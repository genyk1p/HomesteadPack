using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Homestead.Service.Core;
using Homestead.Ships;
using UnityEngine;

namespace Homestead.Service
{
    /// <summary>
    /// A wear node of a loaded part that the table of maintenance knows (todo/eng-tz.md Э9а, Э9е): Kerbalism's Reliability (by its
    /// type), KEF's EngineFailures, and the wear KSPIE keeps itself. What it shows and its reset as new.
    /// </summary>
    internal sealed class LiveNode
    {
        public Part Part;
        public PartModule Module;
        public ServiceNode Info;
        public string Title;
        /// <summary>The wear of a node with a resource, 0…1 (it sets the share renewed); 0 for a calendar node.</summary>
        public double Wear;
        /// <summary>Time since its last maintenance over the mean time between failures of a calendar node (failures begin at 0,5);
        /// NaN — none.</summary>
        public double Age = double.NaN;
        public bool Broken, Critical;
        /// <summary>Kerbalism's inspection said «needs maintenance».</summary>
        public bool Due;

        /// <summary>The part's flight id and the node: a node's name on its ship.</summary>
        public string Key => Part.flightID + "/" + Info.Type;

        /// <summary>What its maintenance takes now.</summary>
        public ServiceNeed Need;

        /// <summary>Can <see cref="Reset"/> renew it: told before its materials are taken.</summary>
        public bool CanReset;

        /// <summary>The nodes of a part that are in the table. A kerbal outside has none: its suit is not a ship. A module that does not
        /// read (another version of its mod) costs only its own node, a line in KSP.log once; so does a node of the table the part
        /// has not.</summary>
        public static List<LiveNode> Of(Part p)
        {
            var list = new List<LiveNode>();
            var table = ServiceData.Table;
            if (table == null || p?.partInfo == null || table.Of(p.partInfo.name).Length == 0 || p.Modules.GetModule<KerbalEVA>() != null) return list;
            foreach (PartModule pm in p.Modules)
            {
                if (pm == null) continue;
                try
                {
                    var n = Read(p, pm, table, list);
                    if (n != null) list.Add(n);
                }
                catch (Exception e)
                {
                    ServiceData.SayOnce("read " + p.partInfo.name + pm.moduleName, $"{p.partInfo.name}: its {pm.moduleName} did not read — this node is " +
                                        $"not serviced (said once a part and module): {e}", true);
                }
            }
            foreach (var node in table.Of(p.partInfo.name))
                if (list.All(x => x.Info != node))
                    ServiceData.SayOnce("gone " + p.partInfo.name + node.Type, $"{p.partInfo.name} has no node «{node.Type}» of the table " +
                                        "(GameData/Homestead/Service/Nodes.cfg), or it did not read — not serviced");
            return list;
        }

        static LiveNode Read(Part p, PartModule pm, ServiceTable table, List<LiveNode> list)
        {
            string type = TypeOf(pm, out var fields);
            var info = type == null ? null : table.Find(p.partInfo.name, type);
            if (info == null || list.Any(x => x.Info == info)) return null;
            var n = new LiveNode { Part = p, Module = pm, Info = info };
            // the other modules' values only for a beam generator: the «quality» of its failure node counts in its life
            var others = ShipCopies.IsBeam(pm.moduleName)
                ? p.Modules.Cast<PartModule>().Where(x => x != null).Select(ShipCopies.LiveValues).ToArray() : new ConfigNode[0];
            n.Wear = Math.Min(1, ShipCopies.NodeWear(p.partInfo, ShipCopies.LiveValues(pm), others, out _));
            if (fields != null)
            {
                n.Title = fields.Title(pm);
                n.Broken = fields.Bool(pm, fields.Broken);
                n.Critical = n.Broken && fields.Bool(pm, fields.Critical);
                n.Due = !n.Broken && fields.Bool(pm, fields.NeedMaintenance);
                if (!fields.Kef)
                {
                    double mtbf = fields.Double(pm, fields.Mtbf), last = fields.Double(pm, fields.Last);
                    if (mtbf > 0) n.Age = last > 0 ? Math.Max(0, Planetarium.GetUniversalTime() - last) / mtbf : 0;
                }
            }
            if (string.IsNullOrEmpty(n.Title)) n.Title = Loc.T("#LOC_Homestead_Service_Node_" + info.Type);
            n.Need = ServiceData.Need(p, info, ServiceCost.Share(n.Critical, n.Wear, table.LeastShare));
            n.CanReset = fields != null || pm.moduleName == ShipCopies.TelescopeModule && Maintained(pm) != null;
            return n;
        }

        /// <summary>KSPIE's telescope: the time of its last maintenance.</summary>
        static System.Reflection.FieldInfo Maintained(PartModule pm) => AccessTools.Field(pm.GetType(), "lastMaintained");

        /// <summary>The node's name in the table, or null; <paramref name="fields"/> — of a failure node (Kerbalism, KEF).</summary>
        static string TypeOf(PartModule pm, out FlightRepair.Nodes fields)
        {
            fields = null;
            string name = pm.moduleName;
            if (name == ShipCopies.EngineFailuresModule || name == ShipCopies.ReliabilityModule)
            {
                fields = FlightRepair.Nodes.Of(pm.GetType());
                return name == ShipCopies.EngineFailuresModule ? name : fields.TypeField?.GetValue(pm) as string;
            }
            if (name == ShipCopies.TelescopeModule || name == ShipCopies.IgnitorModule) return name;
            return ShipCopies.IsBeam(name) ? "BeamGenerator" : null;
        }

        /// <summary>
        /// The node as new (Э9а): its wear, schedule and flags cleared — Kerbalism draws the next failure from now by itself when
        /// «next» is 0 —, and a breakdown mended as a repair does (<see cref="FlightRepair.Mend"/>). The state of the modules of a
        /// node not broken is not touched. Steps that failed are named in <paramref name="failed"/> (and logged).
        /// </summary>
        public void Reset(double now, List<string> failed)
        {
            string name = Module.moduleName;
            if (name == ShipCopies.TelescopeModule)
            {
                (Maintained(Module) ?? throw new MissingFieldException(Module.GetType().FullName, "lastMaintained")).SetValue(Module, now);
                return;
            }
            if (name != ShipCopies.EngineFailuresModule && name != ShipCopies.ReliabilityModule)
                throw new NotSupportedException($"{name}: serviced only in a workshop, its reset comes with it (Э9д)");
            var n = FlightRepair.Nodes.Of(Module.GetType());
            n.NeedMaintenance.SetValue(Module, false);
            n.EnforceBreakdown.SetValue(Module, false);
            n.Last.SetValue(Module, 0.0);
            n.Next.SetValue(Module, 0.0);
            n.LastInspection?.SetValue(Module, now);
            if (n.Kef)
            {
                n.Ignitions.SetValue(Module, 0);
                n.OperationDuration.SetValue(Module, 0.0);
                n.FailDuration.SetValue(Module, 0.0);
                n.LastRunningCheck.SetValue(Module, 0.0);
            }
            if (n.Bool(Module, n.Broken)) FlightRepair.Mend(Module, n, Title, failed);
        }
    }
}
