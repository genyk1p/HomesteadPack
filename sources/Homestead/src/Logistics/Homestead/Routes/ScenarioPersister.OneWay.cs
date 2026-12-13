using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Routes.Core;
using KSP.Localization;
using UnityEngine;
using RouteFleets = Homestead.Routes.Fleets;

namespace Homestead
{
    /// <summary>
    /// The one-way routes (todo/serial-tz.md, stage 4; rules_serial.txt СЕР14–СЕР26): a fleet of rockets built again for every
    /// trip from the pad of the Space Center to a node on a low orbit of Kerbin. A route of its own (<see cref="Route.OneWay"/>,
    /// apart from <see cref="ScenarioPersister.Routes"/> like the passenger routes): its capacity goes to the cargo route A -> B
    /// only (no way back, Cr2-3), it keeps no vessel (no snapshot, Cr2-2), the depots reserve nothing for it; its trips cost money
    /// (СЕР18, a colony line «disposable_N» of the month), grow the launcher's series and the parts' experience (СЕР20) and take
    /// the ship department's reserve (СЕР21, FinanceScenario.ShipReserveSources).
    /// </summary>
    public partial class ScenarioPersister
    {
        public static readonly string ONE_WAY_ROUTES_NODE_NAME = "ONE_WAY_ROUTES";

        private readonly List<Route> _oneWayRoutes = new List<Route>();
        private readonly List<ConfigNode> _unreadOneWay = new List<ConfigNode>();
        /// <summary>ONE_WAY_ROUTES as read at the start of OnLoad: written back as it is while the registry is not loaded.</summary>
        private ConfigNode _oneWayRead;
        private bool _oneWayBookWarned;
        private readonly HashSet<string> _noLauncherWarned = new HashSet<string>();

        /// <summary>The one-way routes (a copy).</summary>
        public List<Route> OneWayRoutes => _oneWayRoutes.ToList();

        /// <summary>The one-way route A -> B (this direction only), or null.</summary>
        public Route OneWayRoute(string aBody, string aBiome, string bBody, string bBiome) =>
            _oneWayRoutes.FirstOrDefault(r => r.OriginBody == aBody && r.OriginBiome == aBiome && r.DestinationBody == bBody
                                              && r.DestinationBiome == bBiome);

        /// <summary>The colony line of a one-way route's trips in the month (AccrueWolf: letters, digits, '_'; Cr2-22).</summary>
        public string OneWayLine(Route r) =>
            "disposable_" + (r?.Fleet != null && r.Fleet.Number > 0 ? r.Fleet.Number : Math.Max(0, _oneWayRoutes.IndexOf(r)) + 1)
                .ToString(CultureInfo.InvariantCulture);

        private void KeepOneWayNode(ConfigNode node) => _oneWayRead = node.GetNode(ONE_WAY_ROUTES_NODE_NAME)?.CreateCopy();

        private void SaveOneWayRoutes(ConfigNode node)
        {
            if (node.HasNode(ONE_WAY_ROUTES_NODE_NAME))
                node.RemoveNode(ONE_WAY_ROUTES_NODE_NAME);
            if (!IsLoaded && _oneWayRead != null)
            {
                node.AddNode(_oneWayRead.CreateCopy());
                Debug.LogError("[Homestead] routes: the registry did not load — the one-way routes are saved as they were read");
                return;
            }
            if (_oneWayRoutes.Count == 0 && _unreadOneWay.Count == 0)
                return;
            var n = node.AddNode(ONE_WAY_ROUTES_NODE_NAME);
            foreach (var r in _oneWayRoutes)
                r.OnSave(n);
            foreach (var unread in _unreadOneWay)
                n.AddNode(unread.CreateCopy());
        }

        private void LoadOneWayRoutes(ConfigNode node)
        {
            _oneWayRoutes.Clear();
            _unreadOneWay.Clear();
            _oneWayBookWarned = false;
            var n = node.GetNode(ONE_WAY_ROUTES_NODE_NAME);
            if (n == null)
                return;
            foreach (var routeNode in n.GetNodes())
            {
                try
                {
                    var route = new Route(this) { OneWay = true };
                    route.OnLoad(routeNode);
                    if (route.Fleet == null && !route.HasUnreadShips)
                        throw new InvalidOperationException("a one-way route without a fleet");
                    _oneWayRoutes.Add(route);
                }
                catch (Exception e)
                {
                    _unreadOneWay.Add(routeNode.CreateCopy());
                    Debug.LogError($"[Homestead] routes: one-way route {routeNode.GetValue("OriginBody")}:{routeNode.GetValue("OriginBiome")} -> " +
                                   $"{routeNode.GetValue("DestinationBody")}:{routeNode.GetValue("DestinationBiome")} not read — kept as it was in " +
                                   $"the save, not in the game: {e}");
                }
            }
        }

        // ------------------------------------------------------------ the numbers of the trips

        private static Finance.FinanceScenario Fin => Finance.FinanceScenario.Instance;

        /// <summary>S(k) of a launcher of the series now (1 — unknown key: no series).</summary>
        private static double SeriesOf(string key)
        {
            var m = Finance.Finances.Model;
            var l = Fin?.SeriesLauncher(key);
            return m == null || l == null ? 1 : Finance.Core.Experience.Series(m, l.K);
        }

        /// <summary>For the routes window: S(k) of a launcher now, the experience multiplier of a counter now.</summary>
        public double OneWaySeries(string key) => SeriesOf(key);
        public double OneWayMultiplier(string key) => MultiplierOf(key);

        private static double MultiplierOf(string key)
        {
            var m = Finance.Finances.Model;
            return m == null || Fin == null ? 1 : Finance.Core.Experience.Multiplier(m, Fin.Pieces(key));
        }

        /// <summary>The routes' reserve of the ship department, points (СЕР21): Σ of every one-way fleet. 0 while the finances
        /// are off (СЕР14: the trips go without money, reserve or series).</summary>
        public double OneWayReserve() =>
            !Finance.Finances.Enabled ? 0 : _oneWayRoutes.Where(r => r.Fleet != null).Sum(r => OneWayMath.Reserve(r.Fleet, SeriesOf));

        /// <summary>Funds a day all one-way trips cost now (СЕР18, СЕР19).</summary>
        public double OneWayCostPerDay() =>
            _oneWayRoutes.Where(r => r.Fleet != null).Sum(r => OneWayMath.CostPerDay(r.Fleet, MultiplierOf, SeriesOf));

        /// <summary>
        /// СЕР19, СЕР20 (Н-23, Н-24): the trips of every one-way fleet over <paramref name="days"/> — their money charged as the
        /// route's colony line, then (only when the money is charged: the module on, Cr2-10) the launcher's k grows by the trips
        /// and the parts' counters by the trips' pieces. Without <paramref name="book"/> only the money is answered. The price is
        /// the one before the trips count (СЕР26: the money of the month at the old price, then the trips).
        /// </summary>
        private double BookOneWay(double days, bool book, double upTo)
        {
            if (!(days > 0) || double.IsInfinity(days))
                return 0;
            double total = 0;
            var fin = Fin;
            foreach (var r in _oneWayRoutes.Where(r => r.Fleet != null).ToList())
            {
                double funds = 0;
                var trips = new List<KeyValuePair<FleetShip, double>>();
                foreach (var s in r.Fleet.Ships.Where(s => s.Disposable && s.Trip != null))
                {
                    double n = FleetMath.FlightsPerDay(s, r.Fleet.Share) * days;
                    if (!(n > 0)) continue;
                    funds += n * s.Trip.Cost(MultiplierOf, SeriesOf(s.Trip.LauncherKey));
                    trips.Add(new KeyValuePair<FleetShip, double>(s, n));
                }
                total += funds;
                if (!book || trips.Count == 0)
                    continue;
                string line = OneWayLine(r);
                if (fin == null || !fin.Accrues)
                    continue;   // off: no money, no series, no experience (СЕР14)
                if (funds > 0 && !fin.AccrueWolf(line, funds))
                {
                    if (!_oneWayBookWarned)
                    {
                        _oneWayBookWarned = true;
                        Debug.LogError($"[Homestead] routes: one-way {line}: {funds} up to UT {upTo:F0} not charged — its trips not counted (said once)");
                    }
                    continue;
                }
                foreach (var t in trips)
                {
                    var s = t.Key;
                    double n = t.Value;
                    if (Fin.SeriesLauncher(s.Trip.LauncherKey) != null)
                        Fin.AddSeriesUnits(s.Trip.LauncherKey, n);
                    else if (_noLauncherWarned.Add(s.Trip.LauncherKey ?? ""))
                        Debug.LogWarning($"[Homestead] routes: one-way {line}: launcher {s.Trip.LauncherKey} of ship «{s.Name}» is not in the " +
                                         "series (unread?) — its trips are paid without the series and grow no k (said once)");
                    Fin.AddPieces(s.Trip.Pieces().Select(p => new KeyValuePair<string, double>(p.Key, p.Value * n)));
                }
                double tripsAll = trips.Sum(t => t.Value);
                string first = trips[0].Key.Trip.LauncherKey;
                double k = Fin.SeriesLauncher(first)?.K ?? 0;
                Debug.Log($"[Homestead] routes: one-way {line} {r.OriginBody}:{r.OriginBiome} -> {r.DestinationBody}:{r.DestinationBiome}: " +
                          $"{tripsAll:0.####} trips up to UT {upTo:F0}, {funds:F0} charged; launcher {first} k {k:0.###}");
                Diagnostics.CareerEvents.Fire("route_trip", () => Diagnostics.CareerEvents.F("route", line, "trips", tripsAll, "k", k,
                    "cost", funds, "to", r.DestinationBody + ":" + r.DestinationBiome));
            }
            return total;
        }

        // ------------------------------------------------------------ the fleet of a one-way route

        /// <summary>
        /// A scored one-way ship into the fleet of its route A -> B (СЕР15): the cargo route A -> B opens if it is not there, the
        /// way back does not (Cr2-3); no snapshot, nothing reserved at the depots. Refused without the finance module (СЕР14) or
        /// LauncherRating 0.2.0 (СЕР31). The fleet keeps its intensity: above 0 the new ship flies at once — its reserve must
        /// fit (СЕР21, the check of every change).
        /// </summary>
        public bool AddOneWayShip(FleetShip ship, bool dryRun, out string failure)
        {
            failure = null;
            if (ship == null || !ship.Disposable || ship.Trip == null || string.IsNullOrEmpty(ship.Id))
            {
                failure = "no one-way ship";
                return false;
            }
            if (!Finance.Finances.Enabled || Fin == null)
            {
                failure = Localizer.Format("#LOC_Homestead_OneWay_NeedFinance");
                return false;
            }
            if (!Ships.Series.LauncherApi.Available)
            {
                failure = Localizer.Format("#LOC_Homestead_Serial_NoLauncherRating");
                return false;
            }
            var saved = new Dictionary<string, string>();
            ship.Save((k, v) => saved[k] = v);
            var check = new FleetShip();
            if (!check.Load(k => saved.TryGetValue(k, out var v) ? v : null))
            {
                failure = $"one-way ship «{ship.Name}» would not load back: {string.Join(", ", check.LoadErrors)}";
                Debug.LogError($"[Homestead] routes: {failure}");
                return false;
            }
            var lead = OneWayRoute(ship.HomeBody, ship.HomeBiome, ship.AwayBody, ship.AwayBiome);
            var ab = GetRoute(ship.HomeBody, ship.HomeBiome, ship.AwayBody, ship.AwayBiome) as Route;
            // a route kept for its unread ships has no fleet: the new ship starts one there
            bool newLead = lead == null, newAb = ab == null, newFleet = lead?.Fleet == null;
            if (newLead)
                lead = new Route(ship.HomeBody, ship.HomeBiome, ship.AwayBody, ship.AwayBiome, this) { OneWay = true };
            if (newAb)
                ab = new Route(ship.HomeBody, ship.HomeBiome, ship.AwayBody, ship.AwayBiome, this);
            void Change()
            {
                if (newLead)
                    _oneWayRoutes.Add(lead);
                if (newFleet)   // its number stays with it: the month's line «disposable_N» (Cr2-22) does not shift
                    lead.Fleet = new RouteFleet
                    {
                        Number = 1 + _oneWayRoutes.Where(r => r.Fleet != null).Select(r => r.Fleet.Number).DefaultIfEmpty(0).Max(),
                    };
                lead.Fleet.Ships.Add(ship);
                if (newAb)
                    Routes.Add(ab);
            }
            void Undo()
            {
                lead.Fleet?.Ships.Remove(ship);
                if (newFleet)
                    lead.Fleet = null;
                if (newLead)
                    _oneWayRoutes.Remove(lead);
                if (newAb)
                    Routes.Remove(ab);
            }
            bool ok = TryChangeFleets(Change, Undo, dryRun, $"one-way ship «{ship.Name}» into {ship.Home} -> {ship.Away}", out failure);
            if (ok && !dryRun)
                Debug.Log($"[Homestead] routes: one-way ship «{ship.Name}» ({ship.Id}) joins the one-way fleet {ship.Home} -> {ship.Away} " +
                          $"({lead.Fleet.Ships.Count} ships, intensity {lead.Fleet.Share:P0}); cargo route -> {(newAb ? "opened" : "kept")}, " +
                          $"launcher {ship.Trip.LauncherKey}, trip work {ship.Trip.Work(SeriesOf(ship.Trip.LauncherKey)):F2} t, " +
                          $"cost {ship.Trip.Cost(MultiplierOf, SeriesOf(ship.Trip.LauncherKey)):F0}");
            return ok;
        }

        /// <summary>A one-way ship out of its fleet (СЕР24: «Снять» — no vessel comes back, there is none): only if the cargo
        /// still fits (TryChangeFleets). The last ship takes the one-way route with it.</summary>
        public bool RemoveOneWayShip(FleetShip ship, bool dryRun, out string failure)
        {
            var lead = ship == null ? null : _oneWayRoutes.FirstOrDefault(r => r.Fleet != null && r.Fleet.Ships.Contains(ship));
            if (lead == null)
            {
                failure = "no such ship in a one-way fleet";
                return false;
            }
            var fleet = lead.Fleet;
            int index = fleet.Ships.IndexOf(ship);
            bool last = fleet.Ships.Count == 1;
            void Change()
            {
                fleet.Ships.Remove(ship);
                if (last)
                    lead.Fleet = null;
            }
            void Undo()
            {
                lead.Fleet = fleet;
                if (!fleet.Ships.Contains(ship))
                    fleet.Ships.Insert(Math.Min(index, fleet.Ships.Count), ship);
            }
            bool ok = TryChangeFleets(Change, Undo, dryRun, $"one-way ship «{ship.Name}» out of {ship.Home} -> {ship.Away}", out failure);
            if (ok && !dryRun)
            {
                Debug.Log($"[Homestead] routes: one-way ship «{ship.Name}» ({ship.Id}) leaves {ship.Home} -> {ship.Away}" +
                          (last ? ", the one-way route is gone" : $", {fleet.Ships.Count} ships left"));
                if (last && !lead.HasUnreadShips && _oneWayRoutes.Remove(lead))
                    CloseOneWay(lead);
            }
            return ok;
        }

        /// <summary>The one-way route is gone (its last ship, a cancel): the cargo route A -> B it fed goes too when nothing is left
        /// on it.</summary>
        private void CloseOneWay(Route lead)
        {
            lead.Closed = true;
            Debug.Log($"[Homestead] routes: one-way route {lead.OriginBody}:{lead.OriginBiome} -> {lead.DestinationBody}:{lead.DestinationBiome} closed");
            // only its own cargo route A -> B, and only when no round-trip fleet keeps the pair (its other way stays with it)
            if (FleetRoute(lead.OriginBody, lead.OriginBiome, lead.DestinationBody, lead.DestinationBiome) != null)
                return;
            if (GetRoute(lead.OriginBody, lead.OriginBiome, lead.DestinationBody, lead.DestinationBiome) is Route ab && ab.Fleet == null
                && !ab.HasUnreadShips && ab.LegacyPayload <= 0 && ab.GetResources().Count == 0 && !FedByOneWay(ab))
            {
                Routes.Remove(ab);
                ab.Closed = true;
                Debug.Log($"[Homestead] routes: route {ab.OriginBody}:{ab.OriginBiome} -> {ab.DestinationBody}:{ab.DestinationBiome} closed: nothing left on it");
                RouteClosed?.Invoke(ab);
            }
        }

        /// <summary>
        /// Why the one-way route cannot be cancelled now (the routes window greys its button by it twice a second — without the
        /// whole check of a change and its log line): the cargo of A -> B would not fit in what is left without this fleet.
        /// The cancel itself checks everything (<see cref="CancelOneWay"/>).
        /// </summary>
        public string CancelOneWayQuickRefusal(Route lead)
        {
            if (lead?.Fleet == null || !_oneWayRoutes.Contains(lead))
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_BACK_FAILED");
            if (lead.HasUnreadShips)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_UNREAD");
            if (GetRoute(lead.OriginBody, lead.OriginBiome, lead.DestinationBody, lead.DestinationBiome) is Route ab
                && ab.CargoKg > ab.Payload - FleetMath.CapacityKg(lead.Fleet) + 1e-6)
                return RouteFleets.CargoBlocksCancel(ab);
            return null;
        }

        /// <summary>
        /// СЕР24 (Н-26): the one-way route cancelled — its fleet goes at once (no vessel comes back), the reserve and the trips' money
        /// with it from this moment (what ran is booked first, Н1). Only if the cargo of A -> B still fits without it (the check of
        /// every change: with its cargo 0 it always does). <paramref name="dryRun"/>: only check. Null — done, else why not.
        /// </summary>
        public string CancelOneWay(Route lead, bool dryRun)
        {
            if (lead?.Fleet == null || !_oneWayRoutes.Contains(lead))
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_BACK_FAILED");
            if (lead.HasUnreadShips)
                return Localizer.Format("#LOC_Homestead_ROUTE_FLEET_UNREAD");
            var fleet = lead.Fleet;
            bool ok = TryChangeFleets(() => lead.Fleet = null, () => lead.Fleet = fleet, dryRun,
                $"one-way route {lead.OriginBody}:{lead.OriginBiome} -> {lead.DestinationBody}:{lead.DestinationBiome} cancelled", out string failure);
            if (!ok)
                return failure;
            if (!dryRun && _oneWayRoutes.Remove(lead))
                CloseOneWay(lead);
            return null;
        }

        /// <summary>The cargo route <paramref name="r"/> is fed by a one-way fleet (it stays while that one flies; the routes window
        /// says so).</summary>
        public bool FedByOneWay(Route r) =>
            r != null && _oneWayRoutes.Any(o => o.Fleet != null && o.OriginBody == r.OriginBody && o.OriginBiome == r.OriginBiome
                                                && o.DestinationBody == r.DestinationBody && o.DestinationBiome == r.DestinationBiome);

        /// <summary>
        /// СЕР21 (Н-25): a change that raises the routes' reserve takes it only from the ship department's paid output now (the duty
        /// shift is the queue's, СР-К1); null — fits, else the window's text (Ar2-5): how much is needed and free, when the
        /// department grows to it at its sum, or that it never does at this sum and VAB level, and what the queue keeps.
        /// </summary>
        private string ReserveRefusal(double before)
        {
            double after = OneWayReserve();
            if (!(after > before + 1e-9))
                return null;
            var fin = Fin;
            var m = Finance.Finances.Model;
            if (!Finance.Finances.Enabled || fin == null || m == null)
                return Localizer.Format("#LOC_Homestead_OneWay_NeedFinance");
            double total = fin.ShipReserve(out bool complete);   // with this change: the source reads the fleets as they are now
            if (!complete)
                return Localizer.Format("#LOC_Homestead_OneWay_ReserveUnknown");
            var st = fin.State(Finance.Core.Dept.Ship);
            if (total <= st.Paid + 1e-9)
                return null;
            int level = fin.Level(Finance.Core.Dept.Ship);
            double max = Finance.Core.DeptMath.MaxOut(m, Finance.Core.Dept.Ship, st.Sum, level);
            double queue = Finance.Core.Reserve.QueuePoints(st.Paid, m[Finance.Core.Dept.Ship].BasePoints, total);
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            string N(double v) => UI.Core.NumberFormat.Number(v, 2, ru);
            string need = Localizer.Format("#LOC_Homestead_OneWay_ReserveNeed", N(total), N(st.Paid));
            string when = total <= max + 1e-9
                ? Localizer.Format("#LOC_Homestead_OneWay_ReserveGrows", Finance.FinanceScenario.Money(st.Sum),
                    UI.Core.NumberFormat.Number(Finance.Core.DeptMath.MonthsTo(m, Finance.Core.Dept.Ship, st.Paid, total, max, st.Sum), 1, ru))
                : Localizer.Format("#LOC_Homestead_OneWay_ReserveNever", Finance.FinanceScenario.Money(st.Sum), N(max));
            return need + " " + when + " " + Localizer.Format("#LOC_Homestead_OneWay_ReserveQueue", N(queue));
        }

        /// <summary>
        /// The intensity of a one-way fleet in trips a month (СЕР21, Cr2-4: a fraction, step 0.01): the share = trips a day ÷ Σ 1 ÷
        /// cycle, not above one trip a sample's time of every ship. Through <see cref="SetShare"/> (the checks of every change).
        /// </summary>
        public bool SetTripsPerMonth(Route lead, double tripsPerMonth, out string failure)
        {
            failure = null;
            if (lead?.Fleet == null || !lead.OneWay)
            {
                failure = "no one-way fleet";
                return false;
            }
            double monthDays = Finance.FinanceScenario.MonthSeconds / RouteFleets.DaySeconds;
            double perDay = Math.Max(0, Math.Round(tripsPerMonth, 2)) / monthDays;
            return SetShare(lead, OneWayMath.ShareFor(lead.Fleet, perDay), out failure);
        }

        /// <summary>Trips a month of a one-way fleet now.</summary>
        public static double TripsPerMonth(RouteFleet f) =>
            FleetMath.FlightsPerDay(f) * Finance.FinanceScenario.MonthSeconds / RouteFleets.DaySeconds;

        /// <summary>For the tests through MCP: the trips a month of the one-way route number <paramref name="index"/> (from 0);
        /// «ok» or why not.</summary>
        public string McpSetTrips(int index, double tripsPerMonth)
        {
            if (index < 0 || index >= _oneWayRoutes.Count)
                return "no such one-way route";
            return SetTripsPerMonth(_oneWayRoutes[index], tripsPerMonth, out string failure) ? "ok" : failure;
        }

        /// <summary>For the tests through MCP: the one-way routes, one a line.</summary>
        public string McpOneWay()
        {
            if (_oneWayRoutes.Count == 0)
                return "no one-way routes";
            return string.Join("\n", _oneWayRoutes.Select(r => string.Format(CultureInfo.InvariantCulture,
                "{0} {1}:{2} -> {3}:{4}: share {5:0.######}, trips a month {6:0.####}, reserve {7:0.####} points, cost a day {8:0.##}, " +
                "capacity {9} kg a day; ships: {10}", OneWayLine(r), r.OriginBody, r.OriginBiome, r.DestinationBody, r.DestinationBiome,
                r.Fleet?.Share ?? 0, TripsPerMonth(r.Fleet), r.Fleet == null ? 0 : OneWayMath.Reserve(r.Fleet, SeriesOf),
                r.Fleet == null ? 0 : OneWayMath.CostPerDay(r.Fleet, MultiplierOf, SeriesOf), FleetMath.CapacityKg(r.Fleet),
                string.Join("; ", r.Fleet?.Ships.Select(s => $"{s.Name} ({s.Id}) cycle {s.CycleDays:0.####} d, {s.ContainersKg:0} kg, launcher " +
                    $"{s.Trip?.LauncherKey} S {SeriesOf(s.Trip?.LauncherKey):0.####}, work {s.Trip?.Work(SeriesOf(s.Trip?.LauncherKey)):0.###} t, " +
                    $"cost {s.Trip?.Cost(MultiplierOf, SeriesOf(s.Trip?.LauncherKey)):0}") ?? Enumerable.Empty<string>()))));
        }
    }
}
