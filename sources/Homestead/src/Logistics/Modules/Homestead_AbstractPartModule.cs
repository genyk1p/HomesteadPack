using KSP.Localization;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

using Situations = Vessel.Situations;

namespace Homestead
{
    public abstract class Homestead_AbstractPartModule : PartModule, IRecipeProvider
    {
        protected string _moduleName = "#LOC_Homestead_GenericPartModuleName";
        protected double _nextLazyUpdate = 0d;
        protected IRegistryCollection _registry;
        protected Homestead_ScenarioModule _scenario;

        protected static string CURRENT_BIOME_GUI_NAME
            = "#LOC_Homestead_CURRENT_BIOME_GUI_NAME"; // "Current biome";
        protected static readonly List<string> KSC_BIOMES = new List<string>
        {
            "KSC",
            "Runway",
            "LaunchPad"
        };
        protected static string NEEDS_TEXT = "#LOC_Homestead_NEEDS";  // "Needs"
        protected static string PROVIDES_TEXT = "#LOC_Homestead_PROVIDES";  // "Provides"

        public IRecipe HomesteadRecipe { get; private set; }

        [KSPField(
            guiActive = true,
            guiActiveEditor = false,
            guiName = "Current biome test",
            isPersistant = false)]
        public string CurrentBiome = "???";

        [KSPField]
        public string ModuleName;

        [KSPField]
        public string PartInfo = "Input something, get something else out.";

        [KSPField]
        public string InputResources = string.Empty;

        [KSPField]
        public string OutputResources = string.Empty;

        /// <summary>Т2 (todo/trials-tz.md): the recipe's key (tools/recipe_names.csv) of a part with one recipe and no recipe
        /// changer — written by tools/gen_economy.py next to InputResources / OutputResources; the field trials and their journal
        /// know the recipe by it. A part with a changer leaves it empty: the key is its chosen Homestead_RecipeOption's.</summary>
        [KSPField]
        public string RecipeKey = string.Empty;

        [KSPEvent(
            guiName = "#LOC_Homestead_CONNECT_TO_DEPOT_GUI_NAME",
            active = true,
            guiActive = true,
            guiActiveEditor = false)]
        public void ConnectToDepotEvent()
        {
            ConnectToDepot();
        }

        [KSPAction("Connect to depot")]
        public void ConnectToDepotAction(KSPActionParam param)
        {
            ConnectToDepotEvent();
        }

        protected abstract void ConnectToDepot();

        /// <summary>The player said yes to <see cref="AskVanish"/>: the next ConnectToDepot goes on (and only that one).</summary>
        protected bool _vanishConfirmed;

        /// <summary>
        /// todo/eng-tz.md Э9д: connecting a module takes the whole ship it is on into the colony (Poof) — a ship with a workshop on board has
        /// the button next to «Maintenance». Asked when every check has passed and the ship has more than this one part;
        /// <paramref name="again"/> — the connection anew (everything is checked again). <paramref name="warning"/> — something the player is to know
        /// first (no level place for a landing pad round a new depot, how high the orbital base is to stand for a gas scoop): with it a ship of one
        /// part is asked about too, in the same window; <paramref name="yes"/> — the key of the button then (null — «all the same»). True —
        /// asked, the caller returns.
        /// </summary>
        protected bool AskVanish(System.Action again, string warning = null, string yes = null)
        {
            bool said = _vanishConfirmed;
            _vanishConfirmed = false;
            bool vanishes = vessel.parts.Count > 1;
            if (said || !vanishes && warning == null) return false;
            var text = (warning == null ? "" : warning + (vanishes ? "\n\n" : "")) +
                       (vanishes ? Localizer.Format("#LOC_Homestead_Upkeep_VanishText", vessel.vesselName, vessel.parts.Count, vessel.GetCrewCount()) : "");
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadVanish",
                    text, Localizer.Format(vanishes ? "#LOC_Homestead_Upkeep_VanishTitle" : "#LOC_Homestead_Pad_FoundTitle"), HighLogic.UISkin,
                    new DialogGUIButton(Localizer.Format(warning == null ? "#LOC_Homestead_Upkeep_VanishYes" : yes ?? "#LOC_Homestead_Pad_FoundYes"), () =>
                    {
                        // called by the dialog's button: nothing above it would catch or say a failure
                        try
                        {
                            if (this == null || part == null || vessel == null || !vessel.loaded) return;
                            _vanishConfirmed = true;
                            again();
                        }
                        catch (System.Exception e)
                        {
                            Debug.LogError($"[Homestead] connecting {vessel?.vesselName} after the question failed: {e}");
                            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                        }
                        finally
                        {
                            _vanishConfirmed = false;
                        }
                    }),
                    new DialogGUIButton(Localizer.Format(warning == null ? "#LOC_Homestead_Upkeep_VanishNo" : "#LOC_Homestead_Plan_Cancel"), () => { })),
                false, HighLogic.UISkin);
            return true;
        }

        public void ChangeRecipe(string inputResources, string outputResources)
        {
            ParseRecipe(inputResources, outputResources);
        }

        protected void DisplayMessage(string message)
        {
            Messenger.DisplayMessage(message);
        }

        /// <summary>An input that is not in the recipe itself, a line of the part's info; null — none.</summary>
        protected virtual string ExtraInputInfo => null;

        public override string GetInfo()
        {
            var info = new StringBuilder();
            info
                .AppendLine(PartInfo)
                .AppendLine();

            if (HomesteadRecipe == null)
                ParseRecipe();

            // Т4 г: the field trial or reactor license that opens the recipe (written while parts load: the table, not this
            // game's state)
            var trial = Homestead.Trials.FieldTrials.InfoLine(RecipeKey);
            if (trial != null)
                info.AppendLine(trial);
            // D-8: the departments needed away from Kerbin — here only for a module without a recipe changer (with one, each
            // recipe option says its own)
            if (part != null && part.FindModuleImplementing<Homestead_RecipeOptionController>() == null)
            {
                var departments = Homestead.Departments.DepartmentList.InfoLine(part, RecipeKey);
                if (departments != null)
                    info.AppendLine(departments);
            }

            if (HomesteadRecipe.InputIngredients.Count > 0)
            {
                info.AppendFormat("<color=#99FF00>{0}:</color>", NEEDS_TEXT);
                info.AppendLine();
                foreach (var resource in HomesteadRecipe.InputIngredients)
                {
                    info
                        .Append("  ")   // an item one step in (TextLayout.Indented below)
                        .Append(resource.Key)
                        .Append(": ")
                        .Append(HomesteadUnits.Format(resource.Value))
                        .AppendLine();
                }
                var extra = ExtraInputInfo;
                if (extra != null)
                    info.Append("  ").AppendLine(extra);
            }
            if (HomesteadRecipe.OutputIngredients.Count > 0)
            {
                info.AppendFormat("<color=#99FF00>{0}:</color>", PROVIDES_TEXT);
                info.AppendLine();
                foreach (var resource in HomesteadRecipe.OutputIngredients)
                {
                    info
                        .Append("  ")   // an item one step in (TextLayout.Indented below)
                        .Append(resource.Key)
                        .Append(": ")
                        .Append(HomesteadUnits.Format(resource.Value))
                        .AppendLine();
                }
            }

            return Homestead.UI.Core.TextLayout.Indented(info.ToString());
        }

        protected virtual void GetLocalizedTextValues()
        {
            if (Localizer.TryGetStringByTag(
                "#LOC_Homestead_NEEDS",
                out string needsText))
            {
                NEEDS_TEXT = needsText;
            }
            if (Localizer.TryGetStringByTag(
                "#LOC_Homestead_PROVIDES",
                out string providesText))
            {
                PROVIDES_TEXT = providesText;
            }
        }

        public override string GetModuleDisplayName()
        {
            // Homestead: called at part load, before OnStart localizes _moduleName — the VAB tooltip got the raw key.
            return Localizer.Format(ModuleName ?? _moduleName);
        }

        public static string GetVesselBiome(Vessel vessel)
        {
            vessel.checkLanded();
            vessel.checkSplashed();

            switch (vessel.situation)
            {                
                case Situations.LANDED:
                case Situations.SPLASHED:
                case Situations.PRELAUNCH:
                    if (string.IsNullOrEmpty(vessel.landedAt))
                    {
                        // Homestead: with bases with coordinates on, a vessel inside a base gets the base's name.
                        return Homestead.Bases.BaseLocator.Resolve(vessel, ScienceUtil.GetExperimentBiome(
                            vessel.mainBody,
                            vessel.latitude,
                            vessel.longitude));
                    }
                    else
                    {
                        return GetVesselLandedAtBiome(vessel.landedAt);
                    }
                case Situations.ORBITING:
                    var altitude =
                        ScienceUtil.GetExperimentSituation(vessel) == ExperimentSituations.InSpaceLow ?
                        "" :
                        "High";
                    var ecc = vessel.GetOrbit().eccentricity > 0.1d ?
                        "Eccentric" :
                        "";
                    var suffix = string.Empty;
                    if (!string.IsNullOrEmpty(altitude))
                    {
                        suffix = altitude;
                    }
                    if (!string.IsNullOrEmpty(ecc))
                    {
                        if (!string.IsNullOrEmpty(suffix))
                        {
                            suffix += "/";
                        }
                        suffix += ecc;
                    }
                    if (!string.IsNullOrEmpty(suffix))
                    {
                        suffix = ":Too " + suffix;
                    }
                    else
                    {
                        suffix = OrbitBandSuffix(vessel);   // Б16: the node's band
                    }
                    return $"Orbit{suffix}";
                default:
                    return string.Empty;
            }
        }

        static Homestead_ScenarioModule _bandScenario;
        static readonly HashSet<System.Guid> _bandErrorsLogged = new HashSet<System.Guid>();

        /// <summary>The registry for the band check: the scenario is cached (GetVesselBiome runs once a second for every module,
        /// every frame under warp — no FindObjectOfType each time); Unity's == finds it destroyed after a scene change.</summary>
        static IRegistryCollection BandRegistry()
        {
            if (_bandScenario == null)
                _bandScenario = FindObjectOfType<Homestead_ScenarioModule>();
            return _bandScenario == null ? null : _bandScenario.Registry;
        }

        /// <summary>
        /// Б16 (Colonies/Core/OrbitBand), read only: «:Out of band» — the body's orbital node has an anchor and this orbit is
        /// outside its band; «:Not circular equatorial» / «:Band above low space» — no anchor yet and the orbit could not give one;
        /// «:Band unknown» — not checked (no registry, an exception; logged once a vessel): refused, but a connected hopper keeps
        /// its node; "" — fine. The anchor of an old save's node comes at the first connection (<see cref="AnchorOnConnect"/>).
        /// </summary>
        public static string OrbitBandSuffix(Vessel vessel)
        {
            try
            {
                var reg = BandRegistry();
                if (reg == null)
                    return BandUnknown(vessel, "no registry of depots in this scene");
                var orbit = vessel.GetOrbit();
                var body = vessel.mainBody;
                double anchor = reg.TryGetDepot(body.name, "Orbit", out var depot) && depot != null ? depot.AnchorRadius : 0;
                string s = Homestead.Colonies.Core.OrbitBand.Check(anchor, orbit.PeR, orbit.ApR, orbit.eccentricity, orbit.inclination,
                    orbit.semiMajorAxis, body.Radius + body.scienceValues.spaceAltitudeThreshold);
                return s.Length == 0 ? "" : ":" + s;
            }
            catch (System.Exception e)
            {
                return BandUnknown(vessel, e.ToString());
            }
        }

        static string BandUnknown(Vessel vessel, string why)
        {
            if (_bandErrorsLogged.Add(vessel != null ? vessel.id : System.Guid.Empty))
                Debug.LogError($"[Homestead] node band of {vessel?.vesselName}: not checked, connections refused (once a vessel): {why}");
            return ":" + Homestead.Colonies.Core.OrbitBand.Unknown;
        }

        /// <summary>
        /// Б16: a module connected to a depot — if it is the orbital node of an old save (no anchor) and the orbit is fine
        /// (GetVesselBiome «Orbit»), this orbit becomes the node's anchor («у старых сейвов якорь ставится при первом подходящем
        /// подключении»); the player is told the band. Called by every module right after a successful connection.
        /// </summary>
        public static void AnchorOnConnect(Vessel vessel)
        {
            try
            {
                if (vessel == null || vessel.situation != Situations.ORBITING)
                    return;
                var reg = BandRegistry();
                if (reg == null || !reg.TryGetDepot(vessel.mainBody.name, "Orbit", out var depot) || depot == null || !depot.IsEstablished
                    || depot.AnchorRadius > 0 || GetVesselBiome(vessel) != "Orbit")
                    return;
                double sma = vessel.orbit.semiMajorAxis;
                depot.Anchor(sma);
                try
                {
                    Homestead.Radiation.RadiationSites.OnAnchored(depot, vessel.mainBody);   // И3: the node's level by its band, once
                }
                catch (System.Exception e)
                {
                    Debug.LogError($"[Homestead] radiation: the level of the node at {vessel.mainBody.name} not counted (the next scene counts it): {e}");
                }
                Homestead.Solar.SolarSites.OnAnchored(depot, vessel.mainBody);   // Д2: the node's light by its band, once (logs its own failure)
                Debug.Log($"[Homestead] node {vessel.mainBody.name}:Orbit (an old save's) anchored at {sma:F0} m by the connection of " +
                          $"{vessel.vesselName}: band {Homestead.Colonies.Core.OrbitBand.Low(sma):F0}–{Homestead.Colonies.Core.OrbitBand.High(sma):F0} m");
                Messenger.DisplayMessage(Messenger.OrbitBandAnchored(vessel.mainBody, sma));
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[Homestead] anchoring the node at {vessel?.mainBody?.name} failed (it stays without an anchor): {e}");
            }
        }

        protected string GetVesselBiome()
        {
            return GetVesselBiome(vessel);
        }

        /// <summary>
        /// If landed at or near KSC, this consolidates all KSC mini biomes down to a single biome.
        /// </summary>
        /// <param name="landedAt"><see cref="Vessel.landedAt"/></param>
        /// <returns></returns>
        protected static string GetVesselLandedAtBiome(string landedAt)
        {
            foreach (var biome in KSC_BIOMES)
            {
                if (landedAt.StartsWith(biome))
                    return "KSC";
            }
            return landedAt;
        }

        public override void OnAwake()
        {
            base.OnAwake();

            GetLocalizedTextValues();
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);

            Localizer.TryGetStringByTag(
                "#LOC_Homestead_GenericPartModuleName",
                out _moduleName);

            if (Localizer.TryGetStringByTag(
                "#LOC_Homestead_CURRENT_BIOME_GUI_NAME",
                out string currentBiomeGuiName))
            {
                CURRENT_BIOME_GUI_NAME = currentBiomeGuiName;
            }
            Fields["CurrentBiome"].guiName = CURRENT_BIOME_GUI_NAME;

            _scenario = FindObjectOfType<Homestead_ScenarioModule>();
            _registry = _scenario.ServiceManager.GetService<IRegistryCollection>();

            ParseRecipe();
        }

        protected void ParseRecipe()
        {
            ParseRecipe(InputResources, OutputResources);
        }

        protected void ParseRecipe(string inputResources, string outputResources)
        {
            var inputIngredients = ParseRecipeIngredientList(inputResources);
            var outputIngredients = ParseRecipeIngredientList(outputResources);

            // If inputs or outputs were null, that means there was an error parsing the ingredients
            if (inputIngredients == null || outputIngredients == null)
            {
                return;
            }

            HomesteadRecipe = new Recipe(inputIngredients, outputIngredients);
        }

        public static Dictionary<string, int> ParseRecipeIngredientList(string ingredients)
        {
            var ingredientList = new Dictionary<string, int>();
            if (!string.IsNullOrEmpty(ingredients))
            {
                var tokens = ingredients.Split(',');
                if (tokens.Length % 2 != 0)
                {
                    Debug.LogError(Messenger.RECIPE_PARSE_FAILURE_MESSAGE);
                    return null;
                }
                for (int i = 0; i < tokens.Length - 1; i += 2)
                {
                    var resource = tokens[i];
                    var quantityString = tokens[i + 1];

                    if (!int.TryParse(quantityString, out int quantity))
                    {
                        Debug.LogError(Messenger.RECIPE_PARSE_FAILURE_MESSAGE);
                        return null;
                    }

                    ingredientList.Add(resource, quantity);
                }
            }

            return ingredientList;
        }

        protected virtual void Update()
        {
            if (HighLogic.LoadedSceneIsFlight)
            {
                var now = Planetarium.GetUniversalTime();
                if (now >= _nextLazyUpdate)
                {
                    _nextLazyUpdate = now + 1d;  // wait one second between biome updates
                    LazyUpdate();
                }
            }
        }

        /// <summary>
        /// Called during Update, but just every second once
        /// </summary>
        protected virtual void LazyUpdate()
        {
            // Display current biome in PAW
            CurrentBiome = GetVesselBiome();
        }
    }
}
