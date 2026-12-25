using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Routes.Core;
using UnityEngine;
using RouteFleets = Homestead.Routes.Fleets;

namespace Homestead
{
    /// <summary>
    /// The fleets of cargo routes in the registry (ECONOMY.md 8.5–8.9, Б1, Б6; ТЗ этап 4, порция 4-2б). A pair of depots has one
    /// fleet, kept by the route of its first ship; the two routes A -> B and B -> A both carry its capacity (8.7) on top of
    /// their old one. What the depots reserve for all fleets together (FleetMath.Reserves) is kept here and saved
    /// (<see cref="RESERVES_NODE_NAME"/>): every change of a fleet — a ship added, the intensity changed — reserves the
    /// difference at once or changes nothing (a depot short of something, cargo that no longer fits).
    /// </summary>
    public partial class ScenarioPersister
    {
        public static readonly string RESERVES_NODE_NAME = "ROUTE_RESERVES";

        /// <summary>Steps a day (quartermaster points) the depots reserve for the fleets, by depot key (FleetMath.Key).</summary>
        private Dictionary<string, Dictionary<string, int>> _fleetReserves = new Dictionary<string, Dictionary<string, int>>();

        /// <summary>The clock of the fleets' virtual launch fees (В1), saved as «feesUT» of the reserves' node.</summary>
        private readonly FeeClock _fees = new FeeClock();
        private bool _feesBehindWarned, _feesNoClockWarned, _feesNoFinanceWarned, _feesFailedWarned;

        /// <summary>UT the fleets' launch fees are booked up to (for the MCP bridge and the log); NaN — no clock yet.</summary>
        public double FleetFeesBookedUT => _fees.UT;

        /// <summary>ПК10, ПК13 (todo/pieces-tz.md П6): how far the parcels on their way along a route are from holding by the row of
        /// containers now (null — none on the way), and the refusal when a change of the fleets made that worse (null — not worse):
        /// a change must not make a size shorter of capacity than it was or leave a parcel without a container of its size (a route
        /// short already may stay so). Set by the construction
        /// scenario, whose the parcels are; null — no parcels to look at (the unit tests, the scenario not up).</summary>
        internal static Func<Route, double[]> ParcelsState;
        internal static Func<Route, double[], string> ParcelsWorse;

        /// <summary>ПК13: a cargo route closed or cancelled (Fleets.Cancel, once its ships are out) — its parcels on the way go back to
        /// the warehouse they left; true — none is left on the way. Set by the construction scenario.</summary>
        internal static Func<Route, bool> RouteClosed;

        /// <summary>The routes being cancelled (Fleets.Cancel): while their ships come back, their parcels are not checked
        /// (<see cref="ParcelsWorse"/>) — they go back home once the ships are out.</summary>
        internal readonly HashSet<Route> Cancelling = new HashSet<Route>();

        /// <summary>Funds a day all fleets cost at their intensities: virtual launch fees and maintenance on Kerbin (Б9, В1, ГМ14).</summary>
        public double FleetFeesPerDay() => FleetRoutes().Sum(r => FleetMath.FeePerDay(r.Fleet)) + OneWayCostPerDay();

        /// <summary>Funds a month of the finance module (ФН20 «занято»): a day of the home world × the month's days.</summary>
        public double FleetFeesPerMonth() => FleetFeesPerDay() * Finance.FinanceScenario.MonthSeconds / RouteFleets.DaySeconds;

        /// <summary>
        /// rules_roster.txt РС47 (the yard's message «корабль готов»): the cargo routes into body:biome — the kg a day they carry
        /// there (their Payload) and the funds a month the fleets of their pairs cost (the fleet of a pair is kept by the route of
        /// its first ship, in either direction). The fee goes by the cargo assigned, not by what the node needs.
        /// </summary>
        public void IntoNode(string body, string biome, out double kgPerDay, out double feesPerMonth)
        {
            kgPerDay = 0;
            feesPerMonth = 0;
            var fleets = new HashSet<RouteFleet>();
            foreach (var r in Routes.OfType<Route>().Where(r => !r.Closed && !r.Seats && r.DestinationBody == body && r.DestinationBiome == biome))
            {
                kgPerDay += Math.Max(0, r.Payload);
                var f = PairFleet(r);
                if (f != null) fleets.Add(f);
            }
            feesPerMonth = fleets.Sum(f => FleetMath.FeePerDay(f)) * Finance.FinanceScenario.MonthSeconds / RouteFleets.DaySeconds;
        }

        /// <summary>
        /// В1: what the fleets owe for their launch fees and maintenance on Kerbin from the clock to <paramref name="upTo"/> — an integral of the intensity
        /// (the numbers stand between two bookings: every change of a fleet books first). <paramref name="book"/>: charge it as a
        /// colony line of the month each (FinanceScenario.AccrueWolf; while the finances are off it charges nothing and says so) and
        /// then move the clock; a charge that did not land leaves the clock, the next booking tries again. No clock yet — it starts
        /// at <paramref name="upTo"/> with nothing owed. A time before the clock (it never goes back within one loaded game) —
        /// nothing, the clock stays.
        /// </summary>
        public double BookFleetFees(double upTo, bool book)
        {
            if (double.IsNaN(upTo) || double.IsInfinity(upTo))
                return 0;
            if (!_fees.Started)
            {
                if (book)
                {
                    if (FleetRoutes().Any() && !_feesNoClockWarned)
                    {
                        _feesNoClockWarned = true;
                        Debug.LogWarning($"[Homestead] routes: the launch fees' clock is missing with {FleetRoutes().Count()} fleets — " +
                                         $"it starts at UT {upTo:F0}, the fees before it are not charged");
                    }
                    _fees.MoveTo(upTo);
                }
                return 0;
            }
            if (upTo < _fees.UT)
            {
                if (book && _fees.UT - upTo > 1 && !_feesBehindWarned)
                {
                    _feesBehindWarned = true;
                    Debug.LogWarning($"[Homestead] routes: launch fees asked up to UT {upTo:F0}, before their clock UT {_fees.UT:F0} — " +
                                     "nothing booked (said once)");
                }
                return 0;
            }
            var fleets = FleetRoutes().Select(r => r.Fleet).ToList();
            double launches = _fees.Owed(fleets, upTo, RouteFleets.DaySeconds, FleetMath.LaunchPerDay);
            double service = _fees.Owed(fleets, upTo, RouteFleets.DaySeconds, FleetMath.ServicePerDay);
            double funds = launches + service;
            // the one-way routes' trips (СЕР19, СЕР20) over the same span of the clock
            double days = (upTo - _fees.UT) / RouteFleets.DaySeconds;
            if (!book)
                return funds + BookOneWay(days, false, upTo);
            if (funds > 0)
            {
                var fin = Finance.FinanceScenario.Instance;
                if (fin == null)
                {
                    // no finance module in this game (not a career): the routes cost nothing, as with the finances off
                    if (Finance.Finances.Enabled && !_feesNoFinanceWarned)
                    {
                        _feesNoFinanceWarned = true;
                        Debug.LogError("[Homestead] routes: the finances are on, but their scenario is not loaded — launch fees not charged");
                    }
                }
                else
                {
                    // two lines of one clock: the first charged — the clock moves whatever the second does (it must not be charged twice)
                    var lines = new[]
                    {
                        new KeyValuePair<string, double>(RouteFleets.FeesLine, launches), new KeyValuePair<string, double>(RouteFleets.ServiceLine, service),
                    }.Where(l => l.Value > 0).ToList();
                    for (int i = 0; i < lines.Count; i++)
                    {
                        if (fin.AccrueWolf(lines[i].Key, lines[i].Value))
                            continue;
                        if (!_feesFailedWarned)
                        {
                            _feesFailedWarned = true;
                            Debug.LogError($"[Homestead] routes: {lines[i].Key} {lines[i].Value} up to UT {upTo:F0} not charged (not a sum?) — " +
                                           (i == 0 ? $"the clock stays at UT {_fees.UT:F0}, the next booking tries again" : "the rest is, this span of it goes uncounted") +
                                           " (said once)");
                        }
                        if (i == 0)
                            return 0;
                        funds -= lines[i].Value;
                    }
                }
            }
            // the launch fees are charged: the clock moves whatever the trips do (a failure there must not charge them twice)
            try
            {
                funds += BookOneWay(days, true, upTo);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: the one-way trips up to UT {upTo:F0} failed to book — the routes charged before the " +
                               $"failure keep it, the rest of the span goes uncounted: {e}");
            }
            _fees.MoveTo(upTo);
            return funds;
        }

        private readonly HashSet<Route> _noCargoRouteWarned = new HashSet<Route>();

        /// <summary>What the depots reserve for the fleets now (a copy; read by the windows and the MCP bridge).</summary>
        public Dictionary<string, Dictionary<string, int>> FleetReserves =>
            _fleetReserves.ToDictionary(p => p.Key, p => new Dictionary<string, int>(p.Value));

        /// <summary>The route that keeps the cargo fleet of the pair of depots (either direction), or null.</summary>
        public Route FleetRoute(string aBody, string aBiome, string bBody, string bBiome)
        {
            if (GetRoute(aBody, aBiome, bBody, bBiome) is Route ab && ab.Fleet != null)
                return ab;
            if (GetRoute(bBody, bBiome, aBody, aBiome) is Route ba && ba.Fleet != null)
                return ba;
            return null;
        }

        /// <summary>The route that keeps the fleet of the pair (either direction) of passenger ships (<paramref name="seats"/>) or
        /// of cargo ships, or null.</summary>
        public Route FleetRoute(string aBody, string aBiome, string bBody, string bBiome, bool seats) =>
            seats ? SeatRoute(aBody, aBiome, bBody, bBiome) : FleetRoute(aBody, aBiome, bBody, bBiome);

        /// <summary>The fleet of the route's pair of depots, or null.</summary>
        public RouteFleet FleetOf(IRoute route) =>
            route == null ? null : FleetRoute(route.OriginBody, route.OriginBiome, route.DestinationBody, route.DestinationBiome)?.Fleet;

        // ------------------------------------------------------------ passenger routes (порция 5-3)

        public static readonly string SEAT_ROUTES_NODE_NAME = "SEAT_ROUTES";

        /// <summary>
        /// The routes of passenger fleets (П1: a pair's seats and its cargo are two routes): one route a pair, kept by the route of
        /// its first ship's direction, carrying no cargo (<see cref="Route.Seats"/>). Apart from <see cref="ScenarioPersister.Routes"/>
        /// — that list is the cargo routes of the depots (cargo given to a route: the routes tab and its transfers window).
        /// </summary>
        private readonly List<Route> _seatRoutes = new List<Route>();
        /// <summary>ROUTE nodes of SEAT_ROUTES that did not read: saved back as they were.</summary>
        private readonly List<ConfigNode> _unreadSeatRoutes = new List<ConfigNode>();

        /// <summary>The passenger routes (a copy).</summary>
        public List<Route> SeatRoutes => _seatRoutes.ToList();

        /// <summary>The passenger route of the pair (either direction), or null.</summary>
        public Route SeatRoute(string aBody, string aBiome, string bBody, string bBiome) =>
            _seatRoutes.FirstOrDefault(r => r.OriginBody == aBody && r.OriginBiome == aBiome && r.DestinationBody == bBody && r.DestinationBiome == bBiome)
            ?? _seatRoutes.FirstOrDefault(r => r.OriginBody == bBody && r.OriginBiome == bBiome && r.DestinationBody == aBody && r.DestinationBiome == aBiome);

        /// <summary>SEAT_ROUTES of the save as it was read at the start of OnLoad: written back as it is while the registry is not
        /// loaded (a load stopped by an exception) — the ships' snapshots there are the only copy of vessels gone into routes.</summary>
        private ConfigNode _seatRoutesRead;

        private void KeepSeatRoutesNode(ConfigNode node) => _seatRoutesRead = node.GetNode(SEAT_ROUTES_NODE_NAME)?.CreateCopy();

        private void SaveSeatRoutes(ConfigNode node)
        {
            if (node.HasNode(SEAT_ROUTES_NODE_NAME))
                node.RemoveNode(SEAT_ROUTES_NODE_NAME);
            if (!IsLoaded && _seatRoutesRead != null)
            {
                node.AddNode(_seatRoutesRead.CreateCopy());
                Debug.LogError("[Homestead] routes: the registry did not load — the passenger routes are saved as they were read");
                return;
            }
            if (_seatRoutes.Count == 0 && _unreadSeatRoutes.Count == 0)
                return;
            var seats = node.AddNode(SEAT_ROUTES_NODE_NAME);
            foreach (var r in _seatRoutes)
                r.OnSave(seats);
            foreach (var unread in _unreadSeatRoutes)
                seats.AddNode(unread.CreateCopy());
        }

        private void LoadSeatRoutes(ConfigNode node)
        {
            _seatRoutes.Clear();
            _unreadSeatRoutes.Clear();
            var seats = node.GetNode(SEAT_ROUTES_NODE_NAME);
            if (seats == null)
                return;
            foreach (var routeNode in seats.GetNodes())
            {
                // as a cargo route (ScenarioPersister.OnLoad): one that does not read keeps its fleet's snapshots in the save
                try
                {
                    var route = new Route(this) { Seats = true };
                    route.OnLoad(routeNode);
                    if (route.Fleet == null && !route.HasUnreadShips)
                        throw new InvalidOperationException("a passenger route without a fleet");
                    _seatRoutes.Add(route);
                }
                catch (Exception e)
                {
                    _unreadSeatRoutes.Add(routeNode.CreateCopy());
                    Debug.LogError($"[Homestead] routes: passenger route {routeNode.GetValue("OriginBody")}:{routeNode.GetValue("OriginBiome")} <-> " +
                                   $"{routeNode.GetValue("DestinationBody")}:{routeNode.GetValue("DestinationBiome")} not read — kept as it was in " +
                                   $"the save, not in the game: {e}");
                }
            }
        }

        /// <summary>
        /// Tests only (MCP, god mode; порция 5-6 — a network of passenger routes without flying a sample for each): a passenger
        /// route between the depots <paramref name="toABody"/>:<paramref name="toABiome"/> and <paramref name="toBBody"/>:
        /// <paramref name="toBBiome"/> with a copy of the fleet of the pair A–B — its ships' records and snapshots under new ids,
        /// homes moved to the new ends, without a window, crew, fuel, spares or service (the depots reserve nothing for it), the
        /// paid flights from 0. Through TryChangeFleets as any change. «ok» or why not.
        /// </summary>
        public string McpCloneSeatRoute(string aBody, string aBiome, string bBody, string bBiome,
                                        string toABody, string toABiome, string toBBody, string toBBiome)
        {
            var src = SeatRoute(aBody, aBiome, bBody, bBiome);
            if (src?.Fleet == null)
                return "no passenger fleet A–B";
            if (SeatRoute(toABody, toABiome, toBBody, toBBiome) != null)
                return "the new pair has a passenger route already";
            if (!HasEstablishedDepot(toABody, toABiome) || !HasEstablishedDepot(toBBody, toBBiome))
                return "no depot at an end of the new pair";
            var holder = new ConfigNode();
            src.OnSave(holder);
            var rn = holder.GetNodes().FirstOrDefault();
            if (rn == null)
                return "the route did not save";
            rn.SetValue("OriginBody", toABody);
            rn.SetValue("OriginBiome", toABiome);
            rn.SetValue("DestinationBody", toBBody);
            rn.SetValue("DestinationBiome", toBBiome);
            var fleetNode = rn.GetNode("FLEET");
            // the paid flights start below (a missing pair reads as «not started», without an error)
            fleetNode?.RemoveValue("Paid");
            fleetNode?.RemoveValue("PaidUT");
            foreach (var ship in fleetNode?.GetNodes("SHIP") ?? new ConfigNode[0])
            {
                ship.SetValue("id", Guid.NewGuid().ToString("N"), true);
                // a vessel of its own, without the source ship's crew: taking the copy out must not seat them in it
                string pid = Guid.NewGuid().ToString("N");
                ship.SetValue("vesselId", pid, true);
                var vessel = ship.GetNode("VESSEL");
                if (vessel != null)
                {
                    vessel.SetValue("pid", pid, true);
                    foreach (var part in vessel.GetNodes("PART"))
                        part.RemoveValues("crew");
                }
                ship.SetValue("home", toABody + "|" + toABiome, true);
                ship.SetValue("away", toBBody + "|" + toBBiome, true);
                ship.SetValue("window", "||0", true);
                ship.SetValue("noWindow", "", true);
                ship.SetValue("crew", "0", true);
                ship.SetValue("crewNames", "", true);
                ship.SetValue("sparesKg", "0", true);
                ship.SetValue("serviceDays", "0", true);
                ship.SetValue("fuelKg0", "", true);
                ship.SetValue("fuelKg1", "", true);
                ship.SetValue("launchFee", "0", true);
                ship.RemoveValues("serviceFunds");
            }
            Route route;
            try
            {
                route = new Route(this) { Seats = true };
                route.OnLoad(rn);
                if (route.Fleet == null)
                    return "the copy did not read (its ships: see KSP.log)";
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: test copy of a passenger route did not read: {e}");
                return "the copy did not read: " + e.Message;
            }
            route.Fleet.Paid[0] = route.Fleet.Paid[1] = 0;
            route.Fleet.PaidUT = Finance.FinanceScenario.Now();
            return TryChangeFleets(() => _seatRoutes.Add(route), () => _seatRoutes.Remove(route), false,
                $"test copy of the passenger route {aBody}:{aBiome} <-> {bBody}:{bBiome} to {toABody}:{toABiome} <-> {toBBody}:{toBBiome}",
                out string failure) ? "ok" : failure;
        }

        /// <summary>
        /// П31 (порция 5-4): every passenger fleet's paid flights accrued up to <paramref name="now"/> at its flights a day — before its
        /// intensity or ships change (TryChangeFleets), before a flight spends one, when read. A clock not started or ahead of
        /// <paramref name="now"/> (a load of an older save is a new registry; a hand-edited save) starts at <paramref name="now"/>.
        /// </summary>
        public void AccrueSeatFlights(double now)
        {
            // the flights and tickets due by now go first, each at its own time (порция 5-6): accrued to the present before them,
            // a second departure on a way would lose the flight that accrued between (capped at the ships)
            try
            {
                Passengers.Tickets.CatchUp(now);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: the passengers' flights and tickets not caught up before the paid flights accrue: {e}");
            }
            double day = RouteFleets.DaySeconds;
            foreach (var f in _seatRoutes.Select(r => r.Fleet).Where(f => f != null))
            {
                if (!double.IsNaN(f.PaidUT) && f.PaidUT <= now && day > 0)
                    for (int way = 0; way < 2; way++)   // a cycle carries both ways: each accrues at the fleet's flights a day
                        f.Paid[way] = Passengers.Core.TripRules.Accrue(f.Paid[way], FleetMath.FlightsPerDay(f), (now - f.PaidUT) / day, f.Ships.Count);
                f.PaidUT = now;
            }
        }

        /// <summary>
        /// П31 for the tickets' departures caught up after a warp (Passengers.Tickets.Tick, порция 5-6): the paid flights accrued up
        /// to <paramref name="ut"/> only for the fleets whose clock is behind it — a clock already there or ahead (another reader
        /// accrued to the present) stays, never set back (a clock set back would accrue that span twice). A clock not started
        /// waits for <see cref="AccrueSeatFlights"/>.
        /// </summary>
        public void AccrueSeatFlightsUpTo(double ut)
        {
            double day = RouteFleets.DaySeconds;
            if (!(day > 0) || double.IsNaN(ut) || double.IsInfinity(ut))
                return;
            foreach (var f in _seatRoutes.Select(r => r.Fleet).Where(f => f != null))
            {
                if (double.IsNaN(f.PaidUT) || f.PaidUT >= ut)
                    continue;
                for (int way = 0; way < 2; way++)
                    f.Paid[way] = Passengers.Core.TripRules.Accrue(f.Paid[way], FleetMath.FlightsPerDay(f), (ut - f.PaidUT) / day, f.Ships.Count);
                f.PaidUT = ut;
            }
        }

        /// <summary>The passenger route of the pair (either direction) is there but its ships did not read (a mod gone, a broken
        /// save): its tickets wait for a fixed save rather than break as «не летает».</summary>
        public bool SeatRouteUnread(string aBody, string aBiome, string bBody, string bBiome)
        {
            var r = SeatRoute(aBody, aBiome, bBody, bBiome);
            if (r != null)
                return r.HasUnreadShips && (r.Fleet == null || r.Fleet.Ships.Count == 0);
            bool Pair(ConfigNode n, string ob, string obi, string db, string dbi) =>
                n.GetValue("OriginBody") == ob && n.GetValue("OriginBiome") == obi && n.GetValue("DestinationBody") == db
                && n.GetValue("DestinationBiome") == dbi;
            return _unreadSeatRoutes.Any(n => Pair(n, aBody, aBiome, bBody, bBiome) || Pair(n, bBody, bBiome, aBody, aBiome));
        }

        /// <summary>Every route keeping a fleet: the cargo ones and the passenger ones.</summary>
        private IEnumerable<Route> FleetRoutes() => Routes.OfType<Route>().Where(r => r.Fleet != null).Concat(_seatRoutes.Where(r => r.Fleet != null))
            .Concat(_oneWayRoutes.Where(r => r.Fleet != null));

        /// <summary>Every ship of every fleet.</summary>
        public IEnumerable<FleetShip> FleetShips() => FleetRoutes().SelectMany(r => r.Fleet.Ships);

        /// <summary>The route whose fleet has a ship with this kerbal in its crew (Routes.RouteCrew), and the ship; null — none.</summary>
        public Route RouteOfCrew(string name, out FleetShip ship)
        {
            ship = null;
            foreach (var r in FleetRoutes())
            {
                ship = r.Fleet.Ships.FirstOrDefault(s => s.CrewNames.Contains(name));
                if (ship != null)
                    return r;
            }
            return null;
        }

        /// <summary>Some route's cargo has come by <paramref name="ut"/> (asked every frame: no lists made).</summary>
        internal bool CargoDue(double ut)
        {
            for (int i = 0; i < Routes.Count; i++)
                if (Routes[i] is Route r && r.OnWay.Count > 0 && r.OnWay.NextUT <= ut)
                    return true;
            return false;
        }

        /// <summary>The cargo on its way to the depot, by arrival, with the route or the road haul it comes by (ГМ9: the depot does not have it yet).</summary>
        public List<KeyValuePair<Homestead.Routes.ICargoWay, CargoOrder>> CargoOnWayTo(string body, string biome) =>
            Routes.OfType<Homestead.Routes.ICargoWay>().Concat(Homestead.Roads.RoadsScenario.Hauls).Where(r => r.DestinationBody == body && r.DestinationBiome == biome)
                .SelectMany(r => r.OnWay.All.Select(o => new KeyValuePair<Homestead.Routes.ICargoWay, CargoOrder>(r, o))).OrderBy(p => p.Value.ArrivesUT).ToList();

        /// <summary>The fleet's part of every route's capacity: each fleet gives its capacity to its route and the reverse one.</summary>
        public void RefreshFleetPayloads()
        {
            foreach (var r in Routes.OfType<Route>())
                r.FleetPayload = 0;
            foreach (var lead in FleetRoutes())
            {
                if (lead.Seats)
                    continue;   // a passenger fleet carries no cargo
                int kg = FleetMath.CapacityKg(lead.Fleet);
                if (lead.OneWay)
                {
                    // a one-way fleet carries A -> B only (Cr2-3), on the cargo route of that direction
                    if (GetRoute(lead.OriginBody, lead.OriginBiome, lead.DestinationBody, lead.DestinationBiome) is Route ab)
                        ab.FleetPayload += kg;
                    else if (kg > 0 && _noCargoRouteWarned.Add(lead))
                        Debug.LogError($"[Homestead] routes: one-way {lead.OriginBody}:{lead.OriginBiome} -> {lead.DestinationBody}:{lead.DestinationBiome}: " +
                                       "no cargo route of its direction (not read?) — its capacity carries nothing while its trips are paid (said once)");
                    continue;
                }
                lead.FleetPayload += kg;
                if (GetRoute(lead.DestinationBody, lead.DestinationBiome, lead.OriginBody, lead.OriginBiome) is Route back && back != lead)
                    back.FleetPayload += kg;
            }
        }

        /// <summary>
        /// Puts a scored ship into the fleet of its pair of depots (Б1). The routes A -> B and B -> A open if they are not there
        /// (8.7). The fleet keeps its intensity: above 0 the ship flies at it at once and the depots reserve its fuel, spares and
        /// quartermaster too — if they cannot, nothing changes and <paramref name="failure"/> says what is missing.
        /// <paramref name="dryRun"/>: only check (the transporter checks before it resets the sample and takes the snapshot).
        /// </summary>
        public bool AddShip(FleetShip ship, ConfigNode snapshot, bool dryRun, out string failure)
        {
            failure = null;
            if (ship == null || string.IsNullOrEmpty(ship.Id) || (!dryRun && snapshot == null))
            {
                failure = "no ship or no snapshot";
                return false;
            }
            // A ship the next load would not read (no cycle, no cargo, a number that is not one) must not take a vessel out of the
            // game: it would come back as a raw node, out of the fleet.
            var saved = new Dictionary<string, string>();
            ship.Save((k, v) => saved[k] = v);
            var check = new FleetShip();
            if (!check.Load(k => saved.TryGetValue(k, out var v) ? v : null))
            {
                failure = $"ship «{ship.Name}» would not load back: {string.Join(", ", check.LoadErrors)}";
                Debug.LogError($"[Homestead] routes: {failure}");
                return false;
            }
            var homeDepot = GetDepot(ship.HomeBody, ship.HomeBiome);
            var awayDepot = GetDepot(ship.AwayBody, ship.AwayBiome);
            if (ship.HasSeats)
                return AddSeatShip(ship, snapshot, dryRun, homeDepot, awayDepot, out failure);
            var lead = FleetRoute(ship.HomeBody, ship.HomeBiome, ship.AwayBody, ship.AwayBiome);
            var ab = GetRoute(ship.HomeBody, ship.HomeBiome, ship.AwayBody, ship.AwayBiome) as Route;
            var ba = GetRoute(ship.AwayBody, ship.AwayBiome, ship.HomeBody, ship.HomeBiome) as Route;
            bool newAb = ab == null, newBa = ba == null, newFleet = lead == null;
            if (newAb)
                ab = new Route(ship.HomeBody, ship.HomeBiome, ship.AwayBody, ship.AwayBiome, this);
            if (newBa)
                ba = new Route(ship.AwayBody, ship.AwayBiome, ship.HomeBody, ship.HomeBiome, this);
            if (newFleet)
                lead = ab;
            void Change()
            {
                if (newAb)
                    Routes.Add(ab);
                if (newBa)
                    Routes.Add(ba);
                if (newFleet)
                    lead.Fleet = new RouteFleet();
                lead.Fleet.Ships.Add(ship);
                if (snapshot != null)
                    lead.Snapshots[ship.Id] = snapshot;
            }
            void Undo()
            {
                lead.Fleet?.Ships.Remove(ship);
                lead.Snapshots.Remove(ship.Id);
                if (newFleet)
                    lead.Fleet = null;
                if (newBa)
                    Routes.Remove(ba);
                if (newAb)
                    Routes.Remove(ab);
            }
            bool ok = TryChangeFleets(Change, Undo, dryRun, $"ship «{ship.Name}» into {ship.Home} <-> {ship.Away}", out failure);
            if (ok && !dryRun)
                Debug.Log($"[Homestead] routes: ship «{ship.Name}» ({ship.Id}, vessel {ship.VesselId}) joins the fleet {ship.Home} <-> " +
                          $"{ship.Away} ({lead.Fleet.Ships.Count} ships, intensity {lead.Fleet.Share:P0}); routes " +
                          $"{(newAb ? "opened" : "kept")} -> and {(newBa ? "opened" : "kept")} <-; depots {homeDepot.Body}:{homeDepot.Biome}, " +
                          $"{awayDepot.Body}:{awayDepot.Biome}");
            return ok;
        }

        /// <summary>A passenger ship into the passenger fleet of its pair (<see cref="AddShip"/>): the pair's passenger route opens
        /// with it (one route, no cargo either way).</summary>
        private bool AddSeatShip(FleetShip ship, ConfigNode snapshot, bool dryRun, IDepot homeDepot, IDepot awayDepot, out string failure)
        {
            var lead = SeatRoute(ship.HomeBody, ship.HomeBiome, ship.AwayBody, ship.AwayBiome);
            bool newRoute = lead == null;
            if (newRoute)
                lead = new Route(ship.HomeBody, ship.HomeBiome, ship.AwayBody, ship.AwayBiome, this) { Seats = true };
            void Change()
            {
                if (newRoute)
                {
                    _seatRoutes.Add(lead);
                    // П31: paid flights from 0 at the registration
                    lead.Fleet = new RouteFleet { PaidUT = Finance.FinanceScenario.Now() };
                }
                lead.Fleet.Ships.Add(ship);
                if (snapshot != null)
                    lead.Snapshots[ship.Id] = snapshot;
            }
            void Undo()
            {
                lead.Fleet?.Ships.Remove(ship);
                lead.Snapshots.Remove(ship.Id);
                if (newRoute)
                {
                    lead.Fleet = null;
                    _seatRoutes.Remove(lead);
                }
            }
            bool ok = TryChangeFleets(Change, Undo, dryRun, $"passenger ship «{ship.Name}» into {ship.Home} <-> {ship.Away}", out failure);
            if (ok && !dryRun)
                Debug.Log($"[Homestead] routes: passenger ship «{ship.Name}» ({ship.Id}, vessel {ship.VesselId}, {ship.Seats} seats) joins the " +
                          $"passenger fleet {ship.Home} <-> {ship.Away} ({lead.Fleet.Ships.Count} ships, intensity {lead.Fleet.Share:P0}); route " +
                          $"{(newRoute ? "opened" : "kept")}; depots {homeDepot?.Body}:{homeDepot?.Biome}, {awayDepot?.Body}:{awayDepot?.Biome}");
            return ok;
        }

        /// <summary>
        /// The intensity of the fleet that <paramref name="lead"/> keeps (8.5): 0 … 1 of one flight a cycle of every ship. More —
        /// if the depots have it; less — if the cargo of both routes fits. Otherwise nothing changes, <paramref name="failure"/> says why.
        /// </summary>
        public bool SetShare(Route lead, double share, out string failure)
        {
            failure = null;
            if (lead?.Fleet == null)
            {
                failure = "no fleet";
                return false;
            }
            if (double.IsNaN(share))
                share = 0;
            share = Math.Max(0, Math.Min(FleetMath.MaxShare, share));
            double old = lead.Fleet.Share;
            if (Math.Abs(share - old) < 1e-12)
                return true;
            bool ok = TryChangeFleets(() => lead.Fleet.Share = share, () => lead.Fleet.Share = old, false,
                $"intensity of {lead.OriginBody}:{lead.OriginBiome} <-> {lead.DestinationBody}:{lead.DestinationBiome} {old:P1} -> {share:P1}",
                out failure);
            if (ok)
                Debug.Log($"[Homestead] routes: intensity of {lead.OriginBody}:{lead.OriginBiome} <-> {lead.DestinationBody}:" +
                          $"{lead.DestinationBiome}: {old:P1} -> {share:P1}, capacity {FleetMath.CapacityKg(lead.Fleet)} kg a day each way");
            return ok;
        }

        /// <summary>The route that keeps the ship (its fleet), or null.</summary>
        public Route LeadOf(FleetShip ship) => FleetRoutes().FirstOrDefault(r => r.Fleet.Ships.Contains(ship));

        /// <summary>The ship of a fleet by its id, or null.</summary>
        public FleetShip ShipById(string id) => FleetShips().FirstOrDefault(s => s.Id == id);

        /// <summary>
        /// Takes the ship out of its fleet (Б1, R5B-11): only if the rest of the fleet still carries the cargo of both routes at
        /// the fleet's intensity; the depots release what the ship took. The last ship takes the fleet with it, and the pair's
        /// routes that are left with nothing (no old capacity, no cargo) go too. <paramref name="snapshot"/> — the ship's vessel
        /// to bring back. <paramref name="dryRun"/>: only check.
        /// </summary>
        public bool RemoveShip(FleetShip ship, bool dryRun, out ConfigNode snapshot, out string failure)
        {
            snapshot = null;
            var lead = ship == null ? null : LeadOf(ship);
            if (ship != null && ship.Disposable)
            {
                failure = "a one-way ship: RemoveOneWayShip";
                return false;
            }
            if (lead == null || !lead.Snapshots.TryGetValue(ship.Id, out snapshot))
            {
                failure = "no such ship in a fleet";
                return false;
            }
            var fleet = lead.Fleet;
            int index = fleet.Ships.IndexOf(ship);
            var kept = snapshot;
            bool last = fleet.Ships.Count == 1;
            void Change()
            {
                fleet.Ships.Remove(ship);
                lead.Snapshots.Remove(ship.Id);
                if (last)
                    lead.Fleet = null;
            }
            void Undo()
            {
                lead.Fleet = fleet;
                if (!fleet.Ships.Contains(ship))
                    fleet.Ships.Insert(Math.Min(index, fleet.Ships.Count), ship);
                lead.Snapshots[ship.Id] = kept;
            }
            bool ok = TryChangeFleets(Change, Undo, dryRun, $"ship «{ship.Name}» out of {ship.Home} <-> {ship.Away}", out failure);
            if (ok && !dryRun)
            {
                Debug.Log($"[Homestead] routes: ship «{ship.Name}» ({ship.Id}) leaves the fleet {ship.Home} <-> {ship.Away}" +
                          (last ? ", the fleet is gone" : $", {fleet.Ships.Count} ships left"));
                if (last)
                    DropEmptyRoutes(lead);
            }
            return ok;
        }

        /// <summary>The route and its reverse, when they have nothing left: no fleet, no ships kept unread, no old capacity, no cargo.</summary>
        private void DropEmptyRoutes(Route lead)
        {
            if (lead.Seats)
            {
                // a passenger route is its fleet: with the last ship it goes
                if (lead.Fleet == null && !lead.HasUnreadShips && _seatRoutes.Remove(lead))
                {
                    lead.Closed = true;
                    Debug.Log($"[Homestead] routes: passenger route {lead.OriginBody}:{lead.OriginBiome} <-> {lead.DestinationBody}:" +
                              $"{lead.DestinationBiome} closed: no ships left");
                }
                return;
            }
            foreach (var r in new[] { lead, GetRoute(lead.DestinationBody, lead.DestinationBiome, lead.OriginBody, lead.OriginBiome) as Route })
            {
                if (r == null || r.Fleet != null || r.HasUnreadShips || r.LegacyPayload > 0 || r.GetResources().Count > 0 || FedByOneWay(r))
                    continue;
                Routes.Remove(r);
                r.Closed = true;
                Debug.Log($"[Homestead] routes: route {r.OriginBody}:{r.OriginBiome} -> {r.DestinationBody}:{r.DestinationBiome} closed: nothing left on it");
                RouteClosed?.Invoke(r);
            }
        }

        /// <summary>The routes A -> B and B -> A removed with their old capacity (8.9, Б7): only with no cargo either way, no ship
        /// left in a fleet (the caller — Routes.Fleets.Cancel — takes every ship out and brings its vessel back first) and no ship
        /// kept unread (it would be lost with the route). Null — removed (or nothing to remove), else why not.</summary>
        public string CancelCargo(string aBody, string aBiome, string bBody, string bBiome)
        {
            var ab = GetRoute(aBody, aBiome, bBody, bBiome) as Route;
            var ba = GetRoute(bBody, bBiome, aBody, aBiome) as Route;
            foreach (var r in new[] { ab, ba })
                if (r != null && r.GetResources().Count > 0)
                    return RouteFleets.CargoBlocksCancel(r);
            if (ab?.HasUnreadShips == true || ba?.HasUnreadShips == true)
                return KSP.Localization.Localizer.Format("#LOC_Homestead_ROUTE_FLEET_UNREAD");
            if (FleetRoute(aBody, aBiome, bBody, bBiome) != null)
                return KSP.Localization.Localizer.Format("#LOC_Homestead_ROUTE_FLEET_SHIPS_LEFT");
            foreach (var r in new[] { ab, ba })
            {
                if (r == null || FedByOneWay(r))   // a one-way fleet carries on it: the route stays
                    continue;
                Routes.Remove(r);
                r.Closed = true;
                Debug.Log($"[Homestead] routes: route {r.OriginBody}:{r.OriginBiome} -> {r.DestinationBody}:{r.DestinationBiome} cancelled " +
                          $"(old capacity {r.LegacyPayload} kg)");
                RouteClosed?.Invoke(r);
            }
            return null;
        }

        /// <summary>What all fleets need now (FleetMath.Reserves with the model's steps).</summary>
        private Dictionary<string, Dictionary<string, int>> FleetNeeds(ICollection<string> unpaid = null) =>
            FleetMath.Reserves(FleetRoutes().Select(r => r.Fleet), RouteFleets.StepKg, unpaid);

        /// <summary>
        /// Makes a change of the fleets (<paramref name="change"/>) and keeps it if the cargo of every route whose capacity fell
        /// still fits and the depots reserve what this change adds to the needs of all fleets (needs after − needs before: an
        /// old mismatch of the record — a step of the model changed, a ship not read — is not charged to this change, see
        /// <see cref="LoadFleetReserves"/>); otherwise <paramref name="undo"/>es it. <paramref name="dryRun"/>: undo in any case,
        /// only the answer counts — checked by the same rule the depots apply.
        /// </summary>
        private bool TryChangeFleets(Action change, Action undo, bool dryRun, string what, out string failure)
        {
            failure = null;
            // В1: the launch fees run at the old numbers up to this moment (a refused change books them too — they ran). The
            // game's time, not the Planetarium's: in the editor after «Revert to VAB» that one shows the flight's future.
            if (!dryRun)
            {
                try
                {
                    BookFleetFees(Finance.FinanceScenario.Now(), true);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] routes: {what}: booking the launch fees failed, the change goes on: {e}");
                }
                // П31: the paid flights accrued at the old numbers up to this moment (a new passenger fleet starts at 0 from here)
                AccrueSeatFlights(Finance.FinanceScenario.Now());
            }
            var before = Routes.OfType<Route>().ToDictionary(r => r, r => r.Payload);
            var needsBefore = FleetNeeds();
            double reserveBefore = OneWayReserve();
            bool changed = false;
            try
            {
                // ПК10, ПК13: how far each route's parcels are from holding now — the change must not make it worse (a route that
                // does not hold already, its flows grown since, is kept from getting worse too)
                Dictionary<Route, double[]> parcelsBefore = null;
                if (ParcelsState != null && ParcelsWorse != null)
                {
                    parcelsBefore = new Dictionary<Route, double[]>();
                    foreach (var r in Routes.OfType<Route>())
                    {
                        if (Cancelling.Contains(r))
                            continue;   // its parcels go back once its ships are out
                        var d = ParcelsState(r);
                        if (d != null)
                            parcelsBefore[r] = d;
                    }
                }
                double feesBefore = FleetFeesPerDay();
                change();
                changed = true;
                RefreshFleetPayloads();
                foreach (var r in Routes.OfType<Route>())
                {
                    if (before.TryGetValue(r, out int was) && r.Payload < was && r.CargoKg > r.Payload + 1e-6)
                    {
                        failure = RouteFleets.CargoDoesNotFit(r);
                        break;
                    }
                }
                if (failure == null && parcelsBefore != null)
                {
                    // every direction it makes worse, at once (both ways of a pair may)
                    var broken = parcelsBefore.Select(kv => ParcelsWorse(kv.Key, kv.Value)).Where(x => x != null).ToList();
                    if (broken.Count > 0)
                        failure = string.Join(" ", broken.ToArray());
                }
                // В3, В4: more launch fees a month are a new money obligation of the colonies (a ship joins a flying fleet, the
                // intensity rises); the finance module counts the obligations with this change already in them
                if (failure == null)
                    failure = RouteFleets.ObligationRefusal(FleetFeesPerDay() - feesBefore);
                // СЕР21: a one-way fleet's reserve grows only into the ship department's free paid output
                if (failure == null)
                    failure = ReserveRefusal(reserveBefore);
                Dictionary<string, Dictionary<string, int>> diff = null;
                if (failure == null)
                {
                    var unpaid = new List<string>();
                    diff = FleetMath.Diff(needsBefore, FleetNeeds(unpaid));
                    if (unpaid.Count > 0)
                        Debug.Log($"[Homestead] routes: {what}: not reserved, the model has no step for {string.Join(", ", unpaid)}");
                    if (dryRun)
                        failure = CanReserve(diff);
                    else
                        Reserve(diff, out failure);
                }
                if (failure != null || dryRun)
                {
                    undo();
                    changed = false;
                    RefreshFleetPayloads();
                    if (failure != null)
                        Debug.Log($"[Homestead] routes: {what}{(dryRun ? " (check)" : "")}: refused — {failure}");
                    return failure == null;
                }
                _fleetReserves = FleetMath.Plus(_fleetReserves, diff);
                Debug.Log($"[Homestead] routes: {what}: depots reserve {Describe(diff)} more, now {Describe(_fleetReserves)}");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: {what} failed{(changed ? ", undone" : "")}: {e}");
                if (changed)
                {
                    try
                    {
                        undo();
                        RefreshFleetPayloads();
                    }
                    catch (Exception e2)
                    {
                        Debug.LogError($"[Homestead] routes: undoing {what} failed too, the fleets may be wrong until the game is loaded again: {e2}");
                    }
                }
                failure = e.Message;
                return false;
            }
        }

        private IDepot DepotByKey(string key) => Depots.FirstOrDefault(d => FleetMath.Key(d.Body, d.Biome) == key);

        /// <summary>Null — every depot would take <paramref name="diff"/>; otherwise what is missing. The same rule as
        /// Depot.NegotiateConsumer, entry by entry: no stream of the resource — missing (a release too), less available than asked
        /// — missing the rest.</summary>
        private string CanReserve(Dictionary<string, Dictionary<string, int>> diff)
        {
            foreach (var p in diff.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var depot = DepotByKey(p.Key);
                if (depot == null)
                    return RouteFleets.NoDepot(p.Key);
                var streams = new Dictionary<string, int>();
                foreach (var s in depot.GetResources())
                    streams[s.ResourceName] = s.Available;
                var missing = new Dictionary<string, int>();
                foreach (var r in p.Value)
                {
                    if (!streams.TryGetValue(r.Key, out int available))
                        missing[r.Key] = r.Value;
                    else if (available < r.Value)
                        missing[r.Key] = r.Value - available;
                }
                if (missing.Count > 0)
                    return RouteFleets.Missing(depot, missing);
            }
            return null;
        }

        /// <summary>Reserves (and releases) <paramref name="diff"/> depot by depot; one that cannot — the ones done are undone.</summary>
        private bool Reserve(Dictionary<string, Dictionary<string, int>> diff, out string failure)
        {
            failure = null;
            var done = new List<KeyValuePair<IDepot, Dictionary<string, int>>>();
            try
            {
                foreach (var p in diff.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    var depot = DepotByKey(p.Key);
                    if (depot == null)
                    {
                        failure = RouteFleets.NoDepot(p.Key);
                        break;
                    }
                    var result = depot.NegotiateConsumer(p.Value);
                    if (result is FailedNegotiationResult f)
                    {
                        failure = RouteFleets.Missing(depot, f.MissingResources);
                        break;
                    }
                    if (!(result is OkNegotiationResult))
                    {
                        failure = $"{depot.Body}:{depot.Biome}: {result?.GetType().Name ?? "no answer"}";
                        break;
                    }
                    done.Add(new KeyValuePair<IDepot, Dictionary<string, int>>(depot, p.Value));
                }
            }
            catch (Exception e)
            {
                failure = e.Message;
                Debug.LogError($"[Homestead] routes: reserving for the fleets failed, the depots done are released: {e}");
            }
            if (failure == null)
                return true;
            for (int i = done.Count - 1; i >= 0; i--)
            {
                try
                {
                    var back = done[i].Value.ToDictionary(r => r.Key, r => -r.Value);
                    if (!(done[i].Key.NegotiateConsumer(back) is OkNegotiationResult))
                        Debug.LogError($"[Homestead] routes: {done[i].Key.Body}:{done[i].Key.Biome}: undoing the reserve " +
                                       $"{Describe(done[i].Value)} refused — the depot keeps it");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] routes: {done[i].Key.Body}:{done[i].Key.Biome}: undoing the reserve " +
                                   $"{Describe(done[i].Value)} failed — the depot keeps it: {e}");
                }
            }
            return false;
        }

        private static string Describe(Dictionary<string, int> d) =>
            string.Join(", ", d.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key} {r.Value}"));

        private static string Describe(Dictionary<string, Dictionary<string, int>> d) =>
            d.Count == 0 ? "nothing" : string.Join("; ", d.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}: {Describe(p.Value)}"));

        private void SaveFleetReserves(ConfigNode node)
        {
            var reserves = node.AddNode(RESERVES_NODE_NAME);
            if (_fees.Save() is string feesUT)
                reserves.AddValue("feesUT", feesUT);
            foreach (var p in _fleetReserves.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var depot = reserves.AddNode("DEPOT");
                depot.AddValue("key", p.Key);
                foreach (var r in p.Value.OrderBy(r => r.Key, StringComparer.Ordinal))
                    depot.AddValue(r.Key, r.Value);
            }
        }

        /// <summary>The reserves of an older save went down to whole steps of MonoPropellant (HydrazineSave), what a fleet needs goes up to one: the missing steps are taken now, where a
        /// depot has them free — nothing takes them later, and the ships would fly for less than they burn. What is still missing — as <paramref name="missing"/> was.</summary>
        private Dictionary<string, Dictionary<string, int>> TopUpFuel(Dictionary<string, Dictionary<string, int>> missing)
        {
            foreach (var p in missing.OrderBy(p => p.Key, StringComparer.Ordinal).ToList())
            {
                if (!p.Value.TryGetValue(Homestead.Saves.Core.ReplacedResource.To, out int more) || more <= 0) continue;
                var one = new Dictionary<string, Dictionary<string, int>> { [p.Key] = new Dictionary<string, int> { [Homestead.Saves.Core.ReplacedResource.To] = more } };
                bool taken = Reserve(one, out string failure);
                if (taken) _fleetReserves = FleetMath.Plus(_fleetReserves, one);
                Debug.Log($"[Homestead] routes: the fleets' fuel turned over: {Describe(one)} more {(taken ? "reserved" : "NOT reserved — " + failure)}");
            }
            return FleetMath.Diff(_fleetReserves, FleetNeeds());
        }

        private void LoadFleetReserves(ConfigNode node)
        {
            _fleetReserves = new Dictionary<string, Dictionary<string, int>>();
            _fees.UT = double.NaN;
            _feesBehindWarned = _feesNoClockWarned = _feesNoFinanceWarned = _feesFailedWarned = false;
            var reserves = node.GetNode(RESERVES_NODE_NAME);
            if (reserves != null)
            {
                string fees = reserves.GetValue("feesUT");
                if (!_fees.Load(fees))
                    Debug.LogError($"[Homestead] routes: the launch fees' clock «{fees}» not read — it starts now, the fees since the last save are not charged");
                foreach (var depot in reserves.GetNodes("DEPOT"))
                {
                    string key = depot.GetValue("key");
                    if (string.IsNullOrEmpty(key))
                        continue;
                    var d = new Dictionary<string, int>();
                    foreach (ConfigNode.Value v in depot.values)
                    {
                        if (v.name == "key")
                            continue;
                        if (int.TryParse(v.value, out int steps))
                            d[v.name] = steps;
                        else
                            Debug.LogError($"[Homestead] routes: reserve {key} {v.name} = «{v.value}» not read, left out of the record: " +
                                           "the depot keeps what it reserved, the fleets' changes reserve and release only their own " +
                                           "difference");
                    }
                    if (d.Count > 0)
                        _fleetReserves[key] = d;
                }
            }
            RefreshFleetPayloads();
            // Fleets with no clock (saved by Homestead 0.8.56, or the clock not read): the fees run from the game's time now. A clock
            // ahead of the save's time (a hand-edited or copied save) would let the fleets fly free until the game caught up.
            double saveUT = HighLogic.CurrentGame?.flightState?.universalTime ?? 0;
            if (!(saveUT > 0))
                saveUT = Planetarium.GetUniversalTime();
            if (!_fees.Started && FleetRoutes().Any())
            {
                _fees.MoveTo(saveUT);
                Debug.Log($"[Homestead] routes: the fleets' launch fees start at UT {_fees.UT:F0} (no clock in the save)");
            }
            // a passenger fleet saved without its paid flights' clock (Homestead 0.8.63) starts accruing at the save's time
            foreach (var f in _seatRoutes.Select(r => r.Fleet).Where(f => f != null && double.IsNaN(f.PaidUT)))
                f.PaidUT = saveUT;
            if (_fees.AheadOf(saveUT) > 1)
            {
                Debug.LogError($"[Homestead] routes: the launch fees' clock UT {_fees.UT:F0} is ahead of the save's time UT {saveUT:F0} — " +
                               "set back to the save's time");
                _fees.UT = saveUT;
            }
            // The record against the fleets as read: a step of the model changed (Economy/Units.cfg), a resource lost its step, a
            // ship or a route not read. Only said — the depots keep what they reserved (a ship not read may come back with a fixed
            // version), and a change reserves only its own difference (TryChangeFleets).
            var mismatch = FleetMath.Diff(_fleetReserves, FleetNeeds());
            if (_turnedOver) mismatch = TopUpFuel(mismatch);
            if (mismatch.Count > 0)
                Debug.LogWarning($"[Homestead] routes: the depots reserve for the fleets not what the fleets need now (needed − reserved: " +
                                 $"{Describe(mismatch)}) — kept as reserved");
            // cargo above capacity: a fleet read with less (its intensity or ships not read) — the cargo keeps flowing, said here
            foreach (var r in Routes.OfType<Route>())
                if (r.CargoKg > r.Payload + 1e-6)
                    Debug.LogWarning($"[Homestead] routes: {r.OriginBody}:{r.OriginBiome} -> {r.DestinationBody}:{r.DestinationBiome}: " +
                                     $"cargo {r.CargoKg:F0} kg a day above its capacity {r.Payload} kg");
        }
    }
}
