using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Homestead.Routes.Core
{
    /// <summary>What a node of a ship wore in a sample: shares of its life (1 — all of it), by what wears it.</summary>
    public sealed class NodeWear
    {
        /// <summary>By ignitions; by the time it ran, on each leg ([0] A -> B, [1] B -> A); by anything else that is measured (a battery's age and cycles,
        /// a beam generator's hours, the ignitors of a fusion engine, a telescope).</summary>
        public double Ignitions, Other;
        public readonly double[] Time = new double[2];
        /// <summary>It failed critically in the sample (mended since or not); not one broken already when the sample began.</summary>
        public bool Critical;
        /// <summary>The shares at the last look; NaN — not looked at yet.</summary>
        internal double LastIgnitions = double.NaN, LastTime = double.NaN, LastOther = double.NaN;
        internal bool LastCritical;

        /// <summary>The share worn: the larger of ignitions and time — a node has one life, not their sum —, or the rest. A ship «без окон» flies the
        /// mean day, not its sample's: its time × the fuel ratio of the leg.</summary>
        public double Share(double ratioOut, double ratioBack) => Math.Max(Math.Max(Ignitions, Time[0] * ratioOut + Time[1] * ratioBack), Other);
    }

    /// <summary>
    /// The wear of a ship's nodes over its sample (ГМ13, ГМ18; todo/freight-tz.md Ф3-1): looked at from time to time; what a share grew by is added up, and a
    /// share that fell — the node was serviced or mended, by anyone and anywhere — goes on from zero: all it shows now is new. So a maintenance on the way
    /// does not hide what was worn before it. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public sealed class SampleWear
    {
        /// <summary>A share that fell by less has not fallen.</summary>
        public const double Noise = 1e-6;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        readonly Dictionary<string, NodeWear> _nodes = new Dictionary<string, NodeWear>(StringComparer.Ordinal);

        public IReadOnlyDictionary<string, NodeWear> Nodes => _nodes;

        /// <summary>The ship was looked at once: a node seen for the first time after that and failed has failed since.</summary>
        public bool Started;

        /// <summary>A node's name: its part's persistent id and its type.</summary>
        public static string Key(uint part, string type) => part.ToString(Inv) + "/" + type;

        public NodeWear Of(uint part, string type) => _nodes.TryGetValue(Key(part, type), out var n) ? n : null;

        /// <summary>The node as it is now; the first look at it only sets what the next ones count from.</summary>
        public void Look(uint part, string type, int leg, double ignitions, double time, double other, bool critical)
        {
            string key = Key(part, type);
            if (!_nodes.TryGetValue(key, out var n))
                _nodes[key] = n = new NodeWear { LastCritical = critical && !Started };
            n.Ignitions += Grown(ref n.LastIgnitions, ignitions);
            n.Time[leg] += Grown(ref n.LastTime, time);
            n.Other += Grown(ref n.LastOther, other);
            n.Critical |= critical && !n.LastCritical;
            n.LastCritical = critical;
        }

        static double Grown(ref double last, double now)
        {
            if (double.IsNaN(now) || double.IsInfinity(now))
                return 0;
            double was = last;
            if (now < was && now >= was - Noise)
                return 0;
            last = now;
            return double.IsNaN(was) ? 0 : now >= was ? now - was : Math.Max(0, now);
        }

        public void Clear()
        {
            _nodes.Clear();
            Started = false;
        }

        // a node's type has neither ',' nor '=' (Kerbalism's Reliability types are module names)
        public string Save() => string.Join(",", _nodes.Select(p => p.Key + "=" + string.Join(":", new[]
        {
            p.Value.Ignitions, p.Value.Time[0], p.Value.Time[1], p.Value.Other, p.Value.LastIgnitions, p.Value.LastTime, p.Value.LastOther,
        }.Select(v => v.ToString("R", Inv)).ToArray()) + ":" + ((p.Value.Critical ? 1 : 0) + (p.Value.LastCritical ? 2 : 0)).ToString(Inv)).ToArray());

        /// <summary>False — something of it did not read. <see cref="Started"/> is the caller's to set.</summary>
        public bool Load(string s)
        {
            Clear();
            bool ok = true;
            foreach (string item in (s ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int e = item.LastIndexOf('=');
                string[] f = e > 0 ? item.Substring(e + 1).Split(':') : new string[0];
                var v = new double[7];
                bool good = f.Length == 8;
                for (int i = 0; good && i < 7; i++)
                    good = double.TryParse(f[i], NumberStyles.Float, Inv, out v[i]) && !double.IsInfinity(v[i]) && (i >= 4 || v[i] >= 0);
                if (!good)
                {
                    ok = false;
                    continue;
                }
                int.TryParse(f[7], NumberStyles.Integer, Inv, out int failed);
                var n = new NodeWear
                {
                    Ignitions = v[0], Other = v[3], LastIgnitions = v[4], LastTime = v[5], LastOther = v[6], Critical = (failed & 1) != 0, LastCritical = (failed & 2) != 0,
                };
                n.Time[0] = v[1];
                n.Time[1] = v[2];
                _nodes[item.Substring(0, e)] = n;
            }
            return ok;
        }
    }

    /// <summary>A part aboard at the connection to A: what its copy costs, dry, and its name — for a part that does not come back (ГМ13, ГМ14).</summary>
    public struct StartPart
    {
        public double Cost;
        public string Name;
    }
}
