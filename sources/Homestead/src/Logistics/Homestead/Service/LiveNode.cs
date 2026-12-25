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
    /// type), KEF's EngineFailures, the wear KSPIE keeps itself, the battery of our mod BatteryAging. What it shows and its reset as new.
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

        /// <summary>Where it is serviced on this copy (<see cref="ServiceData.PlaceOf"/>): read this, not the table's place.</summary>
        public ServicePlace Place;

        /// <summary>A yard's line (the whole part): the share renewed; of the money — the share of the part's price.</summary>
        public double Share;

        /// <summary>A yard's line of a part with other nodes: the wear of the battery in it, renewed with the part (БТ15 (7)); NaN — none.</summary>
        public double BatteryWear = double.NaN;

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
                if (list.All(x => x.Info != node) && !(node.Battery && p.Modules.Contains(ServiceTable.BatteryType)))   // a battery switched off: no charge to hold
                    ServiceData.SayOnce("gone " + p.partInfo.name + node.Type, $"{p.partInfo.name} has no node «{node.Type}» of the table " +
                                        "(GameData/Homestead/Service/Nodes.cfg), or it did not read — not serviced");
            return list;
        }

        /// <summary>A module of a part that is a node of the table; <see cref="Fields"/> — of a failure node (Kerbalism, KEF).</summary>
        public struct NodeModule
        {
            public PartModule Module;
            public ServiceNode Info;
            public FlightRepair.Nodes Fields;
        }

        /// <summary>The modules <see cref="Of"/> makes nodes of, without reading them (a battery switched off too). One that does not tell its type is left out.</summary>
        public static List<NodeModule> Modules(Part p)
        {
            var list = new List<NodeModule>();
            var table = ServiceData.Table;
            if (table == null || p?.partInfo == null || table.Of(p.partInfo.name).Length == 0 || p.Modules.GetModule<KerbalEVA>() != null) return list;
            foreach (PartModule pm in p.Modules)
            {
                if (pm == null) continue;
                try
                {
                    string type = TypeOf(pm, out var fields);
                    var info = type == null ? null : table.Find(p.partInfo.name, type);
                    if (info != null && list.All(x => x.Info != info)) list.Add(new NodeModule { Module = pm, Info = info, Fields = fields });
                }
                catch (Exception e)
                {
                    ServiceData.SayOnce("type " + p.partInfo.name + pm.moduleName, $"{p.partInfo.name}: its {pm.moduleName} did not read: {e}", true);
                }
            }
            return list;
        }

        static LiveNode Read(Part p, PartModule pm, ServiceTable table, List<LiveNode> list)
        {
            string type = TypeOf(pm, out var fields);
            var info = type == null ? null : table.Find(p.partInfo.name, type);
            if (info == null || list.Any(x => x.Info == info)) return null;
            if (info.Battery)
                return !pm.isEnabled ? null : new LiveNode
                {
                    Part = p, Module = pm, Info = info, Place = ServiceData.PlaceOf(p, info), Wear = ServiceData.BatteryWear(pm), CanReset = true,
                    Title = Loc.T("#LOC_Homestead_Service_Node_" + info.Type),
                    Need = ServiceData.Need(p, info, ServiceCost.Share(false, ServiceData.BatteryWear(pm), table.LeastShare)),
                };
            var n = new LiveNode { Part = p, Module = pm, Info = info, Place = info.Place };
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
            n.CanReset = CanRenew(pm, fields);
            return n;
        }

        /// <summary>KSPIE's telescope: the time of its last maintenance.</summary>
        static System.Reflection.FieldInfo Maintained(PartModule pm) => AccessTools.Field(pm.GetType(), "lastMaintained");

        static bool CanRenew(PartModule pm, FlightRepair.Nodes fields)
        {
            var t = pm.GetType();
            return fields != null || pm.moduleName == ServiceTable.BatteryType && pm.isEnabled && ServiceData.Table?.BatteryLike != null
                || pm.moduleName == ShipCopies.TelescopeModule && Maintained(pm) != null
                || pm.moduleName == ShipCopies.IgnitorModule && AccessTools.Field(t, "remainingIgnitions") != null && AccessTools.Field(t, "initialIgnitions") != null
                || ShipCopies.IsBeam(pm.moduleName) && AccessTools.Field(t, "wearHours") != null && AccessTools.Field(t, "lastWearTime") != null;
        }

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
            if (name == ShipCopies.TelescopeModule || name == ShipCopies.IgnitorModule || name == ServiceTable.BatteryType) return name;
            return ShipCopies.IsBeam(name) ? "BeamGenerator" : null;
        }

        /// <summary>
        /// The node as new (Э9а): its wear, schedule and flags cleared — Kerbalism draws the next failure from now by itself when
        /// «next» is 0 —, and a breakdown mended as a repair does (<see cref="FlightRepair.Mend"/>). The state of the modules of a
        /// node not broken is not touched. Steps that failed are named in <paramref name="failed"/> (and logged).
        /// </summary>
        public void Reset(double now, List<string> failed) => Renew(Module, Title, now, failed);

        /// <summary>The nodes of a live part as new: all it has (<paramref name="type"/> «*»: a yard renews the part), or the one of that name.
        /// How many were renewed; a node that fails is named in <paramref name="failed"/>, the others go on.</summary>
        public static int Renew(Part p, string type, double now, List<string> failed)
        {
            int done = 0;
            foreach (PartModule pm in p.Modules)
            {
                if (pm == null) continue;
                try
                {
                    string own = TypeOf(pm, out var fields);
                    if (string.IsNullOrEmpty(own) || type != ServiceOrder.Whole && own != type || !CanRenew(pm, fields)) continue;
                    string title = fields?.Title(pm);
                    Renew(pm, string.IsNullOrEmpty(title) ? own : title, now, failed);
                    done++;
                }
                catch (Exception e)
                {
                    failed.Add((p.partInfo?.title ?? p.name) + " " + pm.moduleName);
                    Debug.LogError($"[Homestead] service: {p.vessel?.vesselName}: {p.partInfo?.name} {pm.moduleName} not renewed: {e}");
                }
            }
            return done;
        }

        static void Renew(PartModule Module, string Title, double now, List<string> failed)
        {
            string name = Module.moduleName;
            var t = Module.GetType();
            System.Reflection.FieldInfo F(string field) => AccessTools.Field(t, field) ?? throw new MissingFieldException(t.FullName, field);
            if (name == ShipCopies.TelescopeModule)
            {
                F("lastMaintained").SetValue(Module, now);
                return;
            }
            if (name == ServiceTable.BatteryType)
            {
                ServiceData.RenewBattery(Module);
                return;
            }
            if (name == ShipCopies.IgnitorModule)
            {
                F("remainingIgnitions").SetValue(Module, F("initialIgnitions").GetValue(Module));
                // out of ignitors it holds the engine's flow at nothing: back to the engine's own (its ReloadIgnitor)
                if (AccessTools.Field(t, "_engineFX")?.GetValue(Module) is ModuleEnginesFX engine && AccessTools.Field(t, "maxFuelFlow")?.GetValue(Module) is float flow && flow > 0)
                    engine.maxFuelFlow = flow;
                return;
            }
            if (ShipCopies.IsBeam(name))
            {
                F("wearHours").SetValue(Module, 0.0);
                AccessTools.Field(t, "wearRate")?.SetValue(Module, 0.0);
                F("lastWearTime").SetValue(Module, now);
                AccessTools.Method(t, "ApplyWear", new[] { typeof(bool) })?.Invoke(Module, new object[] { true });
                return;
            }
            var n = FlightRepair.Nodes.Of(t);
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
