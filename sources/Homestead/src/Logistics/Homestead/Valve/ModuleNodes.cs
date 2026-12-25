using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Radiation.Core;
using Homestead.Valve.Core;

namespace Homestead.Valve
{
    /// <summary>
    /// The record of a module that joined a node (Core/ModuleRecord) in the save, inside its DEPOT — saved and read with the streams
    /// it is the account of:
    ///   NODE_MODULE { id; key; title; mass; ut; [placeKey]; [seats; inFlight]; [solar]; [cell]; [berm = waiting | unshielded | done |
    ///     released; none — no key]; [bermAsked]; [HELD {…} — what it holds back till its berm is done];
    ///     IN { &lt;resource&gt; = &lt;steps&gt; } OUT {…} FLOW { body; biome; IN {…} OUT {…} } … CARGO { from; fromBiome; to; toBiome; resource; steps } … }
    /// One that does not read is kept as it was (Depot): the valve does not see it.
    /// </summary>
    internal static class ModuleNodes
    {
        public const string NodeName = "NODE_MODULE";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static void Save(ModuleRecord r, ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("id", r.Id);
            n.AddValue("key", r.Key ?? "");
            n.AddValue("title", r.Title ?? "");
            n.AddValue("mass", r.MassT.ToString("R", Inv));
            n.AddValue("ut", r.Ut.ToString("R", Inv));
            if (!string.IsNullOrEmpty(r.PlaceKey)) n.AddValue("placeKey", r.PlaceKey);
            if (r.Terminal)
            {
                n.AddValue("seats", r.Seats);
                n.AddValue("inFlight", r.InFlight);
            }
            if (r.SolarPower >= 0) n.AddValue("solar", r.SolarPower);
            if (r.CellId > 0) n.AddValue("cell", r.CellId);
            if (!string.IsNullOrEmpty(r.Field)) n.AddValue("field", r.Field);
            if (r.Berm != Berm.None) n.AddValue("berm", BermRules.Key(r.Berm));
            if (r.BermAsked) n.AddValue("bermAsked", true);
            SaveSteps(n, "HELD", r.Held);
            SaveSteps(n, "IN", r.In);
            SaveSteps(n, "OUT", r.Out);
            foreach (var f in r.Flows)
            {
                var fn = n.AddNode("FLOW");
                fn.AddValue("body", f.Body ?? "");
                fn.AddValue("biome", f.Biome ?? "");
                SaveSteps(fn, "IN", f.In);
                SaveSteps(fn, "OUT", f.Out);
            }
            foreach (var c in r.Cargo)
            {
                var cn = n.AddNode("CARGO");
                cn.AddValue("from", c.FromBody ?? "");
                cn.AddValue("fromBiome", c.FromBiome ?? "");
                cn.AddValue("to", c.ToBody ?? "");
                cn.AddValue("toBiome", c.ToBiome ?? "");
                cn.AddValue("resource", c.Resource ?? "");
                cn.AddValue("steps", c.Steps);
                if (c.Haul) cn.AddValue("haul", true);
            }
        }

        static void SaveSteps(ConfigNode parent, string name, Dictionary<string, int> steps)
        {
            if (steps.Count == 0) return;
            var n = parent.AddNode(name);
            foreach (var kv in steps) n.AddValue(kv.Key, kv.Value);
        }

        /// <summary>The record of a NODE_MODULE; null with <paramref name="error"/>.</summary>
        public static ModuleRecord Load(ConfigNode n, out string error)
        {
            error = null;
            var r = new ModuleRecord { Key = n.GetValue("key") ?? "", Title = n.GetValue("title") ?? "", PlaceKey = n.GetValue("placeKey") ?? "" };
            if (!Int(n, "id", out r.Id) || r.Id <= 0) error = $"id «{n.GetValue("id")}»";
            else if (!Number(n, "mass", out r.MassT)) error = $"mass «{n.GetValue("mass")}»";
            else if (!Number(n, "ut", out r.Ut)) error = $"ut «{n.GetValue("ut")}»";
            if (error == null && n.HasValue("seats"))
            {
                r.Terminal = true;
                if (!Int(n, "seats", out r.Seats) || !Int(n, "inFlight", out r.InFlight)) error = "seats or inFlight";
            }
            if (error == null && n.HasValue("solar") && !Int(n, "solar", out r.SolarPower)) error = $"solar «{n.GetValue("solar")}»";
            if (error == null && n.HasValue("cell") && !Int(n, "cell", out r.CellId)) error = $"cell «{n.GetValue("cell")}»";
            if (error == null && n.HasValue("berm") && !BermRules.TryKey(n.GetValue("berm"), out r.Berm)) error = $"berm «{n.GetValue("berm")}»";
            r.Field = n.GetValue("field") ?? "";
            n.TryGetValue("bermAsked", ref r.BermAsked);
            if (error == null) error = LoadSteps(n, "IN", r.In) ?? LoadSteps(n, "OUT", r.Out) ?? LoadSteps(n, "HELD", r.Held);
            if (error == null)
                foreach (var kv in r.Held)
                    if (!r.Out.TryGetValue(kv.Key, out int gives) || kv.Value > gives || r.Berm != Berm.Waiting)
                        error = $"HELD {kv.Key} {kv.Value} of a module giving {gives}, berm {BermRules.Key(r.Berm)}";
            foreach (var fn in n.GetNodes("FLOW"))
            {
                if (error != null) break;
                var f = new NodeFlow { Body = fn.GetValue("body"), Biome = fn.GetValue("biome") };
                if (string.IsNullOrEmpty(f.Body) || string.IsNullOrEmpty(f.Biome)) error = "a FLOW without its node";
                else error = LoadSteps(fn, "IN", f.In) ?? LoadSteps(fn, "OUT", f.Out);
                r.Flows.Add(f);
            }
            foreach (var cn in n.GetNodes("CARGO"))
            {
                if (error != null) break;
                var c = new WasteCargo
                {
                    FromBody = cn.GetValue("from"), FromBiome = cn.GetValue("fromBiome"), ToBody = cn.GetValue("to"), ToBiome = cn.GetValue("toBiome"),
                    Resource = cn.GetValue("resource"),
                };
                if (string.IsNullOrEmpty(c.FromBody) || string.IsNullOrEmpty(c.FromBiome) || string.IsNullOrEmpty(c.ToBody)
                    || string.IsNullOrEmpty(c.ToBiome) || string.IsNullOrEmpty(c.Resource) || !Int(cn, "steps", out c.Steps) || c.Steps <= 0)
                    error = "a CARGO that does not read";
                cn.TryGetValue("haul", ref c.Haul);
                r.Cargo.Add(c);
            }
            return error == null ? r : null;
        }

        static string LoadSteps(ConfigNode parent, string name, Dictionary<string, int> steps)
        {
            var n = parent.GetNode(name);
            if (n == null) return null;
            foreach (ConfigNode.Value v in n.values)
            {
                if (!int.TryParse(v.value, NumberStyles.Integer, Inv, out int s) || s < 0 || steps.ContainsKey(v.name))
                    return $"{name} {v.name} «{v.value}»";
                steps[v.name] = s;
            }
            return null;
        }

        static bool Int(ConfigNode n, string key, out int v) => int.TryParse(n.GetValue(key), NumberStyles.Integer, Inv, out v);

        static bool Number(ConfigNode n, string key, out double v) =>
            double.TryParse(n.GetValue(key), NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
