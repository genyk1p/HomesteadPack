using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;

namespace Homestead.Roads
{
    /// <summary>
    /// The building of a piece of way by the brigades of a base (ТС9, ТС11): the work «road» of its queue holds this. The materials — MaterialKits and Metals — gather by
    /// reserves of the base's free streams, by the yard's functions (<see cref="IMaterialOrder"/>). In the save: JOB { …; piece; ROADWORK { piece; lanes; raised; STOCK {
    /// name; need; got; flow; flowAt } … } }.
    /// </summary>
    public sealed class RoadOrder : IMaterialOrder
    {
        public const string NodeName = "ROADWORK";
        public const string Kits = "MaterialKits", Metals = "Metals";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Its work: the base and the work's id (set by the work, not saved here).</summary>
        public string Body, Biome;
        public int JobId;
        public int PieceId;
        /// <summary>The lanes the piece has when the work is done.</summary>
        public int Lanes = 1;
        /// <summary>The player moved it up the queue: it gives way to no other work any more (ТС11).</summary>
        public bool Raised;
        /// <summary>Not saved: its last gathering failed (KSP.log says why).</summary>
        public bool Failed;
        public readonly Dictionary<string, YardStock> Stocks = new Dictionary<string, YardStock>(StringComparer.Ordinal);

        public string Title => Lanes > 1 ? RoadBuilds.L("LaneTitle", RoadBuilds.Title(RoadsScenario.Piece(PieceId))) : RoadBuilds.Title(RoadsScenario.Piece(PieceId));

        string IMaterialOrder.Key => "road " + JobId;
        string IMaterialOrder.Body => Body;
        string IMaterialOrder.Biome => Biome;
        string IMaterialOrder.Title => Title;
        string IMaterialOrder.What => $"road {PieceId} (work {JobId})";
        string IMaterialOrder.UraniumName => null;
        Dictionary<string, YardStock> IMaterialOrder.Stocks => Stocks;

        /// <summary>The roads' own text of a key, else the yard's (those that do not speak of a ship).</summary>
        public string Text(string key, params object[] args)
        {
            string own = "#LOC_Homestead_Road_" + key;
            return Localizer.Format(Localizer.TryGetStringByTag(own, out _) ? own : "#LOC_Homestead_Yard_" + key, args);
        }

        internal void Need(string name, double t)
        {
            if (t > 0) Stocks[name] = new YardStock { Name = name, Need = t };
        }

        /// <summary>The reserves it holds of the base's streams, steps a day by resource.</summary>
        public Dictionary<string, int> Reserved()
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var s in Stocks.Values)
                if (s.Flow > 0) d[s.Name] = s.Flow;
            return d;
        }

        public void Save(ConfigNode job)
        {
            // on the work too: a JOB that does not read is found by it (ConstructionScenario.HasBrokenJob)
            job.AddValue("piece", PieceId);
            var n = job.AddNode(NodeName);
            n.AddValue("piece", PieceId);
            n.AddValue("lanes", Lanes);
            n.AddValue("raised", Raised);
            foreach (var st in Stocks.Values)
            {
                var m = n.AddNode("STOCK");
                m.AddValue("name", st.Name);
                m.AddValue("need", st.Need.ToString("R", Inv));
                m.AddValue("got", st.Got.ToString("R", Inv));
                m.AddValue("flow", st.Flow);
                m.AddValue("flowAt", st.FlowUT.ToString("R", Inv));
            }
        }

        static bool Num(ConfigNode n, string key, out double v) =>
            double.TryParse(n.GetValue(key), NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>Null with <paramref name="why"/> — the queue keeps its JOB as it is (its reserves are held).</summary>
        public static RoadOrder Load(ConfigNode n, out string why)
        {
            why = null;
            if (n == null)
            {
                why = "no " + NodeName;
                return null;
            }
            var o = new RoadOrder();
            if (!n.TryGetValue("piece", ref o.PieceId) || o.PieceId <= 0) why = $"piece «{n.GetValue("piece")}»";
            else if (!n.TryGetValue("lanes", ref o.Lanes) || o.Lanes < 1) why = $"lanes «{n.GetValue("lanes")}»";
            else if (!n.TryGetValue("raised", ref o.Raised)) why = $"raised «{n.GetValue("raised")}»";
            if (why != null) return null;
            foreach (var m in n.GetNodes("STOCK"))
            {
                var st = new YardStock { Name = m.GetValue("name") };
                if (string.IsNullOrEmpty(st.Name) || o.Stocks.ContainsKey(st.Name)) why = $"STOCK «{st.Name}»";
                else if (!Num(m, "need", out st.Need) || !(st.Need > 0)) why = $"STOCK {st.Name} need «{m.GetValue("need")}»";
                else if (!Num(m, "got", out st.Got) || st.Got < 0 || st.Got > st.Need * (1 + 1e-6) + 1e-9) why = $"STOCK {st.Name} got «{m.GetValue("got")}»";
                else if (!m.TryGetValue("flow", ref st.Flow) || st.Flow < 0) why = $"STOCK {st.Name} flow «{m.GetValue("flow")}»";
                else if (!Num(m, "flowAt", out st.FlowUT)) why = $"STOCK {st.Name} flowAt «{m.GetValue("flowAt")}»";
                if (why != null) return null;
                st.Got = Math.Min(st.Got, st.Need);
                o.Stocks[st.Name] = st;
            }
            if (o.Stocks.Count > 0) return o;
            why = "no STOCK";
            return null;
        }
    }
}
