using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Yard.Core;

namespace Homestead.Service.Core
{
    /// <summary>What the maintenance of some nodes takes (Э9б; no money in flight and in the workshops — ДВ6 A, ДВ7 A, ДВ9 A).</summary>
    public sealed class ServiceNeed
    {
        public int Nodes;
        /// <summary>Repair kits, as tools.</summary>
        public int Kits;
        /// <summary>Tonnes by material.</summary>
        public readonly Dictionary<string, double> Tonnes = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>The work, t: what is renewed, so the tonnes of all materials (a part outside the tables too).</summary>
        public double WorkT => Tonnes.Values.Sum();

        public ServiceNeed Add(ServiceNeed other)
        {
            if (other == null) return this;
            Nodes += other.Nodes;
            Kits += other.Kits;
            foreach (var kv in other.Tonnes) Tonnes[kv.Key] = (Tonnes.TryGetValue(kv.Key, out double t) ? t : 0) + kv.Value;
            return this;
        }

        /// <summary>Units of each material: tonnes ÷ its density (t a unit). A material without a density — FormatException.</summary>
        public Dictionary<string, double> Units(Func<string, double> density)
        {
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var kv in Tonnes)
            {
                double den = density(kv.Key);
                if (!(den > 0)) throw new FormatException($"no density of «{kv.Key}»");
                d[kv.Key] = kv.Value / den;
            }
            return d;
        }
    }

    /// <summary>
    /// What a node's maintenance takes, one pure function for every place but Kerbin (todo/eng-tz.md Э9б; ДП21, ДВ3 Б, ДВ5; Kerbin
    /// counts whole copies — Ships/Core/ShipMoney). The node is an equal share of its part — or a sample part × a multiplier —;
    /// the share renewed is the larger of the least one and the node's wear, all of it after a critical failure. The materials —
    /// what the yard's table says the part is built of, as shares of its mass (YardMaterials).
    /// </summary>
    public static class ServiceCost
    {
        /// <summary>ДВ3 Б: s = critical ? 1 : max(least share; wear), not above 1.</summary>
        public static double Share(bool critical, double wear, double least) =>
            critical ? 1 : Math.Min(1, Math.Max(least, double.IsNaN(wear) ? 0 : wear));

        /// <param name="partDryT">the part's dry mass, t (its stored things left out; in the game — Service/ServiceData.MassT); for the battery's node —
        /// the mass of the battery (ServiceData.BatteryT)</param>
        /// <param name="share">the share renewed (<see cref="Share"/>)</param>
        public static ServiceNeed Of(ServiceTable table, YardPartTable yard, string part, double partDryT, ServiceNode node, double share)
        {
            var need = new ServiceNeed { Nodes = 1, Kits = node.Step.Kits };
            string name = part;
            double mass = Math.Max(0, partDryT) / Math.Max(1, table.NodesOnPart(part));
            if (node.Battery)
            {
                name = table.BatteryLike;
                mass = Math.Max(0, partDryT);
            }
            else if (node.Sample != null)
            {
                // the sample at its mass in the table (the model's): it is not on the ship
                if (!yard.TryGet(node.Sample, out var row)) throw new FormatException($"the sample part «{node.Sample}» is not in the yard's table");
                name = node.Sample;
                mass = row.MassT * node.SampleMult;
            }
            var m = YardMaterials.Sum(yard, new[] { new YardPiece(name, mass) });
            if (m.BadMass.Count > 0) throw new FormatException($"the mass of «{name}» is not a number ({partDryT})");
            foreach (var kv in m.Tonnes) need.Tonnes[kv.Key] = kv.Value * share;
            return need;
        }

        /// <summary>Litres of the mixed tank that hold every material of <paramref name="units"/> (ДВ8 Б): the largest of
        /// «litres needed ÷ litres in a litre of the mix».</summary>
        public static double MixLitres(ServiceTable table, IDictionary<string, double> units)
        {
            double v = 0;
            foreach (var kv in units)
            {
                if (!(kv.Value > 0)) continue;
                if (!table.Mix.TryGetValue(kv.Key, out double x) || !(x > 0)) throw new FormatException($"no «{kv.Key}» in the mix");
                v = Math.Max(v, kv.Value / table.UnitsPerLitre / x);
            }
            return v;
        }

        /// <summary>What is short: needed more than there is (beyond the rounding of the game's tanks), by how much.</summary>
        public static Dictionary<string, double> Short(IDictionary<string, double> need, Func<string, double> have)
        {
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var kv in need)
            {
                double lack = kv.Value - have(kv.Key);
                if (lack > Math.Max(1e-6, kv.Value * 1e-6)) d[kv.Key] = lack;
            }
            return d;
        }
    }
}
