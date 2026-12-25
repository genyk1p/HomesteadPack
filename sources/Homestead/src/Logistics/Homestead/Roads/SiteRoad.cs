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
    /// A road round the active vessel (todo/look-roads-tz.md, п. 3, 4): the gate at a base's edge, a marker every half a kilometre, the strip itself laid on the ground point by
    /// point — only near the vessel —, the portals of its tunnels, its bridges; and the trucks, seen from afar only (the player's rule of 2026-12-23: nearer than
    /// <see cref="HideM"/> to the camera none goes; the ones that stand are a part of the yard's model).
    /// </summary>
    internal sealed class SiteRoad : WayLook
    {
        /// <summary>The markers, the portals and the bridges are seen this far along the way from the point nearest to the vessel, the strip — this far, the trucks — this far, m.</summary>
        const double AlongM = 1500, StripAlongM = 300, TrucksAlongM = 3000;
        const double MarkEveryM = 500, MarkAsideM = 3.8;
        /// <summary>The strip over the ground, m; the gate's pad reaches this far from its middle, the strip begins there.</summary>
        const double StripOverM = 0.04, GatePadM = 3.6;
        /// <summary>So many pieces of the strip are made, and so many felt again, in one look; while the scene is just loaded — all.</summary>
        const int StripsAtOnce = 6, StripsFelt = 4;
        const float LoadS = 10;
        /// <summary>A portal is looked for so far from the tunnel's end, m: where the slope is the steepest.</summary>
        const double PortalShiftM = 200;
        /// <summary>A truck is taken away nearer to the camera than this, and shown again farther than that, m.</summary>
        const double HideM = 500, ShowM = 600;
        /// <summary>From one truck to the next, m: the way nearly empty, full; it goes this far to the right of the middle.</summary>
        const double ApartM = 1500, ApartFullM = 400, TruckAsideM = 1.4;
        /// <summary>Faster than this time goes they are a blur: not shown.</summary>
        const float SlowRate = 10;

        /// <summary>A piece of the strip, its frame lies in the middle of it.</summary>
        sealed class Strip
        {
            public GameObject Go;
            public Mesh Mesh;
            public double M, Lat, Lon, Alt, AheadLat, AheadLon;
            /// <summary>The points of the net on the level of the frame; the ground over them, m.</summary>
            public Vector3[] Level;
            public float[] Ground;
            public bool Felt;
        }

        sealed class Truck
        {
            public GameObject Go, Model;
            public Transform Box;
            public bool Shown, Lit;
            /// <summary>Its places at two moments of its way, the root's frame, and these moments, m along the way.</summary>
            public Vector3 A, B;
            public double Ma, Mb;
        }

        /// <summary>A tunnel or a bridge, m along the way.</summary>
        struct Cut
        {
            public bool Tunnel;
            public double From, To;
        }

        readonly Dictionary<long, Strip> _strips = new Dictionary<long, Strip>();
        readonly Dictionary<(int Way, long N), Truck> _trucks = new Dictionary<(int, long), Truck>();
        List<Cut> _cuts;
        double _apart;
        int _feelFrom;

        internal SiteRoad(CelestialBody body, RoadPiece piece, WayLine line, double first, double last, SiteBuildings buildings, SiteAround around)
            : base(body, piece, line, first, last, buildings, around) { }

        internal override void Destroy()
        {
            foreach (var s in _strips.Values) UnityEngine.Object.Destroy(s.Mesh);
            _strips.Clear();
            _trucks.Clear();
            base.Destroy();
        }

        // ---------------------------------------------------------------- its tunnels and bridges

        List<Cut> Cuts
        {
            get
            {
                if (_cuts != null) return _cuts;
                _cuts = new List<Cut>();
                foreach (var d in Piece.Digs)
                {
                    double a = Line.Nearest(d.Lat1, d.Lon1), b = Line.Nearest(d.Lat2, d.Lon2);
                    if (a > b) (a, b) = (b, a);
                    if (b - a < 20) continue;
                    if (d.Tunnel)
                    {
                        double by = Math.Min(PortalShiftM, (b - a) / 3);
                        (a, b) = (Steepest(a, 1, by), Steepest(b, -1, by));
                    }
                    _cuts.Add(new Cut { Tunnel = d.Tunnel, From = a, To = b });
                }
                return _cuts;
            }
        }

        /// <summary>Where near the place the ground goes up the most, the way <paramref name="way"/> (1, −1) along the road.</summary>
        double Steepest(double m, int way, double by)
        {
            double best = double.NegativeInfinity, at = m;
            for (double d = -by; d <= by; d += 10)
            {
                double p = m + d;
                if (p < 30 || p > Line.LengthM - 30) continue;
                double up = Ground(p + way * 8) - Ground(p) - Math.Abs(d) * 0.002;
                if (up <= best) continue;
                best = up;
                at = p;
            }
            return at;
        }

        /// <summary>The place is in a tunnel or on a bridge.</summary>
        bool Off(double m, double by) => Cuts.Any(c => m > c.From - by && m < c.To + by);

        /// <summary>The height of the bridge's deck there: its ends lie on the shores, over the water.</summary>
        double Deck(Cut c, double m)
        {
            double Shore(double at) => Math.Max(Body.ocean ? 2 : double.NegativeInfinity, Ground(at)) + 0.1;
            return Shore(c.From) + (Shore(c.To) - Shore(c.From)) * (m - c.From) / (c.To - c.From);
        }

        // ---------------------------------------------------------------- a look

        static readonly (double, double)[] GatePoints = { (0, 0), (4, 0), (-4, 0), (0, 3.4), (0, -3.4), (4, 3.4), (-4, 3.4), (4, -3.4), (-4, -3.4) };
        static readonly (double, double)[] PortalPoints = { (0, 0), (4.5, 0), (-4.5, 0), (0, -3) };

        protected override void Show(WaySight s, bool moved)
        {
            double low = Math.Max(First, s.At - AlongM), high = Math.Min(Math.Min(Last, s.Built), s.At + AlongM);
            if (SiteBuildings.OfWay("ROAD/GATE") is BuildingLook gate)
            {
                // its front, −z, to the road
                if (low <= 0) Stand("gate A", gate, 0, 0, Line.Heading(0) + 180, Foot.Laid, 0.05, 6, GatePoints);
                if (high >= Line.LengthM) Stand("gate B", gate, Line.LengthM, 0, Line.Heading(Line.LengthM), Foot.Laid, 0.05, 6, GatePoints);
            }
            if (SiteBuildings.OfWay("ROAD/MARK") is BuildingLook mark)
                for (long k = (long)Math.Ceiling(Math.Max(low, 30) / MarkEveryM); k * MarkEveryM <= Math.Min(high, Line.LengthM - 30); k++)
                    if (!Off(k * MarkEveryM, 10) && !Wet(k * MarkEveryM)) Stand("mark " + k, mark, k * MarkEveryM, k % 2 == 0 ? MarkAsideM : -MarkAsideM, Line.Heading(k * MarkEveryM), Foot.Middle, 0, 2);
            for (int i = 0; i < Cuts.Count; i++)
            {
                var c = Cuts[i];
                if (c.Tunnel && SiteBuildings.OfWay("ROAD/PORTAL") is BuildingLook portal)
                {
                    // the opening, −z, to the road, the rest of it goes into the slope
                    if (c.From >= low && c.From <= high) Stand($"portal {i}A", portal, c.From, 0, Line.Heading(c.From), Foot.Lowest, 0, 0, PortalPoints);
                    if (c.To >= low && c.To <= high) Stand($"portal {i}B", portal, c.To, 0, Line.Heading(c.To) + 180, Foot.Lowest, 0, 0, PortalPoints);
                }
                if (!c.Tunnel && c.To >= low && c.From <= high && SiteBuildings.OfWay("ROAD/BRIDGE") is BuildingLook bridge && bridge.LengthM > 0) Bridge(i, c, bridge, low, high);
            }
            Strips(s, moved);
            Trucks(s, moved);
        }

        bool Wet(double m) => Body.ocean && Ground(m) < 0;

        /// <summary>The bridge in pieces of its model side by side; they lie on the line between the shores, not on the ground.</summary>
        void Bridge(int i, Cut c, BuildingLook look, double low, double high)
        {
            int n = Math.Max(1, (int)Math.Round((c.To - c.From) / look.LengthM));
            double length = (c.To - c.From) / n;
            for (int k = 0; k < n; k++)
            {
                double a = c.From + k * length, b = a + length;
                if (b < low || a > high) continue;
                var t = Stand($"bridge {i}.{k}", look, (a + b) / 2, 0, Line.Heading((a + b) / 2), Foot.Middle, 0, 0);
                if (t == null) return;
                var (lat1, lon1) = Line.At(a);
                var (lat2, lon2) = Line.At(b);
                Vector3 from = Local(lat1, lon1, Deck(c, a)), to = Local(lat2, lon2, Deck(c, b));
                t.Alt = Deck(c, (a + b) / 2);
                t.Go.transform.localPosition = (from + to) / 2;
                t.Go.transform.localRotation = Quaternion.LookRotation(to - from, Up(from));
                t.Go.transform.localScale = new Vector3(1, 1, (to - from).magnitude / (float)look.LengthM);
            }
        }

        // ---------------------------------------------------------------- the strip

        void Strips(WaySight s, bool moved)
        {
            var look = SiteBuildings.OfWay("ROAD/STRIP");
            var cloth = look?.LengthM > 0 ? Buildings.PieceOf(look.Model) : null;
            double begin = GatePadM, length = look?.LengthM ?? 1, end = Math.Min(Line.LengthM - GatePadM, s.Built);
            var want = new HashSet<long>();
            if (cloth != null)
                for (long k = Math.Max(0, (long)Math.Floor((s.At - StripAlongM - begin) / length)); k <= (s.At + StripAlongM - begin) / length; k++)
                {
                    double m = begin + (k + 0.5) * length;
                    // a piece is laid when all of it is built; the last one goes a little under the gate: the way is not a whole number of them
                    if (m > First && m < Last && (m + length / 2 <= end || s.Built >= Line.LengthM && m - length / 2 < end) && !Off(m, length / 2 - 2) && !Wet(m)) want.Add(k);
                }
            foreach (long gone in _strips.Keys.Where(k => !want.Contains(k)).ToList())
            {
                UnityEngine.Object.Destroy(_strips[gone].Go);
                UnityEngine.Object.Destroy(_strips[gone].Mesh);
                _strips.Remove(gone);
            }
            if (moved)
                foreach (var p in _strips.Values) Put(p);
            int left = Time.timeSinceLevelLoad < LoadS ? int.MaxValue : StripsAtOnce;
            foreach (long k in want.OrderBy(k => Math.Abs(begin + (k + 0.5) * length - s.At)))
            {
                if (_strips.ContainsKey(k)) continue;
                if (left-- <= 0) break;
                _strips[k] = Lay(begin + (k + 0.5) * length, Math.Min(end + 1, begin + (k + 1) * length), cloth.Value);
                Feel(_strips[k]);
            }
            var all = _strips.Values.ToList();
            for (int i = 0; i < Math.Min(StripsFelt, all.Count); i++) Feel(all[_feelFrom++ % all.Count]);
        }

        void Put(Strip p) => SitePlanes.Place(p.Go, Body, p.Lat, p.Lon, p.Alt, p.AheadLat, p.AheadLon);

        /// <summary>A piece of the strip by the ground's formula, bent as the way is: every point of the model by its place along and across the way;
        /// <paramref name="end"/> — the way goes no farther.</summary>
        Strip Lay(double m, double end, (Mesh Mesh, Matrix4x4 Own, Material Lit, Material Dark) cloth)
        {
            var go = new GameObject("strip");
            go.transform.SetParent(Root.transform, false);
            var p = new Strip { Go = go, M = m };
            (p.Lat, p.Lon) = Line.At(m);
            // any way will do: the points of the piece are counted in its frame
            (p.AheadLat, p.AheadLon) = PlanGrid.At(p.Lat, p.Lon, 0, 1, Body.Radius);
            p.Alt = Ground(p.Lat, p.Lon);
            Put(p);
            var own = cloth.Mesh.vertices;
            p.Level = new Vector3[own.Length];
            p.Ground = new float[own.Length];
            for (int i = 0; i < own.Length; i++)
            {
                var at = cloth.Own.MultiplyPoint3x4(own[i]);
                var (lat, lon) = Line.At(Math.Min(end, m + at.z), at.x);
                p.Level[i] = go.transform.InverseTransformPoint(Body.GetWorldSurfacePosition(lat, lon, p.Alt));
                p.Ground[i] = (float)(Ground(lat, lon) - p.Alt);
            }
            p.Mesh = UnityEngine.Object.Instantiate(cloth.Mesh);
            go.AddComponent<MeshFilter>().sharedMesh = p.Mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = cloth.Lit;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Shape(p);
            return p;
        }

        /// <summary>The drawn ground under every point of the piece; it is not where it was taken to be — the piece is laid anew. One of them finds none — it stays.</summary>
        void Feel(Strip p)
        {
            Put(p);
            var t = p.Go.transform;
            var ground = new float[p.Level.Length];
            bool off = !p.Felt;
            for (int i = 0; i < ground.Length; i++)
            {
                float g = SitePlanes.GroundAt(t.TransformPoint(p.Level[i] + Vector3.up * p.Ground[i]), t.up, out _);
                if (float.IsNaN(g)) return;
                ground[i] = p.Ground[i] + g;
                off |= Math.Abs(g) > SitePlanes.OffM;
            }
            p.Felt = true;
            if (!off) return;
            p.Ground = ground;
            Shape(p);
        }

        static void Shape(Strip p)
        {
            p.Mesh.vertices = p.Level.Select((v, i) => v + Vector3.up * (p.Ground[i] + (float)StripOverM)).ToArray();
            p.Mesh.RecalculateNormals();
            p.Mesh.RecalculateBounds();
        }

        // ---------------------------------------------------------------- the trucks

        static double Speed => (RoadSites.Rules?.Road.KmPerDay ?? 0) * 1000 / Routes.Fleets.DaySeconds;

        void Trucks(WaySight s, bool moved)
        {
            var look = SiteBuildings.OfWay("ROAD/TRUCK");
            bool go = look != null && s.Ready && s.CapKg > 0 && Math.Max(s.ForthKg, s.BackKg) > 0 && TimeWarp.CurrentRate <= SlowRate && Speed > 0;
            double apart = go ? RopeRules.Apart(Math.Max(s.ForthKg, s.BackKg) / s.CapKg, ApartM, ApartFullM) : 0;
            // another number of them: every one of them is another one
            if (apart != _apart)
            {
                foreach (var t in _trucks.Values) UnityEngine.Object.Destroy(t.Go);
                _trucks.Clear();
                _apart = apart;
            }
            if (!go) return;
            double ut = Planetarium.GetUniversalTime(), low = Math.Max(First + 10, s.At - TrucksAlongM), high = Math.Min(Last - 10, s.At + TrucksAlongM);
            var want = new HashSet<(int, long)>();
            foreach (int way in new[] { 1, -1 })
            {
                double gone = way * Speed * ut;
                for (long n = (long)Math.Ceiling((low - gone) / apart); n * apart + gone <= high; n++)
                {
                    var key = (way, n);
                    want.Add(key);
                    if (!_trucks.TryGetValue(key, out var t))
                    {
                        var body = new GameObject($"truck {way} {n}");
                        body.transform.SetParent(Root.transform, false);
                        _trucks[key] = t = new Truck { Go = body, Model = Buildings.Make(look.Model, body.transform, false) };
                        body.SetActive(false);
                        if (t.Model == null) return;
                        t.Box = look.Box == null ? null : t.Model.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == look.Box);
                    }
                    // the way back without cargo is empty
                    if (t.Box != null) t.Box.gameObject.SetActive((way > 0 ? s.ForthKg : s.BackKg) > 0);
                    if (t.Lit != Lit) Buildings.Light(t.Model, look.Model, t.Lit = Lit);
                    // where it is now and where it is after the look
                    t.Ma = n * apart + gone;
                    t.Mb = t.Ma + way * Math.Max(6, 1.5 * Speed * TimeWarp.CurrentRate);
                    t.A = At(t.Ma, way);
                    t.B = At(t.Mb, way);
                }
            }
            foreach (var key in _trucks.Keys.Where(k => !want.Contains(k)).ToList())
            {
                UnityEngine.Object.Destroy(_trucks[key].Go);
                _trucks.Remove(key);
            }
        }

        /// <summary>The place of a truck on the way, the root's frame: on the ground as it is drawn, on the deck of a bridge.</summary>
        Vector3 At(double m, int way)
        {
            var (lat, lon) = Line.At(m, way * TruckAsideM);
            foreach (var c in Cuts)
                if (!c.Tunnel && m > c.From && m < c.To) return Local(lat, lon, Deck(c, m));
            var at = Local(lat, lon, Ground(lat, lon));
            float drawn = Drawn(at);
            return float.IsNaN(drawn) ? at : at + Up(at) * drawn;
        }

        protected override void Move()
        {
            if (_trucks.Count == 0 || FlightCamera.fetch == null) return;
            double gone = Speed * Planetarium.GetUniversalTime();
            var eye = Root.transform.InverseTransformPoint(FlightCamera.fetch.transform.position);
            foreach (var kv in _trucks)
            {
                var t = kv.Value;
                double m = kv.Key.N * _apart + kv.Key.Way * gone;
                var at = Vector3.LerpUnclamped(t.A, t.B, (float)((m - t.Ma) / (t.Mb - t.Ma)));
                double far = (eye - at).magnitude;
                t.Shown = far > (t.Shown ? HideM : ShowM) && m > First + 10 && m < Last - 10 && !Cuts.Any(c => c.Tunnel && m > c.From - 2 && m < c.To + 2);
                if (t.Go.activeSelf != t.Shown) t.Go.SetActive(t.Shown);
                if (!t.Shown) continue;
                t.Go.transform.localPosition = at;
                // its nose is −z
                t.Go.transform.localRotation = Quaternion.LookRotation(t.A - t.B, Up(at));
            }
        }

        /// <summary>Test (MCP): where on the screen it is, shares of its width and height from the upper left.</summary>
        static string OnScreen(GameObject go)
        {
            var p = FlightCamera.fetch.mainCamera.WorldToViewportPoint(go.transform.position);
            return p.z > 0 ? $"{p.x:0.000}×{1 - p.y:0.000}" : "the back";
        }

        internal override string McpState()
        {
            var eye = FlightCamera.fetch == null ? Vector3.zero : Root.transform.InverseTransformPoint(FlightCamera.fetch.transform.position);
            return $"cuts {string.Join(", ", Cuts.Select(c => $"{(c.Tunnel ? "tunnel" : "bridge")} {c.From:0}–{c.To:0}").ToArray())}; strip {_strips.Count} pieces, {_strips.Values.Count(p => p.Felt)} on the drawn ground; " +
                   $"trucks {_trucks.Count} every {_apart:0} m, shown {_trucks.Values.Count(t => t.Shown)}: " +
                   string.Join(", ", _trucks.OrderBy(t => (t.Value.Go.transform.localPosition - eye).magnitude).Take(6)
                       .Select(t => $"{t.Key.Way}/{t.Key.N} {(t.Value.Go.transform.localPosition - eye).magnitude:0} m {(t.Value.Shown ? "seen at " + OnScreen(t.Value.Go) : "hidden")}").ToArray()) + "; " + McpThings();
        }
    }
}
