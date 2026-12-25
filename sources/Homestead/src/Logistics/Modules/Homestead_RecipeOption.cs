using KSP.Localization;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Homestead
{
    [KSPModule("Recipe")]
    public class Homestead_RecipeOption : PartModule
    {
        private static string NEEDS_TEXT = "#LOC_Homestead_NEEDS"; // Needs
        private static string PROVIDES_TEXT = "#LOC_Homestead_PROVIDES"; // Provides

        [KSPField]
        public string RecipeDisplayName = "Recipe Option";

        [KSPField]
        public string InputResources = string.Empty;

        [KSPField]
        public string OutputResources = string.Empty;

        /// <summary>The tech node that opens this recipe in career and science games (the power recipes: power_out.csv
        /// tech_node, written by tools/gen_economy.py — «рецепты энергоконтейнера открываются по дереву вместе с реакторами
        /// KSPIE», ECONOMY.md, section 6). Empty — always open.</summary>
        [KSPField]
        public string TechRequired = string.Empty;

        /// <summary>The recipe's stable name (tools/recipe_names.csv key, written by tools/gen_economy.py): the controller saves it
        /// next to the index, so a recipe added or removed by the model does not switch a saved part to its neighbour.</summary>
        [KSPField]
        public string RecipeKey = string.Empty;

        /// <summary>The only bodies this recipe works on (internal names, comma separated; written by tools/gen_economy.py): a
        /// recipe of the air — the bodies whose air it takes (Y-16 а, roster_r4_out.csv «11 тела»); He-3 from regolith — the bodies
        /// of its vein that have a factor of its outputs in the model (ВЭ2, <see cref="OutputFactors"/>). Empty — any body: a
        /// recipe of a map vein, the vein decides. The editor offers every recipe; a depot on another body refuses it
        /// (Homestead_ConverterModule.ConnectToDepot), the VAB planner shows it as not working there.</summary>
        [KSPField]
        public string Bodies = string.Empty;

        string[] BodyList => Bodies.Split(',').Select(b => b.Trim()).Where(b => b.Length > 0).ToArray();

        /// <summary>The recipe works on this body (internal name).</summary>
        public bool WorksOn(string body) => string.IsNullOrEmpty(Bodies) || BodyList.Contains(body);

        /// <summary>The bodies for the player: their names in the game's language once the bodies exist, else the internal ones
        /// (GetInfo runs while parts load).</summary>
        public string BodiesTitle => string.Join(", ", BodyList.Select(BodyTitle).ToArray());

        static string BodyTitle(string name)
        {
            try
            {
                var b = FlightGlobals.fetch != null ? FlightGlobals.Bodies.FirstOrDefault(c => c != null && c.name == name) : null;
                if (b != null)
                    return b.displayName.LocalizeRemoveGender();
            }
            catch (System.Exception)
            {
            }
            return name;
        }

        /// <summary>Chem 4.1, ВЭ2 (в): the factor of the outputs on each body, «Body:factor,…» (He-3 from regolith: the body's
        /// sunlight, solar_night_out.csv he3_factor, written by tools/gen_economy.py); the module joins a depot with its outputs ×
        /// the factor of the depot's body (Colonies.Core.OutputFactors). Empty — the outputs as they are. Bodies lists the same
        /// bodies, so a depot elsewhere refuses the recipe before this is asked.</summary>
        [KSPField]
        public string OutputFactors = string.Empty;

        Dictionary<string, double> _factors;
        bool _factorsRead;
        static readonly HashSet<string> _warnedNoFactor = new HashSet<string>();

        /// <summary>The recipe's outputs depend on the body.</summary>
        public bool HasOutputFactors => !string.IsNullOrEmpty(OutputFactors);

        /// <summary>The factor of the outputs on <paramref name="body"/>; false — the body has none above 0, or the field is not
        /// readable: a settings error (the generator writes a factor for every body of Bodies), said once per recipe and body in
        /// KSP.log; the recipe does not join a depot there.</summary>
        public bool TryOutputFactor(string body, out double factor)
        {
            factor = 1;
            if (!_factorsRead)
            {
                _factorsRead = true;
                _factors = Colonies.Core.OutputFactors.Parse(OutputFactors);
                if (_factors == null)
                    UnityEngine.Debug.LogError("[Homestead] recipe " + RecipeKey + ": OutputFactors «" + OutputFactors +
                                               "» not readable — the recipe joins no depot");
            }
            if (_factors != null && body != null && _factors.TryGetValue(body, out factor) && factor > 0)
                return true;
            if (_factors != null && _warnedNoFactor.Add(RecipeKey + "|" + body))
                UnityEngine.Debug.LogError("[Homestead] recipe " + RecipeKey + ": no output factor above 0 for " + body +
                                           " in OutputFactors «" + OutputFactors + "» — the recipe joins no depot there");
            factor = 1;
            return false;
        }

        /// <summary>The factors for the player: «Moho ×2,5, Mun ×1, Ike ×0,185».</summary>
        string OutputFactorsTitle
        {
            get
            {
                var table = Colonies.Core.OutputFactors.Parse(OutputFactors);
                if (table == null)
                    return OutputFactors;
                var ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
                return string.Join(", ", table.Select(f => BodyTitle(f.Key) + " ×" + UI.Core.NumberFormat.Number(f.Value,
                    Decimals(f.Value), ru)).ToArray());
            }
        }

        /// <summary>As many decimals as the number needs, three at most.</summary>
        static int Decimals(double v)
        {
            var d = 0;
            while (d < 3 && System.Math.Abs(v * System.Math.Pow(10, d) - System.Math.Round(v * System.Math.Pow(10, d))) > 1e-9)
                d++;
            return d;
        }

        /// <summary>Е2: fuel sealed in the module with this recipe, «Resource,amount» (the small fission plant: EnrichedUranium,15 =
        /// 165 kg, r4-Q9 A) — not a resource, it cannot be pumped out; the recipe changer puts it in its field sealedFuel, which
        /// KerbinNuclearBan reads (radioactive for its penalties, but may leave Kerbin, r5-Q2 B). Empty — none.</summary>
        [KSPField]
        public string SealedFuel = string.Empty;

        /// <summary>Е2: one module with this recipe per real biome (r4-Q2 A) — Homestead_ConverterModule.ConnectToDepot refuses a
        /// second (Colonies/OnePerBiome.cs).</summary>
        [KSPField]
        public bool OnePerBiome;

        /// <summary>Е2: not on Kerbin's surface (R5B-1; Colonies.Places.IsHomeSurface).</summary>
        [KSPField]
        public bool NotOnKerbinSurface;

        /// <summary>Е4: a repository — only at a depot on the surface of a body, not in orbit (ECONOMY_draft.txt 20.2).</summary>
        [KSPField]
        public bool SurfaceOnly;

        /// <summary>КТР-2 (rules_contracts.txt ЗК12): weightlessness — only at an orbital depot of any body, not on the ground.</summary>
        [KSPField]
        public bool OrbitOnly;

        /// <summary>Why this recipe never works at the depot <paramref name="biome"/> of <paramref name="body"/>, whatever the depot has: another body
        /// (<see cref="WorksOn"/>), the ground or the orbit; null — the place is right, or it is no question (<paramref name="biome"/> null: a planner without a
        /// place). Asked by every door a module joins a depot by (Homestead_ConverterModule.RecipeOnBody) and before a module is paid for (Departments.ModuleBuilds,
        /// HomeSites.Sites).</summary>
        internal string SpotRefusal(string body, string biome)
        {
            if (!WorksOn(body))
                return Localizer.Format("#LOC_Homestead_RECIPE_WRONG_BODY_MESSAGE", DisplayName, BodiesTitle);
            if (biome == null || !SurfaceOnly && !OrbitOnly)
                return null;
            bool orbit = biome.StartsWith("Orbit", System.StringComparison.Ordinal);
            if (SurfaceOnly && orbit)
                return Localizer.Format("#LOC_Homestead_RECIPE_SURFACE_ONLY_MESSAGE", DisplayName);
            return OrbitOnly && !orbit ? Localizer.Format("#LOC_Homestead_RECIPE_ORBIT_ONLY_MESSAGE", DisplayName) : null;
        }

        /// <summary>Е4: a repository's packaging, «Metals,Dirt» — scaled by the intake the player sets (Homestead_WasteIntake, 20.2);
        /// empty — the recipe is not scaled.</summary>
        [KSPField]
        public string IntakeScaled = string.Empty;

        public string[] IntakeScaledList => string.IsNullOrEmpty(IntakeScaled) ? new string[0]
            : IntakeScaled.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();

        /// <summary>А2: the module's mass with this recipe, t (recipes_out.csv module_mass_t); 0 — the part's own.</summary>
        [KSPField]
        public double ModuleMass;

        /// <summary>А2: the module's price with this recipe, funds (recipes_out.csv container_price); 0 — the part's own.</summary>
        [KSPField]
        public double ModuleCost;

        /// <summary>Б15 (П15, П16): a passenger terminal — F, kerbals one flight carries out of or into its node; 0 — not a
        /// terminal. Economy/Passengers.cfg (generated from passenger_out.csv). Registered in the node when the module joins it
        /// (Passengers.Terminals).</summary>
        [KSPField]
        public int TerminalSeats;

        /// <summary>Б15: a passenger terminal's Q — kerbals in flight at once on the flights that left its node.</summary>
        [KSPField]
        public int TerminalInFlight;

        public bool IsTerminal => TerminalSeats > 0 && TerminalInFlight > 0;

        static HashSet<string> _treeTechs;
        static readonly HashSet<string> _warnedMissingTech = new HashSet<string>();

        /// <summary>The node is in the game's tech tree; null — the tree is not loaded yet (asked again later).</summary>
        static bool? InTree(string tech)
        {
            if (_treeTechs == null)
            {
                var nodes = AssetBase.RnDTechTree?.GetTreeTechs();
                if (nodes == null || nodes.Length == 0)
                    return null;
                _treeTechs = new HashSet<string>(nodes.Where(n => n != null).Select(n => n.techID));
            }
            return _treeTechs.Contains(tech);
        }

        /// <summary>The tech node's title for the player; its id when the tree has no title for it (GetInfo runs while parts
        /// load too, before the tech tree).</summary>
        public string TechTitle
        {
            get
            {
                string tech = null;
                try
                {
                    tech = ResearchAndDevelopment.GetTechnologyTitle(TechRequired);
                }
                catch (System.Exception)
                {
                }
                return string.IsNullOrEmpty(tech) ? TechRequired : Localizer.Format(tech);
            }
        }

        /// <summary>The sealed fuel for the player: «Enriched Uranium 15 (0,165 т)» — the resource's name in the game's language
        /// and its mass when the game defines the resource.</summary>
        public string SealedFuelTitle
        {
            get
            {
                var p = SealedFuel.Split(',');
                if (p.Length != 2 || !double.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount))
                    return SealedFuel;
                var def = PartResourceLibrary.Instance?.GetDefinition(p[0].Trim());
                var name = def != null && !string.IsNullOrEmpty(def.displayName) ? Localizer.Format(def.displayName) : p[0].Trim();
                var ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
                var text = name + " " + UI.Core.NumberFormat.Number(amount, 0, ru);
                return def != null && def.density > 0 ? text + " (" + Colonies.Units.Tonnes(amount * def.density * 1000) + ")" : text;
            }
        }

        /// <summary>The name for the player (RecipeDisplayName is a localization key).</summary>
        public string DisplayName => Localizer.Format(RecipeDisplayName);

        /// <summary>Open in this game: no tech node, a game without research, or the node researched.</summary>
        public bool IsResearched => TechOpen(TechRequired, "recipe " + RecipeKey);

        /// <summary>The node is researched in this game — or there is nothing to research: no node, a game without research, a node
        /// that is not in the tree (<paramref name="what"/> is then open, said once in KSP.log).</summary>
        internal static bool TechOpen(string tech, string what)
        {
            if (string.IsNullOrEmpty(tech) || HighLogic.CurrentGame == null || ResearchAndDevelopment.Instance == null)
                return true;
            var mode = HighLogic.CurrentGame.Mode;
            if (mode != Game.Modes.CAREER && mode != Game.Modes.SCIENCE_SANDBOX)
                return true;
            if (InTree(tech) == false)
            {
                // the node's tree is not installed (the power nodes are Community Tech Tree's): open rather than locked for good
                if (_warnedMissingTech.Add(tech))
                    UnityEngine.Debug.LogWarning("[Homestead] " + what + ": tech node " + tech + " is not in the tech tree — it is open");
                return true;
            }
            return ResearchAndDevelopment.GetTechnologyState(tech) == RDTech.State.Available;
        }

        /// <summary>РД22: the recipe makes Aevumin — closed while Aevumin is off (the setting «Радиация на базах»).</summary>
        [KSPField]
        public bool NeedsAevumin;

        /// <summary>Open in this game: researched, and not closed by a field trial (Trials.FieldTrials, todo/trials-tz.md Т4, Т6: a
        /// group not passed yet, or a reactor license not passed yet; the trials off, a sandbox, a group or license not
        /// introduced — open).</summary>
        public bool IsOpen => IsResearched && Trials.FieldTrials.IsRecipeOpen(RecipeKey)
                              && (!NeedsAevumin || Homestead.Aevumin.AevuminRules.Active);

        /// <summary>Why the recipe cannot join a depot in this game, for the player; null — it can. The tech node first.</summary>
        public string ClosedMessage
        {
            get
            {
                if (!IsResearched)
                    return Localizer.Format("#LOC_Homestead_RECIPE_LOCKED_MESSAGE", DisplayName, TechTitle);
                if (!Trials.FieldTrials.IsRecipeOpen(RecipeKey))
                    return Trials.FieldTrials.ClosedMessage(RecipeKey, DisplayName);
                if (NeedsAevumin && !Homestead.Aevumin.AevuminRules.Active)
                    return DisplayName + ": " + Homestead.Aevumin.AevuminRules.ClosedReason;
                return null;
            }
        }

        public override string GetInfo()
        {
            var info = new StringBuilder();
            info
                .AppendLine(DisplayName)
                .AppendLine();
            if (!string.IsNullOrEmpty(TechRequired))
            {
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_TECH", TechTitle));
            }
            // GetInfo is written once, while parts load: the trial or reactor license that opens the recipe, not whether this
            // game passed it
            var trial = Trials.FieldTrials.InfoLine(RecipeKey);
            if (trial != null)
            {
                info.AppendLine(trial);
            }
            // D-8: the departments this recipe needs away from Kerbin (Economy/Departments.cfg)
            var departments = Departments.DepartmentList.InfoLine(part, RecipeKey);
            if (departments != null)
            {
                info.AppendLine(departments);
            }
            if (!string.IsNullOrEmpty(Bodies))
            {
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_BODIES", BodiesTitle));
            }
            if (HasOutputFactors)
            {
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_OUTPUT_FACTORS", OutputFactorsTitle));
            }
            if (!string.IsNullOrEmpty(SealedFuel))
            {
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_SEALED", SealedFuelTitle));
            }
            if (OnePerBiome)
            {
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_ONE_PER_BIOME"));
            }
            if (NotOnKerbinSurface)
            {
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_NOT_HOME_SURFACE"));
            }
            if (SurfaceOnly)
            {
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_SURFACE_ONLY"));
            }
            if (OrbitOnly)
            {
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_ORBIT_ONLY"));
            }
            if (!string.IsNullOrEmpty(IntakeScaled))
            {
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_INTAKE_SCALED"));
            }
            // Е4: a station with waste joins only when the waste has somewhere to go
            if (Homestead_AbstractPartModule.ParseRecipeIngredientList(OutputResources).Keys.Any(Waste.WasteSites.IsWaste))
            {
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_WASTE"));
            }
            // a word of its own about this recipe, where the texts have one (Ф25 А: the tritium of p-Li6)
            if (!string.IsNullOrEmpty(RecipeKey) && Localizer.TryGetStringByTag("#LOC_Homestead_RECIPE_NOTE_" + RecipeKey, out string note))
            {
                info.AppendLine(note);
            }
            if (ModuleMass > 0 && ModuleCost > 0)
            {
                // numbers as in the windows (skill homestead-ui): a decimal comma in ru, thousands split by U+00A0
                var ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
                info.AppendLine(Localizer.Format("#LOC_Homestead_RECIPE_MASS_COST", Colonies.Units.Tonnes(ModuleMass * 1000),
                    UI.Core.NumberFormat.Whole(ModuleCost, ru)));
            }

            if (!string.IsNullOrEmpty(InputResources))
            {
                var inputs = Homestead_AbstractPartModule.ParseRecipeIngredientList(InputResources);
                info.AppendFormat("<color=#99FF00>{0}:</color>", NEEDS_TEXT);
                info.AppendLine();
                foreach (var resource in inputs)
                {
                    info
                        .Append("  ")   // an item one step in (TextLayout.Indented below)
                        .Append(Colonies.Units.VeinTitle(resource.Key) ?? resource.Key)
                        .Append(": ")
                        .Append(HomesteadUnits.Format(resource.Value))
                        .AppendLine();
                }
            }
            if (!string.IsNullOrEmpty(OutputResources))
            {
                var outputs = Homestead_AbstractPartModule.ParseRecipeIngredientList(OutputResources);
                info.AppendFormat("<color=#99FF00>{0}:</color>", PROVIDES_TEXT);
                info.AppendLine();
                foreach (var resource in outputs)
                {
                    info
                        .Append("  ")   // an item one step in (TextLayout.Indented below)
                        .Append(Colonies.Units.VeinTitle(resource.Key) ?? resource.Key)
                        .Append(": ")
                        .Append(HomesteadUnits.Format(resource.Value))
                        .AppendLine();
                }
            }

            return Homestead.UI.Core.TextLayout.Indented(info.ToString());
        }

        public override void OnAwake()
        {
            base.OnAwake();

            if (Localizer.TryGetStringByTag("#LOC_Homestead_NEEDS", out string needsText))
            {
                NEEDS_TEXT = needsText;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_PROVIDES", out string providesText))
            {
                PROVIDES_TEXT = providesText;
            }
        }
    }
}
