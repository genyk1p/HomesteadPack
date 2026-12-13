using KSP.UI.Screens;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Homestead
{
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public class Homestead_ScenarioMonitor_Editor : Homestead_ScenarioMonitor
    {
        public Homestead_ScenarioMonitor_Editor()
        {
            _isEditor = true;
        }
    }

    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class Homestead_ScenarioMonitor_Flight : Homestead_ScenarioMonitor { }

    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public class Homestead_ScenarioMonitor_SpaceCenter : Homestead_ScenarioMonitor { }

    [KSPAddon(KSPAddon.Startup.TrackingStation, false)]
    public class Homestead_ScenarioMonitor_TStation : Homestead_ScenarioMonitor { }

    public class Homestead_ScenarioMonitor : MonoBehaviour
    {
        private readonly List<Homestead.UI.HsImguiWindow> _childWindows = new List<Homestead.UI.HsImguiWindow>();
        private readonly Dictionary<IDepot, bool> _depotDisplayStatus
            = new Dictionary<IDepot, bool>();
        private bool _displayAllToggle = false;
        private bool _hasInitStyles = false;
        protected bool _isEditor = false;
        private GUIStyle _labelStyle;
        private GUIStyle _wrapStyle;
        /// <summary>The brigades' lines of each depot shown (7-1в-3, Р16–Р26), worked out at a layout pass twice a second: a repaint
        /// draws what its layout counted (IMGUI wants the same controls in both).</summary>
        private readonly Dictionary<string, List<KeyValuePair<int, string>>> _brigadeLines = new Dictionary<string, List<KeyValuePair<int, string>>>();
        private float _brigadeLinesAt = -1f;
        private int _brigadeLinesFrame = -1;
        private bool _brigadeLinesFailed;
        private Homestead_GuiFilters _filters;
        private Homestead_PlanningMonitor _planningMonitor;
        private Homestead_RouteMonitor _routeMonitor;
        private Vector2 _scrollPos = Vector2.zero;
        private GUIStyle _scrollStyle;
        private GUIStyle _smButtonStyle;
        private GUIStyle _closeButtonStyle;
        private string[] _tabLabels;
        private int _trainingTabIndex = -1;
        private readonly Homestead.Training.TrainingTab _trainingTab = new Homestead.Training.TrainingTab();
        private int _sitesTabIndex = -1;
        private readonly Homestead.Bases.SitesTab _sitesTab = new Homestead.Bases.SitesTab();
        private int _milestonesTabIndex = -1;
        private readonly Homestead.Milestones.MilestonesTab _milestonesTab = new Homestead.Milestones.MilestonesTab();
        private int _passengersTabIndex = -1;
        private readonly Homestead.Passengers.PassengersTab _passengersTab = new Homestead.Passengers.PassengersTab();
        private int _warehouseTabIndex = -1;
        private readonly Homestead.Construction.WarehouseTab _warehouseTab = new Homestead.Construction.WarehouseTab();
        private int _yardTabIndex = -1;
        private readonly Homestead.Yard.YardTab _yardTab = new Homestead.Yard.YardTab();
        private Rect _windowPosition = new Rect(300, 60, 700, 460);
        private GUIStyle _windowStyle;
        private int _windowId;
        private ApplicationLauncherButton _homesteadButton;
        private IRegistryCollection _homesteadRegistry;
        private Homestead_ScenarioModule _homesteadScenario;

        public static bool showGui = false;
        public int activeTab = 0;

        /// <summary>
        /// Implementation of <see cref="MonoBehaviour"/>.Awake
        /// </summary>
        void Awake()
        {
            var texture = new Texture2D(36, 36, TextureFormat.RGBA32, false);
            // Homestead: own icon (a house, in git); the original mod's picture is not shipped.
            var textureFile = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/Homestead/Icons/Homestead.png");

            if (GameSettings.VERBOSE_DEBUG_LOG)
                Debug.Log("[Homestead] Homestead_ScenarioMonitor.Awake: Loading " + textureFile);

            texture.LoadImage(File.ReadAllBytes(textureFile));

            _homesteadButton = ApplicationLauncher.Instance.AddModApplication(GuiOn, GuiOff, null, null, null, null,
                ApplicationLauncher.AppScenes.ALWAYS, texture);
        }

        public void GuiOn()
        {
            showGui = true;
        }

        /// <summary>Close the window and pop its toolbar button out (as its «CLOSE»): a window of the new kind opened from here
        /// (the routes window) would stand under this one — IMGUI is drawn over every canvas.</summary>
        public static void CloseAll()
        {
            foreach (var m in FindObjectsOfType<Homestead_ScenarioMonitor>())
            {
                m.GuiOff();
                m._homesteadButton?.SetFalse(false);
            }
        }

        public void GuiOff()
        {
            showGui = false;
        }

        /// <summary>
        /// Implementation of <see cref="MonoBehaviour"/>.Start
        /// </summary>
        void Start()
        {
            _homesteadScenario = FindObjectOfType<Homestead_ScenarioModule>();
            _homesteadRegistry = _homesteadScenario.ServiceManager.GetService<IRegistryCollection>();
            _filters = _homesteadScenario.ServiceManager.GetService<Homestead_GuiFilters>();
            _routeMonitor = _homesteadScenario.ServiceManager.GetService<Homestead_RouteMonitor>();
            _planningMonitor = _homesteadScenario.ServiceManager.GetService<Homestead_PlanningMonitor>();

            _windowId = Random.Range(int.MinValue, int.MaxValue);

            if (!_hasInitStyles)
            {
                InitStyles();
            }

            // Setup tab labels
            _tabLabels = new[] { KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TAB_DEPOTS"), KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TAB_HARVESTABLE"), KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TAB_ROUTES") };
            if (_isEditor)
                _tabLabels = _tabLabels.Concat(new string[] { KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TAB_PLANNER") }).ToArray();

            // Homestead: kerbal training at the space center (roadmap item 18).
            _trainingTabIndex = -1;
            if (HighLogic.LoadedScene == GameScenes.SPACECENTER)
            {
                _trainingTabIndex = _tabLabels.Length;
                _tabLabels = _tabLabels.Concat(new[] { Loc.T("#LOC_Homestead_Training_Tab") }).ToArray();
            }

            // Homestead: flat sites for a new base, in flight (roadmap item 3).
            _sitesTabIndex = -1;
            if (HighLogic.LoadedScene == GameScenes.FLIGHT)
            {
                _sitesTabIndex = _tabLabels.Length;
                _tabLabels = _tabLabels.Concat(new[] { Loc.T("#LOC_Homestead_Sites_Tab") }).ToArray();
            }

            // Homestead: SCANsat survey milestones (todo/scan-milestones-tz.md, СВ-5) — in the space center, flight and the tracking
            // station, when SCANsat is there; career only (the milestones' scenario is a career one).
            _milestonesTabIndex = -1;
            var scene = HighLogic.LoadedScene;
            if ((scene == GameScenes.SPACECENTER || scene == GameScenes.FLIGHT || scene == GameScenes.TRACKSTATION)
                && HighLogic.CurrentGame?.Mode == Game.Modes.CAREER && Homestead.Milestones.ScanSatBridge.Found)
            {
                _milestonesTabIndex = _tabLabels.Length;
                _tabLabels = _tabLabels.Concat(new[] { Loc.T("#LOC_Homestead_Milestones_Tab") }).ToArray();
            }

            // Homestead: the passengers of the nodes (ECONOMY.md Б20, порция 5-5б) — in flight, the space center and the tracking
            // station.
            _passengersTabIndex = -1;
            if (scene == GameScenes.SPACECENTER || scene == GameScenes.FLIGHT || scene == GameScenes.TRACKSTATION)
            {
                _passengersTabIndex = _tabLabels.Length;
                _tabLabels = _tabLabels.Concat(new[] { Loc.T("#LOC_Homestead_PAX_Tab") }).ToArray();
            }

            // Homestead: the warehouses of the nodes (stage 7, portion 7-1б-2) — in flight, the space center and the tracking
            // station (its scenario is loaded there).
            _warehouseTabIndex = -1;
            if (scene == GameScenes.SPACECENTER || scene == GameScenes.FLIGHT || scene == GameScenes.TRACKSTATION)
            {
                _warehouseTabIndex = _tabLabels.Length;
                _tabLabels = _tabLabels.Concat(new[] { Loc.T("#LOC_Homestead_Store_Tab") }).ToArray();
            }

            // Homestead: the colony yard (todo/shipyard-roster-tz.md, Y-5, portion 7-6г-2) — always there in these three scenes (a
            // module may be deployed in flight): its nodes, and the button that opens the window «Верфь колонии».
            _yardTabIndex = -1;
            if (scene == GameScenes.SPACECENTER || scene == GameScenes.FLIGHT || scene == GameScenes.TRACKSTATION)
            {
                _yardTabIndex = _tabLabels.Length;
                _tabLabels = _tabLabels.Concat(new[] { Loc.T("#LOC_Homestead_YardW_Tab") }).ToArray();
            }

            // Setup child windows
            if (!_childWindows.Contains(_routeMonitor.ManageTransfersGui))
                _childWindows.Add(_routeMonitor.ManageTransfersGui);

            // Check for missing hoppers
            StartCoroutine(CheckForMissingHoppers());
        }

        private IEnumerator CheckForMissingHoppers()
        {
            while (!_homesteadRegistry.IsLoaded)
            {
                yield return null;
            }

            // Homestead: the editor has no vessels in FlightGlobals, so upstream
            // treated every hopper as missing and wiped the whole list on each
            // VAB/SPH visit, returning their resources to the depots while the
            // parts stayed connected. Only check where the vessel list is real.
            if (_isEditor || FlightGlobals.Vessels == null || FlightGlobals.Vessels.Count == 0)
            {
                Debug.Log("[Homestead] ScenarioMonitor: skipped missing hopper check (scene "
                    + HighLogic.LoadedScene + ", no vessel list).");
                yield break;
            }

            var hoppers = _homesteadRegistry.GetHoppers();
            if (hoppers.Count > 0)
            {
                var hopperIds = GetHopperIds();
                foreach (var hopper in hoppers)
                {
                    if (!hopperIds.Contains(hopper.Id))
                    {
                        Debug.LogWarning("[Homestead] ScenarioMonitor: Hopper with ID " + hopper.Id + " was not found in game.");
                        var resourcesToRelease = new Dictionary<string, int>();
                        foreach (var input in hopper.Recipe.InputIngredients)
                        {
                            resourcesToRelease.Add(input.Key, input.Value * -1);
                        }

                        var result = hopper.Depot.NegotiateConsumer(resourcesToRelease);
                        if (result is FailedNegotiationResult)
                        {
                            Debug.LogError("[Homestead] Could not release hopper resources back to depot.");
                        }

                        _homesteadRegistry.RemoveHopper(hopper.Id);
                    }
                }
            }
        }

        private List<string> GetHopperIds()
        {
            var vessels = FlightGlobals.Vessels;
            List<string> hopperIds = new List<string>();
            foreach (var vessel in vessels)
            {
                if (vessel.loaded)
                {
                    var modules = vessel.FindPartModulesImplementing<Homestead_HopperModule>();
                    var ids = modules.Select(m => m.HopperId);
                    hopperIds.AddRange(ids);
                }
                else
                {
                    foreach (var part in vessel.protoVessel.protoPartSnapshots)
                    {
                        foreach (var module in part.modules)
                        {
                            if (module.moduleName == "Homestead_HopperModule")
                            {
                                var id = module.moduleValues.GetValue("HopperId") ?? string.Empty;
                                if (!string.IsNullOrEmpty(id))
                                {
                                    hopperIds.Add(id);
                                }
                            }
                        }
                    }
                }
            }

            return hopperIds;
        }

        private void InitStyles()
        {
            _windowStyle = new GUIStyle(HighLogic.Skin.window)
            {
                fixedWidth = 700f,
                fixedHeight = 900f
            };
            _labelStyle = new GUIStyle(HighLogic.Skin.label);
            _wrapStyle = new GUIStyle(_labelStyle) { wordWrap = true };
            _scrollStyle = new GUIStyle(HighLogic.Skin.scrollView);
            _smButtonStyle = new GUIStyle(HighLogic.Skin.button)
            {
                fontSize = 10
            };
            _closeButtonStyle = new GUIStyle(UIHelper.buttonStyle)
            {
                stretchWidth = true,
                alignment = TextAnchor.MiddleCenter,
            };

            _hasInitStyles = true;
        }

        /// <summary>
        /// Implementation of <see cref="MonoBehaviour"/>.OnGUI
        /// </summary>
        void OnGUI()
        {
            try
            {
                if (!showGui)
                    return;

                // Draw main window
                _windowPosition = GUILayout.Window(_windowId, _windowPosition, OnWindow, "Homestead", _windowStyle);

                // Draw child windows
                foreach (var window in _childWindows)
                    window.Draw();
            }
            catch (Exception ex)
            {
                Debug.LogError("[Homestead] ERROR in Homestead_ScenarioMonitor.OnGUI: " + ex.Message);
            }
        }

        /// <summary>
        /// Displays the outer Homestead UI
        /// </summary>
        private void OnWindow(int windowId)
        {
            GUILayout.BeginVertical();

            // Show UI navigation tabs
            GUILayout.BeginHorizontal();
            // six tabs do not fit the window's 700 px in a row (the last one was cut off): more than five go in two rows
            var perRow = _tabLabels.Length <= 5 ? _tabLabels.Length : (_tabLabels.Length + 1) / 2;
            var newActiveTab = GUILayout.SelectionGrid(activeTab, _tabLabels, perRow, _smButtonStyle);
            if (newActiveTab != activeTab)
            {
                // If a new tab was selected, hide the route transfer manager window
                _routeMonitor.ManageTransfersGui.Hide();
                Homestead.UI.HsImguiDropdown.CloseOpen();
                activeTab = newActiveTab;
            }
            GUILayout.EndHorizontal();

            // Display filter buttons

            // Show the UI for the currently selected tab
            if (activeTab == _trainingTabIndex)
                _trainingTab.Draw();
            else if (activeTab == _sitesTabIndex)
                _sitesTab.Draw();
            else if (activeTab == _milestonesTabIndex)   // before the switch: in the tracking station its index is 3 (case 3 is the editor's Planner)
                _milestonesTab.Draw();
            else if (activeTab == _passengersTabIndex)   // before the switch too: its index may be 3
                _passengersTab.Draw();
            else if (activeTab == _warehouseTabIndex)
                _warehouseTab.Draw();
            else if (activeTab == _yardTabIndex)
                _yardTab.Draw();
            else switch (activeTab)
            {
                case 0:
                    _filters.Draw();
                    ShowDepots();
                    break;
                case 1:
                    _filters.Draw();
                    ShowHarvestableResources();
                    break;
                case 2:
                    _filters.Draw(true);
                    _scrollPos = _routeMonitor.DrawWindow(_scrollPos, _filters);
                    break;
                case 3:
                    _planningMonitor.RefreshCache();
                    _scrollPos = _planningMonitor.DrawWindow(_scrollPos);
                    break;
            }

            // Show Close button
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_CLOSE"), _closeButtonStyle))
            {
                GuiOff();
                if (_homesteadButton != null)
                {
                    _homesteadButton.SetFalse(false);
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();

            if (Homestead.UI.HsImguiClose.Draw(_windowPosition.width))
            {
                GuiOff();
                _homesteadButton?.SetFalse(false);
            }

            // the open drop-down list of the tab, over what it has drawn
            if (activeTab >= 0 && activeTab <= 2)
                _filters.DrawLists(_windowPosition.size);
            else if (activeTab == 3)
                _planningMonitor.DrawLists(_windowPosition.size);

            // the «?» hints of the tabs drawn by IMGUI (the milestones' header), on top of everything
            Homestead.UI.HsImguiHint.Draw(new Rect(0, 0, _windowPosition.width, _windowPosition.height));

            // Make UI window draggable
            GUI.DragWindow();
        }

        private bool IsAssembledResource(IResourceStream resource)
        {
            return _homesteadScenario.Configuration.AssembledResourcesFilter.Contains(resource.ResourceName);
        }

        private bool IsCrewResource(IResourceStream resource)
        {
            return resource.ResourceName.EndsWith(Homestead_CrewModule.CREW_RESOURCE_SUFFIX);
        }
        
        private bool IsLifeSupportResource(IResourceStream resource)
        {
            return _homesteadScenario.Configuration.LifeSupportResourcesFilter.Contains(resource.ResourceName);
        }

        private bool IsHarvestableResource(IResourceStream resource)
        {
            return resource.ResourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX);
        }

        private bool IsRawResource(IResourceStream resource)
        {
            return _homesteadScenario.Configuration.AllowedHarvestableResources.Contains(resource.ResourceName);
        }

        private bool IsRefinedResource(IResourceStream resource)
        {
            return _homesteadScenario.Configuration.RefinedResourcesFilter.Contains(resource.ResourceName);
        }

        private bool IsFilterMatch(IResourceStream resource)
        {
            // Homestead: a resource of no list (a new resource of the model nobody put into Homestead.cfg) shows with every
            // tab rather than nowhere.
            if (!IsAssembledResource(resource) && !IsCrewResource(resource) && !IsLifeSupportResource(resource)
                && !IsRawResource(resource) && !IsRefinedResource(resource))
            {
                return true;
            }
            var isMatch = false;
            if (_filters.ShowAssembledMaterials)
            {
                isMatch |= IsAssembledResource(resource);
            }
            if (_filters.ShowCrew)
            {
                isMatch |= IsCrewResource(resource);
            }
            if (_filters.ShowLifeSupportMaterials)
            {
                isMatch |= IsLifeSupportResource(resource);
            }
            if (_filters.ShowRawMaterials)
            {
                isMatch |= IsRawResource(resource);
            }
            if (_filters.ShowRefinedMaterials)
            {
                isMatch |= IsRefinedResource(resource);
            }

            return isMatch;
        }

        private void ShowDepots()
        {
            ShowResources(r => !IsHarvestableResource(r) && IsFilterMatch(r), showResidents: true);
        }

        /// <summary>The brigades' lines of <paramref name="depot"/> (Brigades.DepotLines) — anew every 0,5 s, cleared only at the
        /// first call of a frame's first layout pass, so every pass of that frame (its layout, the repaint and the input events
        /// after it) draws the same lines. A failure — no lines, logged once.</summary>
        private List<KeyValuePair<int, string>> BrigadeLines(IDepot depot)
        {
            if (Event.current != null && Event.current.type == EventType.Layout && Time.frameCount != _brigadeLinesFrame)
            {
                _brigadeLinesFrame = Time.frameCount;
                if (Time.realtimeSinceStartup - _brigadeLinesAt >= 0.5f)
                {
                    _brigadeLines.Clear();
                    _brigadeLinesAt = Time.realtimeSinceStartup;
                }
            }
            string key = depot.Body + ":" + depot.Biome;
            if (!_brigadeLines.TryGetValue(key, out var lines))
            {
                try
                {
                    lines = Homestead.Construction.Brigades.DepotLines(depot.Body, depot.Biome);
                }
                catch (Exception e)
                {
                    lines = new List<KeyValuePair<int, string>>();
                    if (!_brigadeLinesFailed)
                    {
                        _brigadeLinesFailed = true;
                        Debug.LogError($"[Homestead] brigades: the lines of the «Depots» tab not made (logged once): {e}");
                    }
                }
                _brigadeLines[key] = lines;
            }
            return lines;
        }

        private void ShowHarvestableResources()
        {
            ShowResources(IsHarvestableResource, KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_ABUNDANCE"), KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_HARVESTED"));
        }

        /// <summary>
        /// Displays the inner Homestead UI depot and harvestable windows
        /// </summary>
        private void ShowResources(Func<IResourceStream, bool> resourceFilter, string incomingHeaderLabel = null, string outgoingHeaderLabel = null, string availableHeaderLabel = null, bool showResidents = false)
        {
            incomingHeaderLabel = incomingHeaderLabel ?? KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_INCOMING");
            outgoingHeaderLabel = outgoingHeaderLabel ?? KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_OUTGOING");
            availableHeaderLabel = availableHeaderLabel ?? KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_AVAILABLE");
            _scrollPos = GUILayout.BeginScrollView(_scrollPos, _scrollStyle, GUILayout.Width(680), GUILayout.Height(760));
            GUILayout.BeginVertical();

            try
            {
                // Display column headers
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(_displayAllToggle ? "-" : "+", UIHelper.buttonStyle, GUILayout.Width(20), GUILayout.Height(20)))
                {
                    _displayAllToggle = !_displayAllToggle;
                    var depotKeys = _depotDisplayStatus.Keys.ToArray();
                    for (int i = 0; i < depotKeys.Length; i++)
                    {
                        var key = depotKeys[i];
                        _depotDisplayStatus[key] = _displayAllToggle;
                    }
                }
                GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_BODY_BIOME"), _labelStyle, GUILayout.Width(150));
                GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_RESOURCE"), _labelStyle, GUILayout.Width(155));
                GUILayout.Label(incomingHeaderLabel, _labelStyle, GUILayout.Width(80));
                GUILayout.Label(outgoingHeaderLabel, _labelStyle, GUILayout.Width(80));
                GUILayout.Label(availableHeaderLabel, _labelStyle, GUILayout.Width(80));
                GUILayout.EndHorizontal();

                var depots = _homesteadRegistry.GetDepots();
                if (!string.IsNullOrEmpty(_filters.SelectedOriginDepotBody))
                {
                    depots = depots
                        .Where(d => d.Body == _filters.SelectedOriginDepotBody)
                        .ToList();
                }
                if (!string.IsNullOrEmpty(_filters.SelectedOriginDepotBiome))
                {
                    depots = depots
                        .Where(d => d.Biome == _filters.SelectedOriginDepotBiome)
                        .ToList();
                }
                if (depots != null && depots.Any())
                {
                    var depotsByPlanet = depots
                        .GroupBy(d => d.Body)
                        .OrderBy(g => g.Key)
                        .ToDictionary(g => g.Key, g => g.Select(d => d).OrderBy(d => d.Biome));

                    foreach (var planet in depotsByPlanet)
                    {
                        var planetDisplayName = planet.Key;

                        foreach (var depot in planet.Value)
                        {
                            if (!_depotDisplayStatus.ContainsKey(depot))
                            {
                                _depotDisplayStatus.Add(depot, false);
                            }
                            
                            var resources = depot.GetResources()
                                .Where(resourceFilter)
                                .OrderBy(r => r.ResourceName);

                            if (depot.IsEstablished || resources.Any())
                            {
                                var visible = _depotDisplayStatus[depot];
                                GUILayout.BeginHorizontal();
                                if (GUILayout.Button(visible ? "-" : "+", UIHelper.buttonStyle, GUILayout.Width(20), GUILayout.Height(20)))
                                {
                                    _depotDisplayStatus[depot] = !_depotDisplayStatus[depot];
                                    visible = _depotDisplayStatus[depot];
                                    _displayAllToggle = visible;
                                }
                                GUILayout.Label(string.Format("<color=#FFFFFF>{0}:{1}</color>", planetDisplayName, depot.Biome), _labelStyle, GUILayout.Width(160));
                                if (Passengers.PassengersScenario.HasTerminal(depot.Body, depot.Biome))   // the node's passenger terminal (П15)
                                {
                                    GUILayout.Label(string.Format("<color=#99FF00>{0}</color>", Loc.T("#LOC_Homestead_Depot_TerminalDeployed")), _labelStyle);
                                }
                                var brigades = showResidents ? BrigadeLines(depot) : null;
                                if (brigades != null && brigades.Count > 0)   // the brigades connected here (7-1в-3), seen folded too
                                {
                                    GUILayout.Label(Loc.T("#LOC_Homestead_Depot_BrigadesShort", brigades.Count(l => l.Key == 1)), _labelStyle);
                                }
                                // D-6: the modules the debt's valve may take apart (its window is not in the editor: the
                                // construction's scenario is not loaded there)
                                if (showResidents && !HighLogic.LoadedSceneIsEditor && depot is Depot node && node.Modules.Count > 0)
                                {
                                    GUILayout.FlexibleSpace();
                                    if (GUILayout.Button(Loc.T("#LOC_Homestead_Valve_Open"), UIHelper.buttonStyle, GUILayout.Width(90)))
                                        Valve.ValveWindow.Open(node.Body, node.Biome);
                                }
                                GUILayout.EndHorizontal();

                                if (visible)
                                {
                                    foreach (var resource in resources)
                                    {
                                        // ВЭ3: a vein with a name of its own (LqdHe3Vein — «Газы реголита») shows it; the others
                                        // drop the suffix, as upstream did
                                        var resourceName = Colonies.Units.VeinTitle(resource.ResourceName)
                                            ?? (resource.ResourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX)
                                                ? resource.ResourceName.Remove(resource.ResourceName.Length - Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX.Length)
                                                : resource.ResourceName);

                                        GUILayout.BeginHorizontal();
                                        GUILayout.Label(string.Empty, _labelStyle, GUILayout.Width(170));
                                        GUILayout.Label(resourceName, _labelStyle, GUILayout.Width(155));
                                        GUILayout.Label(string.Format("<color=#FFD900>{0}</color>", HomesteadUnits.Format(resource.Incoming)), _labelStyle, GUILayout.Width(80));
                                        GUILayout.Label(string.Format("<color=#FFD900>{0}</color>", HomesteadUnits.Format(resource.Outgoing)), _labelStyle, GUILayout.Width(80));
                                        GUILayout.Label(string.Format("<color=#FFD900>{0}</color>", HomesteadUnits.Format(resource.Available)), _labelStyle, GUILayout.Width(80));
                                        GUILayout.EndHorizontal();
                                    }

                                    // Ф-18 (ФН50): the node's own roster — who settled here.
                                    var residents = showResidents ? depot.Residents : null;
                                    if (residents != null && residents.Count > 0)
                                    {
                                        GUILayout.BeginHorizontal();
                                        GUILayout.Label(string.Empty, _labelStyle, GUILayout.Width(170));
                                        GUILayout.Label(Loc.T("#LOC_Homestead_Depot_Residents", residents.Count, residents.Sum(r => r.Points)), _labelStyle);
                                        GUILayout.EndHorizontal();
                                        foreach (var resident in residents)
                                        {
                                            GUILayout.BeginHorizontal();
                                            GUILayout.Label(string.Empty, _labelStyle, GUILayout.Width(190));
                                            GUILayout.Label(Loc.T("#LOC_Homestead_Depot_Resident", resident.Name, Homestead.Colonies.Residents.TraitTitle(resident.Trait), resident.Level), _labelStyle);
                                            GUILayout.EndHorizontal();
                                        }
                                    }

                                    // 7-1в-3: the brigades connected to the node — their state, power and kits, the lift (Р26)
                                    if (brigades != null)
                                    {
                                        foreach (var line in brigades)
                                        {
                                            float indent = 170 + 20 * line.Key;
                                            GUILayout.BeginHorizontal();
                                            GUILayout.Label(string.Empty, _labelStyle, GUILayout.Width(indent));
                                            GUILayout.Label(line.Value, _wrapStyle, GUILayout.Width(650 - indent));
                                            GUILayout.EndHorizontal();
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("[Homestead] ERROR in Homestead_ScenarioMonitor.ShowDepots: " + ex.StackTrace);
            }
            finally
            {
                GUILayout.EndVertical();
                GUILayout.EndScrollView();
            }
        }

        /// <summary>
        /// Implementation of <see cref="MonoBehaviour"/>.OnDestroy
        /// </summary>
        void OnDestroy()
        {
            if (_homesteadButton != null)
            {
                ApplicationLauncher.Instance.RemoveModApplication(_homesteadButton);
                _homesteadButton = null;
            }
        }
    }
}
