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
    /// Tickets to a final node (ECONOMY.md Б17; passenger_proposals_r4.txt П46–П51, 2.3, 2.9; порция 5-6). The player picks
    /// kerbals waiting at a node (its guests, or at the Space Center the free crew of the Astronaut Complex) and the node they
    /// go to; the paths over the network of passenger routes are found and timed (<see cref="Offers"/>: each leg leaves in the
    /// slot its way's paid flights and launch window allow, the tickets bought before keeping theirs). Buying one (<see cref="Buy"/>)
    /// books a seat on each leg's departure (planned, not money: П51 — the route pays) and a bed and life support at every
    /// transfer and at the end (from what is free); at the Space Center the kerbals are «не на службе» until they leave (П49).
    /// Then the mod sends them by itself in any scene (<see cref="Tick"/>: the flights' arrivals and the tickets' departures in
    /// time order — after a warp each at its own time, the paid flights accrued up to it); a departure that cannot go in its
    /// slot moves to the next (П48: the paid flight not accrued, Q full, the window shut). A ticket breaks (П50) — the player
    /// cancels it, a way of it stops flying (cancelled, intensity 0) or cannot fly at all: the kerbal stays a guest where he waits
    /// or where he flies to, the rest is released, a note «билет прерван в X» stays for «новый путь». A route whose ships did not
    /// read keeps its tickets waiting. A kerbal gone any way (seated in a vessel, retired, dead, fired, removed) takes his ticket
    /// with him. Tickets are only in the save (PassengersScenario TICKET); the check at load drops one that no longer holds with
    /// its bookings (2.9).
    /// </summary>
    public static class Tickets
    {
        static double DaySeconds => Fleets.DaySeconds;

        static string Node(string body, string biome) => $"{body}:{biome}";

        static ProtoCrewMember Kerbal(string name)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            return roster == null || string.IsNullOrEmpty(name) ? null : roster[name];
        }

        static ScenarioPersister LoadedRegistry()
        {
            var reg = Fleets.Registry;
            return reg != null && reg.IsLoaded ? reg : null;
        }

        public static IReadOnlyList<Ticket> All => PassengersScenario.Instance?.TicketList ?? new List<Ticket>();

        /// <summary>The kerbal's ticket with legs to go, or null.</summary>
        public static Ticket Of(string name) => All.FirstOrDefault(t => t.Active && t.Kerbal == name);

        /// <summary>The kerbal's broken ticket (its note «билет прерван»), or null.</summary>
        public static Ticket BrokenOf(string name) => All.FirstOrDefault(t => t.Broken && t.Kerbal == name);

        /// <summary>The kerbal has a ticket with legs to go: he waits for its flights, not for a «Пуск».</summary>
        public static bool Holds(string name) => Of(name) != null;

        /// <summary>
        /// The kerbal waits at the node on his ticket for its next leg (not flying to it): a guest there, or — at the Space Center
        /// — a crew kerbal of the Complex standing Available «не на службе» (П49).
        /// </summary>
        public static bool WaitsAt(string name, string body, string biome)
        {
            var t = Of(name);
            var leg = t?.NextLeg;
            if (leg == null || leg.FromBody != body || leg.FromBiome != biome || Trips.Of(name) != null)
                return false;
            if (Trips.IsSpaceCenter(body, biome))
            {
                var k = Kerbal(name);
                return k != null && k.type == ProtoCrewMember.KerbalType.Crew && k.rosterStatus == ProtoCrewMember.RosterStatus.Available
                       && Guests.Of(name) == null;
            }
            var g = Guests.Of(name);
            return g != null && g.Body == body && g.Biome == biome && Trips.Free(g);
        }

        /// <summary>The kerbal waits at the Space Center on his ticket (П49: on assignment there, «ждёт рейса»).</summary>
        public static bool WaitsAtSpaceCenter(string name)
        {
            var leg = Of(name)?.NextLeg;
            return leg != null && Trips.IsSpaceCenter(leg.FromBody, leg.FromBiome) && WaitsAt(name, leg.FromBody, leg.FromBiome);
        }

        /// <summary>The kerbals the tickets hold a bed for at the node (П47: transfers and ends not reached yet; and a broken
        /// note's bed whose release failed).</summary>
        public static int HeldAt(string body, string biome) =>
            All.Sum(t => t.Legs.Count(l => l.Held && !l.Departed && l.ToBody == body && l.ToBiome == biome));

        // ------------------------------------------------------------ the network and the schedule

        /// <summary>One way of a passenger route: the route keeping the fleet, which way (0 — from its origin), its ends.</summary>
        sealed class Way
        {
            public Route Lead;
            public int Index;
            public string FromBody, FromBiome, ToBody, ToBiome;
            public RouteFleet Fleet => Lead?.Fleet;
            public string Key => $"{FromBody}:{FromBiome}>{ToBody}:{ToBiome}";
        }

        static Way WayOf(ScenarioPersister reg, string fromBody, string fromBiome, string toBody, string toBiome)
        {
            var lead = reg?.SeatRoute(fromBody, fromBiome, toBody, toBiome);
            if (lead == null)
                return null;
            int index = lead.OriginBody == fromBody && lead.OriginBiome == fromBiome ? 0 : 1;
            return new Way { Lead = lead, Index = index, FromBody = fromBody, FromBiome = fromBiome, ToBody = toBody, ToBiome = toBiome };
        }

        static Way WayOf(ScenarioPersister reg, TicketLeg l) => WayOf(reg, l.FromBody, l.FromBiome, l.ToBody, l.ToBiome);

        static Way WayOf(Route lead, int index) => index == 0
            ? new Way { Lead = lead, Index = 0, FromBody = lead.OriginBody, FromBiome = lead.OriginBiome, ToBody = lead.DestinationBody, ToBiome = lead.DestinationBiome }
            : new Way { Lead = lead, Index = 1, FromBody = lead.DestinationBody, FromBiome = lead.DestinationBiome, ToBody = lead.OriginBody, ToBiome = lead.OriginBiome };

        /// <summary>П50: the way flies — its route has ships and an intensity above 0.</summary>
        static bool Flies(Way w) => w?.Fleet != null && w.Fleet.Ships.Count > 0 && FleetMath.FlightsPerDay(w.Fleet) > 0;

        /// <summary>The leg's route is there but its ships did not read (a mod gone, a broken save): not «не летает» — its tickets
        /// wait for a fixed save.</summary>
        static bool Unread(ScenarioPersister reg, TicketLeg l) => reg.SeatRouteUnread(l.FromBody, l.FromBiome, l.ToBody, l.ToBiome);

        /// <summary>The way's paid flights as of their own clock (the fleet's PaidUT: accrued by the caller — to the present, or
        /// to the event caught up after a warp) and the departures the tickets plan on it, but those of <paramref name="except"/>
        /// (being planned anew) and of the tickets that failed (they hold no flight: they do not leave).</summary>
        static WaySchedule Schedule(Way w, double now, ICollection<Ticket> except)
        {
            double clock = w.Fleet.PaidUT;
            var s = new WaySchedule
            {
                NowUT = double.IsNaN(clock) || clock > now ? now : clock,
                Paid = w.Fleet.Paid[w.Index],
                RatePerSecond = FleetMath.FlightsPerDay(w.Fleet) / DaySeconds,
                Cap = w.Fleet.Ships.Count,
            };
            foreach (var t in All)
            {
                if (!t.Active || (except != null && except.Contains(t)) || _failed.Contains(t.Id))
                    continue;
                for (int i = t.Next; i < t.Legs.Count; i++)
                {
                    var l = t.Legs[i];
                    if (l.FromBody == w.FromBody && l.FromBiome == w.FromBiome && l.ToBody == w.ToBody && l.ToBiome == w.ToBiome)
                        s.Add(l.SlotUT, 1);
                }
            }
            return s;
        }

        /// <summary>П34: the most a flight of the way takes at <paramref name="t"/> — the seats of the ship that would fly it, F of
        /// both terminals and Q of the departure one (a flight of more could never leave).</summary>
        static int MaxAt(Way w, double t)
        {
            var ship = Trips.FlierAt(w.Fleet, w.FromBody, w.FromBiome, t);
            PassengersScenario.Totals(w.FromBody, w.FromBiome, out int fFrom, out int qFrom);
            PassengersScenario.Totals(w.ToBody, w.ToBiome, out int fTo, out _);
            return Math.Min(TripRules.MaxAFlight(ship?.Seats ?? 0, fFrom, fTo), qFrom);
        }

        /// <summary>When a leg of <paramref name="kerbals"/> leaves the way no sooner than <paramref name="notBefore"/> and arrives;
        /// false — never (does not fly, too many, no window).</summary>
        static bool Time(Way w, WaySchedule s, double notBefore, int kerbals, out double depart, out double arrive)
        {
            depart = arrive = double.PositiveInfinity;
            if (!Flies(w))
                return false;
            depart = TicketRules.Slot(s, notBefore, kerbals, MaxAt(w, Math.Max(notBefore, s.NowUT)),
                t => Trips.NextOpen(w.Fleet, w.FromBody, w.FromBiome, t), out _);
            if (double.IsInfinity(depart) || double.IsNaN(depart))
                return false;
            arrive = depart + Trips.TripDaysOf(Trips.FlierAt(w.Fleet, w.FromBody, w.FromBiome, depart), w.FromBody, w.FromBiome) * DaySeconds;
            return true;
        }

        /// <summary>
        /// П47: a «Пуск» of the route's way <paramref name="index"/> now (one leg bought now) would take a paid flight a planned
        /// departure of the tickets has — true, and when a flight is free for it (+∞ — not while the intensity is 0). The paid
        /// flights are accrued by the caller.
        /// </summary>
        internal static bool FlightTaken(Route lead, int index, double now, out double free)
        {
            free = now;
            if (lead?.Fleet == null || LoadedRegistry() == null || !All.Any(t => t.Active))
                return false;
            var s = Schedule(WayOf(lead, index), now, null);
            if (s.Planned.Count == 0 || TicketRules.Fits(s, now))
                return false;
            free = TicketRules.EarliestNew(s, now);
            return true;
        }

        /// <summary>A ticket may pass through a node: a node of the network but the Space Center (decided by the developer: there the
        /// kerbal is home, in the Astronaut Complex — a ticket ends there or starts there).</summary>
        static bool Transfer(string body, string biome) => !Trips.IsSpaceCenter(body, biome);

        /// <summary>The ways the network flies now: every passenger route with ships, intensity above 0 and a terminal at both
        /// ends, both ways.</summary>
        static List<TicketEdge> Edges(ScenarioPersister reg)
        {
            var edges = new List<TicketEdge>();
            foreach (var r in reg.SeatRoutes)
            {
                if (r?.Fleet == null || r.Fleet.Ships.Count == 0 || !(FleetMath.FlightsPerDay(r.Fleet) > 0)
                    || !PassengersScenario.HasTerminal(r.OriginBody, r.OriginBiome) || !PassengersScenario.HasTerminal(r.DestinationBody, r.DestinationBiome))
                    continue;
                foreach (int index in new[] { 0, 1 })
                {
                    var w = WayOf(r, index);
                    edges.Add(new TicketEdge { FromBody = w.FromBody, FromBiome = w.FromBiome, ToBody = w.ToBody, ToBiome = w.ToBiome, Tag = w });
                }
            }
            return edges;
        }

        /// <summary>П46: the reference price of a seat on the way, funds: what the route's line costs a day (its virtual launch
        /// fees, Б9, and its maintenance on Kerbin, ГМ14) for the seats it flies a day each way (decided by the developer: the money Homestead books for the route; the
        /// ticket itself costs nothing, П51).</summary>
        static double SeatPrice(Way w)
        {
            double seats = FleetMath.SeatsPerDay(w.Fleet);
            return seats > 0 ? FleetMath.FeePerDay(w.Fleet) / seats : 0;
        }

        // ------------------------------------------------------------ the offers (П46)

        /// <summary>A path offered: its legs with the times, the reference price a seat.</summary>
        public sealed class Offer
        {
            public TicketPath Path;
            public double Price;
            public string StartBody, StartBiome;
            public int Kerbals;
        }

        /// <summary>
        /// П46: the paths for <paramref name="kerbals"/> kerbals together from the node to the final one, the earliest arrival
        /// first (at most <see cref="TicketRules.Variants"/>); empty — none (<paramref name="why"/> says why when it can).
        /// </summary>
        public static List<Offer> Offers(string startBody, string startBiome, string goalBody, string goalBiome, int kerbals, out string why)
        {
            why = null;
            var offers = new List<Offer>();
            var reg = LoadedRegistry();
            if (!PassengersScenario.IsLoaded || reg == null)
            {
                why = Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
                return offers;
            }
            if (startBody == goalBody && startBiome == goalBiome)
            {
                why = Localizer.Format("#LOC_Homestead_PAX_TICKET_SAME_NODE");
                return offers;
            }
            double now = FinanceScenario.Now();
            reg.AccrueSeatFlights(now);
            var schedules = new Dictionary<string, WaySchedule>();
            LegTimer timer = (TicketEdge e, double notBefore, out double dep, out double arr) =>
            {
                var w = (Way)e.Tag;
                if (!schedules.TryGetValue(w.Key, out var s))
                    schedules[w.Key] = s = Schedule(w, now, null);
                return Time(w, s, notBefore, kerbals, out dep, out arr);
            };
            foreach (var path in TicketRules.Paths(startBody, startBiome, goalBody, goalBiome, Edges(reg), now, timer, Transfer))
                offers.Add(new Offer
                {
                    Path = path, StartBody = startBody, StartBiome = startBiome, Kerbals = kerbals,
                    Price = path.Legs.Sum(l => SeatPrice((Way)l.Edge.Tag)),
                });
            if (offers.Count == 0)
                why = Localizer.Format("#LOC_Homestead_PAX_TICKET_NO_PATH", Node(goalBody, goalBiome), kerbals);
            return offers;
        }

        /// <summary>The nodes a ticket can go to from the node: every node of the network but the start (for the window's choice).</summary>
        public static List<string> Destinations(string startBody, string startBiome)
        {
            var reg = LoadedRegistry();
            if (reg == null)
                return new List<string>();
            string start = Node(startBody, startBiome);
            return Edges(reg).Select(e => e.To).Where(n => n != start).Distinct().OrderBy(n => n).ToList();
        }

        // ------------------------------------------------------------ buying (П47, П49)

        /// <summary>Why the kerbal cannot buy a ticket from the node, or null: he waits there for a flight — a guest who can fly,
        /// or at the Space Center a free crew kerbal of the Complex — and has no ticket.</summary>
        static string BuyerRefusal(string name, string body, string biome)
        {
            var k = Kerbal(name);
            if (Holds(name))
                return Localizer.Format("#LOC_Homestead_PAX_TICKET_HAS", k?.displayName ?? name);
            string course = Training.TrainingScenario.BusyAt(body, biome, name);   // ТУ11
            if (course != null) return course;
            bool waits = Trips.IsSpaceCenter(body, biome)
                ? Trips.AtSpaceCenter().Any(x => x.name == name)
                : Guests.Of(name) is Guest g && g.Body == body && g.Biome == biome && Trips.Free(g) && Trips.Of(name) == null;
            return waits ? null : Localizer.Format("#LOC_Homestead_PAX_TICKET_NOT_HERE", k?.displayName ?? name, Node(body, biome));
        }

        /// <summary>Books (<paramref name="n"/> &gt; 0) or releases the beds of n kerbals at the node; null — done, else why not
        /// (an exception is logged and refuses).</summary>
        static string Book(string body, string biome, int n)
        {
            try
            {
                return Guests.Book(body, biome, n);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the beds of {Math.Abs(n)} ticket kerbal(s) at {Node(body, biome)} not " +
                               $"{(n > 0 ? "booked" : "released")}: {e}");
                return Localizer.Format("#LOC_Homestead_PAX_TICKET_FAILED");
            }
        }

        /// <summary>
        /// П47: the kerbals buy tickets along the offer. The legs are timed again now (a departure planned since the offer was made
        /// moves them; a way that stopped flying refuses), each kerbal's inventory is checked for the legs off and down to Kerbin
        /// (П37), the beds and life support at every transfer and at the end are booked (all or none). Null — bought, else why not
        /// (nothing changed).
        /// </summary>
        public static string Buy(IList<string> names, Offer offer)
        {
            var scenario = PassengersScenario.Instance;
            var reg = LoadedRegistry();
            if (scenario == null || reg == null)
                return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
            if (offer?.Path == null || offer.Path.Legs.Count == 0)
                return Localizer.Format("#LOC_Homestead_PAX_TICKET_STALE");
            names = (names ?? new List<string>()).Distinct().ToList();
            if (names.Count == 0)
                return Localizer.Format("#LOC_Homestead_PAX_TICKET_NOBODY");
            foreach (var n in names)
            {
                string why = BuyerRefusal(n, offer.StartBody, offer.StartBiome);
                if (why != null)
                    return why;
            }
            double now = FinanceScenario.Now();
            reg.AccrueSeatFlights(now);
            // the legs timed again for these kerbals together
            var legs = new List<TicketLeg>();
            double t = now;
            foreach (var pl in offer.Path.Legs)
            {
                var w = WayOf(reg, pl.Edge.FromBody, pl.Edge.FromBiome, pl.Edge.ToBody, pl.Edge.ToBiome);
                if (w == null || !Time(w, Schedule(w, now, null), t, names.Count, out double dep, out double arr))
                    return Localizer.Format("#LOC_Homestead_PAX_TICKET_STALE");
                legs.Add(new TicketLeg
                {
                    FromBody = w.FromBody, FromBiome = w.FromBiome, ToBody = w.ToBody, ToBiome = w.ToBiome,
                    SlotUT = dep, Days = (arr - dep) / DaySeconds, Held = !Trips.IsSpaceCenter(w.ToBody, w.ToBiome),
                });
                t = arr;
            }
            // П37: what each carries may go off Kerbin and down to it on these legs
            foreach (var l in legs)
            {
                bool leaving = Trips.OnKerbin(l.FromBody, l.FromBiome), landing = Trips.OnKerbin(l.ToBody, l.ToBiome);
                if (!leaving && !landing)
                    continue;
                foreach (var n in names)
                {
                    string why = Trips.InventoryRefusal(n, leaving, landing);
                    if (why != null)
                        return why;
                }
            }
            // the tickets made before anything is booked (nothing below throws on them)
            var tickets = names.Select(n =>
            {
                var ticket = new Ticket { Id = Guid.NewGuid().ToString("N"), Kerbal = n, BoughtUT = now };
                foreach (var l in legs)
                    ticket.Legs.Add(new TicketLeg
                    {
                        FromBody = l.FromBody, FromBiome = l.FromBiome, ToBody = l.ToBody, ToBiome = l.ToBiome,
                        SlotUT = l.SlotUT, Days = l.Days, Held = l.Held,
                    });
                return ticket;
            }).ToList();
            // П47, П51: a bed and life support at every transfer and at the end, from what is free — all or none
            var booked = new List<TicketLeg>();
            foreach (var l in legs.Where(l => l.Held))
            {
                string why = Book(l.ToBody, l.ToBiome, names.Count);
                if (why != null)
                {
                    foreach (var b in booked)
                        if (Book(b.ToBody, b.ToBiome, -names.Count) != null)
                            Debug.LogError($"[Homestead] passengers: tickets not bought: the beds of {names.Count} booked at {b.To} for them " +
                                           "NOT released — they stay booked with nobody holding them");
                    return why;
                }
                booked.Add(l);
            }
            foreach (var n in names)
                DropNotes(n);   // a new ticket replaces the note of a broken one
            scenario.TicketList.AddRange(tickets);
            // П49: at the Space Center «не на службе» until he leaves (a failure is logged: the check at load does it again)
            if (Trips.IsSpaceCenter(offer.StartBody, offer.StartBiome))
                foreach (var n in names)
                    try
                    {
                        var k = Kerbal(n);
                        if (k != null)
                            RouteCrew.OnAssignment(k);
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] passengers: {n} not put on assignment for his ticket (the check at load does it): {e}");
                    }
            string way = string.Join(" -> ", new[] { Node(offer.StartBody, offer.StartBiome) }.Concat(legs.Select(l => l.To)).ToArray());
            Debug.Log($"[Homestead] passengers: tickets {way} for {string.Join(", ", names.ToArray())}: " +
                      string.Join("; ", legs.Select(l => $"{l.From} -> {l.To} at UT {l.SlotUT:F0} ({l.Days:F2} d){(l.Held ? ", bed held" : "")}").ToArray()));
            Say(Localizer.Format("#LOC_Homestead_PAX_TICKET_BOUGHT", Trips.Names(names), way,
                Trips.Days((legs[0].SlotUT - now) / DaySeconds), Trips.Days((t - now) / DaySeconds)));
            return null;
        }

        // ------------------------------------------------------------ cancelled, broken, gone (П50)

        /// <summary>П50: the player cancels the kerbal's ticket. Null — done, else why not.</summary>
        public static string Cancel(string name)
        {
            var t = Of(name);
            if (t == null)
                return Localizer.Format("#LOC_Homestead_PAX_TICKET_NONE", Kerbal(name)?.displayName ?? name);
            Break(t, Localizer.Format("#LOC_Homestead_PAX_TICKET_WHY_CANCELLED"));
            return null;
        }

        /// <summary>The note of a broken ticket goes (the player dismissed it).</summary>
        public static void Dismiss(string name) => DropNotes(name);

        /// <summary>The notes of broken tickets of these kerbals go: they flew on by a «Пуск» of their own.</summary>
        internal static void ForgetBroken(IEnumerable<string> names)
        {
            foreach (var n in names ?? Enumerable.Empty<string>())
                DropNotes(n);
        }

        /// <summary>The kerbal's notes of broken tickets go, with a bed one of them still holds (its release failed before).</summary>
        static void DropNotes(string name)
        {
            var scenario = PassengersScenario.Instance;
            if (scenario == null)
                return;
            foreach (var t in scenario.TicketList.Where(x => x.Broken && x.Kerbal == name).ToList())
            {
                ReleaseHeld(t);
                scenario.TicketList.Remove(t);
            }
        }

        /// <summary>Releases what the ticket holds (the beds of the legs not departed), each leg's mark cleared only when its bed
        /// is released; false — some not (logged, the leg stays held: whose the bed is stays known).</summary>
        static bool ReleaseHeld(Ticket t)
        {
            bool all = true;
            foreach (var l in TicketRules.Held(t))
            {
                string why = Book(l.ToBody, l.ToBiome, -1);
                if (why == null)
                    l.Held = false;
                else
                {
                    all = false;
                    Debug.LogError($"[Homestead] passengers: ticket {t.Id} of {t.Kerbal}: the bed at {l.To} NOT released ({why}) — still held by it");
                }
            }
            return all;
        }

        /// <summary>
        /// П50: the ticket breaks — what it holds is released, the kerbal stays where he is: a guest where he waits, flying to the
        /// node he flies to (its bed is his flight's), at the Space Center back in the Complex (no longer «не на службе»). The
        /// ticket stays as a note «билет прерван в X» (for «новый путь»), the player is told.
        /// </summary>
        static void Break(Ticket t, string why)
        {
            string body, biome;
            var trip = Trips.Of(t.Kerbal);
            var guest = Guests.Of(t.Kerbal);
            if (trip != null)
            {
                body = trip.ToBody;
                biome = trip.ToBiome;
            }
            else if (guest != null)
            {
                body = guest.Body;
                biome = guest.Biome;
            }
            else
            {
                body = FlightGlobals.GetHomeBodyName();
                biome = "KSC";
            }
            t.Broken = true;
            t.BrokenBody = body;
            t.BrokenBiome = biome;
            t.BrokenWhy = why;
            t.BrokenUT = FinanceScenario.Now();
            bool released = ReleaseHeld(t);
            var k = Kerbal(t.Kerbal);
            if (trip == null && guest == null && k != null)
                Guests.EndAssignment(k);   // back in the Complex (nothing else holds him: the ticket is broken)
            Debug.Log($"[Homestead] passengers: ticket {t.Id} of {t.Kerbal} to {Node(t.FinalBody, t.FinalBiome)} broken at {Node(body, biome)}: {why}" +
                      (released ? "" : " (some beds NOT released)"));
            Say(Localizer.Format("#LOC_Homestead_PAX_TICKET_BROKEN", k?.displayName ?? t.Kerbal, Node(t.FinalBody, t.FinalBiome), Node(body, biome), why));
        }

        /// <summary>П50: the kerbal is gone from the network (seated in a vessel, retired, dead, fired, removed): his tickets go with
        /// everything they hold, the notes too; one who waited at the Space Center is no longer on assignment.</summary>
        public static void Gone(ProtoCrewMember kerbal, string why) => Gone(kerbal?.name, why);

        internal static void Gone(string name, string why)
        {
            var scenario = PassengersScenario.Instance;
            if (scenario == null || string.IsNullOrEmpty(name))
                return;
            var tickets = scenario.TicketList.Where(t => t.Kerbal == name).ToList();
            if (tickets.Count == 0)
                return;
            bool home = WaitsAtSpaceCenter(name);
            foreach (var t in tickets)
            {
                bool released = ReleaseHeld(t);
                scenario.TicketList.Remove(t);
                Debug.Log($"[Homestead] passengers: ticket {t.Id} of {name} dropped ({why}){(released ? "" : " — some beds NOT released")}");
            }
            // waiting at the Space Center he was on assignment for the ticket alone (a guest's or a passenger's ends with theirs)
            var k = Kerbal(name);
            if (home && k != null)
                Guests.EndAssignment(k);
        }

        // ------------------------------------------------------------ the mod sends them (П47, П48)

        /// <summary>Tickets whose handling threw: skipped from then on (logged once) — one bad ticket must not stop every flight.</summary>
        static readonly HashSet<string> _failed = new HashSet<string>();

        /// <summary>The last reason a ticket's slot moved for (its move is logged when the reason is new).</summary>
        static readonly Dictionary<string, string> _moved = new Dictionary<string, string>();

        /// <summary>Tickets waiting for a route whose ships did not read (logged once each).</summary>
        static readonly HashSet<string> _waitingUnread = new HashSet<string>();

        /// <summary>
        /// Once a second in every scene (PassengersScenario.Update): a ticket whose way stopped flying breaks (П50); then the
        /// flights whose time has come arrive and the tickets' departures whose slot has come leave, in time order, the paid
        /// flights accrued up to each (after a warp each at its own time: a kerbal arriving on day 3 leaves on day 4 for the next
        /// leg, a second flight on a way finds what accrued between). Not while the registry did not load.
        /// </summary>
        public static void Tick(double now)
        {
            if (_ticking)
                return;
            _ticking = true;
            try
            {
                TickOnce(now);
            }
            finally
            {
                _ticking = false;
            }
        }

        static bool _ticking;

        /// <summary>
        /// The registry is about to accrue every passenger fleet's paid flights up to the present (a window reads them, a change of
        /// a fleet): the flights' arrivals and the tickets' departures due by then go first, each at its own time — else a window
        /// open during a warp would accrue past them (capped at the ships) and a second departure on a way would lose the flight
        /// that accrued before it. Not inside <see cref="Tick"/> itself, not before the check at load.
        /// </summary>
        internal static void CatchUp(double now)
        {
            var scenario = PassengersScenario.Instance;
            if (_ticking || scenario == null || !scenario.Checked)
                return;
            if (!scenario.TripList.Any(x => x.ArriveUT <= now) && !scenario.TicketList.Any(x => x.Active && x.NextLeg.SlotUT <= now))
                return;
            Tick(now);
        }

        static void TickOnce(double now)
        {
            var scenario = PassengersScenario.Instance;
            var reg = LoadedRegistry();
            if (scenario == null || reg == null || !scenario.Checked)
                return;
            bool tickets = scenario.TicketList.Any(t => t.Active);
            if (scenario.TripList.Count == 0 && !tickets)
                return;
            if (tickets)
                BreakNotFlying(reg);
            var stuck = new HashSet<Trip>();
            // a ticket whose departure was tried and moved to a slot still due (Q waits for an arrival) is not tried again until
            // a flight arrives: every round arrives a flight or tries a new ticket
            var tried = new HashSet<Ticket>();
            for (int guard = 0; guard < 512; guard++)
            {
                var trip = scenario.TripList.Where(x => x.ArriveUT <= now && !stuck.Contains(x)).OrderBy(x => x.ArriveUT).FirstOrDefault();
                var due = scenario.TicketList.Where(x => x.Active && x.NextLeg.SlotUT <= now && !tried.Contains(x) && !_failed.Contains(x.Id))
                    .OrderBy(x => x.NextLeg.SlotUT).ThenBy(x => x.BoughtUT).FirstOrDefault();
                if (trip == null && due == null)
                    return;
                if (trip != null && (due == null || trip.ArriveUT <= due.NextLeg.SlotUT))
                {
                    reg.AccrueSeatFlightsUpTo(trip.ArriveUT);
                    if (Trips.ArriveOne(trip))
                        tried.Clear();
                    else
                        stuck.Add(trip);
                    continue;
                }
                tried.Add(due);
                try
                {
                    reg.AccrueSeatFlightsUpTo(due.NextLeg.SlotUT);
                    Depart(reg, due, now);
                }
                catch (Exception e)
                {
                    Fail(due, e);
                }
            }
            Debug.LogError("[Homestead] passengers: the tickets' departures did not settle in one go — the rest next second");
        }

        /// <summary>A ticket's handling threw: it is skipped from then on (its kerbal and beds as they are; logged once — the check
        /// at load looks at it again), the others go on.</summary>
        static void Fail(Ticket t, Exception e)
        {
            if (t == null || !_failed.Add(t.Id))
                return;
            Debug.LogError($"[Homestead] passengers: ticket {t.Id} of {t.Kerbal} failed — left as it is and skipped until the game is " +
                           $"loaded again: {e}");
            try
            {
                Say(Localizer.Format("#LOC_Homestead_PAX_TICKET_STUCK", Kerbal(t.Kerbal)?.displayName ?? t.Kerbal));
            }
            catch (Exception)
            {
                // the log has it
            }
        }

        /// <summary>П50: every ticket with a way to go that does not fly (its route cancelled, intensity 0) breaks; a route whose
        /// ships did not read keeps it waiting.</summary>
        static void BreakNotFlying(ScenarioPersister reg)
        {
            foreach (var t in All.Where(x => x.Active && !_failed.Contains(x.Id)).ToList())
                try
                {
                    var leg = TicketRules.NotFlying(t, l => Flies(WayOf(reg, l)) || Unread(reg, l));
                    if (leg != null)
                        Break(t, Localizer.Format("#LOC_Homestead_PAX_TICKET_WHY_NOT_FLYING", leg.From, leg.To));
                }
                catch (Exception e)
                {
                    Fail(t, e);
                }
        }

        /// <summary>
        /// The departure the ticket <paramref name="due"/> is due for leaves with every ticket due by then on the same way at the
        /// node (one flight: at most what a flight takes and Q allows — the rest stay due and try the next flight at once, or
        /// move). A kerbal still flying to the node moves to the first slot after he arrives; a departure that cannot go now
        /// moves (П48) or breaks the tickets (П50: the way does not fly, the terminals let nobody through, a failure); a kerbal
        /// whose inventory may not go breaks his own ticket only.
        /// </summary>
        static void Depart(ScenarioPersister reg, Ticket due, double now)
        {
            var leg = due.NextLeg;
            double at = leg.SlotUT;
            var group = All.Where(x => x.Active && !_failed.Contains(x.Id) && x.NextLeg.SlotUT <= at
                                       && x.NextLeg.FromBody == leg.FromBody && x.NextLeg.FromBiome == leg.FromBiome
                                       && x.NextLeg.ToBody == leg.ToBody && x.NextLeg.ToBiome == leg.ToBiome)
                .OrderBy(x => x.NextLeg.SlotUT).ThenBy(x => x.BoughtUT).ToList();
            // flying to the node still (the leg before left late): the first slot after he arrives
            var flying = group.Where(t => Trips.Of(t.Kerbal) != null).ToList();
            group.RemoveAll(flying.Contains);
            ReplanAll(reg, flying, t => Trips.Of(t.Kerbal)?.ArriveUT ?? at, now, "still flying to " + leg.From);
            foreach (var t in group.Where(x => !WaitsAt(x.Kerbal, leg.FromBody, leg.FromBiome)).ToList())
            {
                group.Remove(t);
                Guard(t, () => Break(t, Localizer.Format("#LOC_Homestead_PAX_TICKET_WHY_LOST", leg.From)));
            }
            if (group.Count == 0)
                return;
            if (Unread(reg, leg))
            {
                foreach (var t in group)
                    if (_waitingUnread.Add(t.Id))
                        Debug.LogError($"[Homestead] passengers: ticket {t.Id} of {t.Kerbal}: the ships of {leg.From} <-> {leg.To} did not " +
                                       "read — it waits for a fixed save");
                return;
            }
            var w = WayOf(reg, leg);
            if (!Flies(w))
            {
                foreach (var t in group)
                    Guard(t, () => Break(t, Localizer.Format("#LOC_Homestead_PAX_TICKET_WHY_NOT_FLYING", leg.From, leg.To)));
                return;
            }
            var names = group.Select(x => x.Kerbal).ToList();
            Trips.Plan plan = null;
            // a kerbal whose inventory may not go this way breaks his own ticket; the others try again (at most once each)
            for (int round = 0; round <= group.Count && names.Count > 0; round++)
            {
                plan = Trips.Prepare(w.Lead, leg.FromBody, leg.FromBiome, names, true, at);
                if (plan.Code == TripRefusal.TooMany || plan.Code == TripRefusal.QFull)
                {
                    int allowed = Math.Min(plan.Max, plan.QFrom - plan.InFlight);
                    if (allowed >= 1 && allowed < names.Count)
                    {
                        names = names.Take(allowed).ToList();
                        plan = Trips.Prepare(w.Lead, leg.FromBody, leg.FromBiome, names, true, at);
                    }
                }
                if (plan.Code != TripRefusal.Inventory)
                    break;
                bool leaving = Trips.OnKerbin(leg.FromBody, leg.FromBiome), landing = Trips.OnKerbin(leg.ToBody, leg.ToBiome);
                foreach (var t in group.Where(x => names.Contains(x.Kerbal)).ToList())
                {
                    string why = Trips.InventoryRefusal(t.Kerbal, leaving, landing);
                    if (why == null)
                        continue;
                    names.Remove(t.Kerbal);
                    group.Remove(t);
                    Guard(t, () => Break(t, why));
                }
            }
            if (plan == null || names.Count == 0)
                return;
            if (plan.Refusal == null)
            {
                string why = Trips.Launch(plan);
                if (why == null)
                {
                    Departed(reg, group.Where(x => names.Contains(x.Kerbal)).ToList(), now);
                    // those the flight did not take stay due: the next round tries another flight at once (or moves them)
                    return;
                }
                plan.Refusal = why;
                plan.Code = TripRefusal.None;   // a failure of the launch itself
            }
            switch (plan.Code)
            {
                case TripRefusal.NotPaid:
                case TripRefusal.WindowClosed:
                case TripRefusal.Tickets:
                    // П48: the slot moves — the paid flights and the window are in the schedule
                    ReplanAll(reg, group, t => at + TicketRules.Apart, now, plan.Code.ToString());
                    return;
                case TripRefusal.QFull:
                case TripRefusal.TooMany when plan.Max >= 1:
                {
                    // П48: Q frees when a flight from the node arrives (too many with room in a flight — Q has none left: the
                    // group was cut to what it allows above)
                    double free = TripRules.FirstArrivalFrom(Trips.All, leg.FromBody, leg.FromBiome) ?? at + DaySeconds;
                    ReplanAll(reg, group, t => Math.Max(free, at + TicketRules.Apart), now, "Q full");
                    return;
                }
                case TripRefusal.NoIntensity:
                case TripRefusal.NoRoute:
                    foreach (var t in group)
                        Guard(t, () => Break(t, Localizer.Format("#LOC_Homestead_PAX_TICKET_WHY_NOT_FLYING", leg.From, leg.To)));
                    return;
                default:
                    // a flight no terminal lets through, a failure of the launch (its health, its beds): not by waiting
                    string refusal = plan.Refusal;
                    foreach (var t in group)
                        Guard(t, () => Break(t, refusal));
                    return;
            }
        }

        /// <summary>The flight left with these tickets' kerbals: first every ticket is marked (its leg departed, its bed the
        /// flight's; a ticket with no leg left goes — its flight does the rest), then a next leg planned before the arrival
        /// moves after it — each apart, a failure of one does not undo the marks.</summary>
        static void Departed(ScenarioPersister reg, List<Ticket> left, double now)
        {
            var scenario = PassengersScenario.Instance;
            foreach (var t in left)
            {
                TicketRules.Depart(t);
                if (!t.Active)
                {
                    scenario.TicketList.Remove(t);
                    _moved.Remove(t.Id);
                }
            }
            var late = left.Where(x => x.Active && Trips.Of(x.Kerbal) is Trip trip && x.NextLeg.SlotUT < trip.ArriveUT).ToList();
            ReplanAll(reg, late, t => Trips.Of(t.Kerbal)?.ArriveUT ?? now, now, "the leg before left late");
        }

        /// <summary>
        /// П48 for several tickets at once (a group bought together, those a departure could not take): each is planned anew in
        /// the order bought, with the ones not planned yet left out of the schedule — the first does not leave a flight to its
        /// partners' old slot, the next join it where it has room. <paramref name="notBefore"/> — for each ticket. A failure of
        /// one is that one's (<see cref="Fail"/>).
        /// </summary>
        static void ReplanAll(ScenarioPersister reg, IEnumerable<Ticket> tickets, Func<Ticket, double> notBefore, double now, string why)
        {
            var pending = new HashSet<Ticket>(tickets);
            foreach (var t in pending.OrderBy(x => x.BoughtUT).ToList())
            {
                Guard(t, () => Replan(reg, t, notBefore(t), now, why, pending));
                pending.Remove(t);
            }
        }

        /// <summary>Runs an action on one ticket; its exception is that ticket's (<see cref="Fail"/>), the others go on.</summary>
        static void Guard(Ticket t, Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Fail(t, e);
            }
        }

        /// <summary>
        /// П48: the ticket's legs from the next one get new slots, the first no sooner than <paramref name="notBefore"/> (nor the
        /// way's clock: after a warp the moment being caught up), each after the one before arrives; a leg that will never fly
        /// breaks the ticket (П50), one whose ships did not read leaves it as it is. The beds stay held (the path is the same).
        /// <paramref name="except"/> — the tickets left out of the schedule (this one with them).
        /// </summary>
        static void Replan(ScenarioPersister reg, Ticket t, double notBefore, double now, string why, ICollection<Ticket> except)
        {
            double start = notBefore;
            var trip = Trips.Of(t.Kerbal);
            if (trip != null)
                start = Math.Max(start, trip.ArriveUT);
            double was = t.NextLeg.SlotUT;
            var slots = new List<(TicketLeg leg, double dep, double days)>();
            for (int i = t.Next; i < t.Legs.Count; i++)
            {
                var l = t.Legs[i];
                if (Unread(reg, l))
                {
                    if (_waitingUnread.Add(t.Id))
                        Debug.LogError($"[Homestead] passengers: ticket {t.Id} of {t.Kerbal}: the ships of {l.From} <-> {l.To} did not read — " +
                                       "its slots stay until a fixed save");
                    return;
                }
                var w = WayOf(reg, l);
                if (w == null || !Time(w, Schedule(w, now, except), start, 1, out double dep, out double arr))
                {
                    Break(t, Flies(w) ? Localizer.Format("#LOC_Homestead_PAX_TICKET_WHY_NEVER", l.From, l.To)
                        : Localizer.Format("#LOC_Homestead_PAX_TICKET_WHY_NOT_FLYING", l.From, l.To));
                    return;
                }
                slots.Add((l, dep, (arr - dep) / DaySeconds));
                start = arr;
            }
            foreach (var s in slots)
            {
                s.leg.SlotUT = s.dep;
                s.leg.Days = s.days;
            }
            // logged when the reason is new: a flight stuck in its arrival moves the same tickets every second
            if (!_moved.TryGetValue(t.Id, out string last) || last != why)
            {
                _moved[t.Id] = why;
                Debug.Log($"[Homestead] passengers: ticket {t.Id} of {t.Kerbal}: {t.NextLeg.From} -> {t.NextLeg.To} moved from UT {was:F0} to " +
                          $"{t.NextLeg.SlotUT:F0} ({why}); arrives at {Node(t.FinalBody, t.FinalBiome)} at UT {start:F0}");
            }
        }

        // ------------------------------------------------------------ the check at load (2.9)

        /// <summary>
        /// 2.9 at load: a ticket whose kerbal is gone, not a crew kerbal standing Available, or not where it says (waiting at its
        /// next leg's node — a guest there, at the Space Center in the Complex — or flying to it) is dropped with what it holds;
        /// one whose held bed is at a node that did not load is kept for a fixed save; a second ticket of the same kerbal (a copied
        /// block) goes without releasing (its beds are the first's). Those waiting at the Space Center are «не на службе» again.
        /// A note of a broken ticket goes when its kerbal is gone (with a bed it still holds).
        /// </summary>
        public static void CheckAll()
        {
            var scenario = PassengersScenario.Instance;
            var reg = LoadedRegistry();
            if (scenario == null)
                return;
            _failed.Clear();
            _moved.Clear();
            _waitingUnread.Clear();
            if (reg == null)
            {
                if (scenario.TicketList.Count > 0)
                    Debug.LogError("[Homestead] passengers: no registry of depots loaded — the tickets are not checked this time");
                return;
            }
            var seen = new HashSet<string>();
            foreach (var t in scenario.TicketList.ToList())
                try
                {
                    Check(scenario, reg, t, seen);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] passengers: the check of ticket {t.Id} of {t.Kerbal} failed — left as it is: {e}");
                }
        }

        static void Check(PassengersScenario scenario, ScenarioPersister reg, Ticket t, HashSet<string> seen)
        {
            var k = Kerbal(t.Kerbal);
            if (t.Broken || !t.Active)
            {
                if (!t.Broken || k == null || k.type != ProtoCrewMember.KerbalType.Crew || k.rosterStatus == ProtoCrewMember.RosterStatus.Dead
                    || k.rosterStatus == ProtoCrewMember.RosterStatus.Missing)
                {
                    ReleaseHeld(t);
                    scenario.TicketList.Remove(t);
                }
                return;
            }
            bool nodes = t.Legs.Where(l => l.Held && !l.Departed).All(l => reg.HasEstablishedDepot(l.ToBody, l.ToBiome));
            var check = GuestRules.Check(k != null, k?.type == ProtoCrewMember.KerbalType.Crew,
                k?.rosterStatus == ProtoCrewMember.RosterStatus.Available, nodes, !seen.Add(t.Kerbal));
            if (check == GuestCheck.Twice)
            {
                scenario.TicketList.Remove(t);
                Debug.LogError($"[Homestead] passengers: a second ticket of {t.Kerbal} ({t.Id}) — dropped (its beds are the first's)");
                return;
            }
            if (check == GuestCheck.NoNode)
            {
                Debug.LogError($"[Homestead] passengers: ticket {t.Id} of {t.Kerbal}: a node it holds a bed at did not load — kept for a fixed save");
                return;
            }
            string wrong = check != GuestCheck.Ok ? check.ToString() : null;
            if (wrong == null)
            {
                var leg = t.NextLeg;
                var trip = Trips.Of(t.Kerbal);
                var guest = Guests.Of(t.Kerbal);
                if (trip != null)
                    wrong = trip.ToBody == leg.FromBody && trip.ToBiome == leg.FromBiome ? null : $"flying to {trip.ToBody}:{trip.ToBiome}, not {leg.From}";
                else if (guest != null)
                    wrong = guest.Body == leg.FromBody && guest.Biome == leg.FromBiome ? null : $"a guest of {guest.Body}:{guest.Biome}, not {leg.From}";
                else if (Trips.IsSpaceCenter(leg.FromBody, leg.FromBiome))
                    RouteCrew.OnAssignment(k);   // П49: «не на службе» until he leaves (renewed past 50 years)
                else
                    wrong = $"neither a guest of {leg.From} nor flying to it";
            }
            if (wrong == null)
                return;
            bool released = ReleaseHeld(t);
            scenario.TicketList.Remove(t);
            Debug.LogError($"[Homestead] passengers: ticket {t.Id} of {t.Kerbal} — {wrong}: dropped{(released ? "" : " (some beds NOT released)")}");
            if (k != null && Trips.Of(t.Kerbal) == null && Guests.Of(t.Kerbal) == null)
                Guests.EndAssignment(k);
        }

        static void Say(string text)
        {
            try
            {
                Messenger.DisplayMessage(text);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] passengers: a ticket's message not shown: {e.Message}");
            }
        }

        // ------------------------------------------------------------ MCP (tests)

        /// <summary>The offers for the kerbals ('|'-separated) from the node to the final one: «#i A -> B (UT, d) …, arrives in N d,
        /// price P» or why none.</summary>
        public static string McpOffers(string names, string startBody, string startBiome, string goalBody, string goalBiome)
        {
            int n = Math.Max(1, (names ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Length);
            var offers = Offers(startBody, startBiome, goalBody, goalBiome, n, out string why);
            if (offers.Count == 0)
                return "none: " + why;
            double now = FinanceScenario.Now();
            return string.Join("\n", offers.Select((o, i) => $"#{i} " + string.Join("; ", o.Path.Legs.Select(l =>
                $"{l.Edge.From} -> {l.Edge.To} leaves in {(l.DepartUT - now) / DaySeconds:F3} d, arrives in {(l.ArriveUT - now) / DaySeconds:F3} d").ToArray())
                + $"; price {o.Price:F0}").ToArray());
        }

        /// <summary>The kerbals ('|'-separated) buy the offer number <paramref name="index"/>: «ok» or why not.</summary>
        public static string McpBuy(string names, string startBody, string startBiome, string goalBody, string goalBiome, int index)
        {
            var list = (names ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var offers = Offers(startBody, startBiome, goalBody, goalBiome, Math.Max(1, list.Count), out string why);
            if (index < 0 || index >= offers.Count)
                return "no offer " + index + (why != null ? ": " + why : "");
            return Buy(list, offers[index]) ?? "ok";
        }

        /// <summary>The tickets: «kerbal: A -> B (in N d) …, next i» or «broken at X: why».</summary>
        public static string McpList()
        {
            double now = FinanceScenario.Now();
            if (All.Count == 0)
                return "no tickets";
            return string.Join("\n", All.Select(t => $"{t.Kerbal} {t.Id}: " + (t.Broken
                ? $"BROKEN at {Node(t.BrokenBody, t.BrokenBiome)} ({t.BrokenWhy}) for {Node(t.FinalBody, t.FinalBiome)}"
                : $"next {t.Next}: " + string.Join("; ", t.Legs.Select(l => $"{l.From} -> {l.To} {(l.Departed ? "departed" : $"in {(l.SlotUT - now) / DaySeconds:F3} d")}" +
                    $"{(l.Held ? " held" : "")}").ToArray()))).ToArray());
        }

        /// <summary>The kerbal's ticket cancelled: «ok» or why not.</summary>
        public static string McpCancel(string name) => Cancel(name) ?? "ok";
    }
}
