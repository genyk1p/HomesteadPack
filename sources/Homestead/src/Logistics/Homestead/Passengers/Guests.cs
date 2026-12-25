using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Passengers.Core;
using Homestead.Routes;
using HarmonyLib;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// The guests of the nodes (ECONOMY.md Б13; passenger_proposals_r4.txt П39–П45, 2.2, 2.9; порция 5-2). A crew kerbal leaves a
    /// vessel standing at a node's terminal (TerminalLanding) for the node's roster when the node has a terminal and a free bed and
    /// life support — the booking (1 Habitation + 1 LifeSupport, GuestRules.Booking) is taken from the depot for as long as he
    /// stays. Outside a vessel he is «on assignment» like a teacher of the academy (Routes.RouteCrew.OnAssignment: Available and
    /// inactive — KSP neither seats him in the editor nor makes him Missing; Kerbalism does not count him), the real flight that
    /// brought him closes (bonus and term, as a recovery: RB-13 а) and a new one starts; his Kerbalism health is kept
    /// (KerbalismHealth) and comes back when he sits in a vessel again at the terminal — reset as at home if he rested 30 days in a
    /// row in this node's roster (П43, P13 B). He leaves the node's roster for a vessel at the terminal with a free seat (П44),
    /// retires or is fired (his booking goes), or — later portions — flies a passenger route. Records are only in the save
    /// (PassengersScenario GUEST); a record that no longer holds is dropped at load with its booking (2.9).
    /// </summary>
    public static class Guests
    {
        static double DaySeconds => FlightGlobals.GetHomeBody()?.solarDayLength ?? 21600;

        static IRegistryCollection Registry() => Fleets.Module?.Registry;

        static ProtoCrewMember Kerbal(string name)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            return roster == null || string.IsNullOrEmpty(name) ? null : roster[name];
        }

        public static IReadOnlyList<Guest> All => PassengersScenario.Instance?.GuestList ?? new List<Guest>();

        public static Guest Of(string name) => All.FirstOrDefault(g => g.Name == name);

        public static List<Guest> At(string body, string biome) => All.Where(g => g.Body == body && g.Biome == biome).ToList();

        static string Node(string body, string biome) => $"{body}:{biome}";

        /// <summary>РД14 (8.5, И11а): the rest of every guest at a node with a building without its berm (<paramref name="bare"/>) is held,
        /// the others' goes on. Once a second (Radiation/BermSites.Tick).</summary>
        internal static void HoldRest(Func<string, string, bool> bare)
        {
            if (!PassengersScenario.IsLoaded || All.Count == 0) return;
            double now = Planetarium.GetUniversalTime();
            foreach (var node in All.GroupBy(g => Node(g.Body, g.Biome)))
            {
                bool hold = bare(node.First().Body, node.First().Biome);
                foreach (var g in node) GuestRules.HoldRest(g, hold, now);
            }
        }

        /// <summary>Books (n &gt; 0) or releases (n &lt; 0) the beds and life support of n guests at the node; null — done, else why
        /// not (the depot's shortfall or a missing depot; a release — a missing depot only).</summary>
        internal static string Book(string body, string biome, int n)
        {
            var reg = Registry();
            if (reg == null || !reg.TryGetDepot(body, biome, out var depot) || depot == null)
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_NO_NODE", Node(body, biome));
            if (n < 0)
            {
                // straight off the streams: a negotiation refuses a node short of beds or life support, and would keep them taken for ever
                Construction.Brigades.Release(GuestRules.Booking(-n), Node(body, biome), $"{-n} guest(s)", depot);
                return null;
            }
            var need = GuestRules.Booking(n);
            var result = depot.NegotiateConsumer(need);
            if (result is FailedNegotiationResult failed)
            {
                var missing = string.Join(", ", failed.MissingResources.Select(m => $"{m.Key} {HomesteadUnits.Format(m.Value)}").ToArray());
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_NO_BED", Node(body, biome), missing);
            }
            return null;
        }

        /// <summary>The kerbal is of a fleet ship's crew (Routes.RouteCrew), a passenger in flight (Trips), waits at the Space Center on
        /// a ticket (Tickets) or of the space center's academy (a teacher, a student; a course at a base ends with the guest's record: Drop) — on another assignment than a node's. Not known (a read failed) — yes, the safe side.</summary>
        static bool OnOtherAssignment(string name) => OtherAssignment(name) ?? true;

        static string otherAssignmentFailed;

        /// <summary>As <see cref="OnOtherAssignment"/>; null — not known: the read failed (logged once a kind — the passengers'
        /// window asks twice a second for everyone aboard).</summary>
        static bool? OtherAssignment(string name)
        {
            try
            {
                if (Registry() is ScenarioPersister reg && reg.FleetShips().Any(s => s.CrewNames.Contains(name)))
                    return true;
                if (Trips.Of(name) != null)   // a passenger in flight (порция 5-4)
                    return true;
                if (Tickets.WaitsAtSpaceCenter(name))   // waits at the Space Center on a ticket, «не на службе» (П49, порция 5-6)
                    return true;
                var training = Training.TrainingScenario.Instance;
                return training != null && (training.IsTeacher(name) || training.CourseOfStudent(name) != null);
            }
            catch (Exception e)
            {
                if (otherAssignmentFailed != e.Message)
                {
                    otherAssignmentFailed = e.Message;
                    Debug.LogError($"[Homestead] passengers: whether {name} is on another assignment not known (taken as yes; logged once a kind): {e}");
                }
                return null;
            }
        }

        /// <summary>A guest's record went while he stays in the roster: his node's assignment ends too, unless another one holds
        /// him (a fleet ship, a flight, the academy) — else he would stay inactive with nobody to end it.</summary>
        internal static void EndAssignment(ProtoCrewMember k)
        {
            if (k == null || k.rosterStatus == ProtoCrewMember.RosterStatus.Dead)
                return;
            if (k.rosterStatus == ProtoCrewMember.RosterStatus.Assigned || !OnOtherAssignment(k.name))
                RouteCrew.OffAssignment(k);
        }

        /// <summary>Home without a ship of his own: the flags, orbits and landings of the flight he came to the bases with count now, as after a recovery. Else they waited in the journal of
        /// the flight until his next one was recovered.</summary>
        internal static void CloseJournal(ProtoCrewMember k)
        {
            if (k?.flightLog == null || k.flightLog.Count == 0) return;
            try
            {
                int was = k.experienceLevel;
                k.ArchiveFlightLog();
                Debug.Log($"[Homestead] passengers: {k.name} home, the journal of the flight closed: experience {k.experience:0.#}, level {was} -> {k.experienceLevel}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the journal of the flight of {k.name} not closed, it counts after the next recovery: {e}");
            }
        }

        // ------------------------------------------------------------ over the roads (rules_training.txt ТУ15)

        static string R(string key, params object[] args) => Localizer.Format("#LOC_Homestead_PAX_ROAD_" + key, args);

        /// <summary>The nodes a guest of this one may go to over the roads and ropeways: joined with it by ready pieces, through any number of bases; the space center too. Empty — none, or the
        /// roads are switched off. Builds the network of the body: once a refresh, not once a guest.</summary>
        internal static List<string> RoadGoals(string body, string biome)
        {
            if (!Roads.RoadSites.On || !Roads.RoadNets.Has(body)) return new List<string>();
            var net = Roads.RoadNets.Of(body);
            if (net == null) return new List<string>();
            var reg = Registry();
            return net.Component(biome).Where(b => b != biome && (Trips.IsSpaceCenter(body, b) || reg != null && reg.TryGetDepot(body, b, out var d) && d is Depot to && to.IsEstablished))
                .OrderBy(b => b, StringComparer.Ordinal).ToList();
        }

        /// <summary>Why the guest cannot go over the roads at all now, for the player; null — he can, to any of <see cref="RoadGoals"/> with a bed.</summary>
        internal static string RoadRefusal(Guest g)
        {
            if (!PassengersScenario.IsLoaded) return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
            string title = Kerbal(g.Name)?.displayName ?? g.Name;
            string course = Training.TrainingScenario.BusyAt(g.Body, g.Biome, g.Name);
            if (course != null) return course;
            if (Tickets.Holds(g.Name)) return Localizer.Format("#LOC_Homestead_Live_HasTicket", title);
            return Trips.Free(g) ? null : Localizer.Format("#LOC_Homestead_PAX_GUEST_NONE", title);
        }

        /// <summary>
        /// The guest goes over the roads to the node <paramref name="to"/> of the same body: at once and for nothing (ТУ15). His bed and life support are taken there, then given back here; his
        /// dose and stress go with him, the 30 days of rest begin anew. To the space center — home, as a flight brings him: no bed there, his record is closed, Kerbalism resets him; refused only
        /// when the Complex holds more than it may. Null — done (<paramref name="said"/>), else why not: nothing changed.
        /// </summary>
        public static string MoveByRoad(string name, string to, out string said)
        {
            said = null;
            var g = Of(name);
            var k = Kerbal(name);
            if (g == null || k == null) return Localizer.Format("#LOC_Homestead_PAX_GUEST_NONE", k?.displayName ?? name);
            string why = RoadRefusal(g);
            if (why != null) return why;
            if (!Roads.RoadSites.On) return Localizer.Format("#LOC_Homestead_Road_Off");
            if (!RoadGoals(g.Body, g.Biome).Contains(to)) return R("NONE", Node(g.Body, to));
            string from = g.Biome, body = g.Body;
            double now = Planetarium.GetUniversalTime();
            if (Trips.IsSpaceCenter(body, to))
            {
                if (FinanceScenario.ComplexOver()) return Localizer.Format("#LOC_Homestead_Live_NoRoom");
                Book(body, from, -1);   // a failure is logged there
                PassengersScenario.Instance.GuestList.Remove(g);
                EndAssignment(k);
                if (KerbalismHealth.Present) KerbalismHealth.Restore(name, null, true);
                CloseJournal(k);
                CrewBook.StartFlight(name);
                said = R("HOME", k.displayName);
            }
            else
            {
                why = Book(body, to, 1);
                if (why != null) return why;
                Book(body, from, -1);
                g.Biome = to;
                g.SinceUT = g.RestSinceUT = now;
                g.RestHeldUT = -1;   // the hold of the node he left, before that of the new one (Cr2-6)
                GuestRules.HoldRest(g, Radiation.BermSites.HoldsRest(body, to), now);
                said = R("DONE", k.displayName, Node(body, to));
            }
            Debug.Log($"[Homestead] passengers: {name} went over the roads from {Node(body, from)} to {Node(body, to)}");
            Diagnostics.CareerEvents.Fire("guest_road", () => Diagnostics.CareerEvents.F("kerbal", name, "from", Node(body, from), "to", Node(body, to)));
            return null;
        }

        /// <summary>Tests (MCP): the guest's «По дороге».</summary>
        public static string McpRoad(string name, string to)
        {
            var g = Of(name);
            if (g == null) return "no guest " + name;
            string goals = string.Join(", ", RoadGoals(g.Body, g.Biome).ToArray());
            return (MoveByRoad(name, to, out string said) ?? said) + "\ngoals were: " + goals;
        }

        /// <summary>Tests (MCP): what the kerbal did in the flight he is in («Orbit:Mun,Land:Mun»), not closed yet.</summary>
        public static string McpFlying(string name, string entries)
        {
            var k = Kerbal(name);
            if (k == null) return "no kerbal " + name;
            foreach (string e in entries.Split(','))
            {
                var bits = e.Split(':');
                k.flightLog.AddEntry(new FlightLog.Entry(k.flightLog.Flight, bits[0].Trim(), bits.Length > 1 ? bits[1].Trim() : "Kerbin"));
            }
            return $"{name}: {k.flightLog.Count} in the journal, experience {k.experience}, level {k.experienceLevel}";
        }

        // ------------------------------------------------------------ entering the node's roster (П43)

        /// <summary>Why <paramref name="kerbal"/> cannot leave <paramref name="vessel"/> for the roster of the node it stands in, or
        /// null; <paramref name="body"/>:<paramref name="biome"/> — the node.</summary>
        public static string EnterRefusal(Vessel vessel, ProtoCrewMember kerbal, out string body, out string biome)
        {
            body = vessel?.mainBody?.name;
            biome = null;
            if (!PassengersScenario.IsLoaded)
                return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
            if (vessel == null || kerbal == null || !vessel.GetVesselCrew().Contains(kerbal))
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_NOT_ABOARD", kerbal?.displayName ?? "?");
            if (kerbal.type != ProtoCrewMember.KerbalType.Crew)
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_NOT_CREW", kerbal.displayName);
            // on EVA or in an external seat he sits in his own EVA part: taking him out would leave an empty EVA vessel
            if (vessel.isEVA || vessel.parts.Any(p => p.protoModuleCrew.Contains(kerbal) && p.FindModuleImplementing<KerbalEVA>() != null))
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_EVA", kerbal.displayName);
            if (Of(kerbal.name) != null)
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_ALREADY", kerbal.displayName);
            switch (OtherAssignment(kerbal.name))
            {
                case true:
                    return Localizer.Format("#LOC_Homestead_PAX_GUEST_OTHER_ASSIGNMENT", kerbal.displayName);
                case null:
                    return Localizer.Format("#LOC_Homestead_PAX_GUEST_NOT_CHECKED", kerbal.displayName);
            }
            // Н5: a passenger of a sample on its way to B stays aboard until the vessel connects at B (decided by the developer:
            // refused rather than counted as gone — the player would lose the sample by one press)
            if (Breakdowns.PassengerOnTheWay(vessel, kerbal.name))
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_SAMPLE_ON_WAY", kerbal.displayName);
            biome = Homestead_AbstractPartModule.GetVesselBiome(vessel);
            // the Space Center has no guests: its kerbals live in the Astronaut Complex (a sample landing there sends them home)
            if (body == FlightGlobals.GetHomeBodyName() && biome == "KSC")
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_AT_KSC");
            var reg = Registry();
            if (reg == null || string.IsNullOrEmpty(biome) || !reg.HasEstablishedDepot(body, biome))
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_NOT_AT_NODE");
            if (!PassengersScenario.HasTerminal(body, biome))
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_NO_TERMINAL", Node(body, biome));
            if (TerminalLanding.Check(vessel, body, biome, out var why) != Landing.Ok)
                return why;
            return null;
        }

        /// <summary>П43: <paramref name="kerbal"/> leaves <paramref name="vessel"/> for the node's roster. Null — done, else why not
        /// (nothing changed).</summary>
        public static string Enter(Vessel vessel, ProtoCrewMember kerbal)
        {
            var why = EnterRefusal(vessel, kerbal, out var body, out var biome);
            if (why != null)
                return why;
            var health = KerbalismHealth.Save(kerbal.name, out bool healthFailed);
            if (healthFailed)
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_HEALTH_FAILED", kerbal.displayName);
            why = Book(body, biome, 1);
            if (why != null)
                return why;
            var part = vessel.parts.FirstOrDefault(p => p.protoModuleCrew.Contains(kerbal));
            try
            {
                if (part == null)
                    throw new InvalidOperationException("no part of the vessel holds him");
                part.RemoveCrewmember(kerbal);
                kerbal.seat = null;
                kerbal.seatIdx = -1;
            }
            catch (Exception e)
            {
                Book(body, biome, -1);   // a failure is logged there
                Debug.LogError($"[Homestead] passengers: {kerbal.name} could not leave {vessel.vesselName}: {e}");
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_FAILED", kerbal.displayName);
            }
            RouteCrew.OnAssignment(kerbal);
            double now = Planetarium.GetUniversalTime();
            var entered = new Guest { Name = kerbal.name, Body = body, Biome = biome, SinceUT = now, RestSinceUT = now, Health = health };
            GuestRules.HoldRest(entered, Radiation.BermSites.HoldsRest(body, biome), now);
            PassengersScenario.Instance.GuestList.Add(entered);
            bool closed = CrewBook.CloseFlight(kerbal);
            vessel.CrewListSetDirty();
            RefreshPortraits(vessel);
            Debug.Log($"[Homestead] passengers: {kerbal.name} ({kerbal.trait} {kerbal.experienceLevel}★) left {vessel.vesselName} for the roster of " +
                      $"{Node(body, biome)}: booked 1 Habitation + 1 LifeSupport, health {(health != null ? "kept" : "not kept (no Kerbalism data)")}, " +
                      (closed ? "flight closed" : "no flight closed (FlightTracker not reachable)"));
            Messenger.DisplayMessage(Localizer.Format(health != null ? "#LOC_Homestead_PAX_GUEST_ENTERED" : "#LOC_Homestead_PAX_GUEST_ENTERED_NO_HEALTH",
                kerbal.displayName, Node(body, biome)));
            return null;
        }

        // ------------------------------------------------------------ leaving it for a vessel (П44)

        /// <summary>Why the guest <paramref name="name"/> cannot sit in <paramref name="vessel"/>, or null; <paramref name="part"/> —
        /// the part with a free seat.</summary>
        public static string ExitRefusal(string name, Vessel vessel, out Part part, out Guest guest)
        {
            part = null;
            guest = Of(name);
            if (!PassengersScenario.IsLoaded)
                return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
            if (guest == null)
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_NONE", Kerbal(name)?.displayName ?? name);
            var k = Kerbal(name);
            if (k != null && k.rosterStatus != ProtoCrewMember.RosterStatus.Available)
            {
                // seated (or lost) by another way since he came: no guest any more — not into a second vessel
                Drop(guest, $"{k.rosterStatus} when asked to leave");
                EndAssignment(k);
                guest = null;
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_NONE", k.displayName);
            }
            string course = Training.TrainingScenario.BusyAt(guest.Body, guest.Biome, name);   // ТУ11
            if (course != null) return course;
            if (vessel == null || vessel.mainBody == null || vessel.mainBody.name != guest.Body
                || Homestead_AbstractPartModule.GetVesselBiome(vessel) != guest.Biome)
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_OTHER_NODE", Node(guest.Body, guest.Biome));
            if (TerminalLanding.Check(vessel, guest.Body, guest.Biome, out var why) != Landing.Ok)
                return why;
            part = vessel.parts.FirstOrDefault(p => p.CrewCapacity > p.protoModuleCrew.Count);
            if (part == null)
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_NO_SEAT", vessel.vesselName);
            return null;
        }

        /// <summary>П44: the guest <paramref name="name"/> sits in <paramref name="vessel"/>. Null — done, else why not.</summary>
        public static string Exit(string name, Vessel vessel)
        {
            var why = ExitRefusal(name, vessel, out var part, out var guest);
            if (why != null)
                return why;
            var kerbal = Kerbal(name);
            if (kerbal == null)
            {
                Drop(guest, "not in the roster");
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_NONE", name);
            }
            RouteCrew.OffAssignment(kerbal);
            try
            {
                part.AddCrewmember(kerbal);
                if (!part.protoModuleCrew.Contains(kerbal))
                    throw new InvalidOperationException("the part did not take him");
            }
            catch (Exception e)
            {
                if (part.protoModuleCrew.Contains(kerbal))
                    part.RemoveCrewmember(kerbal);
                RouteCrew.OnAssignment(kerbal);
                Debug.LogError($"[Homestead] passengers: {name} could not sit in {vessel.vesselName}: {e}");
                return Localizer.Format("#LOC_Homestead_PAX_GUEST_FAILED", kerbal.displayName);
            }
            try
            {
                kerbal.seat?.SpawnCrew();   // his IVA kerbal: the portrait and EVA without a reload (as Crew Manifest does)
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] passengers: {name}'s IVA not made, he shows after a reload: {e.Message}");
            }
            double now = Planetarium.GetUniversalTime();
            bool rested = GuestRules.Rested(guest, now, DaySeconds);
            var kept = guest.Health as ConfigNode;
            bool health = KerbalismHealth.Present && KerbalismHealth.Restore(name, kept, rested);
            CrewBook.StartFlight(name);
            Drop(guest, null);
            Tickets.Gone(name, "left the node for a vessel");   // П50: his ticket goes with everything it holds
            vessel.CrewListSetDirty();
            RefreshPortraits(vessel);
            string how = !health ? "not put back (as Kerbalism has it)" : rested ? "reset (rested)" : kept != null ? "as kept" : "as Kerbalism has it (no copy)";
            Debug.Log($"[Homestead] passengers: {name} left the roster of {Node(guest.Body, guest.Biome)} for {vessel.vesselName} after " +
                      $"{(now - guest.SinceUT) / DaySeconds:F1} days: health {how}");
            Messenger.DisplayMessage(Localizer.Format(!health || (!rested && kept == null) ? "#LOC_Homestead_PAX_GUEST_LEFT_NO_HEALTH"
                : rested ? "#LOC_Homestead_PAX_GUEST_LEFT_RESTED" : "#LOC_Homestead_PAX_GUEST_LEFT", kerbal.displayName, vessel.vesselName));
            return null;
        }

        // ------------------------------------------------------------ leaving it aboard a ship of the node's yard (РС21)

        /// <summary>
        /// РС21, Y-10 (Yard.YardOrders.Launch, before the ship's vessel is made): the guest's Kerbalism health as at any leaving
        /// (ФН53: reset after 30 days of rest in a row, else the copy kept when he came), never «rescued» — else the new vessel
        /// gets Kerbalism's rescue supplies and is not simulated at first. <paramref name="rested"/> — reset; <paramref name="kept"/>
        /// — the copy was there. False — not put back (Kerbalism missing, or KSP.log says why): he has what Kerbalism gives him.
        /// </summary>
        internal static bool HealthAtLeaving(Guest guest, out bool rested, out bool kept)
        {
            rested = GuestRules.Rested(guest, Planetarium.GetUniversalTime(), DaySeconds);
            kept = guest.Health is ConfigNode;
            return KerbalismHealth.Present && KerbalismHealth.Restore(guest.Name, guest.Health as ConfigNode, rested);
        }

        /// <summary>РС21: the guest sits in the vessel of a ship of the node's yard just made (the launch seated him from its
        /// snapshot): his record and booking go, a new flight starts, a ticket (none: the launch refuses holders) goes too.</summary>
        internal static void LeftAboard(Guest guest, string vesselName)
        {
            bool started = CrewBook.StartFlight(guest.Name);
            bool freed = Drop(guest, null);
            Tickets.Gone(guest.Name, "left the node aboard a ship of its yard");
            Debug.Log($"[Homestead] passengers: {guest.Name} left the roster of {Node(guest.Body, guest.Biome)} aboard «{vesselName}» of its yard " +
                      $"after {(Planetarium.GetUniversalTime() - guest.SinceUT) / DaySeconds:F1} days" +
                      (freed ? "" : "; booking NOT released") + (started ? "" : "; no flight started (FlightTracker not reachable)"));
        }

        static void RefreshPortraits(Vessel vessel)
        {
            try
            {
                KSP.UI.Screens.Flight.KerbalPortraitGallery.Instance?.StartRefresh(vessel);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] passengers: the crew portraits not refreshed: {e.Message}");
            }
        }

        // ------------------------------------------------------------ the record goes

        /// <summary>The guest's record and its booking go. <paramref name="why"/> — for the log (null: he left for a vessel).
        /// False — the booking could not be released (logged as an error by Book).</summary>
        static bool Drop(Guest guest, string why)
        {
            // first of all: his courses, as a pupil and as a teacher (a star that is due is given only to a guest)
            Training.TrainingScenario.GuestLeaves(guest.Body, guest.Biome, guest.Name);
            PassengersScenario.Instance?.GuestList.Remove(guest);
            var released = Book(guest.Body, guest.Biome, -1);
            if (why != null)
                Debug.Log($"[Homestead] passengers: guest {guest.Name} of {Node(guest.Body, guest.Biome)} dropped ({why})" +
                          (released != null ? "; booking NOT released" : "; booking released"));
            return released == null;
        }

        /// <summary>A guest is gone from the roster for good (retired, fired, dead by another mod): his record and booking go,
        /// the player is told.</summary>
        public static void Gone(ProtoCrewMember kerbal, string why)
        {
            var guest = kerbal == null ? null : Of(kerbal.name);
            if (guest == null)
                return;
            bool freed = Drop(guest, why);
            EndAssignment(kerbal);
            Messenger.DisplayMessage(Localizer.Format(freed ? "#LOC_Homestead_PAX_GUEST_GONE" : "#LOC_Homestead_PAX_GUEST_GONE_HELD",
                kerbal.displayName, Node(guest.Body, guest.Biome)));
        }

        /// <summary>2.9: at load every record is checked against the roster and the nodes; one that does not hold goes with its
        /// booking (logged); the others' assignment is prolonged (RouteCrew.OnAssignment renews it past 50 years).</summary>
        public static void CheckAll()
        {
            var scenario = PassengersScenario.Instance;
            if (scenario == null)
                return;
            var reg = Registry();
            if (reg == null || (reg is ScenarioPersister persister && !persister.IsLoaded))
            {
                Debug.LogError("[Homestead] passengers: no registry of depots loaded — the guests are not checked this time");
                return;
            }
            var seen = new HashSet<string>();
            foreach (var g in scenario.GuestList.ToList())
            {
                var k = Kerbal(g.Name);
                var check = GuestRules.Check(k != null, k?.type == ProtoCrewMember.KerbalType.Crew,
                    k?.rosterStatus == ProtoCrewMember.RosterStatus.Available, reg.HasEstablishedDepot(g.Body, g.Biome), !seen.Add(g.Name));
                if (check == GuestCheck.Ok)
                {
                    RouteCrew.OnAssignment(k);
                    continue;
                }
                if (check == GuestCheck.Twice)
                {
                    // only a copied GUEST block makes a second record (Enter refuses one): it brought no booking of its own
                    scenario.GuestList.Remove(g);
                    Debug.LogError($"[Homestead] passengers: a second record of the guest {g.Name} — dropped (its booking is the first's)");
                    continue;
                }
                if (check == GuestCheck.NoNode)
                {
                    // a depot that did not read is kept by the registry with its streams (UnreadDepots): its guests wait for it
                    Debug.LogError($"[Homestead] passengers: the guest {g.Name}: no depot {Node(g.Body, g.Biome)} loaded — the record is " +
                                   "kept for a fixed save, he stays on assignment");
                    continue;
                }
                Debug.LogError($"[Homestead] passengers: the guest {g.Name} of {Node(g.Body, g.Biome)} — {check} " +
                               $"({(k == null ? "no kerbal" : $"{k.type}, {k.rosterStatus}, inactive {k.inactive}")}): the record goes");
                Drop(g, check.ToString());
                EndAssignment(k);
            }
        }

        // ------------------------------------------------------------ MCP (tests)

        /// <summary>The guests: «name node since days, rest left days, health kept|none».</summary>
        public static string McpList()
        {
            double now = Planetarium.GetUniversalTime();
            if (All.Count == 0)
                return "no guests";
            return string.Join("; ", All.Select(g =>
                $"{g.Name} at {Node(g.Body, g.Biome)} {(now - g.SinceUT) / DaySeconds:F2} d, rest left {GuestRules.RestLeftDays(g, now, DaySeconds):F2} d{(g.RestHeldUT >= 0 ? " (held)" : "")}, " +
                $"health {(g.Health != null ? "kept" : "none")}").ToArray());
        }

        /// <summary>The kerbal of the active vessel enters its node's roster: «ok» or the refusal.</summary>
        public static string McpEnter(string name) => Enter(FlightGlobals.ActiveVessel, Kerbal(name)) ?? "ok";

        /// <summary>The guest sits in the active vessel: «ok» or the refusal.</summary>
        public static string McpExit(string name) => Exit(name, FlightGlobals.ActiveVessel) ?? "ok";

        /// <summary>Tests: a kerbal of the Space Center is a guest of the node at once, without a ship.</summary>
        public static string McpArrive(string name, string body, string biome)
        {
            var k = Kerbal(name);
            if (k == null || Of(name) != null || !Training.TrainingRules.IsFree(k)) return "not free";
            string why = Book(body, biome, 1);
            if (why != null) return why;
            double now = Planetarium.GetUniversalTime();
            RouteCrew.OnAssignment(k);
            PassengersScenario.Instance.GuestList.Add(new Guest { Name = name, Body = body, Biome = biome, SinceUT = now, RestSinceUT = now, Health = KerbalismHealth.Save(name) });
            return "ok";
        }

        /// <summary>Tests: the guest's rest started <paramref name="days"/> earlier (the 30 days without waiting).</summary>
        public static string McpRestedFor(string name, double days)
        {
            var g = Of(name);
            if (g == null) return "no such guest";
            g.RestSinceUT = Planetarium.GetUniversalTime() - days * DaySeconds;
            g.RestHeldUT = -1;
            return "ok";
        }
    }

    /// <summary>
    /// Н2 (Б13): a kerbal «on assignment» (inactive: a guest, a route's crew, a teacher) is not seated by another way than his
    /// own — the game's GetNextAvailableKerbal skips him (a postfix: the stock code checks Available only; Crew Manifest's
    /// «fill» and the stock seating use it), and Crew Manifest's «Add» of a roster kerbal refuses him (a prefix, if Crew Manifest
    /// is there). A guest found in a vessel all the same (another mod) — the check at load drops his record (2.9).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class InactiveSeating : MonoBehaviour
    {
        void Start()
        {
            var harmony = new Harmony("Homestead.Passengers");
            try
            {
                var next = AccessTools.Method(typeof(KerbalRoster), nameof(KerbalRoster.GetNextAvailableKerbal));
                if (next == null)
                    Debug.LogWarning("[Homestead] passengers: KerbalRoster.GetNextAvailableKerbal not found — kerbals on assignment may be seated by it");
                else
                    harmony.Patch(next, postfix: new HarmonyMethod(typeof(InactiveSeating), nameof(NextPostfix)));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: GetNextAvailableKerbal not patched — kerbals on assignment may be seated by it: {e}");
            }
            try
            {
                var controller = AccessTools.TypeByName("CrewManifest.ManifestController");
                if (controller == null)
                    return;   // no Crew Manifest
                var add = AccessTools.Method(controller, "AddCrew", new[] { typeof(Part), typeof(ProtoCrewMember), typeof(bool) });
                if (add == null)
                {
                    Debug.LogWarning("[Homestead] passengers: Crew Manifest's AddCrew(Part, ProtoCrewMember, bool) not found — its «Add» may seat kerbals on assignment");
                    return;
                }
                harmony.Patch(add, prefix: new HarmonyMethod(typeof(InactiveSeating), nameof(AddPrefix)));
                Debug.Log("[Homestead] passengers: kerbals on assignment are not seated by GetNextAvailableKerbal or Crew Manifest's «Add»");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: Crew Manifest's AddCrew not patched — its «Add» may seat kerbals on assignment: {e}");
            }
        }

        static void NextPostfix(KerbalRoster __instance, ProtoCrewMember.KerbalType type, ref ProtoCrewMember __result)
        {
            if (__result == null || !__result.inactive)
                return;   // the stock choice; an inactive one (on assignment or blacked out) is not given for a seat
            try
            {
                // the stock code returns the last Available kerbal of the type: the same among those not on assignment
                __result = __instance.Kerbals(type, ProtoCrewMember.RosterStatus.Available).LastOrDefault(k => !k.inactive);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: GetNextAvailableKerbal's choice of a kerbal on assignment not replaced: {e}");
            }
        }

        static bool AddPrefix(ProtoCrewMember kerbal)
        {
            // only an assignment (inactive for decades); a blackout from g-forces is inactive for seconds and must move freely
            if (kerbal == null || !kerbal.inactive || kerbal.inactiveTimeEnd < Planetarium.GetUniversalTime() + 86400 * 365)
                return true;
            var guest = Guests.Of(kerbal.name);
            ScreenMessages.PostScreenMessage(guest != null
                ? Localizer.Format("#LOC_Homestead_PAX_GUEST_NOT_SEATED", kerbal.displayName, $"{guest.Body}:{guest.Biome}")
                : Localizer.Format("#LOC_Homestead_PAX_ON_ASSIGNMENT_NOT_SEATED", kerbal.displayName), 6f, ScreenMessageStyle.UPPER_CENTER);
            return false;
        }
    }
}
