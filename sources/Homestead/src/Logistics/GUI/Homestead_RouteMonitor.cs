using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Homestead
{
    public class Homestead_RouteMonitor
    {
        private bool _displayAllToggle = false;
        private readonly IRouteRegistry _routeRegistry;
        private readonly Dictionary<IRoute, bool> _routeDisplayStatus
            = new Dictionary<IRoute, bool>();
        private GUIStyle _labelStyle;
        private GUIStyle _scrollStyle;

        public Homestead_GuiManageTransfers ManageTransfersGui { get; private set; }

        public Homestead_RouteMonitor(IRegistryCollection routeRegistry)
        {
            _routeRegistry = routeRegistry;

            InitStyles();

            ManageTransfersGui = new Homestead_GuiManageTransfers(routeRegistry);
        }

        public Vector2 DrawWindow(Vector2 scrollPosition, Homestead_GuiFilters filters)
        {
            var newScrollPosition = GUILayout.BeginScrollView(scrollPosition, _scrollStyle, GUILayout.Width(680), GUILayout.Height(760));
            GUILayout.BeginVertical();

            try
            {
                // Display manage transfers button
                GUILayout.BeginHorizontal();
                // the fleets of the routes: intensity, ships, cancelling (порция 4-2г, Homestead.Routes.RoutesWindow) — not in the
                // editor (ships come back outside it); this window closes, or it would cover the new one
                bool withFleets = !HighLogic.LoadedSceneIsEditor;
                // the supply by Kerbin (В7, порция 7-6а, Homestead.Supply.SupplyWindow): not in the editor either
                string supply = KSP.Localization.Localizer.Format("#LOC_Homestead_Supply_Open");
                GUILayout.Label(string.Empty, UIHelper.labelStyle, GUILayout.Width(withFleets ? 230 : 520));
                if (withFleets && GUILayout.Button(supply, UIHelper.buttonStyle, UIHelper.Fit(UIHelper.buttonStyle, supply, 130)))
                {
                    Homestead.Supply.SupplyWindow.Show();
                    Homestead_ScenarioMonitor.CloseAll();
                }
                if (withFleets && GUILayout.Button(KSP.Localization.Localizer.Format("#LOC_Homestead_Routes_Open"), UIHelper.buttonStyle, GUILayout.Width(140)))
                {
                    Homestead.Routes.RoutesWindow.Show();
                    Homestead_ScenarioMonitor.CloseAll();
                }
                string manage = KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_ROUTES_MANAGE");
                if (GUILayout.Button(manage, UIHelper.buttonStyle, UIHelper.Fit(UIHelper.buttonStyle, manage, 120)))
                {
                    ToggleTransfersWindow();
                }
                GUILayout.EndHorizontal();

                // Display column headers
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(_displayAllToggle ? "-" : "+", UIHelper.buttonStyle, GUILayout.Width(20), GUILayout.Height(20)))
                {
                    _displayAllToggle = !_displayAllToggle;
                    var depotKeys = _routeDisplayStatus.Keys.ToArray();
                    for (int i = 0; i < depotKeys.Length; i++)
                    {
                        var key = depotKeys[i];
                        _routeDisplayStatus[key] = _displayAllToggle;
                    }
                }
                GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_ROUTES_ORIGIN"), _labelStyle, GUILayout.Width(150));
                GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_ROUTES_DESTINATION"), _labelStyle, GUILayout.Width(150));
                GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_ROUTES_CARGO"), _labelStyle, GUILayout.Width(90));
                GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_RESOURCE"), _labelStyle, GUILayout.Width(160));
                GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_ROUTES_QUANTITY"), _labelStyle, GUILayout.Width(70));
                GUILayout.EndHorizontal();

                var routes = _routeRegistry.GetRoutes();
                if (routes != null && routes.Count > 0)
                {
                    var orderedRoutes = routes
                        .Where(filters.Shows)
                        .OrderBy(r => r.OriginBody)
                            .ThenBy(r => r.OriginBiome)
                            .ThenBy(r => r.DestinationBody)
                            .ThenBy(r => r.DestinationBiome);

                    foreach (var route in orderedRoutes)
                    {
                        if (!_routeDisplayStatus.ContainsKey(route))
                        {
                            _routeDisplayStatus.Add(route, false);
                        }

                        var visible = _routeDisplayStatus[route];

                        GUILayout.BeginHorizontal();
                        if (GUILayout.Button(visible ? "-" : "+", UIHelper.buttonStyle, GUILayout.Width(20), GUILayout.Height(20)))
                        {
                            _routeDisplayStatus[route] = !_routeDisplayStatus[route];
                            visible = _routeDisplayStatus[route];
                            _displayAllToggle = visible;
                        }
                        GUILayout.Label(string.Format("<color=#FFFFFF>{0}:{1}</color>", route.OriginBody, route.OriginBiome), _labelStyle, GUILayout.Width(150));
                        GUILayout.Label(string.Format("<color=#FFFFFF>{0}:{1}</color>", route.DestinationBody, route.DestinationBiome), _labelStyle, GUILayout.Width(150));
                        GUILayout.Label(string.Format("<color=#FFFFFF>{0}</color>", Colonies.Units.Tonnes(route.Payload)), _labelStyle, GUILayout.Width(90));
                        GUILayout.EndHorizontal();

                        if (visible)
                        {
                            var resources = route.GetResources()
                                .OrderBy(r => r.Key);

                            if (resources.Any())
                            {
                                foreach (var resource in resources)
                                {
                                    var resourceName = resource.Key;

                                    GUILayout.BeginHorizontal();
                                    GUILayout.Label(string.Empty, _labelStyle, GUILayout.Width(410));
                                    GUILayout.Label(resourceName, _labelStyle, GUILayout.Width(160));
                                    GUILayout.Label(string.Format("<color=#FFD900>{0}</color>", HomesteadUnits.Format(resource.Value)), _labelStyle, GUILayout.Width(70));
                                    GUILayout.EndHorizontal();
                                }
                            }
                            else
                            {
                                GUILayout.BeginHorizontal();
                                GUILayout.Label(string.Empty, _labelStyle, GUILayout.Width(410));
                                GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_NONE"), _labelStyle, GUILayout.Width(160));
                                GUILayout.EndHorizontal();
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError(string.Format("[Homestead] ERROR in {0}: {1} Stack Trace: {2}", GetType().Name, ex.Message, ex.StackTrace));
            }
            finally
            {
                GUILayout.EndVertical();
                GUILayout.EndScrollView();
            }

            return newScrollPosition;
        }

        private void InitStyles()
        {
            _labelStyle = new GUIStyle(HighLogic.Skin.label);
            _scrollStyle = new GUIStyle(HighLogic.Skin.scrollView);
        }

        private void ToggleTransfersWindow()
        {
            if (ManageTransfersGui.Shown)
                ManageTransfersGui.ResetAndClose();
            else
                ManageTransfersGui.Show();
        }
    }
}
