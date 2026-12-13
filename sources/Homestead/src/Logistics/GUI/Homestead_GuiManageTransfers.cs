using Homestead.UI;
using KSP.Localization;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Homestead
{
    public class Homestead_GuiManageTransfers : HsImguiWindow
    {
        #region Local static and instance variables
        private static string INSUFFICIENT_PAYLOAD_MESSAGE = "#LOC_Homestead_TRANSPORTER_UI_INSUFFICIENT_PAYLOAD_MESSAGE"; // "This transfer exceeds the available payload capacity.";
        private static string INSUFFICIENT_ORIGIN_RESOURCES_MESSAGE = "#LOC_Homestead_TRANSPORTER_UI_INSUFFICIENT_ORIGIN_RESOURCES_MESSAGE"; // "This transfer exceeds the availability at the origin depot.";
        private static string CANNOT_CANCEL_TRANSFER_MESSAGE = "#LOC_Homestead_TRANSPORTER_UI_CANNOT_CANCEL_TRANSFER_MESSAGE";  // "Cannot cancel this transfer. {0} is in use.";
        private static string NO_ROUTES_MESSAGE = "#LOC_Homestead_TRANSPORTER_UI_NO_ROUTES_MESSAGE"; // "There are currently no established routes.";
        private static readonly string ROUTE_NAME_TEMPLATE = " {0}:{1} => {2}:{3} ";

        private readonly IRegistryCollection _registry;
        private string _transferAmountText = string.Empty;
        private readonly HsImguiDropdown _routeDropdown;
        private GUIContent[] _routeNames = new GUIContent[0];
        private int _selectedRouteIndex = 0;
        private IRoute _selectedRoute;
        private Vector2 _availableResourceScrollViewPosition = Vector2.zero;
        private Vector2 _transferResourceScrollViewPosition = Vector2.zero;
        private string _selectedResource;
        private List<IResourceStream> _originDepotResources;
        private List<IResourceStream> _destinationDepotResources;
        private Dictionary<string, IRoute> _routes;
        #endregion

        public Homestead_GuiManageTransfers(IRegistryCollection registry)
            : base(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_TITLE"), 400, 460, sizable: true)
        {
            _registry = registry;
            _routeDropdown = new HsImguiDropdown(() => _routeNames, () => _selectedRouteIndex, SelectRoute);

            Start();
        }

        /// <summary>
        /// Initializes the UI.
        /// </summary>
        private void Start()
        {
            // Get localized messages
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_UI_INSUFFICIENT_PAYLOAD_MESSAGE", out string insufficientPayload))
            {
                INSUFFICIENT_PAYLOAD_MESSAGE = insufficientPayload;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_UI_INSUFFICIENT_ORIGIN_RESOURCES_MESSAGE", out string insufficientOriginResources))
            {
                INSUFFICIENT_ORIGIN_RESOURCES_MESSAGE = insufficientOriginResources;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_UI_NO_ROUTES_MESSAGE", out string noRoutes))
            {
                NO_ROUTES_MESSAGE = noRoutes;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_TRANSPORTER_UI_CANNOT_CANCEL_TRANSFER_MESSAGE", out string cannotCancelTransfer))
            {
                CANNOT_CANCEL_TRANSFER_MESSAGE = cannotCancelTransfer;
            }

            // Build route list
            BuildRouteList();
        }

        private void BuildRouteList()
        {
            var routes = _registry.GetRoutes();
            if (routes == null || routes.Count < 1)
            {
                _routes = new Dictionary<string, IRoute>();
            }
            else
            {
                var routeIndex = routes
                    .OrderBy(r => r.OriginBody)
                        .ThenBy(r => r.OriginBiome)
                        .ThenBy(r => r.DestinationBody)
                        .ThenBy(r => r.DestinationBiome)
                    .ToDictionary(
                        r => string.Format(ROUTE_NAME_TEMPLATE, r.OriginBody, r.OriginBiome, r.DestinationBody, r.DestinationBiome),
                        r => r);

                // If we've already built the route list previously and the size hasn't changed, then we're done
                // (the same routes, not only as many: routes are cancelled and opened since 4-2в, Homestead.Routes.Fleets)
                if (_routes != null && _routes.Count == routeIndex.Count && _routes.Values.SequenceEqual(routeIndex.Values))
                {
                    SelectRoute(0);
                    return;
                }

                _routes = routeIndex;
                _routeNames = _routes.Keys
                    .Select(k => new GUIContent(k))
                    .ToArray();

                // Select the first route
                SelectRoute(0);
            }
        }

        protected override void Body()
        {
            // Route selection section
            GUILayout.BeginHorizontal();
            GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_ROUTE"), UIHelper.labelStyle, GUILayout.Width(80));

            if (_routes.Count < 1)
            {
                GUILayout.EndHorizontal();  // route selection section
                GUILayout.Label(string.Empty);
                GUILayout.Label(NO_ROUTES_MESSAGE);

                // Display Close button
                GUILayout.BeginHorizontal();
                GUILayout.Label(string.Empty, UIHelper.labelStyle, GUILayout.Width(140));
                if (GUILayout.Button(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_CLOSE"), UIHelper.buttonStyle, GUILayout.Width(100)))
                {
                    Hide();
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                // Display Previous button
                if (GUILayout.Button(UIHelper.leftArrowSymbol, UIHelper.buttonStyle, GUILayout.Width(30), GUILayout.Height(20)))
                {
                    SelectRoute(GetPreviousRouteIndex(_selectedRouteIndex));
                }

                // Display the list for route selection
                _routeDropdown.Button();

                // Display Next button
                if (GUILayout.Button(UIHelper.rightArrowSymbol, UIHelper.buttonStyle, GUILayout.Width(30), GUILayout.Height(20)))
                {
                    SelectRoute(GetNextRouteIndex(_selectedRouteIndex));
                }
                GUILayout.EndHorizontal();  // route selection section

                // Create some visual separation between sections
                GUILayout.Label(string.Empty);

                // Display transferable resources
                _availableResourceScrollViewPosition = GUILayout.BeginScrollView(_availableResourceScrollViewPosition, GUILayout.MinHeight(130));

                // Calculate and display available amount for transferrable resources
                var availablePayload = 0;
                if (_selectedRoute != null)
                {
                    availablePayload = _selectedRoute.GetAvailablePayload();

                    // Table header
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(string.Empty, UIHelper.labelStyle, GUILayout.Width(22));
                    GUILayout.Label(" " + KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_RESOURCE"), UIHelper.whiteLabelStyle, GUILayout.Width(165));
                    GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_IN_DEPOT"), UIHelper.whiteLabelStyle, GUILayout.MinWidth(150));
                    GUILayout.EndHorizontal();

                    // Table rows
                    foreach (var resource in _originDepotResources)
                    {
                        // Display the table row
                        GUILayout.BeginHorizontal();
                        if (GUILayout.Button(UIHelper.downArrowSymbol, UIHelper.buttonStyle, GUILayout.Width(22), GUILayout.Height(22)))
                        {
                            _selectedResource = resource.ResourceName;
                        }
                        GUILayout.Label(" " + resource.ResourceName, UIHelper.yellowLabelStyle, GUILayout.Width(165));
                        GUILayout.Label(HomesteadUnits.Format(resource.Available), UIHelper.yellowLabelStyle, GUILayout.MinWidth(150));
                        GUILayout.EndHorizontal();
                    }
                }
                GUILayout.EndScrollView();  // transferable resources list

                if (_selectedResource != null)
                {
                    // Calculate origin/destination resource amounts
                    var originResource = _originDepotResources
                        .Where(r => r.ResourceName == _selectedResource)
                        .Single();

                    var destinationResource = _destinationDepotResources
                        .Where(r => r.ResourceName == _selectedResource)
                        .SingleOrDefault();

                    var originAvailable = originResource.Available;
                    var destinationIncoming = destinationResource == null ? 0 : destinationResource.Incoming;
                    var destinationAvailable = destinationResource == null ? 0 : destinationResource.Available;

                    // Show section for selected resource details and to input transfer amount
                    GUILayout.BeginHorizontal();

                    // Show section for resource details
                    GUILayout.BeginVertical();

                    // Show selected resource
                    GUILayout.BeginHorizontal();
                    string resourceLabel = KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_RESOURCE_COLON");
                    GUILayout.Label(resourceLabel, UIHelper.whiteLabelStyle, UIHelper.Fit(UIHelper.whiteLabelStyle, resourceLabel, 80));
                    GUILayout.Label(_selectedResource, UIHelper.yellowLabelStyle, GUILayout.Width(120));
                    GUILayout.EndHorizontal();

                    // Show origin available amount
                    GUILayout.BeginHorizontal();
                    string originLabel = KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_ORIGIN_COLON");
                    GUILayout.Label(originLabel, UIHelper.whiteLabelStyle, UIHelper.Fit(UIHelper.whiteLabelStyle, originLabel, 80));
                    GUILayout.Label(HomesteadUnits.Format(originAvailable), UIHelper.yellowLabelStyle, GUILayout.Width(120));
                    GUILayout.EndHorizontal();

                    // Show destination incoming and available amounts
                    GUILayout.BeginHorizontal();
                    string destinationLabel = KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_DESTINATION_COLON");
                    GUILayout.Label(destinationLabel, UIHelper.whiteLabelStyle, UIHelper.Fit(UIHelper.whiteLabelStyle, destinationLabel, 80));
                    GUILayout.Label(
                        string.Format("{0} / {1}", HomesteadUnits.Format(destinationAvailable), HomesteadUnits.Format(destinationIncoming)),
                        UIHelper.yellowLabelStyle,
                        GUILayout.Width(120)
                    );
                    GUILayout.EndHorizontal();

                    GUILayout.EndVertical();  // resource details section

                    // Show section for transfer amount
                    GUILayout.BeginVertical();

                    // Show transfer amount header
                    GUILayout.Label(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_AMOUNT"), UIHelper.centerAlignLabelStyle, GUILayout.Width(165));

                    // Show fill button and text input box
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(string.Empty, UIHelper.labelStyle, GUILayout.Width(65));
                    _transferAmountText = GUILayout.TextField(
                        _transferAmountText, 10, UIHelper.textFieldStyle,
                        GUILayout.Width(95), GUILayout.Height(25)
                    );
                    GUILayout.EndHorizontal();

                    if (GUILayout.Button(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_GO"), UIHelper.buttonStyle, GUILayout.Width(165)))
                    {
                        // Parse the transfer amount
                        if (HomesteadUnits.TryParse(_transferAmountText, out int amount))
                        {
                            if (amount > 0)
                            {
                                // Check if adding this transfer amount exceeds the current payload capacity: kg (7д), the
                                // steps weigh their step each (Colonies.Units)
                                var kg = Colonies.Units.Table.MassKg(_selectedResource, amount);
                                if (kg == null || kg.Value > availablePayload + 1e-6)
                                {
                                    Messenger.DisplayMessage(INSUFFICIENT_PAYLOAD_MESSAGE);
                                }
                                else if (amount > originAvailable)
                                {
                                    Messenger.DisplayMessage(INSUFFICIENT_ORIGIN_RESOURCES_MESSAGE);
                                }
                                else
                                {
                                    var negotiationResult = _selectedRoute.AddResource(_selectedResource, amount);

                                    // ТК15: the capacity held by the parcels on the way — said to the player, nothing changed
                                    if (negotiationResult is ParcelsHoldNegotiationResult held)
                                    {
                                        Messenger.DisplayMessage(held.Message);
                                    }
                                    // The negotiation shouldn't fail at this point. If it does, there's a bug somewhere.
                                    if (negotiationResult is FailedNegotiationResult)
                                    {
                                        Debug.LogError("[Homestead] Failed to negotiate transfer with origin depot.");
                                        foreach (var resource in (negotiationResult as FailedNegotiationResult).MissingResources)
                                        {
                                            Debug.LogError(string.Format("[Homestead] Resource: {0}  Amount: {1}", resource.Key, resource.Value));
                                        }
                                    }
                                    if (negotiationResult is InsufficientPayloadNegotiationResult)
                                    {
                                        Debug.LogError("[Homestead] Failed to negotiate transfer.");
                                        var overage = (negotiationResult as InsufficientPayloadNegotiationResult).MissingPayload;
                                        {
                                            Debug.LogError(string.Format("[Homestead] Additional payload required: {0}", overage));
                                        }
                                    }
                                }
                            }
                        }
                    }

                    GUILayout.EndVertical();  // transfer amount section

                    GUILayout.EndHorizontal();  // resource details and transfer amount section
                }

                // Create some visual separation between sections
                GUILayout.Label(string.Empty);

                // Display existing transfers
                _transferResourceScrollViewPosition = GUILayout.BeginScrollView(_transferResourceScrollViewPosition, GUILayout.MinHeight(130));

                // Transfer list header
                GUILayout.BeginHorizontal();
                GUILayout.Label(string.Empty, UIHelper.labelStyle, GUILayout.Width(22));
                GUILayout.Label(" " + KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_COL_RESOURCE"), UIHelper.whiteLabelStyle, GUILayout.MinWidth(155));
                string quantityLabel = KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_ROUTES_QUANTITY");
                GUILayout.Label(quantityLabel, UIHelper.whiteLabelStyle, UIHelper.Fit(UIHelper.whiteLabelStyle, quantityLabel, 80));
                GUILayout.EndHorizontal();

                // Transfer list items
                foreach (var resource in _selectedRoute.GetResources())
                {
                    GUILayout.BeginHorizontal();
                    var pressed = GUILayout.Button(UIHelper.deleteSymbol, UIHelper.buttonStyle, GUILayout.Width(22), GUILayout.Height(22));
                    if (pressed && Waste.WasteSites.IsWaste(resource.Key))
                    {
                        // Е4 (20.4): the waste of stations on a route stays while they work — the route is permanent
                        Messenger.DisplayMessage(KSP.Localization.Localizer.Format("#LOC_Homestead_WASTE_ROUTE_LOCKED_MESSAGE", resource.Key));
                    }
                    else if (pressed)
                    {
                        var result = _selectedRoute.RemoveResource(resource.Key, resource.Value);
                        if (result is BrokenNegotiationResult)
                        {
                            foreach (var brokenResource in (result as BrokenNegotiationResult).BrokenDependencies)
                            {
                                Messenger.DisplayMessage(string.Format(CANNOT_CANCEL_TRANSFER_MESSAGE, brokenResource));
                            }
                        }
                        else if (result is FailedNegotiationResult)
                        {
                            foreach (var missingResource in (result as FailedNegotiationResult).MissingResources)
                            {
                                Messenger.DisplayMessage(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_RETURN_FAILED", missingResource.Key));
                            }
                        }
                    }
                    GUILayout.Label(" " + resource.Key, UIHelper.yellowLabelStyle, GUILayout.MinWidth(155));
                    GUILayout.Label(HomesteadUnits.Format(resource.Value), UIHelper.yellowLabelStyle, GUILayout.Width(80));
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndScrollView();

                GUILayout.BeginHorizontal();
                string freeLabel = KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_FREE_PAYLOAD");
                GUILayout.Label(freeLabel, UIHelper.whiteLabelStyle, UIHelper.Fit(UIHelper.whiteLabelStyle, freeLabel, 160));
                // ТК15: what a new flow may take — the parcels on the way hold their share of the fleet's containers
                double shownFree = _selectedRoute is Route heldRoute
                    ? System.Math.Min(availablePayload, Homestead.Construction.Parcels.FreeForFlowsKg(heldRoute)) : availablePayload;
                GUILayout.Label(Colonies.Units.Tonnes(shownFree), UIHelper.yellowLabelStyle, GUILayout.Width(150));
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                string totalLabel = KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_TRANSFERS_TOTAL_PAYLOAD");
                GUILayout.Label(totalLabel, UIHelper.whiteLabelStyle, UIHelper.Fit(UIHelper.whiteLabelStyle, totalLabel, 160));
                GUILayout.Label(Colonies.Units.Tonnes(_selectedRoute.Payload), UIHelper.yellowLabelStyle, GUILayout.Width(150));
                GUILayout.EndHorizontal();

                // Display Close button
                GUILayout.BeginHorizontal();
                GUILayout.Label(string.Empty, UIHelper.labelStyle, GUILayout.Width(140));
                if (GUILayout.Button(KSP.Localization.Localizer.Format("#LOC_Homestead_GUI_CLOSE"), UIHelper.buttonStyle, GUILayout.Width(100)))
                {
                    ResetAndClose();
                }
                GUILayout.EndHorizontal();
            }
        }

        protected override void Over()
        {
            if (_routes.Count > 0)
                _routeDropdown.List(Size);
        }

        public override void Show()
        {
            // Refresh the available routes & resources
            BuildRouteList();
            base.Show();
        }

        /// <summary>
        /// Clear the cache and close the window.
        /// </summary>
        public void ResetAndClose()
        {
            if (_routes.Count > 0)
                SelectRoute(0);
            Hide();
        }

        /// <summary>
        /// Change the selected route.
        /// </summary>
        /// <param name="routeIndex"></param>
        protected void SelectRoute(int routeIndex)
        {
            _selectedResource = null;
            _transferAmountText = string.Empty;
            _selectedRouteIndex = routeIndex;
            _selectedRoute = _routes.ToArray()[routeIndex].Value;
            GetAvailableResources();
        }

        protected void GetAvailableResources()
        {
            _originDepotResources = _selectedRoute.OriginDepot
                .GetResources()
                .Where(r => !r.ResourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX)
                    && !r.ResourceName.EndsWith(Homestead_CrewModule.CREW_RESOURCE_SUFFIX)
                    && !_registry.TransferResourceBlacklist.Contains(r.ResourceName)
                    // Е4 (20.4): waste goes on a route only with its station (Waste.WasteSites), never by hand
                    && !Waste.WasteSites.IsWaste(r.ResourceName)
                    // 7д: a route carries mass — only resources with a step (Economy/Units.cfg); abstract ones stay
                    && Colonies.Units.Table.TryGet(r.ResourceName, out _))
                .OrderBy(r => r.ResourceName)
                .ToList();
            _destinationDepotResources = _selectedRoute.DestinationDepot
                .GetResources()
                .Where(r => !r.ResourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX))
                .ToList();
        }

        /// <summary>
        /// Determine the index of the previous route.
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        protected int GetPreviousRouteIndex(int index)
        {
            if (index == 0)
                return _routes.Count() - 1;
            else
                return index - 1;
        }

        /// <summary>
        /// Determine the index of the next route.
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        protected int GetNextRouteIndex(int index)
        {
            if (index == _routes.Count() - 1)
                return 0;
            else
                return index + 1;
        }
    }
}
