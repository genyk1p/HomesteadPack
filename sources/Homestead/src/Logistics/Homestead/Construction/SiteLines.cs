using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction.Core;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The power lines seen in flight (todo/look-around-tz.md, Ок-3): one row of masts with two wires a record of
    /// ConstructionScenario.AllLines, however many lines it holds, the shortest way over the ground from the centre of one place to the other's;
    /// only near the active vessel, at the bases and midway alike. Where the row begins — an end station past the last building on its way
    /// (<see cref="EndsOf"/>), shown by <see cref="SitePlanes"/> as a building on legs; from the depot to it the cable is under the ground. The
    /// masts and the wires have one material: put together by ten, the wires apart — they cast no shadow (so thin a one is drawn as a dark band
    /// metres wide). The rules — <see cref="MastRules"/>. Only a look: no collider, nothing in
    /// the save. Lives with <see cref="SitePlanes"/>.
    /// </summary>
    internal sealed class SiteLines
    {
        /// <summary>The masts are shown this far along the line from the point nearest to the vessel, m.</summary>
        const double AlongM = 1500;
        /// <summary>At a stock site of Kerbin (it has no base, only a point) nothing is shown this near, m.</summary>
        internal const double StockM = 3000;
        /// <summary>So many masts and spans are one mesh.</summary>
        const int Together = 10;
        /// <summary>So many new meshes are put together in one look (some 40 thousand points each), but while the scene is just loaded: the seconds of it.</summary>
        const int AtOnce = 2;
        const float LoadS = 10;

        /// <summary>The end station of a line at a base or a field: how far it stands from the centre, where, the way the line goes — degrees
        /// from the north to the east.</summary>
        internal struct End
        {
            public int Line;
            public double M, E, N, Heading;
        }

        sealed class Mast
        {
            public double Lat, Lon, Alt, AheadLat, AheadLon;
            public bool Felt;
            /// <summary>The look it was felt in.</summary>
            public int Look;
        }

        /// <summary>Ten spans of a row, from the one of the number <see cref="Together"/> · n on, each from the mast of its number to the next one
        /// (0 and the last — the stations), and the masts these come to.</summary>
        sealed class Piece
        {
            /// <summary>The masts; the wires are a child of it.</summary>
            public GameObject Go;
            public MeshRenderer Renderer, WireRenderer;
            public Mesh Mesh, Wires;
            public double Lat, Lon, Alt, NorthLat, NorthLon;
            /// <summary>The heights the mesh was made by; NaN — nothing stands there.</summary>
            public double[] Heights;
            public bool Lit;
            public int Masts;
        }

        sealed class Row
        {
            public LineArc Arc;
            /// <summary>The stations, m along the arc.</summary>
            public double From, To;
            /// <summary>The places it joins; null — a stock site.</summary>
            public BaseSite A, B;
            public int Masts;
            public readonly Dictionary<int, Mast> Of = new Dictionary<int, Mast>();
            public readonly Dictionary<int, Piece> Pieces = new Dictionary<int, Piece>();
        }

        readonly SiteBuildings _buildings;
        readonly SiteFields _fields;
        /// <summary>The pipes of the base; null — none are laid yet.</summary>
        readonly Func<BaseSite, CampNet> _pipes;
        readonly Dictionary<int, Row> _rows = new Dictionary<int, Row>();
        /// <summary>The ends asked in this look.</summary>
        readonly Dictionary<BaseSite, List<End>> _ends = new Dictionary<BaseSite, List<End>>();
        CelestialBody _body;
        int _look, _builds, _left;

        internal SiteLines(SiteBuildings buildings, SiteFields fields, Func<BaseSite, CampNet> pipes)
        {
            _pipes = pipes;
            _buildings = buildings;
            _fields = fields;
        }

        internal void Clear()
        {
            foreach (var r in _rows.Values) TakeAway(r);
            _rows.Clear();
            _ends.Clear();
        }

        static void TakeAway(Row r)
        {
            foreach (var p in r.Pieces.Values) TakeAway(p);
            r.Pieces.Clear();
        }

        static void TakeAway(Piece p)
        {
            if (p.Go != null) UnityEngine.Object.Destroy(p.Go);
            if (p.Mesh != null) UnityEngine.Object.Destroy(p.Mesh);
            if (p.Wires != null) UnityEngine.Object.Destroy(p.Wires);
        }

        /// <summary>Every frame: the floating origin, the body's turn.</summary>
        internal void Place()
        {
            foreach (var r in _rows.Values)
                foreach (var p in r.Pieces.Values) Place(p);
        }

        void Place(Piece p) => SitePlanes.Place(p.Go, _body, p.Lat, p.Lon, p.Alt, p.NorthLat, p.NorthLon);

        // ------------------------------------------------------------------ the ends

        /// <summary>A look begins.</summary>
        internal void See() => _ends.Clear();

        /// <summary>The end stations at the base or the field, one a line.</summary>
        internal List<End> EndsOf(CelestialBody b, BaseSite site)
        {
            if (_ends.TryGetValue(site, out var ends)) return ends;
            _ends[site] = ends = new List<End>();
            var lines = PowerLines.At(b.name, site.Name).OrderBy(l => l.Id).ToList();
            if (lines.Count == 0) return ends;
            var spans = _pipes(site)?.Spans ?? new List<CampNet.Span>();
            var taken = site.IsField ? _fields.Of(site).SelectMany(s => s.Cells).ToList() : BasePlan.BuiltCells(b.name, site.Name, site, b).ToList();
            foreach (var l in lines)
            {
                if (!PowerLines.PointOf(b.name, l.Other(site.Name), out double lat, out double lon)) continue;
                var arc = new LineArc(site.Latitude, site.Longitude, lat, lon, b.Radius);
                if (!arc.Is) continue;
                var (aheadLat, aheadLon) = arc.At(Math.Min(100, arc.LengthM));
                var (e, n) = PlanGrid.Local(site.Latitude, site.Longitude, aheadLat, aheadLon, b.Radius);
                double way = Math.Atan2(e, n), heading = way * 180 / Math.PI, m = MastRules.Station(heading, taken, ends.Select(x => (x.E, x.N)).ToList(), spans);
                ends.Add(new End { Line = l.Id, M = m, E = m * Math.Sin(way), N = m * Math.Cos(way), Heading = heading });
            }
            return ends;
        }

        double Beginning(CelestialBody b, BaseSite site, int line) =>
            site == null ? MastRules.NearestM : EndsOf(b, site).Where(e => e.Line == line).Select(e => e.M).DefaultIfEmpty(MastRules.NearestM).First();

        // ------------------------------------------------------------------ a look

        /// <summary>The lines of the body within <paramref name="reachM"/> of the vessel; <paramref name="stations"/> — the end stations shown;
        /// <paramref name="star"/> — by it the lamps of the masts are lit; null — they are not.</summary>
        internal void Refresh(Vessel v, double reachM, List<SitePlanes.Block> stations, CelestialBody star)
        {
            var b = _body = v.mainBody;
            _look++;
            _left = Time.timeSinceLevelLoad < LoadS ? int.MaxValue : AtOnce;
            var pieces = BasesOptions.BuildingsOn ? _buildings.Line : null;
            var near = new HashSet<int>();
            if (pieces != null)
                foreach (var l in ConstructionScenario.AllLines)
                {
                    if (l.Body != b.name || !PowerLines.PointOf(l.Body, l.A, out double lat1, out double lon1) || !PowerLines.PointOf(l.Body, l.B, out double lat2, out double lon2)) continue;
                    var arc = new LineArc(lat1, lon1, lat2, lon2, b.Radius);
                    if (!arc.Is) continue;
                    double m = arc.Nearest(v.latitude, v.longitude);
                    var (lat, lon) = arc.At(m);
                    if ((b.GetWorldSurfacePosition(lat, lon, b.TerrainAltitude(lat, lon, true)) - v.GetWorldPos3D()).magnitude > reachM) continue;
                    BaseSite s1 = BasePlan.SiteOf(l.Body, l.A), s2 = BasePlan.SiteOf(l.Body, l.B);
                    double from = Beginning(b, s1, l.Id), to = arc.LengthM - Beginning(b, s2, l.Id);
                    // the stations stand all but side by side: nothing goes between them
                    if (to - from < MastRules.NearestM) continue;
                    near.Add(l.Id);
                    if (!_rows.TryGetValue(l.Id, out var row) || row.A != s1 || row.B != s2 || Math.Abs(row.From - from) > 0.01 || Math.Abs(row.To - to) > 0.01)
                    {
                        if (row != null) TakeAway(row);
                        _rows[l.Id] = row = new Row { Arc = arc, From = from, To = to, A = s1, B = s2, Masts = MastRules.Masts(from, to) };
                    }
                    Show(row, m, pieces, stations.FirstOrDefault(x => x.Id == l.Id && x.Site == s1), stations.FirstOrDefault(x => x.Id == l.Id && x.Site == s2), star);
                }
            foreach (int id in _rows.Keys.Where(i => !near.Contains(i)).ToList())
            {
                TakeAway(_rows[id]);
                _rows.Remove(id);
            }
        }

        /// <summary>The pieces of the row round its point <paramref name="m"/>, on the ground as it is drawn; <paramref name="first"/>,
        /// <paramref name="last"/> — its stations; null — not shown.</summary>
        void Show(Row r, double m, SiteBuildings.LinePieces pieces, SitePlanes.Block first, SitePlanes.Block last, CelestialBody star)
        {
            // a piece is seen while its middle is within reach: at most as many as fit in the two ways
            double step = (r.To - r.From) / (r.Masts + 1), half = Together * step / 2;
            int Of(double at) => (int)Math.Floor((at - r.From) / step / Together);
            int most = r.Masts / Together, low = Math.Min(most, Math.Max(0, Of(m - AlongM + half))), high = Math.Min(most, Math.Max(low, Of(m + AlongM - half)));
            foreach (int gone in r.Pieces.Keys.Where(k => k < low || k > high).ToList())
            {
                TakeAway(r.Pieces[gone]);
                r.Pieces.Remove(gone);
            }
            for (int k = low; k <= high; k++)
            {
                if (!r.Pieces.TryGetValue(k, out var p))
                {
                    if (_left-- <= 0) continue;
                    r.Pieces[k] = p = Make(r, k);
                }
                var heights = new double[Together + 1];
                for (int i = 0; i <= Together; i++)
                {
                    int at = k * Together + i;
                    if (at == 0 || at == r.Masts + 1)
                    {
                        var station = at == 0 ? first : last;
                        heights[i] = station?.Building == null || station.Sunk ? double.NaN : station.Top;
                    }
                    else heights[i] = at > r.Masts ? double.NaN : Height(r, at);
                }
                if (p.Heights == null || Enumerable.Range(0, Together + 1).Any(i => Off(heights[i], p.Heights[i])))
                {
                    p.Heights = heights;
                    Build(r, k, p, pieces, first, last);
                }
                p.Lit = star != null && BuildingRules.Lit(p.Lit, SitePlanes.HeightOf(star, _body, p.Lat, p.Lon, p.Alt));
                p.Renderer.sharedMaterial = p.WireRenderer.sharedMaterial = p.Lit ? pieces.Lit : pieces.Dark;
            }
        }

        static bool Off(double now, double was) => double.IsNaN(now) != double.IsNaN(was) || Math.Abs(now - was) > SitePlanes.OffM;

        /// <summary>The ground under the mast of the number, felt once a look; NaN — it is not shown: in the sea, by a stock site.</summary>
        double Height(Row r, int i)
        {
            double at = MastRules.Mast(i, r.Masts, r.From, r.To);
            if (r.A == null && at < StockM || r.B == null && r.Arc.LengthM - at < StockM) return double.NaN;
            if (!r.Of.TryGetValue(i, out var mast))
            {
                r.Of[i] = mast = new Mast();
                (mast.Lat, mast.Lon) = r.Arc.At(at);
                (mast.AheadLat, mast.AheadLon) = r.Arc.At(at + 1);
                mast.Alt = _body.TerrainAltitude(mast.Lat, mast.Lon, true);
            }
            if (mast.Look != _look)
            {
                mast.Look = _look;
                var place = _body.GetWorldSurfacePosition(mast.Lat, mast.Lon, mast.Alt);
                float ground = SitePlanes.GroundAt(place, (Vector3)(place - _body.position).normalized, out _);
                if (!float.IsNaN(ground) && (!mast.Felt || Math.Abs(ground) > SitePlanes.OffM))
                {
                    mast.Felt = true;
                    mast.Alt += ground;
                }
            }
            return _body.ocean && mast.Alt < 0 ? double.NaN : mast.Alt;
        }

        Piece Make(Row r, int k)
        {
            var p = new Piece { Go = new GameObject("HomesteadLine " + k), Mesh = new Mesh { name = "HomesteadLine" }, Wires = new Mesh { name = "HomesteadWires" } };
            p.Go.AddComponent<MeshFilter>().sharedMesh = p.Mesh;
            p.Renderer = p.Go.AddComponent<MeshRenderer>();
            var wires = new GameObject("Wires");
            wires.transform.SetParent(p.Go.transform, false);
            wires.AddComponent<MeshFilter>().sharedMesh = p.Wires;
            p.WireRenderer = wires.AddComponent<MeshRenderer>();
            p.WireRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            (p.Lat, p.Lon) = r.Arc.At(MastRules.Mast(Math.Min(k * Together + Together / 2, r.Masts + 1), r.Masts, r.From, r.To));
            p.Alt = _body.TerrainAltitude(p.Lat, p.Lon, true);
            (p.NorthLat, p.NorthLon) = PlanGrid.At(p.Lat, p.Lon, 0, 1, _body.Radius);
            return p;
        }

        /// <summary>The meshes of the piece: its masts, the wires from each place to the next where something stands at both.</summary>
        void Build(Row r, int k, Piece p, SiteBuildings.LinePieces pieces, SitePlanes.Block first, SitePlanes.Block last)
        {
            Place(p);
            var origin = _body.GetWorldSurfacePosition(p.Lat, p.Lon, p.Alt);
            var back = Quaternion.Inverse(p.Go.transform.rotation);
            Vector3 upright = back * (Vector3)(origin - _body.position).normalized;
            List<CombineInstance> masts = new List<CombineInstance>(), spans = new List<CombineInstance>();
            p.Masts = 0;
            // where the wires are fixed, the frame of the piece
            var fixedAt = new Vector3?[Together + 1];
            for (int i = 0; i <= Together; i++)
            {
                int at = k * Together + i;
                if (double.IsNaN(p.Heights[i])) continue;
                if (at == 0 || at == r.Masts + 1)
                {
                    var station = at == 0 ? first : last;
                    SitePlanes.Place(station);
                    var wires = station.Go.transform.TransformPoint(new Vector3(0, (float)station.Look.WireY, (float)station.Look.WireZ));
                    fixedAt[i] = back * (Vector3)((Vector3d)wires - origin);
                    continue;
                }
                var mast = r.Of[at];
                var world = _body.GetWorldSurfacePosition(mast.Lat, mast.Lon, mast.Alt);
                Vector3 place = back * (Vector3)(world - origin), up = back * (Vector3)(world - _body.position).normalized;
                fixedAt[i] = place + up * (float)pieces.MastLook.WireY;
                if (i == 0) continue;   // it stands in the piece before
                Vector3 ahead = back * (Vector3)(_body.GetWorldSurfacePosition(mast.AheadLat, mast.AheadLon, mast.Alt) - world);
                var turn = Quaternion.LookRotation(Vector3.ProjectOnPlane(-ahead, up), up);
                masts.Add(new CombineInstance { mesh = pieces.Mast.Mesh, transform = Matrix4x4.TRS(place, turn, Vector3.one) * pieces.Mast.Own });
                p.Masts++;
            }
            for (int i = 0; i < Together; i++)
                if (fixedAt[i] is Vector3 a && fixedAt[i + 1] is Vector3 z)
                {
                    var stretch = new Vector3(1, 1, (z - a).magnitude / (float)pieces.WireM);
                    spans.Add(new CombineInstance { mesh = pieces.Wire.Mesh, transform = Matrix4x4.TRS(a, Quaternion.LookRotation(z - a, upright), stretch) * pieces.Wire.Own });
                }
            foreach (var (mesh, parts) in new[] { (p.Mesh, masts), (p.Wires, spans) })
            {
                mesh.Clear();
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                if (parts.Count > 0) mesh.CombineMeshes(parts.ToArray(), true, true);
            }
            _builds++;
        }

        /// <summary>Test (MCP).</summary>
        internal IEnumerable<string> McpState()
        {
            foreach (var kv in _rows)
            {
                var r = kv.Value;
                var masts = r.Of.Values.ToList();
                yield return $"line {kv.Key} from {r.A?.Name ?? "a stock site"} to {r.B?.Name ?? "a stock site"}, {r.Arc.LengthM:0} m: stations at {r.From:0.#} and {r.Arc.LengthM - r.To:0.#} m from the centres, " +
                             $"{r.Masts} masts every {(r.To - r.From) / (r.Masts + 1):0.#} m; shown {r.Pieces.Values.Sum(p => p.Masts)} in {r.Pieces.Count} pieces " +
                             $"({string.Join(",", r.Pieces.Keys.OrderBy(k => k).Select(k => k.ToString()).ToArray())}), {masts.Count(m => m.Felt)} of {masts.Count} on the drawn ground, " +
                             $"{(r.Pieces.Values.Any(p => p.Lit) ? "lit" : "dark")}; put together {_builds} times";
            }
        }
    }
}
