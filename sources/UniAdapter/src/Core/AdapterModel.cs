using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UniAdapterMod.Core
{
    /// <summary>
    /// A config node without KSP: values and child nodes, in file order. The module fills it from KSP's ConfigNode,
    /// the tests from the generated part config, so the same model numbers reach both.
    /// </summary>
    public sealed class RawNode
    {
        public readonly List<KeyValuePair<string, string>> Values = new List<KeyValuePair<string, string>>();
        public readonly List<KeyValuePair<string, RawNode>> Nodes = new List<KeyValuePair<string, RawNode>>();

        public string Get(string key) => Values.FirstOrDefault(v => v.Key == key).Value;
        public IEnumerable<RawNode> All(string name) => Nodes.Where(n => n.Key == name).Select(n => n.Value);
    }

    public sealed class Material
    {
        public string Id;
        public string Heat;
        public double K;
        public string TechNode;
    }

    /// <summary>
    /// The economy model's numbers for the adapter, as the generator (tools/gen_config.py) writes them into
    /// MODULE { name = UniAdapter }: keys of balance.toml [adapter], [frame] price_per_t, ref_cost, and the nodes
    /// BULKHEAD (world.toml [bulkhead_m]), HEAT ([adapter.heat.*]), MATERIAL ([adapter.material.*]).
    /// Parse throws on a missing, unreadable or senseless number (a step of 0, a price of 0, a duplicate id...): a model
    /// the module cannot use must not give a silent 0 or NaN.
    /// </summary>
    public sealed class AdapterModel
    {
        public double RefCost, PricePerT;
        public double DStep, LMin, LMaxPerD, LStep, HalfAngleMaxDeg;
        public double CSqrt, SigmaMin, RingKgPerM;
        public double BfBaseKN, BfDRef;
        public double KMin, KMax, KStep;
        public double SZeroBelow, DPerSize;
        public int OffsetMin, OffsetMax, NodeSizeMin;
        public bool LinkDefaultOn, LinkStrengthCapped;
        /// <summary>Profile nominals (name, diameter m), smallest first; first and last are the diameter limits.</summary>
        public List<KeyValuePair<string, double>> Bulkheads = new List<KeyValuePair<string, double>>();
        /// <summary>Heat steps in model order (h0 ordinary first): id -> maxTemp = skinMaxTemp, K.</summary>
        public List<KeyValuePair<string, double>> HeatSteps = new List<KeyValuePair<string, double>>();
        public List<Material> Materials = new List<Material>();

        public double DMin => Bulkheads[0].Value;
        public double DMax => Bulkheads[Bulkheads.Count - 1].Value;

        public double HeatTemp(string id)
        {
            foreach (var h in HeatSteps)
                if (h.Key == id) return h.Value;
            return double.NaN;
        }

        public Material MaterialById(string id) => Materials.FirstOrDefault(m => m.Id == id);

        public static AdapterModel Parse(RawNode n)
        {
            var missing = new List<string>();
            double D(string key)
            {
                string s = n.Get(key);
                if (s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    return v;
                missing.Add(key);
                return double.NaN;
            }
            int I(string key)
            {
                string s = n.Get(key);
                if (s != null && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                    return v;
                missing.Add(key);
                return 0;
            }
            bool B(string key)
            {
                string s = n.Get(key);
                if (s != null && bool.TryParse(s, out bool v)) return v;
                missing.Add(key);
                return false;
            }

            var m = new AdapterModel
            {
                RefCost = D("ref_cost"), PricePerT = D("price_per_t"),
                DStep = D("d_step_m"), LMin = D("l_min_m"), LMaxPerD = D("l_max_per_d"), LStep = D("l_step_m"),
                HalfAngleMaxDeg = D("half_angle_max_deg"),
                CSqrt = D("c_sqrt"), SigmaMin = D("sigma_min"), RingKgPerM = D("ring_kg_per_m"),
                BfBaseKN = D("bf_base_kN"), BfDRef = D("bf_d_ref_m"),
                KMin = D("k_min"), KMax = D("k_max"), KStep = D("k_step"),
                SZeroBelow = D("s_zero_below_m"), DPerSize = D("d_per_size_m"),
                OffsetMin = I("offset_min"), OffsetMax = I("offset_max"), NodeSizeMin = I("node_size_min"),
                LinkDefaultOn = B("link_default_on"), LinkStrengthCapped = B("link_strength_capped"),
            };

            foreach (var b in n.All("BULKHEAD"))
                foreach (var kv in b.Values)
                    if (double.TryParse(kv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                        m.Bulkheads.Add(new KeyValuePair<string, double>(kv.Key, d));
                    else
                        missing.Add("BULKHEAD." + kv.Key);
            m.Bulkheads.Sort((a, b) => a.Value.CompareTo(b.Value));

            foreach (var h in n.All("HEAT"))
            {
                string id = h.Get("id");
                if (id != null && double.TryParse(h.Get("t_game"), NumberStyles.Float, CultureInfo.InvariantCulture,
                        out double t))
                    m.HeatSteps.Add(new KeyValuePair<string, double>(id, t));
                else
                    missing.Add("HEAT " + (id ?? "?"));
            }

            foreach (var x in n.All("MATERIAL"))
            {
                string id = x.Get("id");
                if (id != null && x.Get("heat") != null && x.Get("node") != null &&
                    double.TryParse(x.Get("k"), NumberStyles.Float, CultureInfo.InvariantCulture, out double k))
                    m.Materials.Add(new Material { Id = id, Heat = x.Get("heat"), K = k, TechNode = x.Get("node") });
                else
                    missing.Add("MATERIAL " + (id ?? "?"));
            }

            if (m.Bulkheads.Count < 2) missing.Add("BULKHEAD (need at least two nominals)");
            if (m.HeatSteps.Count == 0) missing.Add("HEAT");
            if (m.Materials.Count == 0) missing.Add("MATERIAL");
            foreach (var mat in m.Materials)
                if (double.IsNaN(m.HeatTemp(mat.Heat))) missing.Add($"MATERIAL {mat.Id}: unknown heat step {mat.Heat}");
            foreach (var h in m.HeatSteps)
                if (!m.Materials.Any(x => x.Heat == h.Key)) missing.Add($"HEAT {h.Key}: no MATERIAL of this step");

            // Numbers that parse but make no sense would give NaN or a free part, not an error: refuse them too.
            void Positive(string what, double v) { if (!(v > 0)) missing.Add($"{what} = {v} (must be > 0)"); }
            Positive("ref_cost", m.RefCost); Positive("price_per_t", m.PricePerT);
            Positive("d_step_m", m.DStep); Positive("l_min_m", m.LMin); Positive("l_max_per_d", m.LMaxPerD);
            Positive("l_step_m", m.LStep); Positive("c_sqrt", m.CSqrt); Positive("sigma_min", m.SigmaMin);
            Positive("bf_base_kN", m.BfBaseKN); Positive("bf_d_ref_m", m.BfDRef); Positive("k_min", m.KMin);
            Positive("k_step", m.KStep); Positive("d_per_size_m", m.DPerSize);
            if (!(m.RingKgPerM >= 0)) missing.Add($"ring_kg_per_m = {m.RingKgPerM} (must be >= 0)");
            if (!(m.HalfAngleMaxDeg > 0 && m.HalfAngleMaxDeg < 90))
                missing.Add($"half_angle_max_deg = {m.HalfAngleMaxDeg} (must be in (0, 90))");
            if (!(m.KMin <= m.KMax)) missing.Add($"k_min {m.KMin} > k_max {m.KMax}");
            if (m.OffsetMin > m.OffsetMax) missing.Add($"offset_min {m.OffsetMin} > offset_max {m.OffsetMax}");
            foreach (var b in m.Bulkheads) Positive("BULKHEAD." + b.Key, b.Value);
            foreach (var h in m.HeatSteps) Positive($"HEAT {h.Key} t_game", h.Value);
            foreach (var x in m.Materials) Positive($"MATERIAL {x.Id} k", x.K);
            foreach (var id in m.HeatSteps.GroupBy(h => h.Key).Where(g => g.Count() > 1).Select(g => g.Key))
                missing.Add($"HEAT {id} twice");
            foreach (var id in m.Materials.GroupBy(x => x.Id).Where(g => g.Count() > 1).Select(g => g.Key))
                missing.Add($"MATERIAL {id} twice");
            // the longest allowed length must not fall below the shortest one for the smallest nominal
            if (m.Bulkheads.Count >= 2 && m.LMaxPerD * m.DMin < m.LMin)
                missing.Add($"l_max_per_d x smallest nominal < l_min_m");
            if (missing.Count > 0)
                throw new FormatException("UniAdapter model: missing or bad " + string.Join(", ", missing));
            return m;
        }
    }
}
