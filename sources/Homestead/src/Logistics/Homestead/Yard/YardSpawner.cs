using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Colonies.Core;
using Homestead.Yard.Core;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// The vessel of a ship of the roster made at «Запустить» (todo/shipyard-roster-tz.md, Y-9, Y-11; rules_roster.txt РС22,
    /// РС26–РС28, РС34). The way of ContractConfigurator's SpawnVessel (a craft's PART nodes are not a vessel's — the parts must be
    /// made to save them as a vessel saves them): the snapshot loaded as temporary parts by new ShipConstruct().LoadShip (the
    /// static ShipConstruction.LoadShip would spoil the editor's ShipConfig), their ids, launch and flag set, their snapshots taken
    /// and the temporary parts destroyed at once (switched off first: in flight they stand at the origin, by the active vessel —
    /// a step of physics before Destroy would hit it; a call from FixedUpdate may see several). Then on the snapshots: the crew
    /// in the seats (as a fleet ship coming back, Routes.Fleets.Spawn — the load seats them), the tanks by РС22 and what was
    /// filled, every copy marked flown (Y-11: the takeoff counter never counts it again), the marks of a rollout cleared. The
    /// vessel node — on the circular equatorial prograde orbit of the node's anchor at the point РС27 picks — goes into the game.
    /// All or nothing (РС28): any failure throws and leaves no vessel and no temporary part; the crew is the caller's.
    /// </summary>
    internal static class YardSpawner
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>РС27: points tried on the circle, and the sampling — two turns ahead, 36 samples a turn.</summary>
        internal const int Candidates = 36, Turns = 2, PerTurn = 36;

        /// <summary>The parts' temperature when the vessel appears, K (15 °C).</summary>
        const double BuiltKelvin = 288.15;

        /// <summary>РС27's least distance: the unload distance of a vessel in orbit (VesselRanges.orbit.unload, 2 500 m in the
        /// stock settings) — farther, the new vessel stands unloaded by itself.</summary>
        internal static double MinDistance
        {
            get
            {
                try
                {
                    var r = PhysicsGlobals.Instance?.VesselRangesDefault?.orbit;
                    if (r != null && r.unload > 0) return r.unload;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Homestead] yard: the unload distance of vessels in orbit not read — 2 500 m taken: {e.Message}");
                }
                return 2500;
            }
        }

        /// <summary>The node's circle: radius <paramref name="radius"/> m around <paramref name="body"/>, equatorial, prograde; at
        /// <paramref name="epoch"/> at the mean anomaly <paramref name="meanAnomaly"/> rad.</summary>
        internal static Orbit Circle(CelestialBody body, double radius, double meanAnomaly, double epoch) =>
            new Orbit(0, 0, radius, 0, 0, meanAnomaly, epoch, body);

        /// <summary>
        /// РС27: the mean anomaly (rad, at <paramref name="now"/>) to appear at on the node's circle, or null — every candidate
        /// has a vessel nearer than <see cref="MinDistance"/> within two turns. The vessels tried — those around the body whose
        /// orbit reaches into the node's band (a landed one never crosses it); candidates and vessels sampled by the game's own
        /// orbits, in one frame. <paramref name="nearest"/> — the winner's nearest distance (infinity: nobody);
        /// <paramref name="crossing"/> — the vessels tried.
        /// </summary>
        internal static double? PickPoint(CelestialBody body, double radius, double now, out double nearest, out int crossing)
        {
            double period = Circle(body, radius, 0, now).period;
            var times = SpawnPoint.Times(now, period, Turns, PerTurn);
            var others = new List<IList<double[]>>();
            foreach (var v in FlightGlobals.Vessels)
            {
                if (v == null || v.mainBody != body || v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH) continue;
                var o = v.orbit;
                if (o == null) continue;
                double ap = o.eccentricity < 1 ? o.ApR : double.PositiveInfinity;
                if (o.PeR > OrbitBand.High(radius) || ap < OrbitBand.Low(radius)) continue;
                var track = Track(o, times);
                // a broken orbit (NaN) would make every candidate «too near» — the launch refused with a false reason for good
                if (track.Any(p => p.Any(c => double.IsNaN(c) || double.IsInfinity(c))))
                {
                    Debug.LogWarning($"[Homestead] yard: the orbit of «{v.vesselName}» around {body.name} gives no position — left out of the spawn point");
                    continue;
                }
                others.Add(track);
            }
            crossing = others.Count;
            var candidates = new List<IList<double[]>>();
            for (int j = 0; j < Candidates; j++)
                candidates.Add(Track(Circle(body, radius, 2 * Math.PI * j / Candidates, now), times));
            int? at = SpawnPoint.PickIndex(candidates, others, MinDistance, out nearest);
            return at.HasValue ? 2 * Math.PI * at.Value / Candidates : (double?)null;
        }

        static List<double[]> Track(Orbit o, IList<double> times) =>
            times.Select(t =>
            {
                var p = o.getRelativePositionAtUT(t);
                return new[] { p.x, p.y, p.z };
            }).ToList();

        /// <summary>
        /// Makes the vessel «<paramref name="name"/>» of <paramref name="craft"/> (left as it is) on the node's circle at
        /// <paramref name="meanAnomaly"/>: <paramref name="crew"/> seated (cockpits first; they must be Assigned and off
        /// assignment by now — the load seats them), the tanks by РС22 with <paramref name="filled"/> (resource -> share of its
        /// tanks filled), its copies marked flown into <paramref name="tally"/>. Throws on any failure (РС28: nothing is left).
        /// </summary>
        internal static ProtoVessel Spawn(ConfigNode craft, string name, CelestialBody body, double radius, double meanAnomaly,
                                          IList<ProtoCrewMember> crew, IDictionary<string, double> filled, Ships.ShipCopies.PieceTally tally)
        {
            var game = HighLogic.CurrentGame;
            var parts = PartNodes(craft.CreateCopy(), game, name);
            Seat(parts, crew);
            foreach (var p in parts)
            {
                YardTanks.Empty(p.Node, out _, out _, 0, filled);
                ClearRolloutMarks(p.Node);
                Ships.ShipCopies.MarkFlown(p.Node, tally);
            }
            var orbit = Circle(body, radius, meanAnomaly, Planetarium.GetUniversalTime());
            var node = ProtoVessel.CreateVesselNode(name, VesselType.Ship, orbit, 0, parts.Select(p => p.Node).ToArray(),
                ProtoVessel.CreateDiscoveryNode(DiscoveryLevels.Owned, UntrackedObjectClass.A, double.PositiveInfinity, double.PositiveInfinity));
            // CreateVesselNode writes no stage: 0 would count every stage fired — the space bar would not start the first one
            // (as Konstruction's OrbitalKonstructorModule does; the game brings it down to the vessel's stages)
            node.SetValue("stg", int.MaxValue.ToString(Inv), true);
            // nor the part it is controlled from: the root, as a vessel fresh from the editor
            node.SetValue("ref", parts[0].Node.GetValue("uid") ?? "0", true);
            return AddToGame(node, name);
        }

        /// <summary>A part's snapshot node and the seats of its part as loaded (a switched variant may change them).</summary>
        sealed class PartSnap
        {
            public ConfigNode Node;
            public int Seats;
            public bool Cockpit;
        }

        /// <summary>Y-9 steps 1, 2, 4: the craft's parts made, set as a launch's, saved as a vessel's parts; the temporary parts
        /// gone whatever happens.</summary>
        static List<PartSnap> PartNodes(ConfigNode craft, Game game, string name)
        {
            var ship = new ShipConstruct();
            GameObject holder = null;
            try
            {
                if (!ship.LoadShip(craft))
                    throw new InvalidOperationException($"«{name}»: the game did not load the ship from its snapshot (ShipConstruct.LoadShip " +
                                                        "false — KSP.log above says why)");
                if (ship.parts == null || ship.parts.Count == 0)
                    throw new InvalidOperationException($"«{name}»: its snapshot loaded no parts");
                TreeOrder(ship, name);
                uint mission = (uint)Guid.NewGuid().GetHashCode();
                uint launch = game.launchID++;
                var root = ship.parts[0];
                foreach (var p in ship.parts)
                {
                    p.flightID = ShipConstruction.GetUniqueFlightID(game.flightState);
                    p.missionID = mission;
                    p.launchID = launch;
                    p.flagURL = game.flagURL;
                    // a new part has no temperature of its own (ContractConfigurator: one saved at -1 K blows the vessel up; its
                    // 1 K would chill cryogenic tanks and reactors): as built in a warm hall
                    p.temperature = p.skinTemperature = p.skinUnexposedTemperature = BuiltKelvin;
                    p.UpdateOrgPosAndRot(root);
                }
                // a vessel only to hold the snapshots (storePartRefs finds the parents through it), made without its
                // constructor: that fires onProtoVesselLoad, and Kopernicus's handler throws on an empty node (an error in
                // KSP.log at every launch)
                var proto = (ProtoVessel)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
                proto.protoPartSnapshots = new List<ProtoPartSnapshot>();
                holder = new GameObject("Homestead yard: temporary vessel");
                var dummy = holder.AddComponent<Vessel>();
                dummy.parts = ship.parts;
                proto.vesselRef = dummy;
                foreach (var p in ship.parts)
                {
                    p.vessel = dummy;
                    proto.protoPartSnapshots.Add(new ProtoPartSnapshot(p, proto));
                }
                foreach (var s in proto.protoPartSnapshots)
                    s.storePartRefs();
                var list = new List<PartSnap>();
                for (int i = 0; i < proto.protoPartSnapshots.Count; i++)
                {
                    var n = new ConfigNode("PART");
                    proto.protoPartSnapshots[i].Save(n);
                    var part = ship.parts[i];
                    list.Add(new PartSnap
                    {
                        Node = n,
                        Seats = Math.Max(0, part.CrewCapacity),
                        Cockpit = part.FindModulesImplementing<ModuleCommand>().Any(c => c.minimumCrew > 0),
                    });
                }
                return list;
            }
            finally
            {
                Remove(ship, holder);
            }
        }

        /// <summary>The loaded parts put root first and each after its parent (CraftTree: the vessel's load attaches each part to
        /// one loaded before it), the root being the one part without a parent — not the craft's first part, which some files
        /// have hanging on another (РТ1). Not one tree — throws (РС28).</summary>
        static void TreeOrder(ShipConstruct ship, string name)
        {
            var parts = ship.parts;
            var parents = parts.Select(p => p.parent == null ? -1 : parts.IndexOf(p.parent)).ToList();
            var order = CraftTree.Order(parents, out var why);
            if (order == null)
                throw new InvalidOperationException($"«{name}»: its parts are not one tree ({why})");
            bool same = true;
            for (int i = 0; i < order.Count && same; i++) same = order[i] == i;
            if (same) return;
            var ordered = order.Select(i => parts[i]).ToList();
            Debug.Log($"[Homestead] yard: «{name}»: its craft's parts are not in the order of their tree (the first is " +
                      $"{parts[0].partInfo?.name}, the root {ordered[0].partInfo?.name}) — put root first, each after its parent");
            parts.Clear();
            parts.AddRange(ordered);
        }

        /// <summary>The temporary parts out: off at once (no physics, no Start), their persistent ids freed (LoadShip took them;
        /// Destroy does not give them back), destroyed at the end of the frame.</summary>
        static void Remove(ShipConstruct ship, GameObject holder)
        {
            int failed = 0;
            foreach (var p in ship?.parts ?? new List<Part>())
            {
                if (p == null) continue;
                try
                {
                    if (FlightGlobals.fetch != null)
                        FlightGlobals.PersistentLoadedPartIds.Remove(p.persistentId);
                    p.gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(p.gameObject);
                }
                catch (Exception e)
                {
                    if (failed++ == 0)
                        Debug.LogError($"[Homestead] yard: a temporary part {p.partInfo?.name} not removed (more may follow, logged once): {e}");
                }
            }
            if (holder != null)
            {
                holder.SetActive(false);
                UnityEngine.Object.Destroy(holder);
            }
        }

        /// <summary>Y-9 step 3: each kerbal in a free seat — the cockpits first (their seats fly the ship), then the cabins, each in
        /// the craft's order.</summary>
        static void Seat(List<PartSnap> parts, IList<ProtoCrewMember> crew)
        {
            if (crew == null || crew.Count == 0) return;
            var seats = parts.Where(p => p.Seats > 0).OrderBy(p => p.Cockpit ? 0 : 1).ToList();   // OrderBy keeps the order within
            int at = 0;
            foreach (var k in crew)
            {
                while (at < seats.Count && seats[at].Node.GetValues("crew").Length >= seats[at].Seats) at++;
                if (at >= seats.Count)
                    throw new InvalidOperationException($"no free seat for {k.name}: the parts as loaded have {parts.Sum(p => p.Seats)}");
                seats[at].Node.AddValue("crew", k.name);
            }
        }

        /// <summary>The career log's marks of a rollout (Homestead_PartRecord shipId, liftoff) a craft saved from a vessel may carry:
        /// this vessel was rolled out as no ship of the list, and whether it left the ground is «not known».</summary>
        static void ClearRolloutMarks(ConfigNode pn)
        {
            foreach (var m in pn.GetNodes("MODULE"))
                if (m.GetValue("name") == Ships.ShipCopies.ModuleName)
                {
                    if (m.HasValue("shipId")) m.SetValue("shipId", "");
                    if (m.HasValue("liftoff")) m.SetValue("liftoff", "");
                }
        }

        /// <summary>Y-9 step 7: the node into the game (Game.AddVessel = new ProtoVessel(node).Load). ProtoVessel.Load puts the
        /// vessel into FlightGlobals before the modules of other mods load: one throwing would leave a half-made vessel the next
        /// save writes — it is taken out again (as Routes.Fleets.Spawn does).</summary>
        static ProtoVessel AddToGame(ConfigNode node, string name)
        {
            var game = HighLogic.CurrentGame;
            var made = new Guid(node.GetValue("pid"));
            ProtoVessel pv;
            try
            {
                pv = game.AddVessel(node);
            }
            catch (Exception)
            {
                TakeOut(FlightGlobals.FindVessel(made), made);
                throw;
            }
            if (pv?.vesselRef == null)
            {
                if (pv != null) game.flightState.protoVessels.Remove(pv);
                throw new InvalidOperationException($"«{name}»: the game made no vessel from its node (a part missing?)");
            }
            if (!game.flightState.protoVessels.Contains(pv))
                game.flightState.protoVessels.Add(pv);
            return pv;
        }

        /// <summary>A vessel just made out of the game again (a failure after it was made). False — it could not be (logged): it
        /// stays in the game, the caller must count the launch as done.</summary>
        internal static bool TakeOut(Vessel v, Guid id)
        {
            try
            {
                HighLogic.CurrentGame?.flightState?.protoVessels?.RemoveAll(p => p.vesselID == id);
                if (v != null)
                    UnityEngine.Object.DestroyImmediate(v.gameObject);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard: the vessel {id:N} just made not taken out again — it stays in the game: {e}");
                return false;
            }
        }
    }
}
