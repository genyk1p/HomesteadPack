using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Roads.Core;

namespace Homestead.Roads
{
    /// <summary>
    /// A piece of road or ropeway between two bases of a body (ТС9–ТС13): ready, or built so far. In the save (RoadsScenario): PIECE { id; body; a; b; kind; km; lanes; laneDone; done;
    /// work; mk; metals; tunnelKm; bridgeKm; path = lat,lon;…; via = lat,lon;…; dig = tunnel | bridge,lat,lon,lat,lon … }. Its ends are the depots' names, looked for in the
    /// registry when they are needed. While a work of a queue builds it, <see cref="Done"/> stays what it was at the order: the work has its own share
    /// (<see cref="RoadBuilds.ShareOf"/>).
    /// </summary>
    public sealed class RoadPiece
    {
        public const string NodeName = "PIECE";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public int Id;
        public string Body, A, B;
        public WayKind Kind;
        public double Km;
        public int Lanes = 1;
        /// <summary>0–1; 1 — it carries.</summary>
        public double Done;
        /// <summary>Of a ready piece: what stands of one lane more, when its work was cancelled half-way (0 — nothing).</summary>
        public double LaneDone;
        /// <summary>What a lane of it takes whole: CP·days, t of MaterialKits and Metals.</summary>
        public double Work, KitsT, MetalsT;
        public double TunnelKm, BridgeKm;
        /// <summary>The way for the map and the look (latitude, longitude), the points the player led it through, its tunnels and bridges.</summary>
        public List<double[]> Path = new List<double[]>(), Via = new List<double[]>();
        public List<Dig> Digs = new List<Dig>();

        public bool Ready => Done >= 1;
        public string Other(string end) => end == A ? B : A;
        public bool Touches(string end) => end == A || end == B;
        public bool Joins(string body, string a, string b) => Body == body && Touches(a) && Other(a) == b;
        public RoadCost Cost => new RoadCost { Work = Work, KitsT = KitsT, MetalsT = MetalsT };

        static string Text(double v) => v.ToString("R", Inv);

        internal static string Write(IEnumerable<double[]> points) =>
            string.Join(";", points.Select(p => p[0].ToString("F5", Inv) + "," + p[1].ToString("F5", Inv)).ToArray());

        /// <summary>Null — not such a text; nothing — no points.</summary>
        internal static List<double[]> Read(string text)
        {
            var list = new List<double[]>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string t in text.Split(';'))
            {
                double[] p = Numbers(t);
                if (p == null || p.Length != 2) return null;
                list.Add(p);
            }
            return list;
        }

        static double[] Numbers(string text)
        {
            var bits = text.Split(',');
            var v = new double[bits.Length];
            for (int i = 0; i < bits.Length; i++)
                if (!double.TryParse(bits[i], NumberStyles.Float, Inv, out v[i]) || double.IsNaN(v[i]) || double.IsInfinity(v[i])) return null;
            return v;
        }

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("id", Id);
            n.AddValue("body", Body);
            n.AddValue("a", A);
            n.AddValue("b", B);
            n.AddValue("kind", RoadRules.IdOf(Kind));
            n.AddValue("km", Text(Km));
            n.AddValue("lanes", Lanes);
            if (LaneDone > 0) n.AddValue("laneDone", Text(LaneDone));
            n.AddValue("done", Text(Done));
            n.AddValue("work", Text(Work));
            n.AddValue("mk", Text(KitsT));
            n.AddValue("metals", Text(MetalsT));
            n.AddValue("tunnelKm", Text(TunnelKm));
            n.AddValue("bridgeKm", Text(BridgeKm));
            n.AddValue("path", Write(Path));
            if (Via.Count > 0) n.AddValue("via", Write(Via));
            foreach (var d in Digs)
                n.AddValue("dig", (d.Tunnel ? "tunnel," : "bridge,") + string.Join(",", new[] { d.Lat1, d.Lon1, d.Lat2, d.Lon2 }.Select(x => x.ToString("F5", Inv)).ToArray()));
        }

        static bool Number(ConfigNode n, string key, out double v) =>
            double.TryParse(n.GetValue(key), NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && !double.IsInfinity(v) && v >= 0;

        /// <summary>Null with <paramref name="why"/> — the scenario keeps the node as it is.</summary>
        public static RoadPiece Load(ConfigNode n, out string why)
        {
            why = null;
            var p = new RoadPiece { Body = n.GetValue("body"), A = n.GetValue("a"), B = n.GetValue("b") };
            if (!n.TryGetValue("id", ref p.Id) || p.Id <= 0) why = $"id «{n.GetValue("id")}»";
            else if (string.IsNullOrEmpty(p.Body) || string.IsNullOrEmpty(p.A) || string.IsNullOrEmpty(p.B) || p.A == p.B) why = "no body or two ends";
            else if (!RoadRules.TryKind(n.GetValue("kind"), out p.Kind)) why = $"kind «{n.GetValue("kind")}»";
            else if (!Number(n, "km", out p.Km) || !(p.Km > 0)) why = $"km «{n.GetValue("km")}»";
            else if (!n.TryGetValue("lanes", ref p.Lanes) || p.Lanes < 1) why = $"lanes «{n.GetValue("lanes")}»";
            else if (!Number(n, "done", out p.Done)) why = $"done «{n.GetValue("done")}»";
            else if (!Number(n, "work", out p.Work) || !(p.Work > 0)) why = $"work «{n.GetValue("work")}»";
            else if (!Number(n, "mk", out p.KitsT)) why = $"mk «{n.GetValue("mk")}»";
            else if (!Number(n, "metals", out p.MetalsT)) why = $"metals «{n.GetValue("metals")}»";
            if (why != null) return null;
            if (n.HasValue("laneDone") && (!Number(n, "laneDone", out p.LaneDone) || p.LaneDone >= 1))
            {
                UnityEngine.Debug.LogWarning($"[Homestead] roads: piece {p.Id} {p.Body}: {p.A} – {p.B}: laneDone «{n.GetValue("laneDone")}» — the lane begun is taken as not begun");
                p.LaneDone = 0;
            }
            // what follows is for the map and the look only: unread — the piece still carries
            Number(n, "tunnelKm", out p.TunnelKm);
            Number(n, "bridgeKm", out p.BridgeKm);
            var path = Read(n.GetValue("path"));
            var via = Read(n.GetValue("via"));
            if (path == null || via == null)
                UnityEngine.Debug.LogWarning($"[Homestead] roads: piece {p.Id} {p.Body}: {p.A} – {p.B}: its way on the map does not read — drawn straight");
            p.Path = path ?? p.Path;
            p.Via = via ?? p.Via;
            foreach (string d in n.GetValues("dig"))
            {
                int comma = d.IndexOf(',');
                double[] v = comma > 0 ? Numbers(d.Substring(comma + 1)) : null;
                if (v?.Length != 4) UnityEngine.Debug.LogWarning($"[Homestead] roads: piece {p.Id} {p.Body}: {p.A} – {p.B}: dig «{d}» does not read — that tunnel or bridge is not shown");
                else p.Digs.Add(new Dig { Tunnel = d.StartsWith("tunnel", StringComparison.Ordinal), Lat1 = v[0], Lon1 = v[1], Lat2 = v[2], Lon2 = v[3] });
            }
            return p;
        }
    }
}
