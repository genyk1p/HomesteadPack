using System.Collections.Generic;

namespace Homestead
{
    /// <summary>
    /// A module of a colony as it joins a depot: its recipe (the chosen option's, as the part carries it), the chosen option, its
    /// key, the part's title, its waste intake's share and its mass for the camp — told by a live part (<see cref="Of"/>:
    /// «Подключить», the VAB planner, the camp's batch) or by a part stored as a snapshot (<see cref="FromSnapshot"/>: «развернуть
    /// как лагерь» from a warehouse place or an inventory slot, Р7), so that every way counts it alike
    /// (Homestead_ConverterModule.RecipeOnBody, OptionRefusal; Construction/CampSites.BatchOf).
    /// </summary>
    internal sealed class JoiningModule
    {
        /// <summary>The recipe as the part carries it; null — its InputResources / OutputResources did not parse (logged).</summary>
        public IRecipe Recipe;
        /// <summary>The chosen recipe of a part with a recipe changer; null — a part with one recipe.</summary>
        public Homestead_RecipeOption Option;
        /// <summary>The recipe key of a part with one recipe (Homestead_AbstractPartModule.RecipeKey).</summary>
        public string OwnKey;
        /// <summary>И13: doses of Aevumin a day its converter takes while Aevumin is on (Homestead_ConverterModule.AevuminDoses).</summary>
        public int AevuminDoses;
        /// <summary>The part's title.</summary>
        public string Title;
        /// <summary>Е4: the share of a repository's intake the player set (Homestead_WasteIntake), 1 without one.</summary>
        public double IntakeShare = 1;
        /// <summary>Б15: the part is a passenger terminal (its recipe must be a terminal's).</summary>
        public bool TerminalPart;
        /// <summary>The module's mass for the camp's ceiling (А2: the chosen recipe's, else the part's prefab), t.</summary>
        public double MassT;
        /// <summary>7.5: a half of a solar station taken down (Construction/Halves) — it joins no depot.</summary>
        public bool Half;
        /// <summary>A stored part only: the recipe key saved in its snapshot that the part no longer has (the model's list
        /// changed) — <see cref="Option"/> is the one its part would work by instead; null — as saved.</summary>
        public string ReplacedKey;

        /// <summary>The recipe's key: the chosen option's, else the part's own.</summary>
        public string Key => Option != null ? Option.RecipeKey : OwnKey;

        /// <summary>A module of a colony: it has a recipe key (the route connector and transporter have none — only the crew joins
        /// through them; every module of the model has one, gen_economy.py).</summary>
        public bool IsColonyModule => Option != null || !string.IsNullOrEmpty(OwnKey);

        /// <summary>«Жилой модуль (Казарма)»: the part, and the chosen recipe when there is a choice.</summary>
        public string LongTitle => Half ? KSP.Localization.Localizer.Format("#LOC_Homestead_Half_Title", WholeTitle) : WholeTitle;

        string WholeTitle => Option != null && !string.IsNullOrEmpty(Option.DisplayName) ? $"{Title} ({Option.DisplayName})" : Title;

        /// <summary>The module of a live part.</summary>
        public static JoiningModule Of(IRecipeProvider module)
        {
            var part = (module as PartModule)?.part;
            var controller = part?.FindModuleImplementing<Homestead_RecipeOptionController>();
            var option = controller?.SelectedOption;
            bool half = controller != null && controller.half;
            return new JoiningModule
            {
                Recipe = module?.HomesteadRecipe,
                Option = option,
                OwnKey = (module as Homestead_AbstractPartModule)?.RecipeKey,
                AevuminDoses = (module as Homestead_ConverterModule)?.AevuminDoses ?? 0,
                Title = part?.partInfo?.title ?? part?.name ?? module?.GetType().Name,
                IntakeShare = part?.FindModuleImplementing<Homestead_WasteIntake>()?.Share ?? 1,
                TerminalPart = part?.FindModuleImplementing<Homestead_PassengerTerminalModule>() != null,
                MassT = (option != null && option.ModuleMass > 0 ? option.ModuleMass : part?.partInfo?.partPrefab?.mass ?? part?.mass ?? 0) * (half ? 0.5 : 1),
                Half = half,
            };
        }

        /// <summary>
        /// The module of a stored part (a PART node of a snapshot): its prefab's converter and recipe options, the recipe chosen by
        /// the saved index and key of its changer (Homestead_RecipeOptionController.ResolveRecipe, as the part's OnStart finds it),
        /// the recipe of the option's — or the converter's own — InputResources / OutputResources, the intake its saved field sets.
        /// Null — no module of a colony could be: the part of a removed mod, or no converter on it (a depot, a hopper, any other
        /// part); a module with no key is returned (<see cref="IsColonyModule"/> false).
        /// </summary>
        public static JoiningModule FromSnapshot(ConfigNode part)
        {
            var name = part?.GetValue("name");
            var prefab = string.IsNullOrEmpty(name) ? null : PartLoader.getPartInfoByName(name)?.partPrefab;
            var converter = prefab?.FindModuleImplementing<Homestead_ConverterModule>();
            if (converter == null)
                return null;
            Homestead_RecipeOption option = null;
            string replaced = null;
            bool half = Homestead.Construction.Halves.IsHalf(part);
            var options = prefab.FindModulesImplementing<Homestead_RecipeOption>();
            if (prefab.FindModuleImplementing<Homestead_RecipeOptionController>() != null && options.Count > 0)
            {
                var saved = Saved(part, nameof(Homestead_RecipeOptionController));
                int index = 0;
                saved?.TryGetValue(Homestead_RecipeOptionController.SelectedRecipeField, ref index);
                string key = saved?.GetValue(Homestead_RecipeOptionController.SelectedRecipeKeyField) ?? "";
                option = options[Homestead_RecipeOptionController.ResolveRecipe(options, index, key)];
                // the saved recipe is gone from the part: another one is taken, as the live part's OnStart takes it — said by
                // the caller (CampDeploy), logged once here
                if (!string.IsNullOrEmpty(key) && option.RecipeKey != key)
                {
                    replaced = key;
                    if (Said.Add("gone|" + name + "|" + key))
                        UnityEngine.Debug.LogWarning($"[Homestead] {name}: the stored part's recipe {key} is gone from the part — recipe {option.RecipeKey} taken");
                }
            }
            string inputs = option != null ? option.InputResources : converter.InputResources;
            string outputs = option != null ? option.OutputResources : converter.OutputResources;
            var ins = Parse(inputs, name);
            var outs = Parse(outputs, name);
            double share = 1;
            if (prefab.FindModuleImplementing<Homestead_WasteIntake>() is Homestead_WasteIntake intake)
            {
                double percent = intake.intakePercent;
                Saved(part, nameof(Homestead_WasteIntake))?.TryGetValue(nameof(Homestead_WasteIntake.intakePercent), ref percent);
                share = Homestead_WasteIntake.ShareOf(percent);
            }
            return new JoiningModule
            {
                Recipe = ins == null || outs == null ? null : new Recipe(ins, outs),
                Option = option,
                OwnKey = converter.RecipeKey,
                AevuminDoses = converter.AevuminDoses,
                Title = prefab.partInfo?.title ?? name,
                IntakeShare = share,
                TerminalPart = prefab.FindModuleImplementing<Homestead_PassengerTerminalModule>() != null,
                MassT = (option != null && option.ModuleMass > 0 ? option.ModuleMass : prefab.mass) * (half ? 0.5 : 1),
                Half = half,
                ReplacedKey = replaced,
            };
        }

        /// <summary>Every module the part <paramref name="prefab"/> may be, one a recipe — its title, key, recipe and mass (the plan of a base
        /// knows the modules set before their records only by the title: Construction/BaseZones).</summary>
        public static IEnumerable<JoiningModule> VariantsOf(Part prefab)
        {
            var converter = prefab?.FindModuleImplementing<Homestead_ConverterModule>();
            if (converter == null) yield break;
            string title = prefab.partInfo?.title ?? prefab.name;
            var options = prefab.FindModulesImplementing<Homestead_RecipeOption>();
            if (prefab.FindModuleImplementing<Homestead_RecipeOptionController>() == null || options.Count == 0) options = new List<Homestead_RecipeOption> { null };
            foreach (var option in options)
            {
                var ins = Parse(option != null ? option.InputResources : converter.InputResources, prefab.name);
                var outs = Parse(option != null ? option.OutputResources : converter.OutputResources, prefab.name);
                yield return new JoiningModule
                {
                    Recipe = ins == null || outs == null ? null : new Recipe(ins, outs), Option = option, OwnKey = converter.RecipeKey, Title = title,
                    MassT = option != null && option.ModuleMass > 0 ? option.ModuleMass : prefab.mass,
                };
            }
        }

        /// <summary>What was logged once already (the warehouse tab reads stored parts twice a second).</summary>
        static readonly HashSet<string> Said = new HashSet<string>();

        /// <summary>A recipe list parsed once per text (the warehouse tab reads stored parts twice a second): a copy of it, or
        /// null when it does not parse — logged once, with the part.</summary>
        static Dictionary<string, int> Parse(string list, string partName)
        {
            list = list ?? "";
            if (!Parsed.TryGetValue(list, out var parsed))
            {
                try
                {
                    parsed = Homestead_AbstractPartModule.ParseRecipeIngredientList(list);
                }
                catch (System.ArgumentException e)
                {
                    // a resource named twice
                    UnityEngine.Debug.LogError($"[Homestead] {partName}: the recipe «{list}» names a resource twice: {e.Message}");
                    parsed = null;
                }
                if (parsed == null)
                    UnityEngine.Debug.LogError($"[Homestead] {partName}: the recipe «{list}» does not parse — the stored module does not deploy");
                Parsed[list] = parsed;
            }
            return parsed == null ? null : new Dictionary<string, int>(parsed);
        }

        static readonly Dictionary<string, Dictionary<string, int>> Parsed = new Dictionary<string, Dictionary<string, int>>();

        /// <summary>The saved MODULE node of the first module called <paramref name="module"/> in the snapshot, or null.</summary>
        static ConfigNode Saved(ConfigNode part, string module)
        {
            foreach (var m in part.GetNodes("MODULE"))
                if (m.GetValue("name") == module)
                    return m;
            return null;
        }
    }
}
