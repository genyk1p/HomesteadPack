using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Routes.Core;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// The crew of a fleet ship (порция 4-3б; ECONOMY.md 7е, Б6–Б8, Б13 «Статус», RB-13 а, Н3). When the ship's vessel leaves the
    /// game for its route, its kerbals are taken off it first and stay in the roster «on assignment»: Available and inactive for
    /// 100 years, as a teacher of the academy (Training/TrainingScenario) — neither the stock crew dialog nor the ships window's
    /// crew picker takes them (KSP gives an inactive kerbal no control and no EVA), KSP never
    /// makes them Missing (never Assigned without a vessel). Taken off before the vessel is removed (Kerbalism erases the crew of a
    /// terminated vessel); their Kerbalism data (dose, stress …) is copied into the ship's snapshot and put back when they sit in
    /// the returned vessel (Б13 P13 B: Kerbalism resets every kerbal outside a vessel whenever any vessel is destroyed). Only
    /// crew fly a route: a tourist or a rescued kerbal aboard refuses the scoring (a tourist on assignment fails his tourism
    /// contract). The real flight that brought them closes (bonus and term, as a recovery) and a new one starts (the route's time is
    /// no flight). When the vessel comes back (taken out, cancelled), they sit in their seats of the snapshot again and a new
    /// flight starts. A kerbal of a fleet ship who retires is replaced by a new 0★ of his profession, also on assignment.
    /// Their life support is the fleet's reserve of LifeSupport at depot A (FleetMath.Reserves).
    /// </summary>
    public static class RouteCrew
    {
        const double AssignmentYears = 100;

        /// <summary>A kerbal on a route's assignment: Available, inactive for 100 years (a call past 50 sets 100 again).</summary>
        public static void OnAssignment(ProtoCrewMember k)
        {
            if (k.rosterStatus != ProtoCrewMember.RosterStatus.Available)
                k.rosterStatus = ProtoCrewMember.RosterStatus.Available;
            double now = Planetarium.GetUniversalTime();
            double year = KSPUtil.dateTimeFormatter.Year;
            if (!k.inactive || k.inactiveTimeEnd < now + year * AssignmentYears / 2)
            {
                k.inactiveTimeEnd = now + year * AssignmentYears;
                k.inactive = true;
            }
        }

        /// <summary>Off assignment: inactive cleared (the caller seats him or makes him Available).</summary>
        public static void OffAssignment(ProtoCrewMember k)
        {
            k.inactive = false;
            k.inactiveTimeEnd = 0;
        }

        /// <summary>The kerbal by name, of any type (crew, tourist, the unowned kerbal of a rescue contract), or null.</summary>
        static ProtoCrewMember Kerbal(string name)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            return roster == null || string.IsNullOrEmpty(name) ? null : roster[name];
        }

        /// <summary>
        /// The ship's crew aboard <paramref name="pv"/> (the vessel leaving for its route, not loaded) off it and on assignment;
        /// the flight that brought each of them closes and a new one starts. Called right before the vessel leaves the game. False
        /// (nothing changed) — a kerbal aboard is not of the ship's crew (boarded after scoring): the vessel must not go with him.
        /// A kerbal of the ship's crew who left the vessel since the scoring: on assignment if he is at the Space Center, else an
        /// error in the log (his seat stays empty when the ship comes back).
        /// </summary>
        public static List<string> TakeOff(ProtoVessel pv, FleetShip ship, ConfigNode snapshot)
        {
            var aboard = pv.GetVesselCrew().ToList();   // a copy: pv.RemoveCrew below empties the vessel's own list
            var strangers = aboard.Where(k => !ship.CrewNames.Contains(k.name) || k.type != ProtoCrewMember.KerbalType.Crew)
                .Select(k => k.displayName).ToList();
            if (strangers.Count > 0)
            {
                Debug.LogError($"[Homestead] routes: ship «{ship.Name}»: {string.Join(", ", strangers)} aboard but not of its crew " +
                               $"({(ship.CrewNames.Count == 0 ? "none" : string.Join(", ", ship.CrewNames))}) — its vessel is not removed until they leave");
                return strangers;
            }
            foreach (var part in pv.protoPartSnapshots)
                foreach (var k in part.protoModuleCrew.ToList())
                {
                    // off the part and off the vessel's own list (ProtoVessel keeps one of its own: Kerbalism's VesselTerminated
                    // reads it and erases whom it finds — the part alone is not enough, seen in the game)
                    part.RemoveCrew(k);
                    pv.RemoveCrew(k);
                    k.seat = null;
                    k.seatIdx = -1;
                    OnAssignment(k);
                    KeepKerbalismData(snapshot, k.name);
                    bool closed = CrewBook.CloseFlight(k);
                    Debug.Log($"[Homestead] routes: ship «{ship.Name}»: {k.name} ({k.trait} {k.experienceLevel}★) off the vessel, on assignment" +
                              (closed ? ", flight closed" : " (FlightTracker not reachable: no flight closed)"));
                }
            foreach (var name in ship.CrewNames.Where(n => !aboard.Any(k => k.name == n)))
            {
                var k = Kerbal(name);
                if (Passengers.Guests.Of(name) != null)
                    Debug.LogError($"[Homestead] routes: ship «{ship.Name}»: {name} of its crew is a guest of a node — not on the ship's " +
                                   "assignment; his seat stays empty when the ship comes back");
                else if (k != null && k.rosterStatus == ProtoCrewMember.RosterStatus.Available)
                {
                    OnAssignment(k);
                    Debug.LogWarning($"[Homestead] routes: ship «{ship.Name}»: {name} of its crew was not aboard when it left (at the Space " +
                                     "Center) — on assignment with the ship all the same");
                }
                else
                    Debug.LogError($"[Homestead] routes: ship «{ship.Name}»: {name} of its crew was not aboard when it left and is " +
                                   $"{(k == null ? "not in the roster" : k.rosterStatus.ToString())} — not on assignment; his seat stays empty when the ship comes back");
            }
            return strangers;
        }

        /// <summary>
        /// Before the ship's vessel is made from <paramref name="snapshot"/> (its copy, see Fleets.Spawn): the crew off assignment, so
        /// the vessel's load seats them (Assigned); a seat whose kerbal is gone from the roster (or not Available) is emptied in
        /// the copy. Returns who goes aboard; <see cref="Aboard"/> after the vessel is made, <see cref="Undo"/> if it is not.
        /// </summary>
        public static List<ProtoCrewMember> Prepare(FleetShip ship, ConfigNode snapshot, out ConfigNode crewData)
        {
            // the crew's Kerbalism data goes back after the vessel is made (Aboard); the game does not know the node
            crewData = snapshot.GetNode(CrewDataNode);
            snapshot.RemoveNodes(CrewDataNode);
            var going = new List<ProtoCrewMember>();
            foreach (var part in snapshot.GetNodes("PART"))
            {
                var names = part.GetValues("crew");
                if (names.Length == 0)
                    continue;
                part.RemoveValues("crew");
                foreach (var name in names)
                {
                    var k = Kerbal(name);
                    // only a kerbal on assignment: one who never left with the ship (free at the Space Center, flying elsewhere)
                    // keeps his own life
                    if (k == null || k.rosterStatus != ProtoCrewMember.RosterStatus.Available || !k.inactive)
                    {
                        Debug.LogWarning($"[Homestead] routes: ship «{ship.Name}»: {name} of its snapshot is " +
                                         $"{(k == null ? "not in the roster" : k.inactive ? k.rosterStatus.ToString() : k.rosterStatus + ", not on assignment")} — his seat stays empty");
                        continue;
                    }
                    OffAssignment(k);
                    // Assigned before the load seats him: ProtoPartSnapshot.Load warns of a kerbal «found inside a part» otherwise
                    k.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                    part.AddValue("crew", name);
                    going.Add(k);
                }
            }
            return going;
        }

        /// <summary>
        /// The vessel <paramref name="back"/> is made: a new flight starts for each kerbal it seated (Б8). One the load did not seat
        /// is Available again (Assigned without a vessel KSP would make Missing); a kerbal of the ship's crew without a seat in the
        /// snapshot (a replacement whose seat was not written) is off assignment — no ship holds him any more.
        /// </summary>
        public static void Aboard(FleetShip ship, List<ProtoCrewMember> going, Vessel back, ConfigNode crewData)
        {
            var seated = back?.GetVesselCrew() ?? new List<ProtoCrewMember>();
            foreach (var k in going)
            {
                if (!seated.Contains(k))
                {
                    k.rosterStatus = ProtoCrewMember.RosterStatus.Available;
                    Debug.LogError($"[Homestead] routes: ship «{ship.Name}»: {k.name} was not seated by the vessel's load — Available at the Space Center");
                    continue;
                }
                RestoreKerbalismData(crewData, k.name);
                bool started = CrewBook.StartFlight(k.name);
                Debug.Log($"[Homestead] routes: ship «{ship.Name}»: {k.name} back aboard ({k.rosterStatus})" +
                          (started ? ", flight started" : " (FlightTracker not reachable: no flight started)"));
            }
            foreach (var name in ship.CrewNames.Where(n => !going.Any(k => k.name == n)))
            {
                var k = Kerbal(name);
                if (k != null && k.inactive && k.rosterStatus == ProtoCrewMember.RosterStatus.Available)
                {
                    OffAssignment(k);
                    Debug.LogWarning($"[Homestead] routes: ship «{ship.Name}»: {name} of its crew had no seat in its snapshot — off assignment, at the Space Center");
                }
            }
        }

        /// <summary>ВЭ5: the ship went into the list on the home world: its crew off assignment, free at the Space Center. Their
        /// Kerbalism data kept with the ship is not put back: at home Kerbalism counts a kerbal rested, as after a recovery.</summary>
        public static void Home(FleetShip ship)
        {
            foreach (var name in ship.CrewNames)
            {
                var k = Kerbal(name);
                if (k == null || !k.inactive || k.rosterStatus != ProtoCrewMember.RosterStatus.Available)
                {
                    Debug.LogWarning($"[Homestead] routes: ship «{ship.Name}»: {name} of its crew is {(k == null ? "not in the roster" : k.rosterStatus + ", not on assignment")} — left as is");
                    continue;
                }
                OffAssignment(k);
                Debug.Log($"[Homestead] routes: ship «{ship.Name}»: {name} off assignment, at the Space Center");
            }
        }

        /// <summary>The vessel was not made: the crew back on assignment.</summary>
        public static void Undo(List<ProtoCrewMember> going)
        {
            foreach (var k in going)
                OnAssignment(k);
        }

        /// <summary>
        /// A kerbal retired (CrewBook.RetireDue). If he is of a fleet ship's crew, a new 0★ of his profession takes his place on
        /// assignment (ECONOMY.md Б13 «Пенсия»: экипажу маршрута — автонайм 0★): in the ship's names and its snapshot's seat. The
        /// hire is made whole first; if that fails he is taken out of the roster again and the ship keeps the retired name (an
        /// error in the log: its seat stays empty when the ship comes back).
        /// </summary>
        public static void Retired(ProtoCrewMember gone)
        {
            var reg = Fleets.Registry;
            if (reg == null)
            {
                if (gone.inactive)
                    Debug.LogError($"[Homestead] routes: {gone.name} retired on assignment, but no registry of routes is loaded — if he was of a route's crew, nobody takes his place");
                return;
            }
            FleetShip ship;
            try
            {
                ship = reg.FleetShips().FirstOrDefault(s => s.CrewNames.Contains(gone.name));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] routes: looking for the route of the retired {gone.name} failed — nobody takes his place: {e}");
                return;
            }
            if (ship == null)
                return;
            var roster = HighLogic.CurrentGame.CrewRoster;
            ProtoCrewMember hire = null;
            try
            {
                hire = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                KerbalRoster.SetExperienceTrait(hire, gone.trait);
                hire.experience = 0;
                hire.experienceLevel = 0;
            }
            catch (Exception e)
            {
                if (hire != null)
                    roster.Remove(hire);
                Debug.LogError($"[Homestead] routes: ship «{ship.Name}»: hiring a {gone.trait} in place of the retired {gone.name} failed — " +
                               $"the ship keeps his name, his seat stays empty when it comes back: {e}");
                return;
            }
            int seats = 0;
            var lead = reg.LeadOf(ship);
            ConfigNode snap = null;
            if (lead != null && lead.Snapshots.TryGetValue(ship.Id, out snap) && snap != null)
                foreach (var part in snap.GetNodes("PART"))
                {
                    var names = part.GetValues("crew");
                    if (!names.Contains(gone.name))
                        continue;
                    part.RemoveValues("crew");
                    foreach (var n in names)
                        part.AddValue("crew", n == gone.name ? hire.name : n);
                    seats++;
                }
            if (snap != null)
                foreach (var d in snap.GetNode(CrewDataNode)?.GetNodes("KERBAL") ?? new ConfigNode[0])
                    if (d.GetValue("name") == gone.name)
                        snap.GetNode(CrewDataNode).RemoveNode(d);
            ship.CrewNames[ship.CrewNames.IndexOf(gone.name)] = hire.name;
            OnAssignment(hire);
            if (seats == 0)
                Debug.LogError($"[Homestead] routes: ship «{ship.Name}»: {gone.name} retired, {hire.name} hired in his place, but no seat of " +
                               "the ship's snapshot had his name — the hire comes back to the Space Center, not aboard, when the ship comes back");
            else
                Debug.Log($"[Homestead] routes: ship «{ship.Name}»: {gone.name} retired, {hire.name} ({hire.trait} 0★) hired in his place, on assignment");
            ScreenMessages.PostScreenMessage(KSP.Localization.Localizer.Format("#LOC_Homestead_ROUTE_CREW_REPLACED", gone.displayName,
                hire.displayName, ship.Name), 10f, ScreenMessageStyle.UPPER_CENTER);
        }
        // ------------------------------------------------------------------ Kerbalism's data of the crew (Б13 P13 B)

        /// <summary>The ship snapshot's node of its crew's Kerbalism data: KERBAL { name = …, KERBALISM { KerbalData.Save } }.</summary>
        const string CrewDataNode = "HOMESTEAD_ROUTE_CREW";

        /// <summary>The kerbal's Kerbalism data into the ship's snapshot (going on assignment): Kerbalism resets a kerbal outside a
        /// vessel whenever any vessel is destroyed (VesselDestroyed -> KillKerbal(reallyDead: false) -> Recover).</summary>
        static void KeepKerbalismData(ConfigNode snapshot, string name)
        {
            if (snapshot == null)
                return;
            var data = Passengers.KerbalismHealth.Save(name);
            if (data == null)
                return;
            var keep = new ConfigNode("KERBAL");
            keep.AddValue("name", name);
            keep.AddNode(data);
            var all = snapshot.GetNode(CrewDataNode) ?? snapshot.AddNode(CrewDataNode);
            foreach (var old in all.GetNodes("KERBAL").Where(n => n.GetValue("name") == name).ToList())
                all.RemoveNode(old);
            all.AddNode(keep);
        }

        /// <summary>The kerbal's kept Kerbalism data back (in the returned vessel), not as a rescued kerbal (rescue = false).</summary>
        static void RestoreKerbalismData(ConfigNode crewData, string name)
        {
            var keep = crewData?.GetNodes("KERBAL").FirstOrDefault(n => n.GetValue("name") == name)?.GetNode("KERBALISM");
            if (keep != null && Passengers.KerbalismHealth.Restore(name, keep, false))
                Debug.Log($"[Homestead] routes: Kerbalism's data of {name} put back as it was when he went on assignment");
        }
    }
}
