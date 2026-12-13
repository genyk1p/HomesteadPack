using Homestead.UI;
using KSP.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Homestead
{
    public class Homestead_PlanningMonitor
    {
        private static string NO_DEPOTS_MESSAGE = "#LOC_Homestead_NO_DEPOTS_ESTABLISHED_MESSAGE";  // "There are currently no established depots.";
        private static string INVALID_PART_ATTACHMENT_MESSAGE = "#LOC_Homestead_INVALID_HOPPER_PART_ATTACHMENT_MESSAGE";  // "Hoppers must be detached from other Homestead parts before deployment.";

        private readonly HsImguiDropdown _depotDropdown;
        private readonly IDepotRegistry _depotRegistry;
        private List<IDepot> _depots;
        private GUIContent[] _depotNames;
        private List<IResourceStream> _depotResources;
        private int _selectedDepotIndex = 0;
        private bool _hasHoppers = false;
        private bool _hasNonHoppers = false;

        public bool HasDepots => !(_depots == null || _depots.Count < 1);

        public Homestead_PlanningMonitor(IRegistryCollection depotRegistry)
        {
            _depotRegistry = depotRegistry;

            CreateCache();
            _depotDropdown = new HsImguiDropdown(() => _depotNames, () => _selectedDepotIndex, SelectDepot);

            if (Localizer.TryGetStringByTag("#LOC_Homestead_NO_DEPOTS_ESTABLISHED_MESSAGE", out string noDepotsMessage))
            {
                NO_DEPOTS_MESSAGE = noDepotsMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_INVALID_HOPPER_PART_ATTACHMENT_MESSAGE", out string invalidPartAttachMessage))
            {
                INVALID_PART_ATTACHMENT_MESSAGE = invalidPartAttachMessage;
            }
        }

        private void CreateCache()
        {
            // Cache depots and depot body:biome names
            _depots = _depotRegistry
                .GetDepots()
                .OrderBy(d => d.Body)
                    .ThenBy(d => d.Biome)
                .ToList();

            _depotNames = _depots
                .Select(d => new GUIContent(d.Body + ":" + d.Biome))
                .ToArray();

            // Default to KSC
            var kscIndex = _depots.FindIndex(d => d.Body == "Kerbin" && d.Biome == "KSC");
            if (kscIndex >= 0)
                SelectDepot(kscIndex);
        }

        private void CacheDepotResources(IDepot depot)
        {
            _depotResources = depot.GetResources();
        }

        /// <summary>The open list of depots, over the window's contents (its size — <paramref name="window"/>).</summary>
        public void DrawLists(Vector2 window)
        {
            if (HasDepots)
                _depotDropdown.List(window);
        }

        public Vector2 DrawWindow(Vector2 scrollPosition)
        {
            if (HasDepots)
            {
                GUILayout.BeginVertical();

                // Show depot selection section
                GUILayout.BeginHorizontal();
                GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_DEPOT"), UIHelper.labelStyle, GUILayout.Width(80));

                // Display Previous button
                if (GUILayout.Button(UIHelper.leftArrowSymbol, UIHelper.buttonStyle, GUILayout.Width(30), GUILayout.Height(20)))
                {
                    SelectPreviousDepot();
                }

                // Display depot dropdown
                _depotDropdown.Button();

                // Display Next button
                if (GUILayout.Button(UIHelper.rightArrowSymbol, UIHelper.buttonStyle, GUILayout.Width(30), GUILayout.Height(20)))
                {
                    SelectNextDepot();
                }

                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }

            var newScrollPosition = GUILayout.BeginScrollView(
                scrollPosition,
                UIHelper.scrollStyle,
                GUILayout.Width(680),
                GUILayout.Height(785));
            GUILayout.BeginVertical();

            try
            {
                if (!HasDepots)
                {
                    GUILayout.Label(string.Empty);
                    GUILayout.Label(NO_DEPOTS_MESSAGE);
                }
                else
                {
                    // Create some visual separation between sections
                    GUILayout.Label(string.Empty);

                    // Calculate current vessel recipe — as it works at the selected depot's body (a recipe of other bodies is
                    // left out and named; He-3 from regolith × the body's factor)
                    var ship = EditorLogic.fetch.ship;
                    var depot = _depots[_selectedDepotIndex];
                    var recipe = GetVesselRecipe(ship, depot, Colonies.Places.IsHomeSurfaceDepot(depot.Body, depot.Biome));
                    foreach (var refusal in _refusals)
                        GUILayout.Label("! " + refusal, UIHelper.redLabelStyle);
                    // Д1: a solar station aboard — the light of the depot's place its power comes from
                    var lightLine = Solar.SolarSites.PlannerLine(ship.parts, depot, _depotRegistry);
                    if (lightLine != null)
                        GUILayout.Label(lightLine);
                    // Р10 (stage 7): the camp at this depot — a part of the construction aboard, what is no camp, the ceiling
                    foreach (var (campLine, campRed) in Construction.CampSites.PlannerLines(ship.parts, depot as Depot))
                        GUILayout.Label(campRed ? "! " + campLine : campLine, campRed ? UIHelper.redLabelStyle : UIHelper.whiteLabelStyle);
                    // Р10, Р6 г (stage 7): the inventories aboard go to this depot's warehouse — what it would not take, by the
                    // weight on its body for the crew assigned now, refuses «Подключить»
                    int kerbals = KSP.UI.CrewAssignmentDialog.Instance?.GetManifest()?.CrewCount ?? 0;
                    foreach (var (storeLine, storeRed) in Construction.Unloading.PlannerLines(ship.parts, kerbals,
                                 FlightGlobals.GetBodyByName(depot.Body), depot.Biome))
                        GUILayout.Label(storeRed ? "! " + storeLine : storeLine, storeRed ? UIHelper.redLabelStyle : UIHelper.whiteLabelStyle);
                    // Е4: where the waste of the vessel's stations goes at this depot; into the node — its recipes join the table
                    var wasteIn = new Dictionary<string, int>(recipe.InputIngredients);
                    var wasteOut = new Dictionary<string, int>(recipe.OutputIngredients);
                    var wasteLines = Waste.WasteSites.PlannerLines(_depotRegistry as IRegistryCollection, depot, wasteIn, wasteOut,
                                                                   out var wasteTaken, out var wasteRed);
                    foreach (var line in wasteLines)
                        GUILayout.Label(wasteRed ? "! " + line : line, wasteRed ? UIHelper.redLabelStyle : UIHelper.whiteLabelStyle);
                    if (wasteTaken.Count > 0)
                    {
                        foreach (var flow in wasteTaken)
                        {
                            foreach (var kv in flow.In)
                                wasteIn[kv.Key] = (wasteIn.TryGetValue(kv.Key, out var a) ? a : 0) + kv.Value;
                            foreach (var kv in flow.Out)
                                wasteOut[kv.Key] = (wasteOut.TryGetValue(kv.Key, out var b) ? b : 0) + kv.Value;
                        }
                        recipe = new Recipe(wasteIn, wasteOut);
                    }

                    // Get all affected resources
                    var affectedResources = recipe.InputIngredients.Keys
                        .Union(recipe.OutputIngredients.Keys)
                        .OrderBy(r => r);
                    var suffix = Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX;
                    var affectedHarvestables = affectedResources
                        .Where(r => r.EndsWith(suffix))
                        .ToArray();
                    var affectedNonHarvestables = affectedResources
                        .Where(r => !r.EndsWith(suffix))
                        .ToArray();

                    // Show resource section header
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_RESOURCE"), UIHelper.labelStyle, GUILayout.Width(155));
                    GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_INCOMING"), UIHelper.labelStyle, GUILayout.Width(120));
                    GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_OUTGOING"), UIHelper.labelStyle, GUILayout.Width(120));
                    GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_AVAILABLE"), UIHelper.labelStyle, GUILayout.Width(120));
                    GUILayout.EndHorizontal();

                    // Show how recipe affects resources at the selected depot
                    if (affectedNonHarvestables.Length < 1)
                    {
                        GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_NONE"), UIHelper.whiteLabelStyle);
                    }
                    else
                    {
                        if (_hasHoppers && _hasNonHoppers)
                        {
                            GUILayout.Label("! " + INVALID_PART_ATTACHMENT_MESSAGE, UIHelper.redLabelStyle);
                        }
                        for (int i = 0; i < affectedNonHarvestables.Length; i++)
                        {
                            GUILayout.BeginHorizontal();

                            var resourceName = affectedNonHarvestables[i];
                            GUILayout.Label(resourceName, UIHelper.whiteLabelStyle, GUILayout.Width(155));

                            var depotResource = _depotResources
                                .Where(r => r.ResourceName == resourceName)
                                .FirstOrDefault();
                            var recipeOutputResource = recipe.OutputIngredients
                                .Where(r => r.Key == resourceName)
                                .Select(r => r.Value)
                                .FirstOrDefault();

                            var depotIncoming = depotResource == null ? "0" : HomesteadUnits.Format(depotResource.Incoming);
                            var recipeProvides = recipeOutputResource == 0 ? string.Empty : " (+" + HomesteadUnits.Format(recipeOutputResource) + ")";
                            GUILayout.Label(depotIncoming + recipeProvides, UIHelper.yellowLabelStyle, GUILayout.Width(120));

                            var recipeInputResource = recipe.InputIngredients
                                .Where(r => r.Key == resourceName)
                                .Select(r => r.Value)
                                .FirstOrDefault();
                            var depotOutgoing = depotResource == null ? "0" : HomesteadUnits.Format(depotResource.Outgoing);
                            var recipeConsumes = recipeInputResource == 0 ? string.Empty : " (-" + HomesteadUnits.Format(recipeInputResource) + ")";
                            GUILayout.Label(depotOutgoing + recipeConsumes, UIHelper.yellowLabelStyle, GUILayout.Width(120));

                            var depotAvailable = depotResource == null ? 0 : depotResource.Available;
                            var newAvailable = depotAvailable + recipeOutputResource - recipeInputResource;
                            var availableLabelStyle = newAvailable < 0 ? UIHelper.redLabelStyle : UIHelper.yellowLabelStyle;
                            GUILayout.Label(HomesteadUnits.Format(newAvailable), availableLabelStyle, GUILayout.Width(120));

                            GUILayout.EndHorizontal();
                        }
                    }

                    // Create some visual separation between sections
                    GUILayout.Label(string.Empty);

                    // Show resource section header
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_VEIN"), UIHelper.labelStyle, GUILayout.Width(155));
                    GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_ABUNDANCE"), UIHelper.labelStyle, GUILayout.Width(120));
                    GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_HARVESTED"), UIHelper.labelStyle, GUILayout.Width(120));
                    GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_AVAILABLE"), UIHelper.labelStyle, GUILayout.Width(120));
                    GUILayout.EndHorizontal();

                    // Show how recipe affects harevestable resources at the selected depot
                    if (affectedHarvestables.Length < 1)
                    {
                        GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_NONE"), UIHelper.whiteLabelStyle);
                    }
                    else
                    {
                        for (int i = 0; i < affectedHarvestables.Length; i++)
                        {
                            GUILayout.BeginHorizontal();

                            var resourceName = affectedHarvestables[i];
                            var suffixStartIndex = resourceName.Length - suffix.Length;
                            // ВЭ3: LqdHe3Vein — «Газы реголита»
                            var resourceDisplayName = Colonies.Units.VeinTitle(resourceName) ?? resourceName.Remove(suffixStartIndex);
                            GUILayout.Label(resourceDisplayName, UIHelper.whiteLabelStyle, GUILayout.Width(155));

                            var depotResource = _depotResources
                                .Where(r => r.ResourceName == resourceName)
                                .FirstOrDefault();
                            var recipeOutputResource = recipe.OutputIngredients
                                .Where(r => r.Key == resourceName)
                                .Select(r => r.Value)
                                .FirstOrDefault();

                            var depotIncoming = depotResource == null ? "0" : HomesteadUnits.Format(depotResource.Incoming);
                            var recipeProvides = recipeOutputResource == 0 ? string.Empty : " (+" + HomesteadUnits.Format(recipeOutputResource) + ")";
                            GUILayout.Label(depotIncoming + recipeProvides, UIHelper.yellowLabelStyle, GUILayout.Width(120));

                            var recipeInputResource = recipe.InputIngredients
                                .Where(r => r.Key == resourceName)
                                .Select(r => r.Value)
                                .FirstOrDefault();
                            var depotOutgoing = depotResource == null ? "0" : HomesteadUnits.Format(depotResource.Outgoing);
                            var recipeConsumes = recipeInputResource == 0 ? string.Empty : " (-" + HomesteadUnits.Format(recipeInputResource) + ")";
                            GUILayout.Label(depotOutgoing + recipeConsumes, UIHelper.yellowLabelStyle, GUILayout.Width(120));

                            var depotAvailable = depotResource == null ? 0 : depotResource.Available;
                            var newAvailable = recipeInputResource == 0
                                ? depotAvailable + recipeOutputResource
                                : depotAvailable - recipeInputResource;
                            var availableLabelStyle = newAvailable < 0 ? UIHelper.redLabelStyle : UIHelper.yellowLabelStyle;
                            GUILayout.Label(HomesteadUnits.Format(newAvailable), availableLabelStyle, GUILayout.Width(120));

                            GUILayout.EndHorizontal();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError(string.Format(
                    "[Homestead] Error in {0}: {1} Stack Trace: {2}",
                    GetType().Name,
                    ex.Message,
                    ex.StackTrace));
            }
            finally
            {
                GUILayout.EndVertical();
                GUILayout.EndScrollView();
            }

            return newScrollPosition;
        }

        /// <summary>Why recipes of the vessel do not work at the selected depot's body (shown in red; their recipes are left out).</summary>
        private readonly List<string> _refusals = new List<string>();

        /// <summary>
        /// Reduces all recipes on a vessel down to a single recipe, each as it works at <paramref name="depot"/>
        /// (Homestead_ConverterModule.RecipeOnBody — the same numbers the depot gets when the module connects): its body's
        /// recipes, a solar station's power by the light of its place (Д1); a depot on Kerbin's surface
        /// (<paramref name="homeSurface"/>) refuses the power recipes that may not work there (Е2, Д6).
        /// </summary>
        private IRecipe GetVesselRecipe(ShipConstruct ship, IDepot depot, bool homeSurface)
        {
            var parts = ship.parts
                .SelectMany(p => p.FindModulesImplementing<IRecipeProvider>())
                .Where(p => !(p is Homestead_SurveyModule));

            _hasHoppers = parts.Any(p => p is Homestead_HopperModule);
            _hasNonHoppers = parts.Any(p => !(p is Homestead_HopperModule));

            _refusals.Clear();
            var recipes = new List<IRecipe>();
            foreach (var p in parts)
            {
                var r = Homestead_ConverterModule.RecipeOnBody(p, depot.Body, out var refusal, out _, homeSurface, depot.Biome, _depotRegistry);
                if (r != null)
                    recipes.Add(r);
                else if (refusal != null && !_refusals.Contains(refusal))
                    _refusals.Add(refusal);
            }

            var crewDialog = KSP.UI.CrewAssignmentDialog.Instance;
            if (crewDialog != null)
            {
                var crewManifest = crewDialog.GetManifest();
                if (crewManifest != null && crewManifest.CrewCount > 0)
                {
                    var crewRoster = crewManifest.GetAllCrew(false);
                    var crewRecipe = Homestead_CrewModule.GetCrewRecipe(crewRoster);
                    recipes.Add(crewRecipe);
                }
            }

            var inputIngredients = recipes
                .SelectMany(r => r.InputIngredients)
                .GroupBy(g => g.Key)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Value));
            var outputIngredients = recipes
                .SelectMany(r => r.OutputIngredients)
                .GroupBy(g => g.Key)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Value));

            return new Recipe(inputIngredients, outputIngredients);
        }

        public void RefreshCache()
        {
            SelectDepot(_selectedDepotIndex);
        }

        private void SelectDepot(int index)
        {
            if (!HasDepots)
                return;
            _selectedDepotIndex = index;
            var depot = _depots[index];
            CacheDepotResources(depot);
        }

        private void SelectNextDepot()
        {
            var nextIndex = (_selectedDepotIndex == _depots.Count - 1)
                ? 0
                : _selectedDepotIndex + 1;

            SelectDepot(nextIndex);
        }

        private void SelectPreviousDepot()
        {
            var previousIndex = (_selectedDepotIndex == 0)
                ? _depots.Count - 1
                : _selectedDepotIndex - 1;

            SelectDepot(previousIndex);
        }
    }
}
