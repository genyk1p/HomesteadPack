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
    /// The materials and kits of the maintenance in flight of a ship in the editor (todo/eng-tz.md Э9е, Э9з): what one session takes —
    /// every node at the least share, as a ship serviced in time —, the same with its small engines and telescopes worn out, what its tanks and
    /// inventories hold, and «Fill» of the supply containers set to these materials.
    /// </summary>
    internal static class EditorMaterials
    {
        /// <summary>The B9 subtypes of the supply containers that hold maintenance materials (Service/Materials.cfg; HsAlloys —
        /// Trials/Reactions.cfg): only these tanks are filled, a hopper's cargo of the same resource is not touched.</summary>
        const string Prefix = "HsService", Alloys = "HsAlloys", MixName = "HsServiceMix";

        public sealed class Plan
        {
            /// <summary>A session at the least share; with the engines and telescopes of the place «kit» at full wear.</summary>
            public ServiceNeed Session = new ServiceNeed(), Full = new ServiceNeed();
            public Dictionary<string, double> SessionUnits, FullUnits;
            /// <summary>Litres of the mixed tank that hold a session.</summary>
            public double MixLitres;
            /// <summary>The steps of the nodes, for who is needed.</summary>
            public List<ServiceStep> Steps = new List<ServiceStep>();
            /// <summary>Nodes not serviced in flight: in a workshop, only on a yard or Kerbin.</summary>
            public int Shop, Yard;
            public int Kits;
            /// <summary>Units in all the ship's tanks, and how much they hold.</summary>
            public Dictionary<string, double> Have = new Dictionary<string, double>(), Room = new Dictionary<string, double>();
            public List<Tank> Tanks = new List<Tank>();
            /// <summary>Litres in the mixed tanks, and how much they hold.</summary>
            public double MixHave, MixRoom;
            public bool HasFull => FullUnits.Any(kv => kv.Value > (SessionUnits.TryGetValue(kv.Key, out double s) ? s : 0) * (1 + 1e-9));
        }

        public sealed class Tank
        {
            public Part Part;
            public ServiceTank Core;
        }

        public static List<Part> Parts => HighLogic.LoadedSceneIsEditor ? EditorLogic.fetch?.ship?.parts ?? new List<Part>() : new List<Part>();

        public static Plan Make()
        {
            var plan = new Plan();
            var table = ServiceData.Table;
            foreach (var p in Parts)
            {
                foreach (var n in table.Of(p.partInfo.name))
                {
                    if (n.Place == ServicePlace.Shop) plan.Shop++;
                    else if (n.Place == ServicePlace.Yard) plan.Yard++;
                    if (n.Place != ServicePlace.Kit) continue;
                    plan.Session.Add(ServiceData.Need(p, n, table.LeastShare));
                    // the nodes with a wear of their own (LiveNode.Wear): an engine, a KSPIE telescope (ДВ10 A)
                    bool wears = n.Type == ShipCopies.EngineFailuresModule || n.Type == ShipCopies.TelescopeModule;
                    plan.Full.Add(ServiceData.Need(p, n, wears ? 1 : table.LeastShare));
                    if (!plan.Steps.Contains(n.Step)) plan.Steps.Add(n.Step);
                }
                foreach (var inv in p.Modules.GetModules<ModuleInventoryPart>()) plan.Kits += FlightRepair.Kits.In(inv);
                var tank = TankOf(p);
                if (tank != null) plan.Tanks.Add(tank);
            }
            foreach (string m in ServiceData.Materials)
            {
                double have = 0, room = 0;
                foreach (var r in Parts.Select(p => p.Resources[m]).Where(r => r != null))
                {
                    have += r.amount;
                    room += r.maxAmount;
                }
                plan.Have[m] = have;
                plan.Room[m] = room;
            }
            plan.SessionUnits = plan.Session.Units(ServiceData.Density);
            plan.FullUnits = plan.Full.Units(ServiceData.Density);
            plan.MixLitres = ServiceCost.MixLitres(table, plan.SessionUnits);
            foreach (var t in plan.Tanks.Where(t => t.Core.Material == null))
            {
                // by the proportion of the mix: what is there of its scarcest material
                plan.MixHave += table.Mix.Where(x => x.Value > 0).Min(x => t.Part.Resources[x.Key].amount / table.UnitsPerLitre / x.Value);
                plan.MixRoom += table.Mix.Where(x => x.Value > 0).Min(x => t.Part.Resources[x.Key].maxAmount / table.UnitsPerLitre / x.Value);
            }
            return plan;
        }

        /// <summary>The part as a tank of maintenance materials, or null.</summary>
        static Tank TankOf(Part p)
        {
            string subtype = Subtype(p);
            if (subtype == null || subtype != Alloys && !subtype.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            var core = new ServiceTank();
            foreach (string m in ServiceData.Materials)
                if (p.Resources[m] is PartResource r && r.maxAmount > 0)
                    core.Capacity[m] = r.maxAmount;
            if (core.Capacity.Count != (subtype == MixName ? ServiceData.Materials.Length : 1))
            {
                ServiceData.SayOnce("tank " + subtype, $"the tank «{subtype}» of {p.partInfo.name} holds {core.Capacity.Count} of the maintenance materials — " +
                                    "not filled by the window (another patch of GameData/Homestead/Service/Materials.cfg?)");
                return null;
            }
            if (subtype == MixName) return new Tank { Part = p, Core = core };
            core.Material = core.Capacity.Keys.First();
            return new Tank { Part = p, Core = core };
        }

        /// <summary>The B9PartSwitch subtype of a supply container (its switch «fuelSwitch»), or null.</summary>
        static string Subtype(Part p)
        {
            foreach (PartModule pm in p.Modules)
            {
                if (pm == null || pm.moduleName != "ModuleB9PartSwitch") continue;
                var t = pm.GetType();
                var id = AccessTools.Field(t, "moduleID");
                var name = AccessTools.Property(t, "CurrentSubtypeName");
                if (id == null || name == null)
                {
                    ServiceData.SayOnce("b9", "ModuleB9PartSwitch has no moduleID or CurrentSubtypeName — the tanks of maintenance materials are not found in the editor", true);
                    return null;
                }
                if (id.GetValue(pm) as string == "fuelSwitch") return name.GetValue(pm, null) as string;
            }
            return null;
        }

        /// <summary>«Залить»: the supply containers of these materials for <paramref name="sessions"/> sessions; what did not fit, in units.</summary>
        public static FillPlan Fill(int sessions)
        {
            var plan = Make();
            var fill = FillPlan.Make(ServiceData.Table, plan.SessionUnits, plan.FullUnits, sessions, plan.Tanks.Select(t => t.Core).ToList());
            foreach (var t in plan.Tanks)
                foreach (var kv in t.Core.Capacity)
                    t.Part.Resources[kv.Key].amount = kv.Value * t.Core.Fill;
            Debug.Log($"[Homestead] service: the maintenance materials filled for {sessions} sessions: {plan.Tanks.Count} tanks, {fill.MixLitres:0.#} l of the mix" +
                      (fill.Short.Count > 0 ? "; no room for " + string.Join(", ", fill.Short.Select(kv => $"{kv.Key} {kv.Value:0.##}").ToArray()) : ""));
            GameEvents.onEditorShipModified.Fire(EditorLogic.fetch.ship);   // the ship's price and mass
            EditorLogic.fetch.SetBackup();   // «Undo» takes it back
            return fill;
        }

        /// <summary>Does the button «Материалы ТО» belong to the part: a supply container, a command pod or a probe core.</summary>
        public static bool ButtonOn(Part p) =>
            p?.partInfo != null && (p.partInfo.name.StartsWith("kerbalism-container-", StringComparison.Ordinal) || p.Modules.GetModule<ModuleCommand>() != null);
    }
}
