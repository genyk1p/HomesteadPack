using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;

namespace Homestead.Service
{
    /// <summary>
    /// A ship's maintenance at a node (todo/eng-tz.md Э9г, Э9д): the work «service» of its queue (Construction/JobsService.cs) — by the
    /// yard (<see cref="Yard"/>: whole parts, for money, the brigades' CP) or by the node's workshops (<see cref="Shop"/>: chosen nodes, no
    /// money, repair kits, their own rate while the node's Maintenance is booked for them). Its materials gather of the node's streams as a
    /// yard's order does (<see cref="IMaterialOrder"/>); a workshop takes what the streams do not give out of the ship's tanks at the
    /// placing. In the save, in its JOB: SERVICE { place; vessel_id; vessel; parts; paid; kits; maint; rate; workedAt; NODE { part; node;
    /// title } …; STOCK { name; need; tank; got; flow; flowAt } … }, the materials in t.
    /// </summary>
    public sealed class ServiceOrder : IMaterialOrder
    {
        public const string NodeName = "SERVICE", Yard = "yard", Shop = "shop";
        /// <summary>Every node of the part (a yard renews whole parts).</summary>
        public const string Whole = "*";
        /// <summary>The stream of the workshops (recipe «Maintenance»).</summary>
        public const string Maintenance = "Maintenance";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>A wear node by its part's flight id and its name in the table; <see cref="Whole"/> — all the part's.</summary>
        public sealed class Node
        {
            public uint Part;
            public string Type, Title;
            public bool Is(uint part, string type) => Part == part && (Type == Whole || type == Whole || Type == type);
        }

        /// <summary>Its work in the queue (set by it, not saved here).</summary>
        public string Body, Biome;
        public int JobId;

        public string Place = Yard;
        public Guid VesselId;
        public string Vessel = "";
        /// <summary>Its dry mass at the placing, t (the yard's limit).</summary>
        public double DryT;
        /// <summary>Funds the placing took (the yard): a cancel gives them back.</summary>
        public double Paid;
        /// <summary>Repair kits taken at the placing (the workshops): a cancel puts them on the node's warehouse.</summary>
        public int Kits;
        /// <summary>The Maintenance a day booked for it and the tonnes of work a day it makes; the UT it has worked up to.</summary>
        public int Maint;
        public double Rate, WorkedUT = -1;
        public readonly List<Node> Nodes = new List<Node>();
        public readonly Dictionary<string, YardStock> Stocks = new Dictionary<string, YardStock>(StringComparer.Ordinal);
        /// <summary>What of each came out of the ship's tanks, t (in the stock's <see cref="YardStock.Got"/> too).</summary>
        public readonly Dictionary<string, double> Tanks = new Dictionary<string, double>(StringComparer.Ordinal);

        // not saved
        /// <summary>Its last gathering failed (KSP.log says why).</summary>
        public bool Failed;
        /// <summary>The ship is not at the node since this UT, not in the game since this moment of the clock (&lt; 0 — it is).</summary>
        public double AwaySince = -1;
        public float GoneSince = -1;

        public bool IsShop => Place == Shop;

        string IMaterialOrder.Key => "service " + JobId;
        string IMaterialOrder.Body => Body;
        string IMaterialOrder.Biome => Biome;
        string IMaterialOrder.Title => Vessel;
        string IMaterialOrder.What => $"maintenance of «{Vessel}» (work {JobId})";
        string IMaterialOrder.UraniumName => YardOrder.DefaultUranium;   // never among its materials: fuel is not a node's
        Dictionary<string, YardStock> IMaterialOrder.Stocks => Stocks;

        /// <summary>The maintenance's own text of a key, else the yard's (the ones that do not speak of a ship built).</summary>
        public string Text(string key, params object[] args)
        {
            string own = "#LOC_Homestead_Upkeep_" + key;
            return Localizer.Format(Localizer.TryGetStringByTag(own, out _) ? own : "#LOC_Homestead_Yard_" + key, args);
        }

        /// <summary>What it books of the node, steps a day by resource: the streams its materials gather from, the workshops' Maintenance.</summary>
        public Dictionary<string, int> Reserved()
        {
            var d = Stocks.Values.Where(s => s.Flow > 0).ToDictionary(s => s.Name, s => s.Flow, StringComparer.Ordinal);
            if (Maint > 0) d[Maintenance] = Maint;
            return d;
        }

        public bool Has(uint part, string type) => Nodes.Any(n => n.Is(part, type));

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("place", Place);
            n.AddValue("vessel_id", VesselId.ToString("N"));
            n.AddValue("vessel", Vessel ?? "");
            n.AddValue("dry", DryT.ToString("R", Inv));
            n.AddValue("paid", Paid.ToString("R", Inv));
            n.AddValue("kits", Kits);
            n.AddValue("maint", Maint);
            n.AddValue("rate", Rate.ToString("R", Inv));
            n.AddValue("workedAt", WorkedUT.ToString("R", Inv));
            foreach (var x in Nodes)
            {
                var m = n.AddNode("NODE");
                m.AddValue("part", x.Part);
                m.AddValue("node", x.Type);
                m.AddValue("title", x.Title ?? "");
            }
            foreach (var s in Stocks.Values)
            {
                var m = n.AddNode("STOCK");
                m.AddValue("name", s.Name);
                m.AddValue("need", s.Need.ToString("R", Inv));
                m.AddValue("tank", (Tanks.TryGetValue(s.Name, out double t) ? t : 0).ToString("R", Inv));
                m.AddValue("got", s.Got.ToString("R", Inv));
                m.AddValue("flow", s.Flow);
                m.AddValue("flowAt", s.FlowUT.ToString("R", Inv));
            }
        }

        /// <summary>The SERVICE of a saved JOB, or null with <paramref name="why"/> (the scenario keeps the JOB as it is).</summary>
        public static ServiceOrder Load(ConfigNode n, out string why)
        {
            why = null;
            if (n == null)
            {
                why = "no SERVICE";
                return null;
            }
            var o = new ServiceOrder { Place = n.GetValue("place"), Vessel = n.GetValue("vessel") ?? "" };
            if (o.Place != Yard && o.Place != Shop) why = $"place «{o.Place}»";
            else if (!Guid.TryParse(n.GetValue("vessel_id") ?? "", out o.VesselId) || o.VesselId == Guid.Empty) why = $"vessel_id «{n.GetValue("vessel_id")}»";
            else if (!Num(n, "dry", out o.DryT) || o.DryT < 0) why = $"dry «{n.GetValue("dry")}»";
            else if (!Num(n, "paid", out o.Paid) || o.Paid < 0) why = $"paid «{n.GetValue("paid")}»";
            else if (!n.TryGetValue("kits", ref o.Kits) || o.Kits < 0) why = $"kits «{n.GetValue("kits")}»";
            else if (!n.TryGetValue("maint", ref o.Maint) || o.Maint < 0) why = $"maint «{n.GetValue("maint")}»";
            else if (!Num(n, "rate", out o.Rate) || o.Rate < 0 || o.IsShop && !(o.Rate > 0)) why = $"rate «{n.GetValue("rate")}»";
            else if (!Num(n, "workedAt", out o.WorkedUT)) why = $"workedAt «{n.GetValue("workedAt")}»";
            if (why != null) return null;
            foreach (var m in n.GetNodes("NODE"))
            {
                var x = new Node { Type = m.GetValue("node"), Title = m.GetValue("title") ?? "" };
                if (!uint.TryParse(m.GetValue("part"), NumberStyles.None, Inv, out x.Part) || string.IsNullOrEmpty(x.Type))
                {
                    why = $"a NODE «{m.GetValue("part")}» «{x.Type}»";
                    return null;
                }
                o.Nodes.Add(x);
            }
            if (o.Nodes.Count == 0) why = "no NODE";
            foreach (var m in n.GetNodes("STOCK"))
            {
                if (why != null) break;
                var s = new YardStock { Name = m.GetValue("name") };
                double tank = 0;
                if (string.IsNullOrEmpty(s.Name) || o.Stocks.ContainsKey(s.Name)) why = $"a bad STOCK «{s.Name}»";
                else if (!Num(m, "need", out s.Need) || !(s.Need > 0)) why = $"STOCK {s.Name} need «{m.GetValue("need")}»";
                else if (!Num(m, "tank", out tank) || tank < 0 || tank > s.Need * (1 + 1e-6)) why = $"STOCK {s.Name} tank «{m.GetValue("tank")}»";
                else if (!Num(m, "got", out s.Got) || s.Got < 0 || s.Got > s.Need * (1 + 1e-6) + 1e-9) why = $"STOCK {s.Name} got «{m.GetValue("got")}»";
                else if (!m.TryGetValue("flow", ref s.Flow) || s.Flow < 0) why = $"STOCK {s.Name} flow «{m.GetValue("flow")}»";
                else if (!Num(m, "flowAt", out s.FlowUT)) why = $"STOCK {s.Name} flowAt «{m.GetValue("flowAt")}»";
                else
                {
                    s.Got = Math.Min(s.Got, s.Need);
                    o.Stocks[s.Name] = s;
                    if (tank > 0) o.Tanks[s.Name] = tank;
                }
            }
            return why == null ? o : null;
        }

        static bool Num(ConfigNode n, string key, out double v)
        {
            v = 0;
            return double.TryParse(n.GetValue(key), NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
