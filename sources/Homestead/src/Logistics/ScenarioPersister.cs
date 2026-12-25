using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead
{
    public partial class ScenarioPersister : IRegistryCollection
    {
        public static readonly string DEPOTS_NODE_NAME = "DEPOTS";
        public static readonly string HOPPERS_NODE_NAME = "HOPPERS";
        public static readonly string ROUTES_NODE_NAME = "ROUTES";

        public bool IsLoaded { get; protected set; } = false;

        /// <summary>The save nodes of the old passenger path (crew routes and terminal vessels, removed in 0.8.66, ECONOMY.md Б19):
        /// read by nothing now, kept as they were and saved back — what they booked in depots stays booked, kerbals on their
        /// flights stay missing; nothing of them is lost should a later version want to sort them out.</summary>
        const string OLD_CREW_ROUTES_NODE_NAME = "CREWROUTES", OLD_TERMINALS_NODE_NAME = "TERMINALS";
        ConfigNode _oldCrewRoutes, _oldTerminals;

        protected List<IDepot> Depots { get; private set; }
            = new List<IDepot>();
        /// <summary>DEPOT nodes of the save that did not read: saved back as they were.</summary>
        protected List<ConfigNode> UnreadDepots { get; private set; }
            = new List<ConfigNode>();

        /// <summary>A DEPOT node of <paramref name="body"/>:<paramref name="biome"/> is in the save but did not read (kept as it was).</summary>
        public bool HasUnreadDepot(string body, string biome) =>
            UnreadDepots != null && UnreadDepots.Any(n => n.GetValue("Body") == body && n.GetValue("Biome") == biome);
        protected List<HopperMetadata> Hoppers { get; private set; }
            = new List<HopperMetadata>();
        protected List<IRoute> Routes { get; private set; }
            = new List<IRoute>();
        /// <summary>ROUTE nodes of the save that did not read: saved back as they were.</summary>
        protected List<ConfigNode> UnreadRoutes { get; private set; }
            = new List<ConfigNode>();

        public List<string> TransferResourceBlacklist { get; private set; }
            = new List<string>
            {
                "Lab",
                "LifeSupport",
                "Habitation",
                "Maintenance",
                "Power",
                "Recreation",
                "Greenhouse",
                // Y-0 (РВ1 Б): the yard's limit is only where its module stands — a route must not make a limit without one
                Homestead.Yard.Shipyard.LimitResource,
                // D-0 (ОТ14): a body has a department only where its module stands — a route must not carry one to another body
                Homestead.Departments.Core.DepartmentRules.HeavyStream,
                Homestead.Departments.Core.DepartmentRules.NuclearStream,
                Homestead.Departments.Core.DepartmentRules.PrecisionStream,
                // ДО-0 (ТС29): what a freight yard hauls is its network's — neither a ship nor a road carries it to another base
                Homestead.Roads.Core.RoadRules.RoadStream,
                Homestead.Roads.Core.RoadRules.LineStream,
                // ШК-0 (ТУ4): places of pupils are only where the academy stands
                Homestead.Training.Core.CourseTable.Places
            };

        /// <summary>А3: vein pools, «body|real biome» -> vein streams by name; the depots of a key hold these objects.</summary>
        readonly Dictionary<string, Dictionary<string, IResourceStream>> _veinPools
            = new Dictionary<string, Dictionary<string, IResourceStream>>();

        public void ShareVeins(IDepot depot, string veinKey)
        {
            if (depot == null || string.IsNullOrEmpty(veinKey))
                return;
            if (!_veinPools.TryGetValue(veinKey, out var pool))
                _veinPools[veinKey] = pool = new Dictionary<string, IResourceStream>();
            depot.ShareVeins(veinKey, pool);
        }

        public IDepot CreateDepot(string body, string biome)
        {
            if (TryGetDepot(body, biome, out IDepot depot))
            {
                return depot;
            }

            depot = new Depot(body, biome);
            Depots.Add(depot);

            return depot;
        }

        /// <summary>
        /// Registers a hopper with a depot.
        /// </summary>
        /// <param name="depot"></param>
        /// <param name="recipe"></param>
        /// <returns>The module id for the hopper.</returns>
        public string CreateHopper(IDepot depot, IRecipe recipe)
        {
            var hopper = new HopperMetadata(depot, recipe);
            Hoppers.Add(hopper);

            return hopper.Id;
        }

        public IRoute CreateRoute(
            string originBody,
            string originBiome,
            string destinationBody,
            string destinationBiome,
            int payload)
        {
            // If neither depot exists, this will short-circuit
            //  because GetDepot will throw an exception
            GetDepot(originBody, originBiome);
            GetDepot(destinationBody, destinationBiome);

            // If a route already exists, increase its bandwidth
            var existingRoute = GetRoute(
                originBody,
                originBiome,
                destinationBody,
                destinationBiome);
            if (existingRoute != null)
            {
                existingRoute.IncreasePayload(payload);
                return existingRoute;
            }

            var route = new Route(
                originBody,
                originBiome,
                destinationBody,
                destinationBiome,
                payload,
                this);

            Routes.Add(route);

            return route;
        }

        public IDepot GetDepot(string body, string biome)
        {
            var depot = Depots
                .Where(d => d.Body == body && d.Biome == biome).
                FirstOrDefault();

            if (depot == null)
            {
                throw new DepotDoesNotExistException(body, biome);
            }

            return depot;
        }

        public List<IDepot> GetDepots()
        {
            return Depots.ToList() ?? new List<IDepot>();
        }

        public List<HopperMetadata> GetHoppers()
        {
            return Hoppers.ToList() ?? new List<HopperMetadata>();
        }

        public IRoute GetRoute(string originBody, string originBiome, string destinationBody, string destinationBiome)
        {
            return Routes
                .Where(r => r.OriginBody == originBody
                    && r.OriginBiome == originBiome
                    && r.DestinationBody == destinationBody
                    && r.DestinationBiome == destinationBiome)
                .FirstOrDefault();
        }

        public List<IRoute> GetRoutes()
        {
            return Routes.ToList() ?? new List<IRoute>();
        }

        public bool HasEstablishedDepot(string body, string biome)
        {
            return Depots.Any(d => d.Body == body && d.Biome == biome && d.IsEstablished);
        }

        public bool HasRoute(string originBody, string originBiome, string destinationBody, string destinationBiome)
        {
            return Routes
                .Any(r => r.OriginBody == originBody
                    && r.OriginBiome == originBiome
                    && r.DestinationBody == destinationBody
                    && r.DestinationBiome == destinationBiome);
        }

        /// <summary>The save loading now had Hydrazine in its colonies, MonoPropellant instead now (LoadFleetReserves tops the reserves up).</summary>
        private bool _turnedOver;

        public void OnLoad(ConfigNode node)
        {
            IsLoaded = false;
            // before anything keeps or reads a part of it (todo/hydrazine-tz.md, Г5)
            _turnedOver = Homestead.Saves.ConfigSaveNode.Convert(node, Homestead.Saves.ConfigSaveNode.Colonies, Homestead.Saves.Core.HydrazineSave.Convert);
            KeepSeatRoutesNode(node);
            KeepOneWayNode(node);
            KeepSupplyNode(node);
            KeepContractNode(node);

            // Depots need to be loaded first!
            if (node.HasNode(DEPOTS_NODE_NAME))
            {
                var homesteadNode = node.GetNode(DEPOTS_NODE_NAME);
                var depotNodes = homesteadNode.GetNodes();
                foreach (var depotNode in depotNodes)
                {
                    var bodyValue = depotNode.GetValue("Body");
                    var biomeValue = depotNode.GetValue("Biome");

                    // Homestead: one depot that does not read must not take the others (and their residents, Ф-18) with it:
                    // it is kept as it was and saved back.
                    try
                    {
                        var depot = new Depot(bodyValue, biomeValue);
                        depot.OnLoad(depotNode);
                        Depots.Add(depot);
                    }
                    catch (Exception e)
                    {
                        UnreadDepots.Add(depotNode.CreateCopy());
                        UnityEngine.Debug.LogError($"[Homestead] depot {bodyValue}:{biomeValue} not read — kept as it was in the save, not in the game: {e}");
                    }
                }
            }
            // А3: depots of one vein key share their vein streams again (each saved the same numbers)
            _veinPools.Clear();
            foreach (var depot in Depots)
            {
                if (string.IsNullOrEmpty(depot.VeinKey))
                    continue;
                try
                {
                    ShareVeins(depot, depot.VeinKey);
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogError($"[Homestead] depot {depot.Body}:{depot.Biome}: veins not linked to pool {depot.VeinKey} — its veins stay its own: {e}");
                }
            }
            // the supplies by Kerbin (В7, порция 7-6а) right after the depots whose streams hold them, before the steps below that
            // have no guard of their own (LoadSupplies never throws; a failure keeps the node as it was)
            LoadSupplies(node);
            LoadContracts(node);   // КТР-4: Kerbin's contracts take from the same streams; the same promise, never throws
            // CREWROUTES and TERMINALS of the old passenger path (removed in 0.8.66, Б19): kept as they were, not read
            _oldCrewRoutes = node.GetNode(OLD_CREW_ROUTES_NODE_NAME)?.CreateCopy();
            _oldTerminals = node.GetNode(OLD_TERMINALS_NODE_NAME)?.CreateCopy();
            int oldRoutes = _oldCrewRoutes?.CountNodes ?? 0, oldTerminals = _oldTerminals?.CountNodes ?? 0;
            if (oldRoutes > 0 || oldTerminals > 0)
                UnityEngine.Debug.LogWarning($"[Homestead] the save has {oldRoutes} crew route(s) and {oldTerminals} terminal(s) of the old " +
                                             "passenger path, removed in 0.8.66: kept in the save as they were, but nothing runs them — " +
                                             "what they booked in depots stays booked, kerbals on their flights stay missing");
            if (node.HasNode(HOPPERS_NODE_NAME))
            {
                var homesteadNode = node.GetNode(HOPPERS_NODE_NAME);
                var hoppersNode = homesteadNode.GetNodes();
                foreach (var hopperNode in hoppersNode)
                {
                    var bodyValue = hopperNode.GetValue("Body");
                    var biomeValue = hopperNode.GetValue("Biome");
                    var depot = Depots.FirstOrDefault(d => d.Body == bodyValue && d.Biome == biomeValue);

                    if (depot != null)
                    {
                        var hopper = new HopperMetadata(depot);
                        hopper.OnLoad(hopperNode);
                        Hoppers.Add(hopper);
                    }
                }
            }
            if (node.HasNode(ROUTES_NODE_NAME))
            {
                var homesteadNode = node.GetNode(ROUTES_NODE_NAME);
                var routeNodes = homesteadNode.GetNodes();
                foreach (var routeNode in routeNodes)
                {
                    // One route that does not read (its depot not read, a broken value) must not take the others — and their
                    // fleets, whose snapshots are the only copy of vessels gone into routes — with it: kept and saved back.
                    try
                    {
                        var route = new Route(this);
                        route.OnLoad(routeNode);
                        Routes.Add(route);
                    }
                    catch (Exception e)
                    {
                        UnreadRoutes.Add(routeNode.CreateCopy());
                        UnityEngine.Debug.LogError($"[Homestead] route {routeNode.GetValue("OriginBody")}:{routeNode.GetValue("OriginBiome")} -> " +
                                                   $"{routeNode.GetValue("DestinationBody")}:{routeNode.GetValue("DestinationBiome")} not read — " +
                                                   $"kept as it was in the save, not in the game: {e}");
                    }
                }
            }
            // the passenger routes (порция 5-3) right after the cargo ones, before what has no guard of its own
            LoadSeatRoutes(node);
            // the one-way routes (stage 4 of the serial launcher) with them: their capacity goes to the cargo routes
            LoadOneWayRoutes(node);
            // the fleets of all routes (порция 4-2б): what the depots reserve for them, and their part of the routes' capacity
            LoadFleetReserves(node);

            IsLoaded = true;
        }

        public void OnSave(ConfigNode node)
        {
            ConfigNode depotsNode;
            if (!node.HasNode(DEPOTS_NODE_NAME))
            {
                depotsNode = node.AddNode(DEPOTS_NODE_NAME);
            }
            else
            {
                depotsNode = node.GetNode(DEPOTS_NODE_NAME);
            }

            ConfigNode hoppersNode;
            if (!node.HasNode(HOPPERS_NODE_NAME))
            {
                hoppersNode = node.AddNode(HOPPERS_NODE_NAME);
            }
            else
            {
                hoppersNode = node.GetNode(HOPPERS_NODE_NAME);
            }

            ConfigNode routesNode;
            if (!node.HasNode(ROUTES_NODE_NAME))
            {
                routesNode = node.AddNode(ROUTES_NODE_NAME);
            }
            else
            {
                routesNode = node.GetNode(ROUTES_NODE_NAME);
            }

            foreach (var depot in Depots)
            {
                depot.OnSave(depotsNode);
            }
            foreach (var unread in UnreadDepots)
            {
                depotsNode.AddNode(unread.CreateCopy());
            }
            foreach (var hopper in Hoppers)
            {
                hopper.OnSave(hoppersNode);
            }
            foreach (var route in Routes)
            {
                route.OnSave(routesNode);
            }
            foreach (var unread in UnreadRoutes)
            {
                routesNode.AddNode(unread.CreateCopy());
            }
            SaveSeatRoutes(node);
            SaveOneWayRoutes(node);
            foreach (var old in new[] { _oldCrewRoutes, _oldTerminals })
                if (old != null && old.CountNodes > 0 && !node.HasNode(old.name))
                    node.AddNode(old.CreateCopy());
            if (node.HasNode(RESERVES_NODE_NAME))
                node.RemoveNode(RESERVES_NODE_NAME);
            SaveFleetReserves(node);
            SaveSupplies(node);
            SaveContracts(node);
        }

        public void RemoveHopper(string id)
        {
            var hopper = Hoppers.FirstOrDefault(h => h.Id == id);

            if (hopper != null)
            {
                Hoppers.Remove(hopper);
            }
        }

        public bool TryGetDepot(string body, string biome, out IDepot depot)
        {
            depot = Depots
                .Where(d => d.Body == body && d.Biome == biome)
                .FirstOrDefault();

            return depot != null;
        }
    }
}
