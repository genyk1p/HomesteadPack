using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Finance.Core;

// Pure numbers and rules of the roads and ropeways between bases (todo/roads-tz.md, rules_roads.txt ТС1–ТС44). No KSP or Unity types in this folder: compiled
// into Homestead.Tests too.
namespace Homestead.Roads.Core
{
    /// <summary>The two kinds of way (ТС1): a rolled strip of ground with trucks; a rope on masts with cars.</summary>
    public enum WayKind
    {
        Road = 0,
        Line = 1,
    }

    /// <summary>What both kinds of way have, of their own numbers.</summary>
    public sealed class WayRules
    {
        /// <summary>How far the cargo goes in a day of Kerbin, km (ТС3).</summary>
        public double KmPerDay;
        /// <summary>What a lane carries each way, t a day (ТС6); a piece longer than <see cref="FarKm"/> — <see cref="FarCap"/> (a ropeway has no such length).</summary>
        public double Cap, FarKm = double.PositiveInfinity, FarCap;
        /// <summary>The steepest climb along the way and the steepest ground it crosses, tangents (ТС7).</summary>
        public double Grade, Slope;
    }

    /// <summary>The node HOMESTEAD_ROADS (GameData/Homestead/Economy/Roads.cfg, tools/gen_roads.py): every number of the roads.</summary>
    public sealed class RoadRules
    {
        public const string NodeName = "HOMESTEAD_ROADS";
        /// <summary>The abstract streams of a freight yard: 1 = 1 t·km a day of the busier side (ТС19, ТС20). No route and no road carries them.</summary>
        public const string RoadStream = "HaulRoad", LineStream = "HaulLine";
        public static readonly WayKind[] Kinds = { WayKind.Road, WayKind.Line };

        public static string StreamOf(WayKind kind) => kind == WayKind.Road ? RoadStream : LineStream;
        public static bool IsHaul(string resource) => resource == RoadStream || resource == LineStream;

        /// <summary>The save's word for the kind.</summary>
        public static string IdOf(WayKind kind) => kind == WayKind.Road ? "road" : "line";
        public static bool TryKind(string id, out WayKind kind)
        {
            kind = id == "line" ? WayKind.Line : WayKind.Road;
            return id == "road" || id == "line";
        }

        /// <summary>The least gravity of a road, g (ТС2); over <see cref="GFull"/> a yard hauls less (ТС22).</summary>
        public double GMin, GFull;
        /// <summary>The recharging post of a base without a yard where two ways or more meet, steps of Power (ТС43).</summary>
        public int PostKW;
        /// <summary>What one brigade does in a day, CP: for the days in the window.</summary>
        public double BrigadeCp;
        public WayRules Road, Line;

        /// <summary>A km of a road across a slope t costs 1 + Side·t ÷ (1 − t ÷ Repose) level ones (ТС36).</summary>
        public double Side, Repose;
        /// <summary>A level km of a road: CP·days, kg of MaterialKits (ТС4).</summary>
        public double WorkCpKm, MkKgKm;
        /// <summary>The search (ТС35, ТС36): its grid and the points of the second count, km; the strip past the ends and to each side, shares of the length.</summary>
        public double StepKm, FineKm, Ends, HalfWidth, HalfWidthMinKm;
        /// <summary>One brigade leads a ropeway no faster, km a day (ТС5).</summary>
        public double MinKmPerDay;
        /// <summary>The ropeway's tonnes a km by gravity: g, MaterialKits, Metals; the least g first.</summary>
        public readonly List<double[]> Steps = new List<double[]>();

        /// <summary>The longest way between two bases, km (ТС8), and the heaviest indivisible piece of a parcel, t (ТС30).</summary>
        public double PieceKm, PieceT;
        /// <summary>The longest tunnel, km; the CP·days and the t of MaterialKits of its km (ТС7).</summary>
        public double TunnelKm, TunnelCp, TunnelMk;
        /// <summary>The widest water a way crosses, km, and the t of Metals of a km of a road's bridge, 1 CP·day each (ТС7).</summary>
        public double BridgeKm, BridgeMetals;

        public WayRules Of(WayKind kind) => kind == WayKind.Road ? Road : Line;

        /// <summary>ТС2: may this kind of way lie on a body of this gravity?</summary>
        public bool Allowed(WayKind kind, double g) => kind == WayKind.Line || g >= GMin - 1e-9;

        /// <summary>ТС22: what of its t·km a yard gives on a body of this gravity.</summary>
        public double Factor(double g) => g > GFull ? GFull / g : 1;

        /// <summary>ТС6: what the piece carries each way, t a day.</summary>
        public double CapOf(WayKind kind, double km, int lanes)
        {
            var w = Of(kind);
            return (km > w.FarKm ? w.FarCap : w.Cap) * Math.Max(1, lanes);
        }

        /// <summary>ТС5: MaterialKits and Metals of a km of ropeway at this gravity, t: linear between the steps; lighter than the first — the first, heavier than the
        /// last — on by the last two.</summary>
        public void LineTonnes(double g, out double mk, out double metals)
        {
            if (g <= Steps[0][0])
            {
                mk = Steps[0][1];
                metals = Steps[0][2];
                return;
            }
            int i = 1;
            while (i < Steps.Count - 1 && g > Steps[i][0]) i++;
            double[] a = Steps[i - 1], b = Steps[i];
            double k = (g - a[0]) / (b[0] - a[0]);
            mk = a[1] + (b[1] - a[1]) * k;
            metals = a[2] + (b[2] - a[2]) * k;
        }

        /// <summary>ТС36: the price of a km, level ones: <paramref name="full"/> — the tangent of the ground's whole slope, <paramref name="along"/> — of the climb
        /// along the road; what is left lies across it. A ropeway pays the length only.</summary>
        public double Price(double full, double along)
        {
            double f = Math.Min(full, Road.Slope), a = Math.Min(along, Road.Grade);
            double t = Math.Sqrt(Math.Max(0, f * f - a * a));
            return 1 + Side * t / (1 - t / Repose);
        }

        static double Number(RawNode n, string where, string key)
        {
            string text = n.Get(key);
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || double.IsNaN(v) || double.IsInfinity(v) || !(v > 0))
                throw new FormatException($"{NodeName}{where}: {key} «{text ?? "missing"}» is not a number above 0");
            return v;
        }

        static RawNode One(RawNode n, string name)
        {
            RawNode one = null;
            foreach (var x in n.All(name))
            {
                if (one != null) throw new FormatException($"{NodeName}: two {name} nodes");
                one = x;
            }
            return one ?? throw new FormatException($"{NodeName}: no {name} node");
        }

        static WayRules Way(RawNode n, string where) => new WayRules
        {
            KmPerDay = Number(n, where, "kmPerDay"), Cap = Number(n, where, "cap"), Grade = Number(n, where, "grade"), Slope = Number(n, where, "slope"),
        };

        /// <summary>Reads the node; throws FormatException with what is wrong.</summary>
        public static RoadRules Parse(RawNode n)
        {
            if (n == null) throw new FormatException($"no {NodeName} node");
            RawNode road = One(n, "ROAD"), line = One(n, "LINE"), lim = One(n, "LIMITS");
            const string R = " ROAD", L = " LINE", X = " LIMITS";
            var r = new RoadRules
            {
                GMin = Number(n, "", "gMin"), GFull = Number(n, "", "gFull"), PostKW = (int)Math.Round(Number(n, "", "postKW")), BrigadeCp = Number(n, "", "brigadeCp"),
                Road = Way(road, R), Line = Way(line, L),
                Side = Number(road, R, "side"), Repose = Number(road, R, "repose"), WorkCpKm = Number(road, R, "workCpKm"), MkKgKm = Number(road, R, "mkKgKm"),
                StepKm = Number(road, R, "stepKm"), FineKm = Number(road, R, "fineKm"), Ends = Number(road, R, "ends"),
                HalfWidth = Number(road, R, "halfWidth"), HalfWidthMinKm = Number(road, R, "halfWidthMinKm"),
                MinKmPerDay = Number(line, L, "minKmPerDay"),
                PieceKm = Number(lim, X, "pieceKm"), PieceT = Number(lim, X, "pieceT"),
                TunnelKm = Number(lim, X, "tunnelKm"), TunnelCp = Number(lim, X, "tunnelCp"), TunnelMk = Number(lim, X, "tunnelMk"),
                BridgeKm = Number(lim, X, "bridgeKm"), BridgeMetals = Number(lim, X, "bridgeMetals"),
            };
            r.Road.FarKm = Number(road, R, "farKm");
            r.Road.FarCap = Number(road, R, "farCap");
            if (r.PostKW < 1) throw new FormatException($"{NodeName}: postKW is below one step of Power");
            // a steeper shelf than the ground's own rest has no price (the denominator of Price)
            if (!(r.Road.Slope < r.Repose)) throw new FormatException($"{NodeName} ROAD: slope is not below repose");
            if (!(r.FineKm < r.StepKm)) throw new FormatException($"{NodeName} ROAD: fineKm is not below stepKm");
            foreach (var s in line.All("STEP"))
                r.Steps.Add(new[] { Number(s, L + " STEP", "g"), Number(s, L + " STEP", "mk"), Number(s, L + " STEP", "metals") });
            if (r.Steps.Count < 2) throw new FormatException($"{NodeName} LINE: fewer than two STEP nodes");
            for (int i = 1; i < r.Steps.Count; i++)
                if (!(r.Steps[i][0] > r.Steps[i - 1][0]))
                    throw new FormatException($"{NodeName} LINE: STEP g {r.Steps[i][0].ToString(CultureInfo.InvariantCulture)} does not grow over the one before it");
            return r;
        }
    }
}
