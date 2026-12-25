using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Ports.Core;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;

namespace Homestead.Ports
{
    /// <summary>
    /// A visiting ship filling its tanks at a node by its fuel port (ГМ22–ГМ24; todo/freight-tz.md Ф4-3): an order of <see cref="TankOrders"/>, as the
    /// refuelling of a ship in the yard's roster. It goes by the port's part: docking gives the vessel another id. In the save: FILL { id; part; body; biome;
    /// ship; TANK { name; stream; want; got; applied; flow; flowAt } } of <see cref="PortScenario"/>.
    /// </summary>
    public sealed class PortFill : ITankOrder
    {
        public const string NodeName = "FILL";

        public string Id = Guid.NewGuid().ToString("N");
        /// <summary>The port's flightID.</summary>
        public uint Part;
        public string Body, Biome;
        /// <summary>The ship's name when last seen.</summary>
        public string Ship = "";
        public readonly Dictionary<string, PortTank> Ports = new Dictionary<string, PortTank>(StringComparer.Ordinal);

        /// <summary>Not saved: looks in a row the ship was away from the node (it ends at two).</summary>
        public int Away;
        /// <summary>Not saved: over and out of the scenario — the next pour is another order (the window may still hold this one).</summary>
        public bool Over;
        /// <summary>Not saved: its reserves were compared with the depot's streams since the load.</summary>
        public bool Checked;

        public string Node => Body + ":" + Biome;
        public bool Going => Ports.Values.Any(t => t.Tank.Refuelling);
        public bool Done => Ports.Values.All(t => t.Done);

        string ITankOrder.Key => "port " + Id;
        string ITankOrder.Body => Body;
        string ITankOrder.Biome => Biome;
        string ITankOrder.Title => Ship;
        string ITankOrder.What => "fuel port of «" + Ship + "»";
        public Dictionary<string, YardTank> Tanks => Ports.ToDictionary(p => p.Key, p => p.Value.Tank, StringComparer.Ordinal);
        double ITankOrder.InTanks(YardTank t) => Ports.TryGetValue(t.Resource, out var p) ? Math.Min(p.Max, p.Amount + p.Pending) : 0;
        double ITankOrder.TanksHold(YardTank t) => Ports.TryGetValue(t.Resource, out var p) ? p.Max : 0;

        string ITankOrder.Text(string key, params object[] args)
        {
            switch (key)
            {
                case "RefuelDone": return Localizer.Format("#LOC_Homestead_Port_Done", Ship);
                case "RefuelNoStep": return Localizer.Format("#LOC_Homestead_Port_NoStep", args);
                case "RefuseNoTables": return Localizer.Format("#LOC_Homestead_Port_NoTables");
                default: return Localizer.Format("#LOC_Homestead_Yard_" + key, args);
            }
        }

        public void Save(ConfigNode n)
        {
            n.AddValue("id", Id);
            n.AddValue("part", Part);
            n.AddValue("body", Body);
            n.AddValue("biome", Biome);
            n.AddValue("ship", Ship);
            foreach (var t in Ports.Values)
            {
                var tn = n.AddNode("TANK");
                t.Save((k, v) => tn.AddValue(k, v));
            }
        }

        /// <summary>Null — it does not read; <paramref name="why"/>.</summary>
        public static PortFill Load(ConfigNode n, out string why)
        {
            why = null;
            var f = new PortFill { Id = n.GetValue("id"), Body = n.GetValue("body"), Biome = n.GetValue("biome"), Ship = n.GetValue("ship") ?? "" };
            if (string.IsNullOrEmpty(f.Id) || string.IsNullOrEmpty(f.Body) || string.IsNullOrEmpty(f.Biome) || !uint.TryParse(n.GetValue("part"), out f.Part))
            {
                why = "no id, part, body or biome";
                return null;
            }
            foreach (var tn in n.GetNodes("TANK"))
            {
                var t = PortTank.Load(tn.GetValue, YardTanks.Density, out string bad);
                if (t == null || f.Ports.ContainsKey(t.Tank.Resource))
                {
                    why = "a tank: " + (bad ?? "twice");
                    return null;
                }
                f.Ports[t.Tank.Resource] = t;
                TankOrders.SetStep(f, t.Tank);
            }
            return f;
        }
    }
}
