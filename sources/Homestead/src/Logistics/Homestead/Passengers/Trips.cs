using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Passengers.Core;
using Homestead.Routes;
using Homestead.Routes.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// The flights of passenger routes (ECONOMY.md Б12; passenger_proposals_r4.txt П31, П34, П35, П40, П45, 2.2–2.4, 2.9; порция
    /// 5-4). «Пуск» of one leg sends guests of the departure node by a virtual flight: a paid flight of that way accrued (П31, the
    /// registry's AccrueSeatFlights) is spent; at most min(S, F of both terminals) kerbals; the departure node's Q holds them until
    /// they arrive; each takes a bed and life support at the arrival node from the departure (to the Space Center — the departure
    /// node keeps its booking until the arrival). The flight takes the leg of the sample, at least a day. On the way the kerbals
    /// stay «on assignment», Kerbalism does not count them (their kept health goes with them), their flight (FlightTracker, through
    /// CrewBook) restarts at the departure and the arrival (no bonus for a virtual flight). They arrive as guests of the arrival
    /// node — its 30 days of rest start then — or, at the Space Center, home in the Astronaut Complex (Kerbalism resets them).
    /// Flights are only in the save (PassengersScenario TRIP); a passenger who no longer holds is dropped at load with his booking
    /// (2.9) — unless the node holding it did not load (kept for a fixed save, as a guest's).
    /// Порция 5-4б: from the Space Center fly the free crew kerbals of the Astronaut Complex the player picks (П18, П36, П46);
    /// a leg with a launch window leaves only in it (П35, LaunchWindow: the arc of phases the ship's Δv covers); a flight from or
    /// to Kerbin's surface checks each passenger's personal inventory by KerbinNuclearBan (П37, Ships.NuclearCargo).
    /// </summary>
    public static class Trips
    {
        static double DaySeconds => Fleets.DaySeconds;

        static string Node(string body, string biome) => $"{body}:{biome}";

        internal static bool IsSpaceCenter(string body, string biome) => body == FlightGlobals.GetHomeBodyName() && biome == "KSC";

        /// <summary>A node on Kerbin's ground (the Space Center too): П37 checks the passengers' inventories on flights from and to it.</summary>
        internal static bool OnKerbin(string body, string biome) => body == FlightGlobals.GetHomeBodyName() && biome != SeatRules.OrbitBiome;

        /// <summary>
        /// Who may fly from the Space Center (П18, П36, П46 for one leg): crew kerbals (not tourists) of the Astronaut Complex
        /// standing Available and not on assignment — not inactive (a teacher, a route's crew, a guest elsewhere), not a guest or a
        /// passenger in flight — by name.
        /// </summary>
        public static List<ProtoCrewMember> AtSpaceCenter()
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null)
                return new List<ProtoCrewMember>();
            return roster.Kerbals().Where(k => k != null && k.type == ProtoCrewMember.KerbalType.Crew
                                                && k.rosterStatus == ProtoCrewMember.RosterStatus.Available && !k.inactive
                                                && Passengers.Guests.Of(k.name) == null && Of(k.name) == null)
                .OrderBy(k => k.displayName).ToList();
        }

        /// <summary>Who waits for a flight at the node, to pick by name (the windows; <see cref="Prepare(Route, string, string, IList{string})"/>
        /// takes the same): at the Space Center — <see cref="AtSpaceCenter"/>, elsewhere — the node's guests who can fly, in the
        /// order they came; not those with tickets (they wait for their tickets' flights, порция 5-6).</summary>
        public static List<ProtoCrewMember> Waiting(string body, string biome)
        {
            if (IsSpaceCenter(body, biome))
                return AtSpaceCenter();
            return Passengers.Guests.At(body, biome).Where(g => Free(g) && !Tickets.Holds(g.Name)).OrderBy(g => g.SinceUT)
                .Select(g => Kerbal(g.Name)).Where(k => k != null).ToList();
        }

        public static IReadOnlyList<Trip> All => PassengersScenario.Instance?.TripList ?? new List<Trip>();

        /// <summary>The flight a kerbal is on, or null.</summary>
        public static Trip Of(string name) => All.FirstOrDefault(t => t.Kerbals.Contains(name));

        /// <summary>Flights between the two nodes, either way.</summary>
        public static List<Trip> Between(string aBody, string aBiome, string bBody, string bBiome) =>
            All.Where(t => (t.From(aBody, aBiome) && t.ToBody == bBody && t.ToBiome == bBiome)
                           || (t.From(bBody, bBiome) && t.ToBody == aBody && t.ToBiome == aBiome)).ToList();

        static ProtoCrewMember Kerbal(string name)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            return roster == null || string.IsNullOrEmpty(name) ? null : roster[name];
        }

        /// <summary>A guest who can fly: still a crew kerbal standing Available (not seated in a vessel by another way since he came).</summary>
        internal static bool Free(Guest g)
        {
            var k = Kerbal(g.Name);
            return k != null && k.type == ProtoCrewMember.KerbalType.Crew && k.rosterStatus == ProtoCrewMember.RosterStatus.Available;
        }

        /// <summary>The registry of depots, loaded; null — not (nothing is booked or released then).</summary>
        static ScenarioPersister LoadedRegistry()
        {
            var reg = Fleets.Registry;
            return reg != null && reg.IsLoaded ? reg : null;
        }

        // ------------------------------------------------------------ «Пуск» (П34)

        /// <summary>
        /// The ship of the fleet that flies a flight: of those whose leg from this end is open now (no window, or in it: П35) the
        /// most seats, then the shortest leg; none open — the one whose window opens first (<paramref name="open"/> false; its
        /// <paramref name="opens"/> and <paramref name="closes"/>, UT; NaN — not found).
        /// </summary>
        static FleetShip Flier(RouteFleet fleet, string fromBody, string fromBiome, double now, out bool open, out double opens, out double closes)
        {
            var states = fleet.Ships.Select(s =>
            {
                bool windowed = WindowOf(s, fromBody, fromBiome, now, out double o, out double c);
                return new { Ship = s, Open = !windowed || (o <= now && now < c), Opens = windowed ? o : now, Closes = windowed ? c : double.PositiveInfinity };
            }).ToList();
            var best = states.Where(x => x.Open).OrderByDescending(x => x.Ship.Seats).ThenBy(x => LegDays(x.Ship, fromBody, fromBiome)).FirstOrDefault()
                       ?? states.OrderBy(x => double.IsNaN(x.Opens) ? double.MaxValue : x.Opens).ThenByDescending(x => x.Ship.Seats).FirstOrDefault();
            open = best?.Open ?? false;
            opens = best?.Opens ?? double.NaN;
            closes = best?.Closes ?? double.NaN;
            return best?.Ship;
        }

        // ------------------------------------------------------------ the launch window (П35)

        sealed class WindowState
        {
            public double At, Opens, Closes;
            public bool Found;
        }

        /// <summary>The windows worked out, by ship and leg: valid from when worked out until that opening closes (the bodies are
        /// on rails, the same times come again); one not found — for a step of the search.</summary>
        static readonly Dictionary<string, WindowState> _windows = new Dictionary<string, WindowState>();

        static readonly HashSet<string> _windowFailed = new HashSet<string>();

        /// <summary>
        /// П35: the ship's leg from <paramref name="fromBody"/>:<paramref name="fromBiome"/> waits for a launch window (true), and
        /// when it is next open from <paramref name="now"/>: <paramref name="opens"/> (≤ now — open now) and <paramref name="closes"/>
        /// (+∞ — every day), UT; NaN both — not found (no such bodies, the search failed: logged once). The window is the arc of
        /// phases of its two bodies around the sample's own phase at the start of that leg (FleetShip.ArcBehind / ArcAhead).
        /// False — a leg without a window (no window pair, «без окон»): it leaves any day.
        /// </summary>
        public static bool WindowOf(FleetShip s, string fromBody, string fromBiome, double now, out double opens, out double closes)
        {
            opens = closes = double.NaN;
            if (s == null || s.NoWindow || string.IsNullOrEmpty(s.WindowA) || string.IsNullOrEmpty(s.WindowB) || !(s.SynodicDays > 0))
                return false;
            bool outbound = s.HomeBody == fromBody && s.HomeBiome == fromBiome;
            int leg = outbound ? 0 : 1;
            string key = s.Id + (outbound ? ">" : "<");
            double periodS = s.SynodicDays * DaySeconds;
            if (_windows.TryGetValue(key, out var st) && st.At <= now
                && (st.Found ? now < st.Closes : now - st.At < periodS / LaunchWindow.StepsAPeriod))
            {
                opens = st.Opens;
                closes = st.Closes;
                return true;
            }
            st = new WindowState { At = now, Opens = double.NaN, Closes = double.NaN };
            try
            {
                var a = FlightGlobals.GetBodyByName(outbound ? s.WindowA : s.WindowB);
                var b = FlightGlobals.GetBodyByName(outbound ? s.WindowB : s.WindowA);
                if (a?.orbit == null || b?.orbit == null)
                    throw new InvalidOperationException($"no bodies {s.WindowA} and {s.WindowB} with orbits");
                double t0 = outbound ? s.StartUT : s.ArriveUT;
                double sample = Homestead_TransporterModule.PhaseAt(a, b, t0);
                LaunchWindow.Arc(s.ArcBehind[leg], s.ArcAhead[leg], out double behind, out double ahead);
                st.Found = LaunchWindow.Next(ut => Homestead_TransporterModule.PhaseAt(a, b, ut), now, periodS, sample, behind, ahead,
                    out st.Opens, out st.Closes);
                if (!st.Found && _windowFailed.Add(key))
                    Debug.LogError($"[Homestead] passengers: the window of «{s.Name}» from {Node(fromBody, fromBiome)} ({s.WindowA}–{s.WindowB}, " +
                                   $"every {s.SynodicDays:F2} d) not found in one and a half periods — its flights wait");
            }
            catch (Exception e)
            {
                st.Found = false;
                st.Opens = st.Closes = double.NaN;
                if (_windowFailed.Add(key))
                    Debug.LogError($"[Homestead] passengers: the window of «{s.Name}» from {Node(fromBody, fromBiome)} not worked out — its flights wait: {e}");
            }
            _windows[key] = st;
            opens = st.Opens;
            closes = st.Closes;
            return true;
        }

        /// <summary>For the routes window: the window of a flight from this end now (the ship that would fly it): «open for N
        /// more days» or «opens in N days for M days»; null — no window on this leg.</summary>
        public static string WindowNote(Route lead, string fromBody, string fromBiome)
        {
            var fleet = lead?.Fleet;
            if (fleet == null || fleet.Ships.Count == 0)
                return null;
            double now = FinanceScenario.Now();
            var ship = Flier(fleet, fromBody, fromBiome, now, out bool open, out double opens, out double closes);
            if (!WindowOf(ship, fromBody, fromBiome, now, out _, out _))
                return null;
            if (double.IsNaN(opens))
                return Localizer.Format("#LOC_Homestead_PAX_WINDOW_UNKNOWN");
            if (open)
                return double.IsInfinity(closes) ? Localizer.Format("#LOC_Homestead_PAX_WINDOW_ALWAYS")
                    : Localizer.Format("#LOC_Homestead_PAX_WINDOW_OPEN", Days((closes - now) / DaySeconds));
            return Localizer.Format("#LOC_Homestead_PAX_WINDOW_OPENS", Days((opens - now) / DaySeconds),
                double.IsInfinity(closes) ? "∞" : Days((closes - opens) / DaySeconds));
        }

        // ------------------------------------------------------------ for the tickets' schedule (порция 5-6)

        /// <summary>П35 for a ticket's slot: the earliest moment from <paramref name="t"/> a flight of the fleet can leave the node —
        /// <paramref name="t"/> itself if some ship's leg has no window or is in it then; +∞ — no window of any ship found.</summary>
        internal static double NextOpen(RouteFleet fleet, string fromBody, string fromBiome, double t)
        {
            double best = double.PositiveInfinity;
            foreach (var s in fleet?.Ships ?? new List<FleetShip>())
            {
                if (!WindowOf(s, fromBody, fromBiome, t, out double o, out double c))
                    return t;
                if (double.IsNaN(o))
                    continue;
                if (o <= t && t < c)
                    return t;
                best = Math.Min(best, Math.Max(o, t));
            }
            return best;
        }

        /// <summary>The ship that would fly a flight leaving the node at <paramref name="t"/> (as «Пуск» picks it then), or null.</summary>
        internal static FleetShip FlierAt(RouteFleet fleet, string fromBody, string fromBiome, double t) =>
            fleet == null || fleet.Ships.Count == 0 ? null : Flier(fleet, fromBody, fromBiome, t, out _, out _, out _);

        /// <summary>The days of a flight of <paramref name="ship"/> leaving the node (its sample's leg, at least a day).</summary>
        internal static double TripDaysOf(FleetShip ship, string fromBody, string fromBiome) =>
            ship == null ? TripRules.MinTripDays : TripRules.TripDays(LegDays(ship, fromBody, fromBiome));

        /// <summary>The ship's sample leg leaving <paramref name="fromBody"/>:<paramref name="fromBiome"/>, days: from its home — A -> B,
        /// else B -> A.</summary>
        static double LegDays(FleetShip s, string fromBody, string fromBiome)
        {
            bool fromHome = s.HomeBody == fromBody && s.HomeBiome == fromBiome;
            double span = fromHome ? s.ArriveUT - s.StartUT : s.EndUT - s.ArriveUT;
            return span / DaySeconds;
        }

        /// <summary>A flight leaving the node now, as planned: its guests (in the order they came), the other end, its way in the
        /// fleet's paid flights, the ship, the limits — or why not (<see cref="Refusal"/>, null — it can go).</summary>
        public sealed class Plan
        {
            public Route Lead;
            public string FromBody, FromBiome, ToBody, ToBiome;
            /// <summary>0 — from the lead's origin, 1 — back (RouteFleet.Paid).</summary>
            public int Way;
            public readonly List<Guest> Guests = new List<Guest>();
            public FleetShip Ship;
            public int Max, FFrom, FTo, QFrom, InFlight;
            public double Days;
            public string Refusal;
            /// <summary>The kind of <see cref="Refusal"/> (None — it can go): a ticket's departure acts on it (порция 5-6).</summary>
            public TripRefusal Code;
            /// <summary>The kerbals fly on tickets (порция 5-6): the beds at the arrival are the tickets' already, the flights the
            /// tickets planned are theirs to take.</summary>
            public bool Ticketed;
            /// <summary>When it leaves, UT: now — or, for a ticket's departure caught up after a warp, its slot (П47).</summary>
            public double At;
            /// <summary>The refusal is the launch window's (П35): it says the window itself.</summary>
            public bool WindowClosed;
            /// <summary>From the Space Center: the kerbals are of the Astronaut Complex, not guests (no booking to release).</summary>
            public bool FromHome;
            /// <summary>From the Space Center with no names: who flies is the player's to pick — the plan only says whether a flight
            /// can go (its <see cref="Guests"/> are the first free ones, for the limits); <see cref="Launch"/> refuses it.</summary>
            public bool PickNeeded;
            /// <summary>Free kerbals of the Astronaut Complex now (from the Space Center).</summary>
            public int Free;
            /// <summary>Guests passed over in the queue (no names given): what they carry may not go this way (П37).</summary>
            public readonly List<string> Skipped = new List<string>();
        }

        /// <summary>
        /// «Пуск» from <paramref name="fromBody"/>:<paramref name="fromBiome"/> by the passenger route <paramref name="lead"/>:
        /// <paramref name="names"/> — these guests of the node (null — the guests waiting there, first come first, as many as a
        /// flight takes); from the Space Center — these free kerbals of the Astronaut Complex (null — the plan only says whether a
        /// flight can go: <see cref="Plan.PickNeeded"/>). Accrues the paid flights to now (that changes nothing else).
        /// <see cref="Plan.Refusal"/> — why not; the first that applies: the route, the kerbals, intensity, paid flights, the limits
        /// of the ship and the terminals, the launch window (П35), the inventories (П37).
        /// </summary>
        public static Plan Prepare(Route lead, string fromBody, string fromBiome, IList<string> names) =>
            Prepare(lead, fromBody, fromBiome, names, false, double.NaN);

        /// <summary>
        /// As <see cref="Prepare(Route, string, string, IList{string})"/>; <paramref name="ticketed"/> — the departure of the
        /// tickets of <paramref name="names"/> (порция 5-6, П47): they wait there on their tickets (at the Space Center «не на
        /// службе», П49), the beds at the arrival are held already, the flights the tickets planned are theirs; it leaves at
        /// <paramref name="at"/> (its slot: a departure caught up after a warp leaves when it would have). Not ticketed: the
        /// kerbals with tickets are not among those waiting, and a paid flight the tickets need is not taken (<see cref="TripRefusal.Tickets"/>).
        /// </summary>
        internal static Plan Prepare(Route lead, string fromBody, string fromBiome, IList<string> names, bool ticketed, double at)
        {
            var p = new Plan { Lead = lead, FromBody = fromBody, FromBiome = fromBiome, Ticketed = ticketed, Code = TripRefusal.NoRoute };
            if (!PassengersScenario.IsLoaded)
            {
                p.Refusal = Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
                return p;
            }
            var reg = LoadedRegistry();
            var fleet = lead?.Fleet;
            if (reg == null || fleet == null || !lead.Seats || fleet.Ships.Count == 0)
            {
                p.Refusal = Localizer.Format("#LOC_Homestead_PAX_TRIP_NO_ROUTE");
                return p;
            }
            if (lead.OriginBody == fromBody && lead.OriginBiome == fromBiome)
            {
                p.ToBody = lead.DestinationBody;
                p.ToBiome = lead.DestinationBiome;
                p.Way = 0;
            }
            else if (lead.DestinationBody == fromBody && lead.DestinationBiome == fromBiome)
            {
                p.ToBody = lead.OriginBody;
                p.ToBiome = lead.OriginBiome;
                p.Way = 1;
            }
            else
            {
                p.Refusal = Localizer.Format("#LOC_Homestead_PAX_TRIP_NO_ROUTE");
                return p;
            }
            double now = FinanceScenario.Now();
            p.At = ticketed && !double.IsNaN(at) && at <= now ? at : now;
            p.Ship = Flier(fleet, fromBody, fromBiome, p.At, out bool windowOpen, out double opens, out double closes);
            p.FromHome = IsSpaceCenter(fromBody, fromBiome);
            PassengersScenario.Totals(fromBody, fromBiome, out p.FFrom, out p.QFrom);
            PassengersScenario.Totals(p.ToBody, p.ToBiome, out p.FTo, out _);
            p.Max = TripRules.MaxAFlight(p.Ship.Seats, p.FFrom, p.FTo);
            p.InFlight = TripRules.InFlightFrom(All, fromBody, fromBiome);
            p.Days = TripRules.TripDays(LegDays(p.Ship, fromBody, fromBiome));
            // who waits: the guests of the node (a guest seated in a vessel by another way since he came is not waiting — the
            // check at load drops his record); at the Space Center — the free kerbals of the Astronaut Complex (П18), as guests
            // that hold no booking. Those with tickets wait for their tickets' flights (порция 5-6): only those flights take them
            List<Guest> waiting;
            if (ticketed)
                waiting = (names ?? new List<string>()).Where(n => Tickets.WaitsAt(n, fromBody, fromBiome))
                    .Select(n => p.FromHome ? new Guest { Name = n, Body = fromBody, Biome = fromBiome, SinceUT = now, RestSinceUT = now }
                        : Passengers.Guests.Of(n)).Where(g => g != null).ToList();
            else
                waiting = p.FromHome
                    ? AtSpaceCenter().Select(k => new Guest { Name = k.name, Body = fromBody, Biome = fromBiome, SinceUT = now, RestSinceUT = now }).ToList()
                    : Passengers.Guests.At(fromBody, fromBiome).Where(g => Free(g) && !Tickets.Holds(g.Name)).OrderBy(g => g.SinceUT).ToList();
            p.Free = p.FromHome ? waiting.Count : 0;
            bool leaving = OnKerbin(fromBody, fromBiome), landing = OnKerbin(p.ToBody, p.ToBiome);
            if (names == null)
            {
                p.PickNeeded = p.FromHome;
                // П37 in the queue: a guest whose inventory may not go this way is passed over, not holding up the others (the
                // choice by name comes with порция 5-5); everyone passed over — the first one's reason. At the Space Center the
                // player picks, and only those picked are checked.
                if (!p.FromHome && (leaving || landing))
                {
                    string first = null;
                    foreach (var g in waiting.ToList())
                    {
                        string why = InventoryRefusal(g.Name, leaving, landing);
                        if (why == null)
                            continue;
                        waiting.Remove(g);
                        p.Skipped.Add(Kerbal(g.Name)?.displayName ?? g.Name);
                        first = first ?? why;
                    }
                    if (waiting.Count == 0 && first != null)
                    {
                        p.Refusal = first;
                        p.Code = TripRefusal.Inventory;
                        return p;
                    }
                }
                // as many as a flight takes and Q has room for; none taken (F 0, Q full) — one, so the check names the limit
                if (waiting.Count > 0)
                    p.Guests.AddRange(waiting.Take(Math.Max(1, Math.Min(p.Max, p.QFrom - p.InFlight))));
            }
            else
                foreach (var n in names)
                {
                    var g = waiting.FirstOrDefault(x => x.Name == n);
                    if (g == null)
                    {
                        p.Code = TripRefusal.NotWaiting;
                        p.Refusal = !ticketed && Tickets.Holds(n) ? Localizer.Format("#LOC_Homestead_PAX_TRIP_HAS_TICKET", Kerbal(n)?.displayName ?? n)
                            : p.FromHome
                            ? Localizer.Format("#LOC_Homestead_PAX_TRIP_NOT_FREE", Kerbal(n)?.displayName ?? n)
                            : Localizer.Format("#LOC_Homestead_PAX_TRIP_NOT_GUEST", Kerbal(n)?.displayName ?? n, Node(fromBody, fromBiome));
                        return p;
                    }
                    if (!p.Guests.Contains(g))
                        p.Guests.Add(g);
                }
            // a ticket's departure caught up after a warp finds what accrued up to its slot (never set back: Tickets.Tick)
            if (ticketed)
                reg.AccrueSeatFlightsUpTo(p.At);
            else
                reg.AccrueSeatFlights(now);
            double perDay = FleetMath.FlightsPerDay(fleet), paid = fleet.Paid[p.Way];
            p.Code = TripRules.Check(p.Guests.Count, p.Ship.Seats, p.FFrom, p.FTo, p.QFrom, p.InFlight, paid, perDay);
            switch (p.Code)
            {
                case TripRefusal.NoKerbals:
                    p.Refusal = p.FromHome ? Localizer.Format("#LOC_Homestead_PAX_TRIP_NOBODY_KSC")
                        : Localizer.Format("#LOC_Homestead_PAX_TRIP_NOBODY", Node(fromBody, fromBiome));
                    return p;
                case TripRefusal.NoIntensity:
                    p.Refusal = Localizer.Format("#LOC_Homestead_PAX_TRIP_NO_INTENSITY");
                    return p;
                case TripRefusal.NotPaid:
                    p.Refusal = Localizer.Format("#LOC_Homestead_PAX_TRIP_NOT_PAID", Days(TripRules.DaysToNext(paid, perDay)));
                    return p;
                case TripRefusal.TooMany:
                    p.Refusal = Localizer.Format("#LOC_Homestead_PAX_TRIP_TOO_MANY", p.Max, p.Ship.Seats, p.FFrom, p.FTo);
                    return p;
                case TripRefusal.QFull:
                    var first = TripRules.FirstArrivalFrom(All, fromBody, fromBiome);
                    p.Refusal = Localizer.Format("#LOC_Homestead_PAX_TRIP_Q_FULL", Node(fromBody, fromBiome), p.QFrom, p.InFlight,
                        first == null ? "?" : Days((first.Value - now) / DaySeconds));
                    return p;
            }
            // П35: a leg with a window leaves only in it
            if (!windowOpen)
            {
                p.WindowClosed = true;
                p.Code = TripRefusal.WindowClosed;
                p.Refusal = double.IsNaN(opens) ? Localizer.Format("#LOC_Homestead_PAX_TRIP_WINDOW_UNKNOWN")
                    : Localizer.Format("#LOC_Homestead_PAX_TRIP_WINDOW_CLOSED", Days((opens - now) / DaySeconds),
                        double.IsInfinity(closes) ? "∞" : Days((closes - opens) / DaySeconds));
                return p;
            }
            // П37: the inventory goes with its kerbal — nothing radioactive off Kerbin, nothing punished on landing down to it (the
            // kerbals named; the queue was sorted out above, the Space Center's are checked when picked)
            if (names != null && (leaving || landing))
                foreach (var g in p.Guests)
                {
                    p.Refusal = InventoryRefusal(g.Name, leaving, landing);
                    if (p.Refusal != null)
                    {
                        p.Code = TripRefusal.Inventory;
                        return p;
                    }
                }
            // П47: «Пуск» of one leg is a ticket of one leg bought now — it does not take a paid flight a ticket bought before
            // needs (the tickets' own departure takes its planned flight)
            if (!ticketed && Tickets.FlightTaken(lead, p.Way, now, out double free))
            {
                p.Code = TripRefusal.Tickets;
                p.Refusal = Localizer.Format("#LOC_Homestead_PAX_TRIP_TICKETS", Days((free - now) / DaySeconds));
            }
            return p;
        }

        /// <summary>П37: why <paramref name="name"/>'s personal inventory may not go — off Kerbin (<paramref name="leaving"/>) or down
        /// to it (<paramref name="landing"/>); null — it may (or KerbinNuclearBan is not there). A check that failed refuses.</summary>
        internal static string InventoryRefusal(string name, bool leaving, bool landing)
        {
            var k = Kerbal(name);
            foreach (bool off in new[] { true, false })
            {
                if (off ? !leaving : !landing)
                    continue;
                string cargo = Ships.NuclearCargo.OfKerbal(k, off, out bool failed);
                if (failed)
                    return Localizer.Format("#LOC_Homestead_PAX_TRIP_INVENTORY_FAILED", k?.displayName ?? name);
                if (cargo != null)
                    return Localizer.Format(off ? "#LOC_Homestead_PAX_TRIP_INVENTORY_OUT" : "#LOC_Homestead_PAX_TRIP_INVENTORY_IN",
                        k?.displayName ?? name, cargo.Replace("\n", "; "));
            }
            return null;
        }

        internal static string Days(double days) =>
            double.IsInfinity(days) ? Localizer.Format("#LOC_Homestead_PAX_TRIP_NEVER")
                : Localizer.Format("#LOC_Homestead_ROUTE_SAMPLE_DAYS", UI.Core.NumberFormat.Number(Math.Max(0, days), 1, RuLang));

        static bool RuLang => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        /// <summary>
        /// «Пуск» (П34): the planned flight leaves. Null — it left, else why not (nothing changed). From the Space Center the
        /// kerbals' health is taken first (П43: what they have at home; one that cannot be taken refuses). The beds move next (the
        /// arrival node's booked, the departure node's released — either failing undoes the other and refuses; the Space Center
        /// has none to release); then the flight is recorded before the guests' records go, and a failure there puts everything back.
        /// A ticketed flight (порция 5-6) books nothing at the arrival — its tickets hold those beds already and hand them to the
        /// flight (Tickets marks the legs departed) — and leaves at <see cref="Plan.At"/>.
        /// </summary>
        public static string Launch(Plan p)
        {
            if (p == null)
                return Localizer.Format("#LOC_Homestead_PAX_TRIP_NO_ROUTE");
            if (p.Refusal != null)
                return p.Refusal;
            if (p.PickNeeded)
                return Localizer.Format("#LOC_Homestead_PAX_TRIP_PICK");
            var scenario = PassengersScenario.Instance;
            int n = p.Guests.Count;
            bool toHome = IsSpaceCenter(p.ToBody, p.ToBiome);
            // from the Space Center: the health they have at home goes with them (a guest's was kept when he came)
            var homeHealth = new Dictionary<string, ConfigNode>();
            if (p.FromHome)
                foreach (var g in p.Guests)
                {
                    var kept = KerbalismHealth.Save(g.Name, out bool failed);
                    if (failed)
                        return Localizer.Format("#LOC_Homestead_PAX_TRIP_HEALTH_FAILED", Kerbal(g.Name)?.displayName ?? g.Name);
                    if (kept != null)
                        homeHealth[g.Name] = kept;
                }
            // the beds at the arrival node from the departure (П40; a ticket's are held since the purchase, П47); to the Space
            // Center the departure node keeps its own (2.2)
            bool bookArrival = !toHome && !p.Ticketed;
            if (!toHome)
            {
                string why;
                try
                {
                    why = bookArrival ? Passengers.Guests.Book(p.ToBody, p.ToBiome, n) : null;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] passengers: a flight to {Node(p.ToBody, p.ToBiome)} not launched: booking its beds failed: {e}");
                    return Localizer.Format("#LOC_Homestead_PAX_TRIP_FAILED");
                }
                if (why != null)
                    return why;
                string released;
                try
                {
                    released = p.FromHome ? null : Passengers.Guests.Book(p.FromBody, p.FromBiome, -n);
                }
                catch (Exception e)
                {
                    released = e.ToString();
                }
                if (released != null)
                {
                    string undone;
                    try
                    {
                        undone = bookArrival ? Passengers.Guests.Book(p.ToBody, p.ToBiome, -n) : null;
                    }
                    catch (Exception e)
                    {
                        undone = e.ToString();
                    }
                    Debug.LogError($"[Homestead] passengers: a flight from {Node(p.FromBody, p.FromBiome)} not launched: the beds of its " +
                                   $"{n} guest(s) there could not be released ({released}); the beds booked at {Node(p.ToBody, p.ToBiome)} " +
                                   (undone == null ? "released again" : $"NOT released ({undone})"));
                    return Localizer.Format("#LOC_Homestead_PAX_TRIP_FAILED");
                }
            }
            double now = double.IsNaN(p.At) || p.At <= 0 ? FinanceScenario.Now() : p.At;
            var trip = new Trip
            {
                Id = Guid.NewGuid().ToString("N"),
                FromBody = p.FromBody, FromBiome = p.FromBiome, ToBody = p.ToBody, ToBiome = p.ToBiome,
                DepartUT = now, ArriveUT = now + p.Days * DaySeconds,
                HeldBody = toHome ? p.FromBody : p.ToBody, HeldBiome = toHome ? p.FromBiome : p.ToBiome,
            };
            foreach (var g in p.Guests)
            {
                trip.Kerbals.Add(g.Name);
                if (g.Health != null)
                    trip.Health[g.Name] = g.Health;
                else if (homeHealth.TryGetValue(g.Name, out var kept))
                    trip.Health[g.Name] = kept;
            }
            var fleet = p.Lead.Fleet;
            double paidBefore = fleet.Paid[p.Way];
            try
            {
                scenario.TripList.Add(trip);
                foreach (var g in p.Guests)
                    scenario.GuestList.Remove(g);
                fleet.Paid[p.Way] = Math.Max(0, paidBefore - 1);
            }
            catch (Exception e)
            {
                scenario.TripList.Remove(trip);
                // the Space Center's kerbals were never guests
                if (!p.FromHome)
                    foreach (var g in p.Guests)
                        if (!scenario.GuestList.Contains(g))
                            scenario.GuestList.Add(g);
                fleet.Paid[p.Way] = paidBefore;
                if (!toHome)
                {
                    if (!p.FromHome)
                        Passengers.Guests.Book(p.FromBody, p.FromBiome, n);
                    if (bookArrival)
                        Passengers.Guests.Book(p.ToBody, p.ToBiome, -n);
                }
                Debug.LogError($"[Homestead] passengers: a flight from {Node(p.FromBody, p.FromBiome)} not launched, put back: {e}");
                return Localizer.Format("#LOC_Homestead_PAX_TRIP_FAILED");
            }
            // the flight is recorded: what follows only marks its kerbals; a failure of one is logged (the check at load puts
            // every passenger in flight on assignment again) and the others go on
            foreach (var name in trip.Kerbals)
                try
                {
                    var k = Kerbal(name);
                    if (k != null)
                        RouteCrew.OnAssignment(k);
                    CrewBook.StartFlight(name);   // Б8: a virtual flight earns no flight bonus
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] passengers: flight {trip.Id}: {name} not put on assignment (the check at load does it): {e}");
                }
            if (!p.Ticketed)
                Tickets.ForgetBroken(trip.Kerbals);
            Debug.Log($"[Homestead] passengers: flight {trip.Id} {Node(p.FromBody, p.FromBiome)} -> {Node(p.ToBody, p.ToBiome)} left with " +
                      $"{string.Join(", ", trip.Kerbals)}{(p.FromHome ? " from the Astronaut Complex" : "")}{(p.Ticketed ? " on tickets" : "")} " +
                      $"at UT {now:F0} ({n} of at most {p.Max}: S " +
                      $"{p.Ship.Seats} of «{p.Ship.Name}», F {p.FFrom}/{p.FTo}; Q " +
                      $"{p.InFlight + n}/{p.QFrom}); arrives in {p.Days:F2} d; beds held at {Node(trip.HeldBody, trip.HeldBiome)}; paid flights " +
                      $"this way left {fleet.Paid[p.Way]:F3}");
            try
            {
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_PAX_TRIP_LEFT", Node(p.FromBody, p.FromBiome), Node(p.ToBody, p.ToBiome),
                    Names(trip.Kerbals), Days(p.Days)));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] passengers: the departure of flight {trip.Id} not announced: {e.Message}");
            }
            return null;
        }

        internal static string Names(IEnumerable<string> names) => string.Join(", ", names.Select(x => Kerbal(x)?.displayName ?? x).ToArray());

        // ------------------------------------------------------------ the arrival

        /// <summary>The flight arrives (Tickets.Tick calls it for every flight whose time has come, in time order with the tickets'
        /// departures: any scene, after a warp all at once at their own times). False — it did not fully arrive: who arrived so
        /// far is done and out of the flight, the rest stay to try again (logged once a flight). Not while the registry of depots
        /// is not loaded (the beds could not move).</summary>
        internal static bool ArriveOne(Trip trip)
        {
            var scenario = PassengersScenario.Instance;
            if (scenario == null || trip == null || LoadedRegistry() == null)
                return false;
            try
            {
                Arrive(scenario, trip);
                return true;
            }
            catch (Exception e)
            {
                if (_arriveFailed.Add(trip.Id))
                    Debug.LogError($"[Homestead] passengers: flight {trip.Id} did not fully arrive, the rest kept to try again: {e}");
                return false;
            }
        }

        static readonly HashSet<string> _arriveFailed = new HashSet<string>();

        /// <summary>Each kerbal leaves the flight first, then arrives: a failure halfway does not repeat what was done.</summary>
        static void Arrive(PassengersScenario scenario, Trip trip)
        {
            bool home = IsSpaceCenter(trip.ToBody, trip.ToBiome);
            var arrived = new List<string>();
            foreach (var name in trip.Kerbals.ToList())
            {
                trip.Health.TryGetValue(name, out var health);
                trip.Kerbals.Remove(name);
                trip.Health.Remove(name);
                arrived.Add(name);
                if (home)
                {
                    // home: out of Homestead's care; his departure node's bed goes (2.2); Kerbalism resets him (П43)
                    string released = Passengers.Guests.Book(trip.HeldBody, trip.HeldBiome, -1);
                    if (released != null)
                        Debug.LogError($"[Homestead] passengers: {name} home from flight {trip.Id}: the bed at {Node(trip.HeldBody, trip.HeldBiome)} " +
                                       $"NOT released ({released})");
                    var k = Kerbal(name);
                    if (k != null)
                    {
                        RouteCrew.OffAssignment(k);
                        if (KerbalismHealth.Present)
                            KerbalismHealth.Restore(name, null, true);
                    }
                }
                else
                    scenario.GuestList.Add(new Guest
                    {
                        Name = name, Body = trip.ToBody, Biome = trip.ToBiome, SinceUT = trip.ArriveUT, RestSinceUT = trip.ArriveUT, Health = health,
                    });
                CrewBook.StartFlight(name);
            }
            scenario.TripList.Remove(trip);
            Debug.Log($"[Homestead] passengers: flight {trip.Id} arrived at {Node(trip.ToBody, trip.ToBiome)} (UT {trip.ArriveUT:F0}) with " +
                      $"{string.Join(", ", arrived)}" + (home ? " — home in the Astronaut Complex" : " — guests of the node"));
            Announce(trip, arrived);
        }

        /// <summary>The message of an arrival naming who came; a failure of it is only logged (the arrival is done).</summary>
        static void Announce(Trip trip, IEnumerable<string> kerbals)
        {
            try
            {
                bool home = IsSpaceCenter(trip.ToBody, trip.ToBiome);
                Messenger.DisplayMessage(Localizer.Format(home ? "#LOC_Homestead_PAX_TRIP_HOME" : "#LOC_Homestead_PAX_TRIP_ARRIVED",
                    Node(trip.ToBody, trip.ToBiome), Names(kerbals)));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] passengers: the arrival of flight {trip.Id} not announced: {e.Message}");
            }
        }

        // ------------------------------------------------------------ a passenger gone (2.4, Б13), the check at load (2.9)

        /// <summary>A passenger in flight who is gone for good (retired, dead, fired, removed): out of the flight, his bed and his
        /// place in Q go.</summary>
        public static void Gone(ProtoCrewMember kerbal, string why)
        {
            var trip = kerbal == null ? null : Of(kerbal.name);
            if (trip == null)
                return;
            bool freed = Drop(trip, kerbal.name, why);
            Passengers.Guests.EndAssignment(kerbal);
            Messenger.DisplayMessage(Localizer.Format(freed ? "#LOC_Homestead_PAX_TRIP_GONE" : "#LOC_Homestead_PAX_TRIP_GONE_HELD",
                kerbal.displayName, Node(trip.FromBody, trip.FromBiome), Node(trip.ToBody, trip.ToBiome)));
        }

        /// <summary>The passenger out of the flight and his bed released; false — the bed could not be released (logged).</summary>
        static bool Drop(Trip trip, string name, string why)
        {
            trip.Kerbals.Remove(name);
            trip.Health.Remove(name);
            string released = Passengers.Guests.Book(trip.HeldBody, trip.HeldBiome, -1);
            if (released == null)
                Debug.Log($"[Homestead] passengers: {name} out of flight {trip.Id} ({why}); bed at {Node(trip.HeldBody, trip.HeldBiome)} released");
            else
                Debug.LogError($"[Homestead] passengers: {name} out of flight {trip.Id} ({why}); bed at {Node(trip.HeldBody, trip.HeldBiome)} " +
                               $"NOT released ({released})");
            if (trip.Kerbals.Count == 0)
                PassengersScenario.Instance?.TripList.Remove(trip);
            return released == null;
        }

        /// <summary>2.9 at load: a passenger in flight who is no longer a crew kerbal standing Available (sitting in a vessel, dead,
        /// gone from the roster), or in a second flight, or a guest too, leaves the flight with his bed; one whose bed is at a node
        /// that did not load is kept for a fixed save; the others' assignment is prolonged. Nothing while the registry did not load.</summary>
        public static void CheckAll()
        {
            var scenario = PassengersScenario.Instance;
            if (scenario == null)
                return;
            var reg = LoadedRegistry();
            if (reg == null)
            {
                if (scenario.TripList.Count > 0)
                    Debug.LogError("[Homestead] passengers: no registry of depots loaded — the flights are not checked this time");
                return;
            }
            var seen = new HashSet<string>();
            foreach (var trip in scenario.TripList.ToList())
                foreach (var name in trip.Kerbals.ToList())
                {
                    var k = Kerbal(name);
                    var check = GuestRules.Check(k != null, k?.type == ProtoCrewMember.KerbalType.Crew,
                        k?.rosterStatus == ProtoCrewMember.RosterStatus.Available, reg.HasEstablishedDepot(trip.HeldBody, trip.HeldBiome),
                        !seen.Add(name) || Passengers.Guests.Of(name) != null);
                    if (check == GuestCheck.Ok)
                    {
                        RouteCrew.OnAssignment(k);
                        continue;
                    }
                    if (check == GuestCheck.NoNode)
                    {
                        Debug.LogError($"[Homestead] passengers: the passenger {name} of flight {trip.Id}: no depot {Node(trip.HeldBody, trip.HeldBiome)} " +
                                       "loaded — kept for a fixed save, he stays on assignment");
                        continue;
                    }
                    Debug.LogError($"[Homestead] passengers: the passenger {name} of flight {trip.Id} — {check}: out of the flight");
                    if (check == GuestCheck.Twice)
                    {
                        // his bed is the other record's: only the name goes
                        trip.Kerbals.Remove(name);
                        trip.Health.Remove(name);
                        if (trip.Kerbals.Count == 0)
                            scenario.TripList.Remove(trip);
                        continue;
                    }
                    Drop(trip, name, check.ToString());
                    if (k != null)
                        Passengers.Guests.EndAssignment(k);
                }
        }

        // ------------------------------------------------------------ MCP (tests)

        /// <summary>The flights: «from -> to: kerbals, arrives in N d».</summary>
        public static string McpList()
        {
            double now = Planetarium.GetUniversalTime();
            return All.Count == 0 ? "no flights" : string.Join("; ", All.Select(t =>
                $"{t.Id} {Node(t.FromBody, t.FromBiome)} -> {Node(t.ToBody, t.ToBiome)}: {string.Join("|", t.Kerbals)}, arrives in " +
                $"{(t.ArriveUT - now) / DaySeconds:F3} d, beds at {Node(t.HeldBody, t.HeldBiome)}").ToArray());
        }

        /// <summary>«Пуск» from the node by the passenger route of the pair; <paramref name="names"/> '|'-separated guests ("" — those
        /// waiting; from the Space Center — free kerbals of the Astronaut Complex, "" refuses: they are picked). «ok» or the refusal.</summary>
        public static string McpLaunch(string aBody, string aBiome, string bBody, string bBiome, string fromBody, string fromBiome, string names)
        {
            var lead = Fleets.Registry?.SeatRoute(aBody, aBiome, bBody, bBiome);
            var list = string.IsNullOrEmpty(names) ? null : names.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var plan = Prepare(lead, fromBody, fromBiome, list);
            return (Launch(plan) ?? "ok") + (plan.Skipped.Count > 0 ? "; passed over: " + string.Join(", ", plan.Skipped.ToArray()) : "");
        }

        /// <summary>The passenger fleet's paid flights now: «paid out / back of N ships, F a day».</summary>
        public static string McpPaid(string aBody, string aBiome, string bBody, string bBiome)
        {
            var reg = Fleets.Registry;
            var lead = reg?.SeatRoute(aBody, aBiome, bBody, bBiome);
            var f = lead?.Fleet;
            if (f == null)
                return "no passenger fleet";
            reg.AccrueSeatFlights(FinanceScenario.Now());
            return $"paid {lead.OriginBody}:{lead.OriginBiome} -> {f.Paid[0]:F4}, back {f.Paid[1]:F4} of {f.Ships.Count} ships, " +
                   $"{FleetMath.FlightsPerDay(f):F4} a day";
        }


        /// <summary>Tests (MCP): the launch window of the passenger fleet's leg from the node — the routes window's note and the
        /// times (days from now), the phase now and the sample's (degrees).</summary>
        public static string McpWindow(string aBody, string aBiome, string bBody, string bBiome, string fromBody, string fromBiome)
        {
            var lead = Fleets.Registry?.SeatRoute(aBody, aBiome, bBody, bBiome);
            var fleet = lead?.Fleet;
            if (fleet == null || fleet.Ships.Count == 0)
                return "no passenger fleet";
            double now = FinanceScenario.Now();
            var ship = Flier(fleet, fromBody, fromBiome, now, out bool open, out double opens, out double closes);
            if (!WindowOf(ship, fromBody, fromBiome, now, out _, out _))
                return $"«{ship.Name}»: no window";
            bool outbound = ship.HomeBody == fromBody && ship.HomeBiome == fromBiome;
            var a = FlightGlobals.GetBodyByName(outbound ? ship.WindowA : ship.WindowB);
            var b = FlightGlobals.GetBodyByName(outbound ? ship.WindowB : ship.WindowA);
            string phases = a == null || b == null ? "no bodies" : $"phase now {Homestead_TransporterModule.PhaseAt(a, b, now) * 180 / Math.PI:F2}°, " +
                $"sample {Homestead_TransporterModule.PhaseAt(a, b, outbound ? ship.StartUT : ship.ArriveUT) * 180 / Math.PI:F2}°";
            int leg = outbound ? 0 : 1;
            return $"«{ship.Name}» {(open ? "OPEN" : "closed")}: opens in {(opens - now) / DaySeconds:F3} d, closes in {(closes - now) / DaySeconds:F3} d; " +
                   $"{phases}; arc −{ship.ArcBehind[leg] * 180 / Math.PI:F1}° +{ship.ArcAhead[leg] * 180 / Math.PI:F1}°; note «{WindowNote(lead, fromBody, fromBiome)}»";
        }

        /// <summary>Tests (MCP): give every ship of the passenger fleet a window — the bodies, the period (days), the arc of each leg
        /// (degrees; below 0 — not known); "" bodies — none. «ok».</summary>
        public static string McpSetWindow(string aBody, string aBiome, string bBody, string bBiome, string windowA, string windowB,
                                          double synodicDays, double behindDeg, double aheadDeg)
        {
            var fleet = Fleets.Registry?.SeatRoute(aBody, aBiome, bBody, bBiome)?.Fleet;
            if (fleet == null)
                return "no passenger fleet";
            foreach (var s in fleet.Ships)
            {
                s.NoWindow = false;
                s.WindowA = string.IsNullOrEmpty(windowA) ? null : windowA;
                s.WindowB = string.IsNullOrEmpty(windowB) ? null : windowB;
                s.SynodicDays = synodicDays;
                for (int leg = 0; leg < 2; leg++)
                {
                    s.ArcBehind[leg] = behindDeg < 0 ? double.NaN : behindDeg * Math.PI / 180;
                    s.ArcAhead[leg] = aheadDeg < 0 ? double.NaN : aheadDeg * Math.PI / 180;
                }
            }
            _windows.Clear();
            _windowFailed.Clear();
            return "ok";
        }

        /// <summary>Tests (MCP): put an item in a kerbal's personal inventory — a part <paramref name="part"/> holding
        /// <paramref name="amount"/> of <paramref name="resource"/> (marked, for <see cref="McpClearItems"/>). «ok» or why not.</summary>
        public static string McpGiveItem(string name, string part, string resource, double amount)
        {
            var k = Kerbal(name);
            if (k == null)
                return "no kerbal " + name;
            var inv = k.InventoryNode;
            if (inv == null)
                return "no inventory node";
            var stored = inv.GetNode("STOREDPARTS") ?? inv.AddNode("STOREDPARTS");
            var item = stored.AddNode("STOREDPART");
            item.AddValue("slotIndex", stored.CountNodes - 1);
            item.AddValue("partName", part);
            item.AddValue("quantity", 1);
            item.AddValue("stackCapacity", 1);
            item.AddValue("mcpTest", true);
            var pn = item.AddNode("PART");
            pn.AddValue("name", part);
            var r = pn.AddNode("RESOURCE");
            r.AddValue("name", resource);
            r.AddValue("amount", amount.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            r.AddValue("maxAmount", amount.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            r.AddValue("flowState", true);
            r.AddValue("isTweakable", true);
            r.AddValue("hideFlow", false);
            r.AddValue("isVisible", true);
            r.AddValue("flowMode", "Both");
            return "ok";
        }

        /// <summary>Tests (MCP): take away the items <see cref="McpGiveItem"/> put in. «removed N».</summary>
        public static string McpClearItems(string name)
        {
            var stored = Kerbal(name)?.InventoryNode?.GetNode("STOREDPARTS");
            if (stored == null)
                return "removed 0";
            int n = 0;
            foreach (var item in stored.GetNodes("STOREDPART"))
                if (item.GetValue("mcpTest") == "True")
                {
                    stored.RemoveNode(item);
                    n++;
                }
            return "removed " + n;
        }
    }
}
