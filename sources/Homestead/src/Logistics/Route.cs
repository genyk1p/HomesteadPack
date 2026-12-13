using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Routes.Core;

namespace Homestead
{
    /// <summary>A route's payload, kg (7д, ВЭ-К2).</summary>
    public struct CargoRoutePayload : IRoutePayload
    {
        public int Payload { get; private set; }

        public CargoRoutePayload(int payload)
        {
            Payload = payload;
        }

        public string GetDisplayValue()
        {
            return Colonies.Units.Tonnes(Payload);
        }

        public int GetRewards()
        {
            return Payload;
        }

        public double GetRouteCostRatio(int routeCost)
        {
            return (double)routeCost / Payload;
        }

        public bool HasMinimumPayload(int minimum)
        {
            return Payload >= minimum;
        }

        public static CargoRoutePayload Zero => new CargoRoutePayload(0);
    }

    public class Route : IRoute
    {
        public string OriginBody { get; protected set; }
        public string OriginBiome { get; protected set; }
        public IDepot OriginDepot { get; protected set; }
        public string DestinationBody { get; protected set; }
        public string DestinationBiome { get; protected set; }
        public IDepot DestinationDepot { get; protected set; }
        /// <summary>Kg a day each way: <see cref="LegacyPayload"/> plus the fleet of the pair of depots at its intensity
        /// (<see cref="FleetPayload"/>, set by the registry).</summary>
        public int Payload => LegacyPayload + FleetPayload;
        /// <summary>The capacity of a route opened before fleets (порция 4-1 and older): the containers' payload, kg. Saved as
        /// «Payload».</summary>
        public int LegacyPayload { get; protected set; }
        /// <summary>The fleet's part of <see cref="Payload"/>, kg a day (FleetMath.CapacityKg of the pair's fleet).</summary>
        public int FleetPayload { get; set; }
        /// <summary>The fleet of the pair of depots (Б1), kept by the route of its first ship (the other direction has none);
        /// null — no ships.</summary>
        public RouteFleet Fleet { get; set; }
        /// <summary>The snapshot of every ship of <see cref="Fleet"/> (a VESSEL node without resources and science, Б7), by its id.</summary>
        public readonly Dictionary<string, ConfigNode> Snapshots = new Dictionary<string, ConfigNode>();
        /// <summary>SHIP nodes that did not read: saved back as they were, not in the fleet.</summary>
        private readonly List<ConfigNode> _unreadShips = new List<ConfigNode>();

        /// <summary>Ships kept as they were in the save (not read): the route must not be dropped with them.</summary>
        public bool HasUnreadShips => _unreadShips.Count > 0;

        /// <summary>The route was cancelled or closed (out of the registry): it takes no cargo.</summary>
        public bool Closed { get; set; }

        /// <summary>A passenger route (порция 5-3): its fleet's ships have seats, it carries no cargo; the registry keeps it apart
        /// from the cargo routes (ScenarioPersister SEAT_ROUTES) — set by the registry, not saved in the node.</summary>
        public bool Seats { get; set; }
        /// <summary>A one-way route (todo/serial-tz.md, stage 4): its fleet's rockets are spent every trip — kept by the registry
        /// apart (ScenarioPersister.OneWayRoutes), its capacity goes to the cargo route A -> B, its ships have no snapshot.</summary>
        public bool OneWay { get; set; }

        protected readonly Dictionary<string, int> _resources = new Dictionary<string, int>();
        private readonly IDepotRegistry _depotRegistry;
        protected static readonly string _routeNodeName = "ROUTE";
        protected static readonly string _resourceNodeName = "RESOURCE";

        public Route(
            string originBody,
            string originBiome,
            string destinationBody,
            string destinationBiome,
            int payload,
            IDepotRegistry depotRegistry)
        {
            OriginBody = originBody;
            OriginBiome = originBiome;
            DestinationBody = destinationBody;
            DestinationBiome = destinationBiome;
            if (payload < 1)
            {
                throw new RouteInsufficientPayloadException();
            }
            LegacyPayload = payload;

            OriginDepot = depotRegistry.GetDepot(originBody, originBiome);
            DestinationDepot = depotRegistry.GetDepot(destinationBody, destinationBiome);
        }

        /// <summary>A route of a fleet (порция 4-2б): no capacity of its own, the fleet's comes with its intensity.</summary>
        public Route(
            string originBody,
            string originBiome,
            string destinationBody,
            string destinationBiome,
            IDepotRegistry depotRegistry)
        {
            OriginBody = originBody;
            OriginBiome = originBiome;
            DestinationBody = destinationBody;
            DestinationBiome = destinationBiome;
            OriginDepot = depotRegistry.GetDepot(originBody, originBiome);
            DestinationDepot = depotRegistry.GetDepot(destinationBody, destinationBiome);
        }

        /// <summary>
        /// Don't use this constructor. It's used only by the persistence layer.
        /// </summary>
        public Route(IDepotRegistry depotRegistry)
        {
            _depotRegistry = depotRegistry;
        }

        /// <summary>
        /// Puts <paramref name="quantity"/> steps of the resource on the route (7д, ВЭ-К2): its mass, steps × step
        /// (Colonies.Units), must fit into the kg left. A resource without a step — abstract, a vein, unknown to the model — is
        /// not carried: BrokenNegotiationResult naming it.
        /// </summary>
        public NegotiationResult AddResource(string resourceName, int quantity)
        {
            if (Closed)
            {
                // a window still holding a cancelled route: its flow would stay in the depots with no route to undo it
                UnityEngine.Debug.LogWarning($"[Homestead] routes: {Name}: cargo given to a closed route refused");
                return new BrokenNegotiationResult(new List<string> { resourceName });
            }
            // Y-0 (РВ1 Б), D-0 (ОТ14): the yard's limit and a department's stream are never carried — each is only where its module
            // stands (they have no step either; said here so a step added later keeps it so). Every route's cargo given in play comes
            // here: the transfers window, the waste sites, the MCP test Fleets.McpCargo (a save's ROUTE is read by OnLoad as it is).
            if (resourceName == Homestead.Yard.Shipyard.LimitResource
                || Homestead.Departments.Core.DepartmentRules.OfStream(resourceName) != Homestead.Departments.Core.DeptSet.None)
                return new BrokenNegotiationResult(new List<string> { resourceName });
            var table = Colonies.Units.Table;
            var kg = table.MassKg(resourceName, quantity);
            if (kg == null)
            {
                return new BrokenNegotiationResult(new List<string> { resourceName });
            }
            var after = new Dictionary<string, int>(_resources);
            after[resourceName] = (after.TryGetValue(resourceName, out var had) ? had : 0) + quantity;
            var proposedKg = Waste.WasteSites.CargoKg(after);
            if (proposedKg > Payload + 1e-6)
            {
                return new InsufficientPayloadNegotiationResult((int)Math.Ceiling(proposedKg - Payload - 1e-6));
            }
            // ТК15 (todo/pieces-tz.md): a new flow takes only the capacity the parcels on the way leave free — refused, never recalls them
            var held = Homestead.Construction.Parcels.CargoRefusal(this, proposedKg);
            if (held != null)
            {
                return new ParcelsHoldNegotiationResult(held);
            }

            var resource = new Dictionary<string, int>
            {
                { resourceName, quantity }
            };

            var originResult = OriginDepot.NegotiateConsumer(resource);

            if (originResult is FailedNegotiationResult)
            {
                return originResult;
            }

            var destinationResult = DestinationDepot.NegotiateProvider(resource);

            if (!_resources.ContainsKey(resourceName))
            {
                _resources.Add(resourceName, quantity);
            }
            else
            {
                _resources[resourceName] += quantity;
            }
            return destinationResult;
        }

        public int GetAvailablePayload()
        {
            return Math.Max(0, (int)Math.Floor(Payload - CargoKg + 1e-6));
        }

        public Dictionary<string, int> GetResources()
        {
            // Return a copy to insure a single source of truth
            return _resources.ToDictionary(r => r.Key, r => r.Value);
        }

        public void IncreasePayload(int amount)
        {
            LegacyPayload += amount;
        }

        /// <summary>Kg a day of the cargo of the route: what the player gave it and the waste of stations (Е4: rounded up to whole
        /// kg, Waste.WasteSites.CargoKg).</summary>
        public double CargoKg => Waste.WasteSites.CargoKg(_resources);

        public NegotiationResult RemoveResource(string resourceName, int quantity)
        {
            if (quantity > 0)
            {
                quantity = quantity * -1;
            }

            var resource = new Dictionary<string, int>
            {
                { resourceName, quantity }
            };

            var destinationResult = DestinationDepot.NegotiateProvider(resource);

            if (destinationResult is BrokenNegotiationResult)
            {
                return destinationResult;
            }

            var originResult = OriginDepot.NegotiateConsumer(resource);
            _resources[resourceName] += quantity;  // this will actually deduct the resources since quantity will be negative
            if (_resources[resourceName] < 1)
            {
                _resources.Remove(resourceName);
            }

            return originResult;
        }

        /// <summary>The waste of a module the debt's valve took apart (Valve/DebtValve): off the route's cargo, its ends' streams
        /// the caller's. Less than <paramref name="quantity"/> there — all of it.</summary>
        internal void DropCargo(string resourceName, int quantity)
        {
            if (!_resources.TryGetValue(resourceName, out int had)) return;
            if (had > quantity) _resources[resourceName] = had - quantity;
            else _resources.Remove(resourceName);
        }

        public void OnLoad(ConfigNode node)
        {
            OriginBody = node.GetValue("OriginBody");
            OriginBiome = node.GetValue("OriginBiome");
            DestinationBody = node.GetValue("DestinationBody");
            DestinationBiome = node.GetValue("DestinationBiome");
            LegacyPayload = int.Parse(node.GetValue("Payload"));

            OriginDepot = _depotRegistry.GetDepot(OriginBody, OriginBiome);
            DestinationDepot = _depotRegistry.GetDepot(DestinationBody, DestinationBiome);

            // Only RESOURCE nodes: a route keeps other child nodes too (C2 of todo/containers-tz.md; the fleet of Б1).
            var resourceNodes = node.GetNodes(_resourceNodeName);
            foreach (var resourceNode in resourceNodes)
            {
                var resourceName = resourceNode.GetValue("ResourceName");
                if (!_resources.ContainsKey(resourceName))
                {
                    var quantity = int.Parse(resourceNode.GetValue("Quantity"));

                    _resources.Add(resourceName, quantity);
                }
            }

            var fleetNode = node.GetNode(FleetNodeName);
            if (fleetNode != null)
                LoadFleet(fleetNode);
        }

        private const string FleetNodeName = "FLEET";
        private const string ShipNodeName = "SHIP";
        private const string VesselNodeName = "VESSEL";

        private string Name => $"{OriginBody}:{OriginBiome} -> {DestinationBody}:{DestinationBiome}";

        private void LoadFleet(ConfigNode fleetNode)
        {
            var fleet = new RouteFleet();
            if (!double.TryParse(fleetNode.GetValue("Share"), NumberStyles.Float, CultureInfo.InvariantCulture, out fleet.Share)
                || double.IsNaN(fleet.Share) || fleet.Share < 0 || fleet.Share > FleetMath.MaxShare)
            {
                // The depots keep what they reserved for it (ROUTE_RESERVES; the registry warns of the mismatch): setting the
                // intensity again reserves on top of that.
                UnityEngine.Debug.LogError($"[Homestead] routes: {Name}: intensity «{fleetNode.GetValue("Share")}» not read: the fleet " +
                                           "carries nothing until it is set again; the depots keep what they reserved for it");
                fleet.Share = 0;
            }
            // a one-way fleet's number (optional: 0 — counted by its place in the list)
            if (int.TryParse(fleetNode.GetValue("Number"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number > 0)
                fleet.Number = number;
            // a passenger fleet's paid flights each way (П31; порция 5-4): optional — a fleet saved before starts from 0 at the load
            string paid = fleetNode.GetValue("Paid"), paidUT = fleetNode.GetValue("PaidUT");
            if (paid != null || paidUT != null)
            {
                var two = (paid ?? "").Split('|');
                bool ok = two.Length == 2 && double.TryParse(paidUT, NumberStyles.Float, CultureInfo.InvariantCulture, out fleet.PaidUT);
                for (int i = 0; ok && i < 2; i++)
                    ok = double.TryParse(two[i], NumberStyles.Float, CultureInfo.InvariantCulture, out fleet.Paid[i])
                         && !double.IsNaN(fleet.Paid[i]) && fleet.Paid[i] >= 0;
                if (!ok)
                {
                    UnityEngine.Debug.LogError($"[Homestead] routes: {Name}: paid flights «{paid}» at «{paidUT}» not read — they accrue from 0 now");
                    fleet.Paid[0] = fleet.Paid[1] = 0;
                    fleet.PaidUT = double.NaN;
                }
            }
            foreach (var shipNode in fleetNode.GetNodes(ShipNodeName))
            {
                var ship = new FleetShip();
                bool ok = ship.Load(shipNode.GetValue);
                var snapshot = shipNode.GetNode(VesselNodeName);
                // a one-way ship keeps no vessel (Cr2-2): no snapshot is its normal
                if (!ok || (snapshot == null && !ship.Disposable) || fleet.Ships.Any(s => s.Id == ship.Id))
                {
                    _unreadShips.Add(shipNode.CreateCopy());
                    UnityEngine.Debug.LogError($"[Homestead] routes: {Name}: ship «{ship.Name}» ({ship.Id}) not read " +
                                               $"({string.Join(", ", ship.LoadErrors)}{(snapshot == null ? ", no snapshot" : "")}" +
                                               $"{(ok && snapshot != null ? ", the same id twice" : "")}): kept in the save as it was, not in the fleet");
                    continue;
                }
                if (ship.LoadErrors.Count > 0)
                    UnityEngine.Debug.LogWarning($"[Homestead] routes: {Name}: ship «{ship.Name}» ({ship.Id}): values not read, " +
                                                 $"left at 0: {string.Join(", ", ship.LoadErrors)}");
                fleet.Ships.Add(ship);
                if (snapshot != null)
                    Snapshots[ship.Id] = snapshot.CreateCopy();
            }
            Fleet = fleet;
        }

        public void OnSave(ConfigNode node)
        {
            var routeNode = node.AddNode(_routeNodeName);
            routeNode.AddValue("OriginBody", OriginBody);
            routeNode.AddValue("OriginBiome", OriginBiome);
            routeNode.AddValue("DestinationBody", DestinationBody);
            routeNode.AddValue("DestinationBiome", DestinationBiome);
            routeNode.AddValue("Payload", LegacyPayload);   // the old capacity; a fleet's comes from its ships and intensity

            if (_resources.Count > 0)
            {
                foreach (var resource in _resources)
                {
                    var resourceNode = routeNode.AddNode(_resourceNodeName);
                    resourceNode.AddValue("ResourceName", resource.Key);
                    resourceNode.AddValue("Quantity", resource.Value);
                }
            }

            if (Fleet != null || _unreadShips.Count > 0)
            {
                var fleetNode = routeNode.AddNode(FleetNodeName);
                fleetNode.AddValue("Share", (Fleet?.Share ?? 0).ToString("R", CultureInfo.InvariantCulture));
                if (Fleet != null && Fleet.Number > 0)
                    fleetNode.AddValue("Number", Fleet.Number.ToString(CultureInfo.InvariantCulture));
                if (Fleet != null && Seats && !double.IsNaN(Fleet.PaidUT))
                {
                    fleetNode.AddValue("Paid", Fleet.Paid[0].ToString("R", CultureInfo.InvariantCulture) + "|"
                                               + Fleet.Paid[1].ToString("R", CultureInfo.InvariantCulture));
                    fleetNode.AddValue("PaidUT", Fleet.PaidUT.ToString("R", CultureInfo.InvariantCulture));
                }
                if (Fleet != null)
                {
                    foreach (var ship in Fleet.Ships)
                    {
                        var shipNode = fleetNode.AddNode(ShipNodeName);
                        ship.Save((k, v) => shipNode.AddValue(k, v));
                        if (Snapshots.TryGetValue(ship.Id, out var snapshot) && snapshot != null)
                            shipNode.AddNode(snapshot.CreateCopy());
                    }
                }
                foreach (var unread in _unreadShips)
                    fleetNode.AddNode(unread.CreateCopy());
            }
        }
    }
}
