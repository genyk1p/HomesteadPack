using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KSP.Localization;
using RelayFormation.Core;

namespace RelayFormation
{
    /// <summary>
    /// Writes a plan into the game: maneuver nodes into each relay's flight plan (the solver of a loaded vessel, the
    /// FLIGHTPLAN the game keeps for a vessel not loaded and loads when the player switches to it) and an alarm before
    /// each burn (<see cref="Alarms"/>). Nodes and alarms this mod wrote before are taken away first; the player's own are
    /// left unless he says so.
    /// </summary>
    internal static class NodeWriter
    {
        /// <summary>Two node times this close are one node, s.</summary>
        public const double SameUt = 0.5;
        /// <summary>The alarm rings this long before the burn starts, s.</summary>
        const double AlarmLead = 300;

        static string L(string key, params object[] args) => Localizer.Format("#RelayFormation_" + key, args);

        /// <summary>Nodes on a vessel that this mod did not write.</summary>
        public static int Foreign(Vessel v, FormationScenario sc)
        {
            sc.Writes.TryGetValue(v.persistentId, out var w);
            return RelayScan.Nodes(v).Count(n => w == null || !w.NodeUts.Any(u => Math.Abs(u - n.ut) < SameUt));
        }

        /// <summary>Takes away the nodes and alarms this mod wrote on a vessel (and the player's nodes too when asked).</summary>
        public static void Clear(Vessel v, FormationScenario sc, bool foreignToo)
        {
            if (sc.Writes.TryGetValue(v.persistentId, out var w)) Alarms.Clear(w);
            bool Ours(double ut) => w != null && w.NodeUts.Any(u => Math.Abs(u - ut) < SameUt);
            if (v.patchedConicSolver != null && v.PatchedConicsAttached)
            {
                var solver = v.patchedConicSolver;
                // RemoveSelf, as the game's own buttons: it also takes away the gizmo and the node's map object
                foreach (var n in solver.maneuverNodes.ToList())
                    if (foreignToo || Ours(n.UT))
                        n.RemoveSelf();
                solver.UpdateFlightPlan();
            }
            else
            {
                var plan = SavedPlan(v);
                var keep = plan.GetNodes("MANEUVER").Where(n => !foreignToo && !Ours(ParseUt(n))).ToList();
                plan.RemoveNodes("MANEUVER");
                foreach (var n in keep) plan.AddNode(n);
            }
            w?.NodeUts.Clear();
        }

        /// <summary>The flight plan of a vessel without its solver that goes into the save. A vessel unloaded in this scene
        /// keeps a copy in its ProtoVessel (Vessel.Unload builds a new one), and the save writes that copy: the nodes go there,
        /// and the vessel's own plan is pointed at it, as a scene load leaves them (ProtoVessel.Load).</summary>
        public static ConfigNode SavedPlan(Vessel v)
        {
            if (!v.loaded && v.protoVessel != null)
            {
                if (v.protoVessel.flightPlan == null) v.protoVessel.flightPlan = v.flightPlanNode ?? new ConfigNode("FLIGHTPLAN");
                v.flightPlanNode = v.protoVessel.flightPlan;
                return v.protoVessel.flightPlan;
            }
            if (v.flightPlanNode == null) v.flightPlanNode = new ConfigNode("FLIGHTPLAN");
            return v.flightPlanNode;
        }

        static double ParseUt(ConfigNode n) =>
            double.TryParse(n.GetValue("UT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ut) ? ut : double.NaN;

        /// <summary>Writes the burns of one relay: nodes in time order, an alarm for each. Returns what became of the
        /// alarms.</summary>
        public static Alarms.Tally Write(Vessel v, RelayResult row, FormationScenario sc)
        {
            var tally = new Alarms.Tally();
            double now = Planetarium.GetUniversalTime();
            var w = sc.WrittenFor(v.persistentId);
            var burns = row.Burns.OrderBy(b => b.Ut).ToList();
            if (v.patchedConicSolver != null && v.PatchedConicsAttached)
            {
                var solver = v.patchedConicSolver;
                foreach (var b in burns)
                {
                    var node = solver.AddManeuverNode(b.Ut);
                    w.NodeUts.Add(node.UT);   // ours from the moment it is on the vessel, whatever happens next
                    node.DeltaV = new Vector3d(b.Node.X, b.Node.Y, b.Node.Z);
                    solver.UpdateFlightPlan();
                }
            }
            else
            {
                var plan = SavedPlan(v);
                var all = plan.GetNodes("MANEUVER").ToList();
                foreach (var b in burns)
                {
                    var n = new ConfigNode("MANEUVER");
                    n.AddValue("UT", b.Ut.ToString("R", CultureInfo.InvariantCulture));
                    n.AddValue("dV", KSPUtil.WriteVector(new Vector3d(b.Node.X, b.Node.Y, b.Node.Z)));
                    all.Add(n);
                    w.NodeUts.Add(b.Ut);
                }
                plan.RemoveNodes("MANEUVER");
                foreach (var n in all.OrderBy(ParseUt)) plan.AddNode(n);
            }

            bool noClock = Alarms.Obstacle != null;   // the window says so once, not the log for every burn
            for (int i = 0; i < burns.Count; i++)
            {
                var b = burns[i];
                double ring = b.Ut - b.Duration / 2 - AlarmLead;
                bool late = ring < now + 5;
                if (noClock || !Alarms.Set(v, L("AlarmTitle", v.GetDisplayName(), i + 1, burns.Count),
                        L("AlarmNotes", BurnName(b.Kind), Num(b.Dv, 2), Duration(b.Duration), i + 1, burns.Count)
                        + (b.Blocked != null ? "\n\n" + L("AlarmBlocked", b.Blocked, RelayWindow.HomeName()) : ""),
                        late ? now + 5 : ring, b.Ut, w))
                {
                    tally.Failed++;
                    continue;
                }
                tally.Set++;
                if (late) tally.Late++;
            }
            Log.Info($"«{v.vesselName}»: {burns.Count} node(s) written ({(v.PatchedConicsAttached ? "solver" : "flight plan")}), " +
                     string.Join("; ", burns.Select(b => $"{b.Kind} @{b.Ut:F0} dV({b.Node.X:F3}, {b.Node.Y:F3}, {b.Node.Z:F3}) → a={b.After.A:F0} e={b.After.E:F5} i={Kepler.Deg(b.After.Inc):F3} lan={Kepler.Deg(b.After.Lan):F3}")));
            return tally;
        }

        public static string BurnName(BurnKind k) => L("Burn" + k);

        static string Num(double v, int d) => UI.Core.NumberFormat.Number(v, d, RelayWindow.Ru);

        public static string Duration(double s)
        {
            if (s <= 0) return "?";
            if (s < 60) return L("Seconds", Math.Max(1, (int)Math.Round(s)));
            return KSPUtil.PrintDateDeltaCompact(s, true, true);
        }
    }
}
