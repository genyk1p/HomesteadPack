using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Homestead.Roads.Core
{
    /// <summary>The ground of a body as the search asks for it; degrees and metres.</summary>
    public sealed class RoadGround
    {
        public double RadiusM;
        /// <summary>The body has a sea: ground below 0 is under water.</summary>
        public bool Ocean;
        /// <summary>(latitude, longitude) -> the height of the ground, the sea's floor below 0.</summary>
        public Func<double, double, double> Height;
        /// <summary>Is the place surveyed (ТС39)? Null — no survey is needed.</summary>
        public Func<double, double, bool> Scanned;
    }

    public enum PathVerdict
    {
        Searching,
        Ok,
        /// <summary>Water wider than a way crosses parts the bases.</summary>
        Sea,
        /// <summary>Slopes steeper than the way takes, all round.</summary>
        Slopes,
        /// <summary>Only through ground that was not surveyed.</summary>
        Unscanned,
        /// <summary>Longer than a piece may be: a base in the middle, about at <see cref="RoadPath.Where"/>.</summary>
        TooLong,
        /// <summary>A point of the player (<see cref="RoadPath.Where"/>) lies in water, or on ground that was not surveyed.</summary>
        PointWater,
        PointUnscanned,
    }

    /// <summary>A tunnel or a bridge of the way: its ends, degrees.</summary>
    public struct Dig
    {
        public bool Tunnel;
        public double Lat1, Lon1, Lat2, Lon2;
    }

    /// <summary>
    /// The way of a road or a ropeway over the ground (ТС35–ТС39; the model's scratch_roads_r2/roads_paths_r2.py: route, cost, one). A strip along the arc between two
    /// points, a grid of 2 km, 16 neighbours, A*; then the way found is counted once more by points 200 m apart, and its length and work are the mean of both counts —
    /// 2 km do not see a small knoll, 200 m count every one of them, though most are driven round. Not found or longer than a piece may be — once more in a strip
    /// twice as wide, then (a road) with tunnels — a way too long is then looked for by its length, not its price —, then a refusal with its reason. The points of the player (ТС38) cut the way into legs, each searched by itself.
    /// The work goes in portions: <see cref="Step"/>.
    /// </summary>
    public sealed class RoadPath
    {
        /// <summary>Water found by the second count closes an edge and the search starts again, so many times at most (Cr2-15).</summary>
        const int MaxAgain = 20;
        const int MaxTrack = 100;
        static readonly int[][] Around =
        {
            new[] { 1, 0 }, new[] { 0, 1 }, new[] { 1, 1 }, new[] { 1, -1 }, new[] { 2, 1 }, new[] { 2, -1 }, new[] { 1, 2 }, new[] { 1, -2 },
            new[] { -1, 0 }, new[] { 0, -1 }, new[] { -1, -1 }, new[] { -1, 1 }, new[] { -2, -1 }, new[] { -2, 1 }, new[] { -1, -2 }, new[] { -1, 2 },
        };

        enum Cell : byte { Open, Slope, Water, Unscanned }

        readonly RoadRules _r;
        readonly WayKind _kind;
        readonly WayRules _way;
        readonly RoadGround _ground;
        readonly List<double[]> _points;
        /// <summary>The edges of the strip as long as in its middle (the model's count, the test against it): cos t = 1.</summary>
        readonly bool _flat;
        readonly IEnumerator<bool> _run;

        public PathVerdict Verdict { get; private set; } = PathVerdict.Searching;
        public bool Done => Verdict != PathVerdict.Searching;
        /// <summary>The way, km, and the same in level km without its tunnels (RoadCost.Of); of a bridge the first count's half is left in it.</summary>
        public double Km { get; private set; }
        public double LevelKm { get; private set; }
        public double TunnelKm { get; private set; }
        public double BridgeKm { get; private set; }
        /// <summary>The arc between the points, km.</summary>
        public double StraightKm { get; private set; }
        /// <summary>The way for the map: latitude, longitude; at most <see cref="MaxTrack"/> points, the ends and the player's points among them.</summary>
        public List<double[]> Track { get; } = new List<double[]>();
        public List<Dig> Digs { get; } = new List<Dig>();
        /// <summary>TooLong: the middle of the way — a base about there cuts it in two. PointWater, PointUnscanned — the point.</summary>
        public double[] Where { get; private set; }
        /// <summary>For the log and the speed test: heights asked, searches made.</summary>
        public int Heights { get; private set; }
        public int Searches { get; private set; }

        /// <param name="points">The first base, the player's points, the second base: latitude, longitude.</param>
        public RoadPath(RoadRules rules, WayKind kind, RoadGround ground, IEnumerable<double[]> points, bool flat = false)
        {
            _r = rules;
            _kind = kind;
            _way = rules.Of(kind);
            _ground = ground;
            _points = points.ToList();
            _flat = flat;
            if (_points.Count < 2) throw new ArgumentException("a way needs two ends");
            _run = Run().GetEnumerator();
        }

        /// <summary>Works for about so many ms; true — done (<see cref="Verdict"/>).</summary>
        public bool Step(double ms)
        {
            if (Done) return true;
            var watch = Stopwatch.StartNew();
            while (_run.MoveNext())
                if (watch.Elapsed.TotalMilliseconds >= ms) return false;
            return true;
        }

        // ---------------------------------------------------------------- the attempts

        IEnumerable<bool> Run()
        {
            double radius = _ground.RadiusM;
            // a point of the player on another one or on a base says nothing, and its leg would have a grid of centimetres
            for (int i = _points.Count - 2; i > 0; i--)
                if (Arc(Vec(_points[i][0], _points[i][1]), Vec(_points[i + 1][0], _points[i + 1][1])) * radius < 2000 * _r.FineKm
                    || Arc(Vec(_points[i][0], _points[i][1]), Vec(_points[0][0], _points[0][1])) * radius < 2000 * _r.FineKm) _points.RemoveAt(i);
            for (int i = 1; i < _points.Count - 1; i++)
            {
                bool wet = _ground.Ocean && _ground.Height(_points[i][0], _points[i][1]) < 0;
                if (!wet && (_ground.Scanned == null || _ground.Scanned(_points[i][0], _points[i][1]))) continue;
                Where = _points[i];
                Verdict = wet ? PathVerdict.PointWater : PathVerdict.PointUnscanned;
                yield break;
            }
            var at = _points.Select(p => Vec(p[0], p[1])).ToList();
            double arc = 0;
            for (int i = 1; i < at.Count; i++) arc += Arc(at[i - 1], at[i]) * radius;
            StraightKm = arc / 1000;
            if (StraightKm > _r.PieceKm)
            {
                Where = Middle(_points);
                Verdict = PathVerdict.TooLong;
                yield break;
            }
            var why = PathVerdict.Slopes;
            for (int attempt = 0; attempt < (_kind == WayKind.Road ? 3 : 2); attempt++)
            {
                var legs = new List<Leg>();
                bool found = true;
                for (int i = 1; i < at.Count && found; i++)
                {
                    // the third attempt is the second with tunnels: its strips are kept
                    Leg leg = attempt == 2 && i - 1 < _wide.Count ? _wide[i - 1] : new Leg(this, at[i - 1], at[i], attempt == 0 ? 1 : 2, i == 1, i == at.Count - 1);
                    if (attempt == 1) _wide.Add(leg);
                    foreach (bool b in leg.Search(attempt == 2, attempt == 2 && why == PathVerdict.TooLong)) yield return b;
                    legs.Add(leg);
                    if (leg.Found) continue;
                    found = false;
                    foreach (bool b in leg.WhyNot()) yield return b;
                    why = leg.Why;
                }
                if (!found) continue;
                Km = legs.Sum(l => l.Metres) / 1000;
                Collect(legs);
                if (Km <= _r.PieceKm)
                {
                    LevelKm = legs.Sum(l => l.Level) / 1000;
                    TunnelKm = legs.Sum(l => l.Tunnel) / 1000;
                    BridgeKm = legs.Sum(l => l.Bridge) / 1000;
                    Verdict = PathVerdict.Ok;
                    yield break;
                }
                why = PathVerdict.TooLong;
                Where = Middle(Track);
            }
            Verdict = why;
        }

        readonly List<Leg> _wide = new List<Leg>();

        void Collect(List<Leg> legs)
        {
            Track.Clear();
            Digs.Clear();
            int each = Math.Max(2, MaxTrack / legs.Count);
            for (int i = 0; i < legs.Count; i++)
            {
                var track = legs[i].Points(each);
                Track.AddRange(i == 0 ? track : track.Skip(1));
                Digs.AddRange(legs[i].Digs);
            }
        }

        /// <summary>The point half-way along these.</summary>
        static double[] Middle(List<double[]> points)
        {
            var at = points.Select(p => Vec(p[0], p[1])).ToList();
            double all = 0;
            for (int i = 1; i < at.Count; i++) all += Arc(at[i - 1], at[i]);
            double left = all / 2;
            for (int i = 1; i < at.Count; i++)
            {
                double arc = Arc(at[i - 1], at[i]);
                if (arc < left)
                {
                    left -= arc;
                    continue;
                }
                double k = arc > 0 ? left / arc : 0;
                double[] a = at[i - 1], b = at[i];
                double x = a[0] * (1 - k) + b[0] * k, y = a[1] * (1 - k) + b[1] * k, z = a[2] * (1 - k) + b[2] * k;
                // opposite points have no chord to go along: any place between them
                return x * x + y * y + z * z > 1e-12 ? LatLon(x, y, z) : LatLon(-a[1], a[0], Math.Abs(a[2]) > 0.999 ? 0 : 0.001);
            }
            return points[points.Count - 1];
        }

        // ---------------------------------------------------------------- the sphere

        static double[] Vec(double lat, double lon)
        {
            double a = lat * Math.PI / 180, o = lon * Math.PI / 180;
            return new[] { Math.Cos(a) * Math.Cos(o), Math.Cos(a) * Math.Sin(o), Math.Sin(a) };
        }

        static double[] LatLon(double x, double y, double z) =>
            new[] { Math.Atan2(z, Math.Sqrt(x * x + y * y)) * 180 / Math.PI, Math.Atan2(y, x) * 180 / Math.PI };

        static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        static double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };

        static double Arc(double[] a, double[] b)
        {
            double[] c = Cross(a, b);
            return Math.Atan2(Math.Sqrt(Dot(c, c)), Dot(a, b));
        }

        // ---------------------------------------------------------------- one leg

        /// <summary>The strip between two points and the way in it. The grid: i along the arc, j across; (Ex, W) — the first point, (Ex + Nn, W) — the second.</summary>
        sealed class Leg
        {
            readonly RoadPath _o;
            readonly RoadRules _r;
            readonly WayRules _way;
            readonly bool _road, _base0, _base1;
            readonly double _radius, _step;
            readonly double[] _a, _u, _v, _b;
            readonly int _ex, _w, _nn, _ni, _nj, _from, _to;
            readonly double[] _cosT;
            double[] _h, _s2;
            Cell[] _cell;
            /// <summary>The edges the second count found water on: from · nodes + to, both ways.</summary>
            readonly HashSet<long> _shut = new HashSet<long>();
            readonly HashSet<int> _probed = new HashSet<int>();
            /// <summary>The way: the nodes, and the tunnel on the step to each: from this share of the step to that; null — none.</summary>
            List<int> _path;
            List<double[]> _bored;

            public bool Found => _path != null;
            public double Metres, Level, Tunnel, Bridge;
            public PathVerdict Why = PathVerdict.Slopes;
            public readonly List<Dig> Digs = new List<Dig>();

            public Leg(RoadPath o, double[] a, double[] b, int wide, bool base0, bool base1)
            {
                _base0 = base0;
                _base1 = base1;
                _o = o;
                _r = o._r;
                _way = o._way;
                _road = o._kind == WayKind.Road;
                _radius = o._ground.RadiusM;
                _a = a;
                _b = b;
                double d = Math.Max(1, Arc(a, b) * _radius), grid = _r.StepKm * 1000;
                // a whole number of steps between the points; a short way — a finer grid, down to the points of the second count
                _nn = Math.Max((int)Math.Round(d / grid), Math.Max(1, Math.Min(4, (int)(d / (_r.FineKm * 1000)))));
                _step = d / _nn;
                double k = Dot(a, b);
                double[] u = { b[0] - k * a[0], b[1] - k * a[1], b[2] - k * a[2] };
                double len = Math.Sqrt(Dot(u, u));
                if (len < 1e-9)
                {
                    // one point or the opposite one: any plane does
                    u = Cross(a, Math.Abs(a[2]) < 0.9 ? new[] { 0.0, 0, 1 } : new[] { 1.0, 0, 0 });
                    len = Math.Sqrt(Dot(u, u));
                }
                _u = new[] { u[0] / len, u[1] / len, u[2] / len };
                _v = Cross(_a, _u);
                // no farther to a side than a radian (the grid squeezes there), nor once round the body along
                _ex = Math.Min((int)Math.Ceiling(_r.Ends * d / _step * wide - 1e-6), Math.Max(0, ((int)(2 * Math.PI * _radius / _step) - 1 - _nn) / 2));
                _w = (int)Math.Ceiling(Math.Max(_r.HalfWidth * d, _r.HalfWidthMinKm * 1000) / _step - 1e-6) * wide;
                if (!o._flat) _w = Math.Max(1, Math.Min(_w, (int)(_radius / _step)));
                _ni = _nn + 2 * _ex + 1;
                _nj = 2 * _w + 1;
                _from = _ex * _nj + _w;
                _to = (_ex + _nn) * _nj + _w;
                _cosT = new double[_nj];
                for (int j = 0; j < _nj; j++) _cosT[j] = o._flat ? 1 : Math.Cos((j - _w) * _step / _radius);
            }

            double S(double i) => (i - _ex) * _step / _radius;
            double T(double j) => (j - _w) * _step / _radius;

            double[] At(double s, double t)
            {
                double x = Math.Cos(t) * Math.Cos(s), y = Math.Cos(t) * Math.Sin(s), z = Math.Sin(t);
                return new[] { x * _a[0] + y * _u[0] + z * _v[0], x * _a[1] + y * _u[1] + z * _v[1], x * _a[2] + y * _u[2] + z * _v[2] };
            }

            double[] LatLonAt(double s, double t)
            {
                double[] p = At(s, t);
                return LatLon(p[0], p[1], p[2]);
            }

            double Height(double[] at)
            {
                _o.Heights++;
                return _o._ground.Height(at[0], at[1]);
            }

            IEnumerable<bool> Build()
            {
                int n = _ni * _nj;
                _h = new double[n];
                _cell = new Cell[n];
                for (int c = 0; c < n; c++)
                {
                    double[] at = LatLonAt(S(c / _nj), T(c % _nj));
                    double h = Height(at);
                    if (_o._ground.Ocean && h < 0)
                    {
                        _cell[c] = Cell.Water;
                        h = 0;   // the way would lie on the water, not on its floor
                    }
                    else if (_o._ground.Scanned != null && !_o._ground.Scanned(at[0], at[1])) _cell[c] = Cell.Unscanned;
                    _h[c] = h;
                    if ((c & 63) == 63) yield return true;
                }
                _s2 = new double[n];
                for (int c = 0; c < n; c++)
                {
                    int i = c / _nj, j = c % _nj;
                    int i0 = Math.Max(0, i - 1), i1 = Math.Min(_ni - 1, i + 1), j0 = Math.Max(0, j - 1), j1 = Math.Min(_nj - 1, j + 1);
                    double x = (_h[i1 * _nj + j] - _h[i0 * _nj + j]) / ((i1 - i0) * _step * _cosT[j]), y = (_h[i * _nj + j1] - _h[i * _nj + j0]) / ((j1 - j0) * _step);
                    double slope = Math.Sqrt(x * x + y * y);
                    if (slope > _way.Slope && _cell[c] == Cell.Open) _cell[c] = Cell.Slope;
                    double s = Math.Min(slope, _way.Slope);
                    _s2[c] = s * s;
                    if ((c & 1023) == 1023) yield return true;
                }
                // a base is where it is; a point of the player may stand on a slope, not in water nor on ground not surveyed
                if (_base0 || _cell[_from] == Cell.Slope) _cell[_from] = Cell.Open;
                if (_base1 || _cell[_to] == Cell.Slope) _cell[_to] = Cell.Open;
            }

            long Edge(int a, int b) => (long)a * _cell.Length + b;

            double EdgeM(int di, int dj, int j)
            {
                double c = (_cosT[j] + _cosT[j + dj]) / 2;
                return _step * Math.Sqrt(di * di * c * c + dj * dj);
            }

            public IEnumerable<bool> Search(bool tunnels, bool byLength)
            {
                if (_h == null)
                    foreach (bool b in Build()) yield return b;
                for (int again = 0; again <= MaxAgain; again++)
                {
                    foreach (bool b in Once(tunnels, byLength)) yield return b;
                    if (_path == null) yield break;
                    _wetTooWide = false;
                    foreach (bool b in Second()) yield return b;
                    if (!_wetTooWide) yield break;
                }
                _path = null;
            }

            /// <summary>The ground between two open cells is steeper than the way takes, though the cells are not: the top of a wall has no slope of its own. The model lets a road
            /// there (its serpentine is dear enough); here a wall must not pass for a road.</summary>
            bool TooSteep(double climb) => climb > (_road ? _way.Slope : _way.Grade);

            /// <summary>A* over the open cells; <paramref name="byLength"/> — the shortest way, not the cheapest.</summary>
            IEnumerable<bool> Once(bool tunnels, bool byLength)
            {
                _o.Searches++;
                _path = null;
                int n = _cell.Length, count = 0;
                var price = new double[n];
                var metres = new double[n];
                var level = new double[n];
                var came = new int[n];
                var bored = new double[n][];
                var done = new bool[n];
                for (int c = 0; c < n; c++) price[c] = double.PositiveInfinity;
                price[_from] = 0;
                came[_from] = -1;
                var heap = new Heap();
                heap.Push(0, _from);
                double boredPrice = byLength ? 1 : _r.TunnelCp / _r.WorkCpKm;
                int asked = _o.Heights;
                while (heap.Count > 0)
                {
                    int c = heap.Pop();
                    if (done[c]) continue;
                    done[c] = true;
                    if (c == _to) break;
                    if ((++count & 255) == 0) yield return true;
                    int i = c / _nj, j = c % _nj;
                    foreach (int[] e in Around)
                    {
                        int i1 = i + e[0], j1 = j + e[1];
                        if (i1 < 0 || i1 >= _ni || j1 < 0 || j1 >= _nj) continue;
                        int to = i1 * _nj + j1;
                        if (_cell[to] != Cell.Open && _cell[to] != Cell.Slope) continue;
                        double d = EdgeM(e[0], e[1], j), climb = Math.Abs(_h[to] - _h[c]) / d;
                        if (_cell[to] == Cell.Open && !TooSteep(climb))
                        {
                            if (done[to] || _shut.Count > 0 && _shut.Contains(Edge(c, to))) continue;
                            double m = d, k = 1;
                            if (_road)
                            {
                                // steeper than the grade — a serpentine
                                if (climb > _way.Grade) m = d * climb / _way.Grade;
                                double al = Math.Min(climb, _way.Grade);
                                al *= al;
                                double x = Math.Sqrt(Math.Max(0, _s2[to] - al)), y = Math.Sqrt(Math.Max(0, _s2[c] - al));
                                k = 1 + _r.Side * 0.5 * (x / (1 - x / _r.Repose) + y / (1 - y / _r.Repose));
                            }
                            Relax(c, to, m, byLength ? m : m * k, m * k, null);
                            continue;
                        }
                        if (!tunnels) continue;
                        // straight on under the steep ground to the first open cell a tunnel may come out at: the crest of a ridge is open too, but its floor would be too steep
                        for (int steps = 2; ; steps++)
                        {
                            i1 += e[0];
                            j1 += e[1];
                            if (i1 < 0 || i1 >= _ni || j1 < 0 || j1 >= _nj) break;
                            to = i1 * _nj + j1;
                            if (_cell[to] != Cell.Open && _cell[to] != Cell.Slope) break;
                            d += EdgeM(e[0], e[1], j1 - e[1]);
                            double under = d * (steps - 1) / steps;
                            if (under > _r.TunnelKm * 1000) break;
                            if (_cell[to] != Cell.Open || done[to] || _shut.Count > 0 && _shut.Contains(Edge(c, to)) || !(price[c] + d - under + under * boredPrice < price[to])) continue;
                            double[] hole = Portals(i, j, i1, j1, d, steps);
                            if (_o.Heights - asked > 64)
                            {
                                asked = _o.Heights;
                                yield return true;
                            }
                            if (hole == null) continue;
                            under = d * (hole[1] - hole[0]);
                            Relax(c, to, d, d - under + under * boredPrice, d - under, hole);
                            break;
                        }
                    }
                }
                if (double.IsInfinity(price[_to])) yield break;
                _path = new List<int>();
                _bored = new List<double[]>();
                for (int c = _to; c >= 0; c = came[c])
                {
                    _path.Add(c);
                    _bored.Add(bored[c]);
                }
                _path.Reverse();
                _bored.Reverse();
                Metres = metres[_to];
                Level = level[_to];

                void Relax(int c, int to, double m, double cost, double lvl, double[] bore)
                {
                    double p = price[c] + cost;
                    if (!(p < price[to])) return;
                    price[to] = p;
                    metres[to] = metres[c] + m;
                    level[to] = level[c] + lvl;
                    came[to] = c;
                    bored[to] = bore;
                    heap.Push(p + Rest(to), to);
                }
            }

            /// <summary>Where a tunnel between two open cells goes in and comes out, shares of the step: the closed cells between them, and past them as far as the ground
            /// itself is too steep. Null — longer than a tunnel may be, or its floor steeper than a road.</summary>
            double[] Portals(int i, int j, int i1, int j1, double d, int steps)
            {
                double q0 = 0.5 / steps, q1 = 1 - q0;
                int n = Math.Max(steps * 2, (int)Math.Ceiling(d / (_r.FineKm * 1000)));
                var h = new double[n + 1];
                for (int p = 0; p <= n; p++) h[p] = Height(LatLonAt(S(i + (i1 - i) * (double)p / n), T(j + (j1 - j) * (double)p / n)));
                for (int p = 0; p < n; p++)
                {
                    if (Math.Abs(h[p + 1] - h[p]) <= _way.Slope * d / n) continue;
                    q0 = Math.Min(q0, (double)p / n);
                    q1 = Math.Max(q1, (p + 1.0) / n);
                }
                double under = d * (q1 - q0);
                return under > _r.TunnelKm * 1000 || Math.Abs(h[(int)Math.Round(q1 * n)] - h[(int)Math.Round(q0 * n)]) > _way.Grade * under ? null : new[] { q0, q1 };
            }

            /// <summary>No less than this is left to the end: the chord (in the test — the plane, as the model).</summary>
            double Rest(int c)
            {
                int i = c / _nj, j = c % _nj;
                if (_o._flat)
                {
                    double x = i - _ex - _nn, y = j - _w;
                    return Math.Sqrt(x * x + y * y) * _step;
                }
                double[] p = At(S(i), T(j));
                double dx = p[0] - _b[0], dy = p[1] - _b[1], dz = p[2] - _b[2];
                return Math.Sqrt(dx * dx + dy * dy + dz * dz) * _radius * 0.999;
            }

            bool _wetTooWide;

            /// <summary>The second count (ТС36): points <see cref="RoadRules.FineKm"/> apart along the way and half that to each side. Water: up to BridgeKm — a bridge
            /// (a span), wider — its edges are shut and the search goes again.</summary>
            IEnumerable<bool> Second()
            {
                Tunnel = Bridge = 0;
                Digs.Clear();
                int m = _path.Count;
                var s = new double[m];
                var t = new double[m];
                var cum = new double[m];
                for (int k = 0; k < m; k++)
                {
                    int i = _path[k] / _nj, j = _path[k] % _nj;
                    s[k] = S(i);
                    t[k] = T(j);
                    if (k == 0) continue;
                    double c = (_cosT[j] + _cosT[_path[k - 1] % _nj]) / 2, dx = (s[k] - s[k - 1]) * c, dy = t[k] - t[k - 1];
                    double d = Math.Sqrt(dx * dx + dy * dy) * _radius;
                    cum[k] = cum[k - 1] + d;
                    double[] hole = _bored[k];
                    if (hole == null) continue;
                    Tunnel += d * (hole[1] - hole[0]);
                    AddDig(true, s[k - 1] + (s[k] - s[k - 1]) * hole[0], t[k - 1] + (t[k] - t[k - 1]) * hole[0],
                           s[k - 1] + (s[k] - s[k - 1]) * hole[1], t[k - 1] + (t[k] - t[k - 1]) * hole[1]);
                }
                double fine = _r.FineKm * 1000, all = cum[m - 1];
                int n = (int)Math.Ceiling(all / fine - 1e-9);
                if (n < 3) yield break;   // shorter than the points: the first count alone
                var ss = new double[n];
                var tt = new double[n];
                var part = new int[n];
                var under = new bool[n];
                for (int k = 0, e = 1; k < n; k++)
                {
                    double at = k * fine;
                    while (e < m - 1 && at > cum[e]) e++;
                    double q = (at - cum[e - 1]) / (cum[e] - cum[e - 1]);
                    ss[k] = s[e - 1] + (s[e] - s[e - 1]) * q;
                    tt[k] = t[e - 1] + (t[e] - t[e - 1]) * q;
                    part[k] = e;
                    under[k] = _bored[e] != null && q >= _bored[e][0] - 1e-9 && q < _bored[e][1];
                }
                var h = new double[n];
                var across = new double[n];
                var wet = new bool[n];
                bool sea = _o._ground.Ocean;
                for (int k = 0; k < n; k++)
                {
                    h[k] = Height(LatLonAt(ss[k], tt[k]));
                    wet[k] = sea && h[k] < 0 && !under[k];
                    if (sea) h[k] = Math.Max(0, h[k]);
                    if (_road)
                    {
                        int k0 = Math.Max(0, k - 1), k1 = Math.Min(n - 1, k + 1);
                        double c = _o._flat ? 1 : Math.Cos(tt[k]), dx = (ss[k1] - ss[k0]) * c, dy = tt[k1] - tt[k0], len = Math.Sqrt(dx * dx + dy * dy), half = fine / 2 / _radius;
                        double ox = -dy / len * half / c, oy = dx / len * half;
                        double left = Height(LatLonAt(ss[k] + ox, tt[k] + oy)), right = Height(LatLonAt(ss[k] - ox, tt[k] - oy));
                        if (sea)
                        {
                            left = Math.Max(0, left);
                            right = Math.Max(0, right);
                        }
                        across[k] = Math.Abs(left - right) / fine;
                    }
                    if ((k & 31) == 31) yield return true;
                }
                for (int k = 0; k < n; k++)
                {
                    if (!wet[k]) continue;
                    int k1 = k;
                    while (k1 + 1 < n && wet[k1 + 1]) k1++;
                    double width = (k1 - k + 1) * fine;
                    if (width > _r.BridgeKm * 1000 + 1)
                    {
                        _wetTooWide = true;
                        for (int q = part[k]; q <= part[k1]; q++)
                        {
                            Shut(_path[q - 1], _path[q]);
                            // its neighbours lie over the same water: found at once, not one a search
                            for (int c = 0; c < 49; c++)
                            {
                                int i = _path[q] / _nj + c / 7 - 3, j = _path[q] % _nj + c % 7 - 3;
                                if (i < 0 || i >= _ni || j < 0 || j >= _nj) continue;
                                int asked = _o.Heights;
                                Probe(i * _nj + j);
                                if (_o.Heights > asked) yield return true;
                            }
                        }
                    }
                    else
                    {
                        Bridge += width;
                        int b0 = Math.Max(0, k - 1), b1 = Math.Min(n - 1, k1 + 1);
                        AddDig(false, ss[b0], tt[b0], ss[b1], tt[b1]);
                    }
                    k = k1;
                }
                if (_wetTooWide || !_road) yield break;   // a ropeway pays the length only (ТС36)
                double metres = 0, level = 0;
                for (int k = 0; k < n - 1; k++)
                {
                    if (under[k] || under[k + 1])
                    {
                        metres += fine;
                        continue;
                    }
                    double climb = Math.Abs(h[k + 1] - h[k]) / fine, d = Math.Max(fine, fine * climb / _way.Grade);
                    metres += d;
                    if (!wet[k]) level += d * _r.Price(Math.Sqrt(climb * climb + across[k] * across[k]), climb);
                }
                double scale = all / (fine * (n - 1));
                Metres = (Metres + metres * scale) / 2;
                Level = (Level + level * scale) / 2;
            }

            void Shut(int a, int b)
            {
                _shut.Add(Edge(a, b));
                _shut.Add(Edge(b, a));
            }

            /// <summary>Shuts the edges of an open cell that cross water wider than a way does.</summary>
            void Probe(int c)
            {
                if (_cell[c] != Cell.Open || !_probed.Add(c)) return;
                int i = c / _nj, j = c % _nj;
                for (int k = 0; k < 8; k++)   // the other eight are the same edges from their other ends
                {
                    int di = Around[k][0], dj = Around[k][1];
                    if (i + di >= _ni || j + dj < 0 || j + dj >= _nj) continue;
                    int to = (i + di) * _nj + j + dj;
                    if (_cell[to] != Cell.Open || _shut.Contains(Edge(c, to))) continue;
                    int n = (int)Math.Ceiling(EdgeM(di, dj, j) / (_r.FineKm * 1000)), wet = 0;
                    for (int p = 1; p < n; p++)
                    {
                        double q = (double)p / n;
                        wet = Height(LatLonAt(S(i + di * q), T(j + dj * q))) < 0 ? wet + 1 : 0;
                        if (wet * EdgeM(di, dj, j) / n <= _r.BridgeKm * 1000 + 1) continue;
                        Shut(c, to);
                        break;
                    }
                }
            }

            void AddDig(bool tunnel, double s1, double t1, double s2, double t2)
            {
                double[] a = LatLonAt(s1, t1), b = LatLonAt(s2, t2);
                Digs.Add(new Dig { Tunnel = tunnel, Lat1 = a[0], Lon1 = a[1], Lat2 = b[0], Lon2 = b[1] });
            }

            /// <summary>What parts the two points. Joined as it is — the searches ran out on wide water (<see cref="MaxAgain"/>). Joined once the ground not surveyed is
            /// opened — the survey. Else that ground is not what holds: with the steep ground open too — the slopes, else the water.</summary>
            public IEnumerable<bool> WhyNot()
            {
                Why = PathVerdict.Sea;
                foreach (bool b in Join(false, false)) yield return b;
                if (_joined) yield break;
                Why = PathVerdict.Unscanned;
                foreach (bool b in Join(true, false)) yield return b;
                if (_joined) yield break;
                Why = PathVerdict.Slopes;
                foreach (bool b in Join(true, true)) yield return b;
                if (!_joined && _o._ground.Ocean) Why = PathVerdict.Sea;
            }

            bool _joined;

            IEnumerable<bool> Join(bool unscanned, bool steep)
            {
                _joined = false;
                var seen = new bool[_cell.Length];
                var next = new Queue<int>();
                seen[_from] = true;
                next.Enqueue(_from);
                int count = 0;
                while (next.Count > 0)
                {
                    int c = next.Dequeue(), i = c / _nj, j = c % _nj;
                    if (c == _to)
                    {
                        _joined = true;
                        yield break;
                    }
                    if ((++count & 1023) == 0) yield return true;
                    foreach (int[] e in Around)
                    {
                        int i1 = i + e[0], j1 = j + e[1];
                        if (i1 < 0 || i1 >= _ni || j1 < 0 || j1 >= _nj) continue;
                        int to = i1 * _nj + j1;
                        if (seen[to] || _cell[to] == Cell.Water || _cell[to] == Cell.Unscanned && !unscanned || _cell[to] == Cell.Slope && !steep) continue;
                        if (!steep && TooSteep(Math.Abs(_h[to] - _h[c]) / EdgeM(e[0], e[1], j)) || _shut.Contains(Edge(c, to))) continue;
                        seen[to] = true;
                        next.Enqueue(to);
                    }
                }
            }

            /// <summary>The way for the map: the turns; too many — evenly thinned.</summary>
            public List<double[]> Points(int most)
            {
                var turns = new List<int>();
                for (int k = 0; k < _path.Count; k++)
                {
                    if (k > 0 && k < _path.Count - 1
                        && _path[k + 1] / _nj - _path[k] / _nj == _path[k] / _nj - _path[k - 1] / _nj
                        && _path[k + 1] % _nj - _path[k] % _nj == _path[k] % _nj - _path[k - 1] % _nj) continue;
                    turns.Add(_path[k]);
                }
                var list = new List<double[]>();
                int n = Math.Min(most, turns.Count);
                for (int k = 0; k < n; k++)
                {
                    int c = turns[n == turns.Count ? k : (int)Math.Round(k * (turns.Count - 1.0) / (n - 1))];
                    list.Add(LatLonAt(S(c / _nj), T(c % _nj)));
                }
                return list;
            }
        }

        /// <summary>A binary heap: the least key first.</summary>
        sealed class Heap
        {
            double[] _keys = new double[1024];
            int[] _nodes = new int[1024];
            public int Count { get; private set; }

            public void Push(double key, int node)
            {
                if (Count == _keys.Length)
                {
                    Array.Resize(ref _keys, Count * 2);
                    Array.Resize(ref _nodes, Count * 2);
                }
                int i = Count++;
                while (i > 0)
                {
                    int up = (i - 1) / 2;
                    if (_keys[up] <= key) break;
                    _keys[i] = _keys[up];
                    _nodes[i] = _nodes[up];
                    i = up;
                }
                _keys[i] = key;
                _nodes[i] = node;
            }

            public int Pop()
            {
                int top = _nodes[0], node = _nodes[--Count], i = 0;
                double key = _keys[Count];
                while (true)
                {
                    int down = 2 * i + 1;
                    if (down >= Count) break;
                    if (down + 1 < Count && _keys[down + 1] < _keys[down]) down++;
                    if (_keys[down] >= key) break;
                    _keys[i] = _keys[down];
                    _nodes[i] = _nodes[down];
                    i = down;
                }
                _keys[i] = key;
                _nodes[i] = node;
                return top;
            }
        }
    }
}
