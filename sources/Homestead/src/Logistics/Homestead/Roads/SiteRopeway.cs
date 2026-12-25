using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Roads.Core;
using UnityEngine;

namespace Homestead.Roads
{
    /// <summary>
    /// A ropeway round the active vessel (todo/look-roads-tz.md, п. 2): the masts set by the ground (<see cref="RopeRules"/>), each as high as it needs, the tension stations,
    /// two ropes from saddle to saddle, the cars that hang on them — on the right rope of their way — and bend it under their weight. The way begins and ends at a station at
    /// the edge of the base, or at its yard, out of whose front the ropes come.
    /// </summary>
    internal sealed class SiteRopeway : WayLook
    {
        /// <summary>The masts are seen this far along the way from the point nearest to the vessel, m.</summary>
        const double AlongM = 1500;
        /// <summary>The ends of a saddle are so much lower than its middle, m.</summary>
        const float SaddleM = 0.3f;
        /// <summary>From one car to the next, m: the way nearly empty, full; never two in a span (<see cref="RopeRules.SpanM"/>).</summary>
        const double ApartM = 1500, ApartFullM = 800;
        const float SlowRate = 10;

        /// <summary>What holds the ropes: a mast, a station, a yard.</summary>
        sealed class Support
        {
            public string Name;
            public double M, RaiseM;
            public bool Station;
            /// <summary>1 — the yard at the beginning of the way, −1 — at its end, 0 — none.</summary>
            public int Yard;
            /// <summary>How far along the way the ropes lie on it to each side of its middle, m.</summary>
            public double HalfM;
            /// <summary>Where the two ropes come to it, lie on its middle and leave it, the root's frame.</summary>
            public readonly Vector3[] In = new Vector3[2], Middle = new Vector3[2], Out = new Vector3[2];
        }

        /// <summary>The ropes from one support to the next: each of two pieces, the corner between them under a car.</summary>
        sealed class Span
        {
            public Support A, B;
            public readonly GameObject[] Near = new GameObject[2], Far = new GameObject[2];
            public readonly bool[] Bent = new bool[2];
        }

        sealed class Car
        {
            public GameObject Go, Model;
            public bool Lit, Loaded;
        }

        readonly Func<SitePlanes.Block> _yardA, _yardB;
        /// <summary>The stations of the whole way, the ends among them; the supports between two of them — once asked.</summary>
        List<double> _stations;
        readonly Dictionary<int, List<RopeMast>> _masts = new Dictionary<int, List<RopeMast>>();
        List<Support> _supports = new List<Support>();
        readonly List<Span> _spans = new List<Span>();
        readonly Dictionary<string, GameObject> _ropes = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        readonly HashSet<string> _keptRopes = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<(int Way, long N), Car> _cars = new Dictionary<(int, long), Car>();
        Mesh _rope;
        double _ropeM, _apart;

        /// <param name="yardA">The yard whose front the ropes come out of at the beginning of the way; null — a station stands there.</param>
        internal SiteRopeway(CelestialBody body, RoadPiece piece, WayLine line, double first, double last, Func<SitePlanes.Block> yardA, Func<SitePlanes.Block> yardB, SiteBuildings buildings,
            SiteAround around) : base(body, piece, line, first, last, buildings, around) => (_yardA, _yardB) = (yardA, yardB);

        internal override void Destroy()
        {
            if (_rope != null) UnityEngine.Object.Destroy(_rope);
            _ropes.Clear();
            _cars.Clear();
            _spans.Clear();
            base.Destroy();
        }

        // ---------------------------------------------------------------- where everything stands

        static BuildingLook Mast => SiteBuildings.OfWay("ROPEWAY/MAST");
        static BuildingLook Station => SiteBuildings.OfWay("ROPEWAY/STATION");

        List<double> Stations => _stations ?? (_stations = RopeRules.Stations(0, Line.LengthM, Line.Turns, Ground));

        /// <summary>How high the ropes are over the ground at the station <paramref name="k"/>: at an end with a yard — as they leave it.</summary>
        double RopeAt(int k)
        {
            var yard = (k == 0 ? _yardA : k == Stations.Count - 1 ? _yardB : null) == null ? null : SiteBuildings.Yard;
            return (yard ?? Station)?.RopeY ?? 0;
        }

        List<RopeMast> MastsOf(int section)
        {
            if (_masts.TryGetValue(section, out var masts)) return masts;
            return _masts[section] = RopeRules.Masts(Stations[section], Stations[section + 1], RopeAt(section), RopeAt(section + 1), Mast.RopeY, Ground);
        }

        /// <summary>The supports from <paramref name="low"/> to <paramref name="high"/>, m along the way, in their order.</summary>
        List<Support> Of(double low, double high)
        {
            var list = new List<Support>();
            int last = Stations.Count - 1;
            for (int k = 0; k <= last; k++)
            {
                if (Stations[k] >= low && Stations[k] <= high)
                    list.Add(new Support { Name = "station " + k, M = Stations[k], Station = true, Yard = k == 0 && _yardA != null ? 1 : k == last && _yardB != null ? -1 : 0 });
                if (k == last || Stations[k + 1] < low || Stations[k] > high) continue;
                var masts = MastsOf(k);
                for (int i = 0; i < masts.Count; i++)
                    if (masts[i].At >= low && masts[i].At <= high) list.Add(new Support { Name = $"mast {k}.{i}", M = masts[i].At, RaiseM = masts[i].RaiseM });
            }
            return list;
        }

        // ---------------------------------------------------------------- a look

        static readonly (double, double)[] StationPoints = { (0, 0), (3, 5.5), (-3, 5.5), (3, -5.5), (-3, -5.5) };

        protected override void Show(WaySight s, bool moved)
        {
            _supports = new List<Support>();
            _keptRopes.Clear();
            var cable = SiteBuildings.OfWay("ROPEWAY/CABLE");
            if (Mast?.HasRope == true && cable?.LengthM > 0)
                foreach (var p in Of(Math.Max(First, s.At - AlongM), Math.Min(Math.Min(Last, s.Built), s.At + AlongM)))
                    if (Set(p)) _supports.Add(p);
            // the saddles
            foreach (var p in _supports)
                for (int r = 0; r < 2 && !p.Station; r++)
                {
                    Rope($"{p.Name} in {r}", p.In[r], p.Middle[r], cable);
                    Rope($"{p.Name} out {r}", p.Middle[r], p.Out[r], cable);
                }
            _spans.Clear();
            for (int i = 1; i < _supports.Count; i++)
            {
                var span = new Span { A = _supports[i - 1], B = _supports[i] };
                for (int r = 0; r < 2; r++)
                {
                    span.Near[r] = Rope($"{span.A.Name} near {r}", span.A.Out[r], span.B.In[r], cable);
                    span.Far[r] = Rope($"{span.A.Name} far {r}", span.A.Out[r], span.B.In[r], cable);
                    if (span.Far[r] != null) span.Far[r].SetActive(false);
                }
                _spans.Add(span);
            }
            foreach (var gone in _ropes.Keys.Where(k => !_keptRopes.Contains(k)).ToList())
            {
                UnityEngine.Object.Destroy(_ropes[gone]);
                _ropes.Remove(gone);
            }
            Cars(s);
            Move();
        }

        /// <summary>The support in its place, its ropes told; false — nothing to hold them there (no model, the yard is not seen).</summary>
        bool Set(Support p)
        {
            if (p.Yard != 0)
            {
                var yard = (p.Yard > 0 ? _yardA : _yardB)();
                if (yard?.Building == null || yard.Look?.HasRope != true || yard.Sunk) return false;
                SitePlanes.Place(yard);
                for (int r = 0; r < 2; r++)
                {
                    // its front looks along the way from the beginning, against it from the end; r = 0 — the right rope of the way on
                    float x = (r == 0 ? 1 : -1) * -p.Yard * (float)yard.Look.RopeX;
                    p.In[r] = p.Middle[r] = p.Out[r] = Root.transform.InverseTransformPoint(yard.Building.transform.TransformPoint(new Vector3(x, (float)yard.Look.RopeY, (float)yard.Look.RopeZ)));
                }
                return true;
            }
            var look = p.Station ? Station : Mast;
            if (look?.HasRope != true) return false;
            var t = p.Station ? Stand(p.Name, look, p.M, 0, Line.Heading(p.M), Foot.Highest, 0, 7, StationPoints) : Stand(p.Name, look, p.M, 0, Line.Heading(p.M), Foot.Middle, 0, 4);
            if (t == null) return false;
            // the foot stands on the ground, the ropes are counted from the water where that is higher
            double raise = p.Station ? 0 : p.RaiseM + (Body.ocean ? Math.Max(0, -t.Alt) : 0);
            if (!p.Station) Raise(t.Model.transform, (float)raise);
            p.HalfM = look.RopeZ;
            var at = t.Go.transform;
            for (int r = 0; r < 2; r++)
            {
                Vector3 Point(double y, double z) => at.localPosition + at.localRotation * new Vector3((r == 0 ? 1 : -1) * (float)look.RopeX, (float)(look.RopeY + raise + y), (float)z);
                p.In[r] = Point(p.Station ? 0 : -SaddleM, -look.RopeZ);
                p.Middle[r] = Point(0, 0);
                p.Out[r] = Point(p.Station ? 0 : -SaddleM, look.RopeZ);
            }
            return true;
        }

        static bool _saidNodes;

        /// <summary>The shaft of the mast stretched, its head on it: its ropes so much higher than the model has them.</summary>
        static void Raise(Transform mast, float by)
        {
            Transform shaft = null, head = null;
            foreach (var t in mast.GetComponentsInChildren<Transform>(true))
                if (t.name.EndsWith("_shaft", StringComparison.Ordinal)) shaft = t;
                else if (t.name.EndsWith("_head", StringComparison.Ordinal)) head = t;
            if (shaft == null || head == null)
            {
                if (!_saidNodes) Debug.LogError("[Homestead] roads: the mast of the ropeway has no node …_shaft or …_head — it is not made higher, its ropes hang over it (logged once)");
                _saidNodes = true;
                return;
            }
            // the head of the model lies on its shaft: how long that is, is told by where they are — the first time, the shaft not stretched yet
            float now = head.localPosition.y - shaft.localPosition.y, own = now / shaft.localScale.y;
            if (Mathf.Abs(own + by - now) < 0.005f) return;
            shaft.localScale = new Vector3(1, (own + by) / own, 1);
            head.localPosition = new Vector3(head.localPosition.x, shaft.localPosition.y + own + by, head.localPosition.z);
        }

        // ---------------------------------------------------------------- the ropes

        GameObject Rope(string name, Vector3 from, Vector3 to, BuildingLook look)
        {
            _keptRopes.Add(name);
            if (!_ropes.TryGetValue(name, out var go))
            {
                if (!(Buildings.PieceOf(look.Model) is ValueTuple<Mesh, Matrix4x4, Material, Material> piece)) return null;
                if (_rope == null)
                {
                    _rope = UnityEngine.Object.Instantiate(piece.Item1);
                    _rope.vertices = _rope.vertices.Select(v => piece.Item2.MultiplyPoint3x4(v)).ToArray();
                    _rope.RecalculateBounds();
                    _ropeM = look.LengthM;
                }
                go = new GameObject("rope");
                go.transform.SetParent(Root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _rope;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = piece.Item4;
                // so thin a thing casts a dark band metres wide
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _ropes[name] = go;
            }
            Stretch(go, from, to);
            return go;
        }

        void Stretch(GameObject go, Vector3 from, Vector3 to)
        {
            if (go == null) return;
            var way = to - from;
            float length = way.magnitude;
            if (length < 1e-3f)
            {
                go.SetActive(false);
                return;
            }
            if (!go.activeSelf) go.SetActive(true);
            go.transform.localPosition = from;
            go.transform.localRotation = Quaternion.LookRotation(way, Vector3.up);
            go.transform.localScale = new Vector3(1, 1, length / (float)_ropeM);
        }

        // ---------------------------------------------------------------- the cars

        static double Speed => (RoadSites.Rules?.Line.KmPerDay ?? 0) * 1000 / Routes.Fleets.DaySeconds;

        void Cars(WaySight s)
        {
            var look = SiteBuildings.OfWay("ROPEWAY/CAR");
            bool go = look != null && s.Ready && s.CapKg > 0 && Math.Max(s.ForthKg, s.BackKg) > 0 && TimeWarp.CurrentRate <= SlowRate && Speed > 0 && _spans.Count > 0;
            double apart = go ? RopeRules.Apart(Math.Max(s.ForthKg, s.BackKg) / s.CapKg, ApartM, ApartFullM) : 0;
            if (apart != _apart)
            {
                foreach (var c in _cars.Values) UnityEngine.Object.Destroy(c.Go);
                _cars.Clear();
                _apart = apart;
            }
            if (!go) return;
            double ut = Planetarium.GetUniversalTime(), ahead = 2 * Speed * TimeWarp.CurrentRate, low = _supports[0].M - ahead, high = _supports[_supports.Count - 1].M + ahead;
            var want = new HashSet<(int, long)>();
            foreach (int way in new[] { 1, -1 })
            {
                double gone = way * Speed * ut;
                for (long n = (long)Math.Ceiling((low - gone) / apart); n * apart + gone <= high; n++)
                {
                    var key = (way, n);
                    want.Add(key);
                    if (!_cars.TryGetValue(key, out var c))
                    {
                        var body = new GameObject($"car {way} {n}");
                        body.transform.SetParent(Root.transform, false);
                        _cars[key] = c = new Car { Go = body, Model = Buildings.Make(look.Model, body.transform, false) };
                        body.SetActive(false);
                        if (c.Model == null) return;
                    }
                    c.Loaded = (way > 0 ? s.ForthKg : s.BackKg) > 0;
                    if (c.Lit != Lit) Buildings.Light(c.Model, look.Model, c.Lit = Lit);
                }
            }
            foreach (var key in _cars.Keys.Where(k => !want.Contains(k)).ToList())
            {
                UnityEngine.Object.Destroy(_cars[key].Go);
                _cars.Remove(key);
            }
        }

        protected override void Move()
        {
            double gone = Speed * Planetarium.GetUniversalTime();
            foreach (var kv in _cars)
            {
                int rope = kv.Key.Way > 0 ? 0 : 1;
                double m = kv.Key.N * _apart + kv.Key.Way * gone;
                var span = _spans.FirstOrDefault(x => m >= x.A.M && m < x.B.M);
                if (span == null != !kv.Value.Go.activeSelf) kv.Value.Go.SetActive(span != null);
                if (span == null) continue;
                Vector3 from = span.A.Out[rope], to = span.B.In[rope], at;
                double a = span.A.M + span.A.HalfM, b = span.B.M - span.B.HalfM;
                if (m < a) at = Vector3.Lerp(span.A.Middle[rope], from, (float)((m - span.A.M) / span.A.HalfM));
                else if (m > b) at = Vector3.Lerp(to, span.B.Middle[rope], (float)((m - b) / span.B.HalfM));
                else
                {
                    double k = (m - a) / (b - a);
                    at = Vector3.Lerp(from, to, (float)k);
                    at -= Up(at) * (float)RopeRules.Push(b - a, k, kv.Value.Loaded);
                    span.Bent[rope] = true;
                    Stretch(span.Near[rope], from, at);
                    Stretch(span.Far[rope], at, to);
                }
                var t = kv.Value.Go.transform;
                t.localPosition = at;
                var up = Up(at);
                t.localRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(to - from, up), up);
            }
            // a car has gone from the span: its rope is straight again
            foreach (var span in _spans)
                for (int r = 0; r < 2; r++)
                    if (span.Bent[r] && !_cars.Any(c => c.Value.Go.activeSelf && (c.Key.Way > 0 ? 0 : 1) == r && On(span, c.Key.N * _apart + c.Key.Way * gone)))
                    {
                        span.Bent[r] = false;
                        Stretch(span.Near[r], span.A.Out[r], span.B.In[r]);
                        if (span.Far[r] != null) span.Far[r].SetActive(false);
                    }
        }

        static bool On(Span s, double m) => m >= s.A.M + s.A.HalfM && m <= s.B.M - s.B.HalfM;

        // ---------------------------------------------------------------- tests (MCP)

        internal override string McpState() =>
            $"stations {Stations.Count} at {string.Join(", ", Stations.Take(12).Select(x => x.ToString("0")).ToArray())}; supports seen: " +
            string.Join(", ", _supports.Select(p => $"{p.Name}{(p.Yard != 0 ? " (yard)" : "")} at {p.M:0} +{p.RaiseM:0}").ToArray()) + $"; ropes {_ropes.Count}, cars {_cars.Count} every {_apart:0} m, seen " +
            $"{_cars.Values.Count(c => c.Go.activeSelf)}: {string.Join(", ", _cars.Where(c => c.Value.Go.activeSelf).Select(c => $"{c.Key.Way}/{c.Key.N} at {c.Key.N * _apart + c.Key.Way * Speed * Planetarium.GetUniversalTime():0}{(c.Value.Loaded ? " loaded" : " empty")}").ToArray())}; {McpThings()}";

        /// <summary>Test (MCP): the masts of the whole way by the ground's formula — how many, how high, the longest span, the least the empty rope and the foot of a loaded car
        /// are over the ground.</summary>
        internal string McpWhole()
        {
            var took = System.Diagnostics.Stopwatch.StartNew();
            var all = new List<(double M, double Z, double Raise)>();
            for (int k = 0; k < Stations.Count; k++)
            {
                all.Add((Stations[k], Math.Max(0, Ground(Stations[k])) + RopeAt(k), -1));
                if (k < Stations.Count - 1) all.AddRange(MastsOf(k).Select(x => (x.At, Math.Max(0, Ground(x.At)) + Mast.RopeY + x.RaiseM, x.RaiseM)));
            }
            double ms = took.Elapsed.TotalMilliseconds, longest = 0, clear = double.PositiveInfinity, car = double.PositiveInfinity, clearAt = 0, carAt = 0;
            for (int i = 1; i < all.Count; i++)
            {
                double span = all[i].M - all[i - 1].M;
                longest = Math.Max(longest, span);
                for (double d = 10; d < span; d += 10)
                {
                    double m = all[i - 1].M + d, z = all[i - 1].Z + (all[i].Z - all[i - 1].Z) * d / span, over = z - Math.Max(0, Ground(m));
                    // where the ropes come down to a station they are lower
                    bool low = all[i - 1].Raise < 0 && d < 80 || all[i].Raise < 0 && span - d < 80;
                    if (!low && over < clear) (clear, clearAt) = (over, m);
                    double foot = over - RopeRules.Push(span, d / span, true) - 2.85;
                    if (foot < car) (car, carAt) = (foot, m);
                }
            }
            var raises = all.Where(x => x.Raise >= 0).GroupBy(x => x.Raise).OrderBy(g => g.Key);
            return $"{Line.LengthM:0} m, turns {Line.Turns.Count}, stations {Stations.Count}, masts {all.Count(x => x.Raise >= 0)}: {string.Join(", ", raises.Select(g => $"{40 + g.Key:0} m × {g.Count()}").ToArray())}; " +
                   $"the longest span {longest:0} m; the empty rope over the ground {clear:0.0} m at the least (at {clearAt:0}), the foot of a loaded car {car:0.0} m (at {carAt:0}); {ms:0} ms";
        }
    }
}
