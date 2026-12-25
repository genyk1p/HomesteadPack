using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Roads.Core
{
    /// <summary>A piece of way between two bases of one body, with no base in the middle.</summary>
    public sealed class NetPiece
    {
        public int Id;
        /// <summary>Its ends (the bases' keys); «forward» is A -> B.</summary>
        public string A, B;
        public WayKind Kind;
        public double Km;
        public int Lanes = 1;
        /// <summary>Only a ready piece carries.</summary>
        public bool Ready = true;

        public string Other(string end) => end == A ? B : A;
        public bool Touches(string end) => end == A || end == B;
    }

    /// <summary>A piece on a way through the network and the side it is passed by.</summary>
    public struct NetStep
    {
        public int Piece;
        public bool Forward;

        /// <summary>The save's words: «3+» — the piece 3 from A to B, «7-» — back.</summary>
        public override string ToString() => Piece.ToString(System.Globalization.CultureInfo.InvariantCulture) + (Forward ? "+" : "-");

        public static string Write(IEnumerable<NetStep> way) => string.Join(";", way.Select(s => s.ToString()).ToArray());

        /// <summary>Null — not such a text.</summary>
        public static List<NetStep> Read(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var way = new List<NetStep>();
            foreach (string t in text.Split(';'))
            {
                char side = t.Length > 1 ? t[t.Length - 1] : ' ';
                if (side != '+' && side != '-' || !int.TryParse(t.Substring(0, t.Length - 1), System.Globalization.NumberStyles.None,
                                                               System.Globalization.CultureInfo.InvariantCulture, out int id)) return null;
                way.Add(new NetStep { Piece = id, Forward = side == '+' });
            }
            return way;
        }
    }

    /// <summary>Cargo that goes over the network for good or for a time: a haul, a parcel, the waste of a station.</summary>
    public sealed class NetFlow
    {
        /// <summary>Whose it is: the caller's own.</summary>
        public object Owner;
        public List<NetStep> Way = new List<NetStep>();
        /// <summary>Kg a day.</summary>
        public double Kg;
        /// <summary>The base it leaves, and the km of its way whose pieces the network does not have (their records did not read, Cr2-22): they take t·km of roads all the same.</summary>
        public string From;
        public double LostKm;
    }

    /// <summary>Why the network does not carry a cargo.</summary>
    public enum NetVerdict
    {
        Ok,
        /// <summary>No ready pieces between the two bases.</summary>
        NotJoined,
        /// <summary>Every way has a piece without the room: <see cref="NetPath.Tight"/>, <see cref="NetPath.FreeKg"/> of its side.</summary>
        NoLane,
        /// <summary>The yards have not enough t·km: <see cref="NetPath.Lacks"/> of <see cref="NetPath.LackKind"/>.</summary>
        NoHaul,
    }

    public sealed class NetPath
    {
        public NetVerdict Verdict;
        public List<NetStep> Way = new List<NetStep>();
        public double Km;
        /// <summary>What the cargo adds to the t·km of each kind of yard (index — WayKind).</summary>
        public double[] Adds = new double[2];
        public NetPiece Tight;
        public double FreeKg;
        public WayKind LackKind;
        public double Lacks;
    }

    /// <summary>
    /// The roads and ropeways of one body (ТС19–ТС27): the pieces, the t·km a day the freight yards of every base give (their streams' Incoming), the flows. The bases
    /// joined by ready pieces are one network: its yards of a kind haul for all of it, over the pieces of their kind. A piece takes its km × the t of its BUSIER side:
    /// the cargo back up to that side rides in the trucks that return anyway and adds nothing. One rule for everything — what is taken is no more than the yards give
    /// (<see cref="Fits"/>): a new flow, a larger one, a piece, a lane or a yard taken away.
    /// </summary>
    public sealed class RoadNet
    {
        const double Eps = 1e-6;

        readonly RoadRules _rules;
        readonly double _factor;
        readonly List<NetPiece> _pieces;
        readonly Dictionary<int, NetPiece> _byId = new Dictionary<int, NetPiece>();
        readonly Dictionary<string, int[]> _yards;
        readonly List<NetFlow> _flows;
        /// <summary>Kg a day of each piece: A -> B, B -> A.</summary>
        readonly Dictionary<int, double[]> _sides = new Dictionary<int, double[]>();

        /// <param name="g">The body's gravity, g: a heavy body's yard hauls less (ТС22).</param>
        /// <param name="yards">The Incoming of HaulRoad and HaulLine of the bases that have any (index — WayKind).</param>
        public RoadNet(RoadRules rules, double g, IEnumerable<NetPiece> pieces, IDictionary<string, int[]> yards, IEnumerable<NetFlow> flows)
        {
            _rules = rules;
            _factor = rules.Factor(g);
            _pieces = pieces.ToList();
            _yards = new Dictionary<string, int[]>(yards);
            _flows = flows.ToList();
            foreach (var p in _pieces)
            {
                _byId[p.Id] = p;
                _sides[p.Id] = new double[2];
            }
            foreach (var f in _flows) Put(_sides, f.Way, f.Kg);
        }

        public IEnumerable<NetPiece> Pieces => _pieces;
        public IEnumerable<NetFlow> Flows => _flows;
        public NetPiece Piece(int id) => _byId.TryGetValue(id, out var p) ? p : null;

        /// <summary>Adds the kg to the sides the way goes by; a piece the network does not have (its record did not read) is passed over.</summary>
        static void Put(Dictionary<int, double[]> sides, IEnumerable<NetStep> way, double kg)
        {
            foreach (var s in way)
                if (sides.TryGetValue(s.Piece, out var side)) side[s.Forward ? 0 : 1] += kg;
        }

        /// <summary>Kg a day of one side of the piece.</summary>
        public double SideKg(NetPiece p, bool forward) => _sides[p.Id][forward ? 0 : 1];

        /// <summary>What of the piece's side is free, kg a day (below 0 — more goes there than it holds).</summary>
        public double FreeKg(NetPiece p, bool forward) => _rules.CapOf(p.Kind, p.Km, p.Lanes) * 1000 - SideKg(p, forward);

        /// <summary>The bases joined with this one by ready pieces, itself among them.</summary>
        public HashSet<string> Component(string from) => Component(from, _pieces);

        static HashSet<string> Component(string from, List<NetPiece> pieces)
        {
            var set = new HashSet<string> { from };
            var next = new Queue<string>(set);
            while (next.Count > 0)
            {
                string at = next.Dequeue();
                foreach (var p in pieces)
                    if (p.Ready && p.Touches(at) && set.Add(p.Other(at))) next.Enqueue(p.Other(at));
            }
            return set;
        }

        double RawUsed(WayKind kind, HashSet<string> net, List<NetPiece> pieces, Dictionary<int, double[]> sides) =>
            (pieces.Where(p => p.Ready && p.Kind == kind && net.Contains(p.A)).Sum(p => p.Km * Math.Max(sides[p.Id][0], sides[p.Id][1]))
             + (kind == WayKind.Road ? _flows.Where(f => f.LostKm > 0 && net.Contains(f.From)).Sum(f => f.LostKm * f.Kg) : 0)) / 1000;

        static int Up(double used) => (int)Math.Ceiling(used - Eps);

        /// <summary>The t·km a day taken in the network of this base (ТС19): whole, rounded up.</summary>
        public int Used(WayKind kind, string at) => Up(RawUsed(kind, Component(at), _pieces, _sides));

        /// <summary>The t·km a day its yards give (ТС21, ТС22): whole, rounded down.</summary>
        public int Have(WayKind kind, string at) => Have(kind, Component(at), _yards);

        int Have(WayKind kind, HashSet<string> net, Dictionary<string, int[]> yards) =>
            (int)Math.Floor(yards.Where(y => net.Contains(y.Key)).Sum(y => (long)y.Value[(int)kind]) * _factor + Eps);

        /// <summary>What one yard of so many t·km gives on this body.</summary>
        public int YardGives(int incoming) => (int)Math.Floor(incoming * _factor + Eps);

        /// <summary>The t·km each kind would take more with <paramref name="kg"/> a day over this way (0 for the return trip).</summary>
        public double[] Delta(IEnumerable<NetStep> way, double kg)
        {
            var adds = new double[2];
            foreach (var s in way)
            {
                if (!_byId.TryGetValue(s.Piece, out var p)) continue;
                double mine = _sides[p.Id][s.Forward ? 0 : 1], other = _sides[p.Id][s.Forward ? 1 : 0];
                adds[(int)p.Kind] += p.Km * (Math.Max(mine + kg, other) - Math.Max(mine, other)) / 1000;
            }
            return adds;
        }

        /// <summary>Does what is taken with these adds fit into what the yards of this network give? <paramref name="kind"/>, <paramref name="lacks"/> — what does not,
        /// t·km; a kind the way has no pieces of does not matter. A network already over its yards (a body changed its gravity, a save was edited) takes nothing new,
        /// not even a return trip (Cr2-23).</summary>
        bool Fits(string at, List<NetStep> way, double[] adds, out WayKind kind, out double lacks)
        {
            var net = Component(at);
            foreach (var k in RoadRules.Kinds)
            {
                if (!way.Any(s => _byId[s.Piece].Kind == k)) continue;
                double over = Up(RawUsed(k, net, _pieces, _sides) + adds[(int)k]) - Have(k, net, _yards);
                if (over > 0)
                {
                    kind = k;
                    lacks = over;
                    return false;
                }
            }
            kind = WayKind.Road;
            lacks = 0;
            return true;
        }

        /// <summary>The cheapest way by this price of a step (below 0 — the step is closed); null — none.</summary>
        List<NetStep> Cheapest(string from, string to, Func<NetPiece, bool, double> price)
        {
            var best = new Dictionary<string, double> { [from] = 0 };
            var came = new Dictionary<string, NetStep>();
            var done = new HashSet<string>();
            while (true)
            {
                string at = null;
                foreach (var b in best)
                    if (!done.Contains(b.Key) && (at == null || b.Value < best[at])) at = b.Key;
                if (at == null) return null;
                if (at == to) break;
                done.Add(at);
                foreach (var p in _pieces)
                {
                    if (!p.Ready || !p.Touches(at)) continue;
                    bool forward = p.A == at;
                    double w = price(p, forward);
                    if (w < 0) continue;
                    string next = p.Other(at);
                    if (best.TryGetValue(next, out double had) && had <= best[at] + w) continue;
                    best[next] = best[at] + w;
                    came[next] = new NetStep { Piece = p.Id, Forward = forward };
                }
            }
            var way = new List<NetStep>();
            for (string at = to; at != from;)
            {
                var s = came[at];
                way.Add(s);
                at = s.Forward ? _byId[s.Piece].A : _byId[s.Piece].B;
            }
            way.Reverse();
            return way;
        }

        public double KmOf(IEnumerable<NetStep> way) => way.Sum(s => _byId.TryGetValue(s.Piece, out var p) ? p.Km : 0);

        /// <summary>How long the cargo goes, days: every piece at its own speed (ТС28).</summary>
        public double DaysOf(IEnumerable<NetStep> way) => way.Sum(s => _byId.TryGetValue(s.Piece, out var p) ? p.Km / _rules.Of(p.Kind).KmPerDay : 0);

        /// <summary>
        /// ТС27: the way of a new cargo of <paramref name="kg"/> a day — the shortest one of the pieces with room for it on its side; it does not fit into the yards' t·km —
        /// the one that ADDS the least of the kind that lacks (a return trip and a way round by the other kind add 0); then the other kind lacks — the least of both, by what each
        /// has free. Else why not, with the numbers of the way that lacks the least.
        /// </summary>
        public NetPath Path(string from, string to, double kg)
        {
            var r = new NetPath();
            if (from == to || !Component(from).Contains(to))
            {
                r.Verdict = NetVerdict.NotJoined;
                return r;
            }
            bool Room(NetPiece p, bool forward) => FreeKg(p, forward) >= kg - Eps;
            var way = Cheapest(from, to, (p, f) => Room(p, f) ? p.Km : -1);
            if (way == null)
            {
                // the shortest way at all says which piece is in the way
                r.Verdict = NetVerdict.NoLane;
                foreach (var s in Cheapest(from, to, (p, f) => p.Km))
                {
                    var p = _byId[s.Piece];
                    double free = FreeKg(p, s.Forward);
                    if (r.Tight != null && free >= r.FreeKg) continue;
                    r.Tight = p;
                    r.FreeKg = Math.Max(0, free);
                }
                return r;
            }
            if (Take(r, from, way, kg)) return r;
            var lack = r.LackKind;
            double Adds(NetPiece p, bool f) => Delta(new[] { new NetStep { Piece = p.Id, Forward = f } }, kg)[(int)p.Kind];
            // a hair of the length parts equal ones
            way = Cheapest(from, to, (p, f) => Room(p, f) ? (p.Kind == lack ? Adds(p, f) : 0) + p.Km * 1e-6 : -1);
            if (Take(r, from, way, kg)) return r;
            if (r.LackKind == lack) return r;
            // the first kind has enough by this way, the other one has not
            double[] spare = RoadRules.Kinds.Select(k => (double)Math.Max(1, Have(k, from) - Used(k, from))).ToArray();
            way = Cheapest(from, to, (p, f) => Room(p, f) ? Adds(p, f) / spare[(int)p.Kind] + p.Km * 1e-9 : -1);
            Take(r, from, way, kg);
            return r;
        }

        bool Take(NetPath r, string from, List<NetStep> way, double kg)
        {
            r.Way = way;
            r.Km = KmOf(way);
            r.Adds = Delta(way, kg);
            bool ok = Fits(from, way, r.Adds, out r.LackKind, out r.Lacks);
            r.Verdict = ok ? NetVerdict.Ok : NetVerdict.NoHaul;
            return ok;
        }

        /// <summary>
        /// The most this way still carries, kg a day (ТС30, Br2-2): no more than the free room of its tightest side, and no more than what adds the t·km the yards have
        /// free — the return trip is free, so this may be far above «free t·km ÷ km».
        /// </summary>
        public double MaxFlow(IList<NetStep> way)
        {
            if (way.Count == 0) return 0;
            double most = double.PositiveInfinity;
            var steps = new List<KeyValuePair<NetPiece, bool>>();
            foreach (var s in way)
            {
                if (!_byId.TryGetValue(s.Piece, out var p) || !p.Ready) return 0;
                steps.Add(new KeyValuePair<NetPiece, bool>(p, s.Forward));
                most = Math.Min(most, FreeKg(p, s.Forward));
            }
            if (!(most > 0)) return 0;
            var net = Component(steps[0].Key.A);
            foreach (var kind in RoadRules.Kinds)
            {
                if (!steps.Any(s => s.Key.Kind == kind)) continue;
                double free = Have(kind, net, _yards) - RawUsed(kind, net, _pieces, _sides);
                if (Up(-free) > 0) return 0;
                // the t·km grow by the km of the pieces whose side has passed the other one; each starts at its own kg
                var starts = steps.Where(s => s.Key.Kind == kind)
                    .Select(s => new KeyValuePair<double, double>(Math.Max(0, SideKg(s.Key, !s.Value) - SideKg(s.Key, s.Value)), s.Key.Km))
                    .OrderBy(s => s.Key).ToList();
                double km = 0, at = 0, left = Math.Max(0, free) * 1000;
                for (int i = 0; i < starts.Count; i++)
                {
                    double need = (starts[i].Key - at) * km;
                    if (need > left) break;
                    left -= need;
                    at = starts[i].Key;
                    km += starts[i].Value;
                }
                most = Math.Min(most, at + left / km);
            }
            return most;
        }

        /// <summary>What stands in the way of taking something off: the kind of t·km a part of the network would lack and how much, or a side over its room.</summary>
        public sealed class Refusal
        {
            /// <summary>The piece has cargo on it: kg a day of both sides.</summary>
            public double GoesKg;
            public WayKind Kind;
            /// <summary>T·km a day that would be missing (0 — <see cref="GoesKg"/> or <see cref="OverKg"/> say why).</summary>
            public double Lacks;
            /// <summary>Kg a day over the room of the lanes that would be left.</summary>
            public double OverKg;
        }

        /// <summary>ТС13: may the whole piece go? Not with cargo on it. Null — it may.</summary>
        public Refusal CanDropPiece(int id)
        {
            var p = Piece(id);
            if (p == null || !p.Ready) return null;
            double goes = SideKg(p, true) + SideKg(p, false);
            return goes > Eps ? new Refusal { GoesKg = goes } : After(_pieces.Where(x => x.Id != id).ToList(), _yards);
        }

        /// <summary>ТС13: may a lane of it go?</summary>
        public Refusal CanDropLane(int id)
        {
            var p = Piece(id);
            if (p == null || p.Lanes < 2) return null;
            double over = Math.Max(SideKg(p, true), SideKg(p, false)) - _rules.CapOf(p.Kind, p.Km, p.Lanes - 1) * 1000;
            return over > Eps ? new Refusal { OverKg = over } : null;
        }

        /// <summary>ТС24: may the yards of these bases give so many t·km less (index — WayKind)?</summary>
        public Refusal CanDropYards(IDictionary<string, int[]> less)
        {
            var yards = _yards.ToDictionary(y => y.Key, y => (int[])y.Value.Clone());
            foreach (var l in less)
                if (yards.TryGetValue(l.Key, out var y))
                    for (int k = 0; k < 2; k++) y[k] = Math.Max(0, y[k] - l.Value[k]);
            return After(_pieces, yards);
        }

        /// <summary>Every part of the network as it would be: its yards give what its cargo takes. A part that lacked before and would lack no more than now is let be
        /// — what is off already must not hold what does not matter to it.</summary>
        Refusal After(List<NetPiece> pieces, Dictionary<string, int[]> yards)
        {
            var seen = new HashSet<string>();
            foreach (string at in pieces.SelectMany(p => new[] { p.A, p.B }).Distinct())
            {
                if (seen.Contains(at)) continue;
                var net = Component(at, pieces);
                seen.UnionWith(net);
                foreach (var k in RoadRules.Kinds)
                {
                    int over = Up(RawUsed(k, net, pieces, _sides)) - Have(k, net, yards);
                    if (over > 0 && over > Used(k, at) - Have(k, at)) return new Refusal { Kind = k, Lacks = over };
                }
            }
            return null;
        }

        /// <summary>ТС43: does a base need the recharging post — no yard of its own and two ways or more meet there: ready, ordered or half-built with work in a queue?</summary>
        public static bool NeedsPost(bool yard, int ways) => !yard && ways >= 2;
    }
}
