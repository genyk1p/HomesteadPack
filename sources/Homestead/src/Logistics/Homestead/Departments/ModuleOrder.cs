using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Departments.Core;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;

namespace Homestead.Departments
{
    /// <summary>
    /// A module of a colony built on the spot (todo/departments-tz.md, D-4; rules_departments.txt ОТ21–ОТ30): the pair part +
    /// recipe, what the placing paid (ОТ24: given back whole by a cancel, ОТ30), the departments it needs (ОТ16, ОТ35: the
    /// condition of its work), its mass, and its materials with the reserves of the node's streams they gather by — the yard's
    /// functions (Y-2, ОТ25; <see cref="IMaterialOrder"/>). It lives in its work of the node's queue (JobRecord «module»): in the
    /// save BUILD { part; recipe; title; paid; dept; mass; uraniumName; MATERIAL { name; t } …; STOCK { name; got; flow;
    /// flowAt } … }, the materials in t, the uranium (ОТ27) in its units.
    /// </summary>
    public sealed class ModuleOrder : IMaterialOrder
    {
        public const string NodeName = "BUILD";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Its work in the queue: the node and the work's id (set by the work, not saved here).</summary>
        public string Body, Biome;
        public int JobId;

        /// <summary>The part as the game names it (dotted), the recipe's RecipeKey; the title at the placing — the module and its
        /// recipe as the player read them (its line when the part is gone from the game).</summary>
        public string Part, RecipeKey, Name;
        /// <summary>ОТ24: funds the placing took (the work × the experience multiplier then) — ОТ30: a cancel gives it back.</summary>
        public double Paid;
        /// <summary>ОТ16: the departments the pair needs, as the list said at the placing (what was paid for).</summary>
        public DeptSet Needed;
        /// <summary>The module with its recipe, t (А2); its work is the same in CP·days (ОТ28).</summary>
        public double MassT;
        /// <summary>ОТ27: the uranium's resource (counted in units); the module needs it only if it is among <see cref="Materials"/>.</summary>
        public string Uranium = YardOrder.DefaultUranium;
        /// <summary>What it needs of each: t of the materials, units of the uranium.</summary>
        public readonly Dictionary<string, double> Materials = new Dictionary<string, double>(StringComparer.Ordinal);
        public readonly Dictionary<string, YardStock> Stocks = new Dictionary<string, YardStock>(StringComparer.Ordinal);

        /// <summary>Not saved: its last gathering failed (KSP.log says why) — the queue's line says so.</summary>
        public bool Failed;

        string IMaterialOrder.Key => "module " + JobId;
        string IMaterialOrder.Body => Body;
        string IMaterialOrder.Biome => Biome;
        string IMaterialOrder.Title => Name;
        string IMaterialOrder.What => $"module build «{Name}» (work {JobId})";
        string IMaterialOrder.UraniumName => Uranium;
        Dictionary<string, YardStock> IMaterialOrder.Stocks => Stocks;

        /// <summary>The departments' own text of a key, else the yard's (the ones that do not speak of a ship).</summary>
        public string Text(string key, params object[] args)
        {
            string own = "#LOC_Homestead_Dept_" + key;
            return Localizer.Format(Localizer.TryGetStringByTag(own, out _) ? own : "#LOC_Homestead_Yard_" + key, args);
        }

        /// <summary>A stock for each material needed, nothing gathered or reserved; the ones there stay.</summary>
        public void MakeStocks()
        {
            foreach (var kv in Materials)
                if (kv.Value > 0 && !Stocks.ContainsKey(kv.Key))
                    Stocks[kv.Key] = new YardStock { Name = kv.Key, Need = kv.Value };
        }

        /// <summary>The reserves it holds of the node's streams, steps a day by resource.</summary>
        public Dictionary<string, int> Reserved()
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var s in Stocks.Values)
                if (s.Flow > 0) d[s.Name] = s.Flow;
            return d;
        }

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("part", Part ?? "");
            n.AddValue("recipe", RecipeKey ?? "");
            n.AddValue("title", Name ?? "");
            n.AddValue("paid", Paid.ToString("R", Inv));
            n.AddValue("dept", Needed == DeptSet.None ? DepartmentRules.NoneText : DepartmentRules.Letters(Needed));
            n.AddValue("mass", MassT.ToString("R", Inv));
            n.AddValue("uraniumName", Uranium ?? YardOrder.DefaultUranium);
            foreach (var kv in Materials)
            {
                var m = n.AddNode("MATERIAL");
                m.AddValue("name", kv.Key);
                m.AddValue("t", kv.Value.ToString("R", Inv));
            }
            foreach (var st in Stocks.Values)
            {
                var m = n.AddNode("STOCK");
                m.AddValue("name", st.Name);
                m.AddValue("got", st.Got.ToString("R", Inv));
                m.AddValue("flow", st.Flow);
                m.AddValue("flowAt", st.FlowUT.ToString("R", Inv));
            }
        }

        /// <summary>The BUILD of a saved JOB, or null with <paramref name="why"/> (the scenario keeps the JOB as it is: its money
        /// was paid and its reserves are held).</summary>
        public static ModuleOrder Load(ConfigNode n, out string why)
        {
            why = null;
            if (n == null)
            {
                why = "no BUILD";
                return null;
            }
            var o = new ModuleOrder
            {
                Part = n.GetValue("part"), RecipeKey = n.GetValue("recipe"), Name = n.GetValue("title") ?? "",
                Uranium = n.GetValue("uraniumName") ?? YardOrder.DefaultUranium,
            };
            if (string.IsNullOrEmpty(o.Part) || string.IsNullOrEmpty(o.RecipeKey)) why = "no part or recipe";
            else if (!Num(n, "paid", out o.Paid) || o.Paid < 0) why = $"paid «{n.GetValue("paid")}»";
            else if (!Num(n, "mass", out o.MassT) || !(o.MassT > 0)) why = $"mass «{n.GetValue("mass")}»";
            else if (!DepartmentRules.TryParse(n.GetValue("dept"), out o.Needed)) why = $"dept «{n.GetValue("dept")}»";
            else
                foreach (var m in n.GetNodes("MATERIAL"))
                {
                    string name = m.GetValue("name");
                    if (string.IsNullOrEmpty(name) || o.Materials.ContainsKey(name) || !Num(m, "t", out double t) || !(t > 0))
                    {
                        why = $"a bad MATERIAL {name}";
                        break;
                    }
                    o.Materials[name] = t;
                }
            if (why == null && o.Materials.Count == 0) why = "no MATERIAL";
            if (why != null) return null;
            o.MakeStocks();
            foreach (var m in n.GetNodes("STOCK"))
            {
                string name = m.GetValue("name");
                int flow = 0;
                if (string.IsNullOrEmpty(name) || !o.Stocks.TryGetValue(name, out var st))
                    why = $"a STOCK {name} it does not need";
                else if (!Num(m, "got", out double got) || got < 0 || got > st.Need * (1 + 1e-6) + 1e-9)
                    why = $"STOCK {name} got «{m.GetValue("got")}» (need {st.Need})";
                else if (!m.TryGetValue("flow", ref flow) || flow < 0)
                    why = $"STOCK {name} flow «{m.GetValue("flow")}»";
                else if (!Num(m, "flowAt", out double at))
                    why = $"STOCK {name} flowAt «{m.GetValue("flowAt")}»";
                else
                {
                    st.Got = Math.Min(got, st.Need);
                    st.Flow = flow;
                    st.FlowUT = at;
                    continue;
                }
                break;
            }
            return why == null ? o : null;
        }

        static bool Num(ConfigNode n, string key, out double v) =>
            double.TryParse(n.GetValue(key), NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
