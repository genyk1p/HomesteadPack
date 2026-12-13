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
    /// FLIGHTPLAN the game keeps for a vessel not loaded and loads when the player switches to it) and a stock alarm before
    /// each burn. Nodes and alarms this mod wrote before are taken away first; the player's own are left unless he says
    /// so.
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
            if (sc.Writes.TryGetValue(v.persistentId, out var w))
            {
                foreach (uint id in w.Alarms)
                    if (AlarmClockScenario.Instance != null && AlarmClockScenario.Instance.alarms.ContainsKey(id))
                        AlarmClockScenario.DeleteAlarm(id);
                w.Alarms.Clear();
            }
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

        /// <summary>Writes the burns of one relay: nodes in time order, an alarm for each. Returns how many alarms the game
        /// did not take, and how many had to ring at once (the burn starts sooner than the alarm's lead).</summary>
        public static (int failed, int late) Write(Vessel v, RelayResult row, FormationScenario sc)
        {
            int failed = 0, late = 0;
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

            for (int i = 0; i < burns.Count; i++)
            {
                var b = burns[i];
                var alarm = new AlarmTypeRaw
                {
                    title = L("AlarmTitle", v.GetDisplayName(), i + 1, burns.Count),
                    description = L("AlarmNotes", BurnName(b.Kind), Num(b.Dv, 2), Duration(b.Duration), i + 1, burns.Count),
                    ut = Math.Max(b.Ut - b.Duration / 2 - AlarmLead, now + 5),
                    vesselId = v.persistentId,
                    vesselName = v.GetDisplayName(),
                    linkToVessel = true,
                };
                if (b.Ut - b.Duration / 2 - AlarmLead < now + 5) late++;
                alarm.actions.warp = AlarmActions.WarpEnum.KillWarp;
                alarm.actions.message = AlarmActions.MessageEnum.Yes;
                if (AlarmClockScenario.Instance != null && AlarmClockScenario.AddAlarm(alarm)) w.Alarms.Add(alarm.Id);
                else
                {
                    failed++;
                    Log.Warning($"alarm for «{v.vesselName}» burn {i + 1} not added");
                }
            }
            Log.Info($"«{v.vesselName}»: {burns.Count} node(s) written ({(v.PatchedConicsAttached ? "solver" : "flight plan")}), " +
                     string.Join("; ", burns.Select(b => $"{b.Kind} @{b.Ut:F0} dV({b.Node.X:F3}, {b.Node.Y:F3}, {b.Node.Z:F3}) → a={b.After.A:F0} e={b.After.E:F5} i={Kepler.Deg(b.After.Inc):F3} lan={Kepler.Deg(b.After.Lan):F3}")));
            return (failed, late);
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
