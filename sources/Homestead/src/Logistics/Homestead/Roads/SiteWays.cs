using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Roads.Core;
using UnityEngine;

namespace Homestead.Roads
{
    /// <summary>
    /// The roads and the ropeways between the bases seen in flight (todo/look-roads-tz.md, ДО-7): the pieces of RoadsScenario near the active vessel — each by a
    /// <see cref="SiteRoad"/> or a <see cref="SiteRopeway"/> —, where they end at their bases (<see cref="EndsOf"/>), and the recharging posts. Of a piece being built only
    /// what stands is seen, from its first base on. Only a look: no collider, nothing in the save. Lives with <see cref="SitePlanes"/>, looked over once a second.
    /// </summary>
    internal sealed class SiteWays
    {
        /// <summary>The corners of a road are rounded over this, m; a ropeway goes straight where that is no farther than the second from its turns, m.</summary>
        const double RoundM = 250, StraightM = 300;
        /// <summary>The circle of what stands at the end of a road and of a ropeway, half the width of the way, m; the nearest it stands to the depot — out of its square.</summary>
        const double GateM = 6, StationM = 7.2, RoadM = 3, RopeM = 2.5, SquareM = 21;
        /// <summary>The circle of a landing pad without its ramps, m.</summary>
        const double PadM = 14;
        /// <summary>A turn of the way nearer to its base than this is not looked at, m.</summary>
        const double NearM = 300;
        /// <summary>Between two bases nearer to each other than this there is no room for a way to be seen, m.</summary>
        const double LeastM = 150;
        /// <summary>The ropes of a yard on a slab, that turns only half round, may leave it this much aside, degrees.</summary>
        const double AsideDeg = 40;
        /// <summary>A post stands at (±, ±) this from the middle of the depot's square, m; is out of sight under a vessel nearer than this; its light is on nearer than this to the
        /// vessel, m.</summary>
        const double PostM = 7.5, PostUnderM = 2.5, PostShinesM = 1000;
        /// <summary>What goes over the ways is asked so often, s.</summary>
        const float FlowsEvery = 10;

        /// <summary>The end of a way at a base: metres east and north of the centre, which way the way goes on — the front of its yard looks there —, degrees from the north to
        /// the east.</summary>
        internal struct End
        {
            public int Piece;
            public WayKind Kind;
            public double E, N, Heading;
            /// <summary>The cell of the yard whose front the ropes come out of; null — a gate, a station.</summary>
            public GridCell? Yard;
        }

        sealed class Post
        {
            public GameObject Go, Model;
            public CelestialBody Body;
            public double Lat, Lon, Alt, BackLat, BackLon;
            public (double E, double N) At;
            public List<Light> Lamps;
            public bool Lit, Under;
        }

        readonly SiteBuildings _buildings;
        readonly SiteAround _around;
        readonly SiteLines _lines;
        readonly SiteFields _fields;
        readonly Func<BaseSite, CampNet> _pipes;
        /// <summary>The block of a cell of a base as it is shown; null — it is not.</summary>
        readonly Func<BaseSite, GridCell, SitePlanes.Block> _block;
        readonly Dictionary<int, WayLook> _ways = new Dictionary<int, WayLook>();
        /// <summary>The ways of the pieces on the ground and what they were made of: the points of the map, the two ends.</summary>
        readonly Dictionary<int, (List<double[]> Path, End? A, End? Z, WayLine Line)> _of = new Dictionary<int, (List<double[]>, End?, End?, WayLine)>();
        readonly Dictionary<BaseSite, List<End>> _ends = new Dictionary<BaseSite, List<End>>();
        readonly Dictionary<BaseSite, Post> _posts = new Dictionary<BaseSite, Post>();
        RoadNet _net;
        string _netBody;
        float _netAt = float.NegativeInfinity;

        internal SiteWays(SiteBuildings buildings, SiteAround around, SiteLines lines, SiteFields fields, Func<BaseSite, CampNet> pipes, Func<BaseSite, GridCell, SitePlanes.Block> block) =>
            (_buildings, _around, _lines, _fields, _pipes, _block) = (buildings, around, lines, fields, pipes, block);

        internal void Clear()
        {
            foreach (var w in _ways.Values) w.Destroy();
            _ways.Clear();
            foreach (var p in _posts.Values) UnityEngine.Object.Destroy(p.Go);
            _posts.Clear();
            _of.Clear();
            _ends.Clear();
            _net = null;
            _netAt = float.NegativeInfinity;
        }

        /// <summary>Every frame: the floating origin, the body's turn, what goes along the ways.</summary>
        internal void Place()
        {
            try
            {
                foreach (var w in _ways.Values) w.Place();
                foreach (var p in _posts.Values) Place(p);
            }
            catch (Exception e)
            {
                Failed("placed", e);
            }
        }

        // ------------------------------------------------------------------ failures: the buildings of the bases do not go for a way

        /// <summary>After a failure the ways (or the one that failed) are not looked at so long, s (real time).</summary>
        const float Retry = 30;
        float _asleep;
        /// <summary>The pieces that failed: until when they are not looked at.</summary>
        readonly Dictionary<int, float> _bad = new Dictionary<int, float>();
        /// <summary>The failures said in KSP.log.</summary>
        static readonly HashSet<string> Said = new HashSet<string>(StringComparer.Ordinal);

        void Failed(string what, Exception e)
        {
            Clear();
            _asleep = Time.unscaledTime + Retry;
            if (Said.Add(e.ToString())) Debug.LogError($"[Homestead] roads: the ways in flight not {what} — not shown, tried again in {Retry:0} s: {e}");
        }

        bool Bad(RoadPiece p) => _bad.TryGetValue(p.Id, out float until) && Time.unscaledTime < until;

        void Failed(RoadPiece p, Exception e)
        {
            _bad[p.Id] = Time.unscaledTime + Retry;
            if (_ways.TryGetValue(p.Id, out var way))
            {
                way.Destroy();
                _ways.Remove(p.Id);
            }
            if (Said.Add(p.Id + e.ToString())) Debug.LogError($"[Homestead] roads: piece {p.Id} {p.Body}: {p.A} – {p.B} is not shown in flight, tried again in {Retry:0} s: {e}");
        }

        static void Place(Post p) => SitePlanes.Place(p.Go, p.Body, p.Lat, p.Lon, p.Alt, p.BackLat, p.BackLon);

        // ------------------------------------------------------------------ the ends

        /// <summary>A look begins.</summary>
        internal void See() => _ends.Clear();

        /// <summary>The points of the piece's way as the map has it; null — its ends are one place or not known.</summary>
        static List<double[]> PointsOf(CelestialBody b, RoadPiece p)
        {
            var points = p.Path;
            // its way did not read: straight, as on the map
            if (points.Count < 2 && PowerLines.PointOf(p.Body, p.A, out double lat1, out double lon1) && PowerLines.PointOf(p.Body, p.B, out double lat2, out double lon2))
                points = new List<double[]> { new[] { lat1, lon1 }, new[] { lat2, lon2 } };
            return points.Count >= 2 && Far(b, points[0], points[points.Count - 1]) > LeastM ? points : null;
        }

        /// <summary>What of the way stands, 0–1: of a ready one all, whatever its work does — it adds a lane.</summary>
        static double Stands(RoadPiece p) => p.Ready ? 1 : Math.Min(1, RoadBuilds.ShareOf(p));

        static double Far(CelestialBody b, double[] p, double[] q) => BaseGeometry.SurfaceDistance(p[0], p[1], q[0], q[1], b.Radius);

        /// <summary>The ends of the ways at the base, one a piece; the ones of the lines of power stand there already.</summary>
        internal List<End> EndsOf(CelestialBody b, BaseSite site)
        {
            if (_ends.TryGetValue(site, out var ends)) return ends;
            _ends[site] = ends = new List<End>();
            var pieces = RoadsScenario.Pieces.Where(p => p.Body == b.name && p.Touches(site.Name)).OrderBy(p => p.Id).ToList();
            if (pieces.Count == 0) return ends;
            var spans = _pipes(site)?.Spans ?? new List<CampNet.Span>();
            var taken = site.IsField ? _fields.Of(site).SelectMany(s => s.Cells).ToList() : BasePlan.BuiltCells(b.name, site.Name, site, b).ToList();
            var others = _lines.EndsOf(b, site).Select(e => new WayOut { E = e.E, N = e.N, R = MastRules.StationM, Heading = e.Heading, HalfM = MastRules.WiresM })
                .Concat(SiteAround.PadsRound(b, site).Select(p => new WayOut { E = p.E, N = p.N, R = PadM + p.Reach, Heading = double.NaN })).ToList();
            var yards = YardsOf(b, site);
            foreach (var p in pieces)
            {
                if (Bad(p)) continue;
                try
                {
                    if (EndOf(b, site, p, taken, others, spans, yards) is End end) ends.Add(end);
                }
                catch (Exception e)
                {
                    Failed(p, e);
                }
            }
            return ends;
        }

        /// <summary>The end of the piece at the base; null — the piece has no way. What stands there now joins the <paramref name="others"/>, a yard taken leaves the
        /// <paramref name="yards"/>.</summary>
        static End? EndOf(CelestialBody b, BaseSite site, RoadPiece p, List<GridCell> taken, List<WayOut> others, List<CampNet.Span> spans, List<(GridCell Cell, bool Slab, double Angle)> yards)
        {
            var points = PointsOf(b, p);
            if (points == null) return null;
            bool first = p.A == site.Name, rope = p.Kind == WayKind.Line;
            // the first turn of the way that is not at the base itself
            var next = (first ? points : points.AsEnumerable().Reverse()).Skip(1).First(q => q == points[0] || q == points[points.Count - 1] || Far(b, q, new[] { site.Latitude, site.Longitude }) > NearM);
            if (!(WayLine.Toward(site.Latitude, site.Longitude, next, b.Radius) is (double East, double North) to)) return null;
            double Way((double E, double N) from) => Math.Atan2(to.East - from.E, to.North - from.N) * 180 / Math.PI;
            var end = new End { Piece = p.Id, Kind = p.Kind, Heading = Way((0, 0)) };
            // a way being built has not come to its second base: the yard there still looks to the depot
            if (rope && (first || Stands(p) >= 1))
                foreach (var yard in yards.OrderByDescending(y => Along(PlanGrid.Middle(y.Cell), end.Heading)))
                {
                    var at = PlanGrid.Middle(yard.Cell);
                    double way = Way(at), front = way;
                    if (yard.Slab)
                    {
                        front = FrontOf(yard.Angle, way);
                        if (Math.Abs(MastRules.Turn(front - way)) > AsideDeg) continue;
                    }
                    if (!MastRules.Open(at, way, taken.Where(c => !c.Equals(yard.Cell)).Concat(Square), others, RopeM)) continue;
                    double a = front * Math.PI / 180, z = -SiteBuildings.Yard.RopeZ;
                    (end.E, end.N, end.Heading, end.Yard) = (at.East + z * Math.Sin(a), at.North + z * Math.Cos(a), front, yard.Cell);
                    yards.Remove(yard);
                    others.Add(new WayOut { E = at.East, N = at.North, R = z, Heading = way, HalfM = RopeM });
                    break;
                }
            if (end.Yard == null)
            {
                double r = rope ? StationM : GateM, half = rope ? RopeM : RoadM;
                (end.E, end.N) = MastRules.End(end.Heading, first ? 1 : -1, taken, others, spans, r, half, SquareM + r);
                others.Add(new WayOut { E = end.E, N = end.N, R = r, Heading = end.Heading, HalfM = half });
            }
            return end;
        }

        /// <summary>The cells of the depot's square: ships stand there, the depot, the lamps — no rope goes over it out of a yard behind it.</summary>
        static readonly GridCell[] Square = Enumerable.Range(-PlanGrid.DepotZoneCells, 2 * PlanGrid.DepotZoneCells + 1)
            .SelectMany(x => Enumerable.Range(-PlanGrid.DepotZoneCells, 2 * PlanGrid.DepotZoneCells + 1).Select(y => new GridCell(x, y))).ToArray();

        static double Along((double E, double N) p, double heading) => p.E * Math.Sin(heading * Math.PI / 180) + p.N * Math.Cos(heading * Math.PI / 180);

        /// <summary>Where the front of a building on a slab looks when it is turned to <paramref name="way"/>: one way or the other along the slab.</summary>
        static double FrontOf(double slab, double way) => Math.Cos((slab - way) * Math.PI / 180) > 0 ? slab : slab + 180;

        /// <summary>The yards of the base a rope may come out of.</summary>
        static List<(GridCell Cell, bool Slab, double Angle)> YardsOf(CelestialBody b, BaseSite site)
        {
            var list = new List<(GridCell, bool, double)>();
            if (!BasesOptions.BuildingsOn || SiteBuildings.Yard == null) return list;
            Dictionary<int, Valve.Core.ModuleRecord> records = null;
            foreach (var c in ConstructionScenario.AllCells)
                if (c.HasCell && c.HasModule && c.Body == b.name && c.Biome == site.Name)
                {
                    if (records == null) records = SiteBuildings.RecordsOf(c.Body, c.Biome);
                    if (SiteBuildings.LookOf(c, records)?.HasRope == true) list.Add((c.Cell, c.HasSlab, c.Angle));
                }
            return list;
        }

        /// <summary>Where the front of the yard in this cell looks for the ropes that come out of it, degrees from the north to the east; null — none do: as all the
        /// buildings, to the depot.</summary>
        internal double? FrontOf(CelestialBody b, BaseSite site, GridCell cell)
        {
            if (Time.unscaledTime < _asleep) return null;
            try
            {
                return EndsOf(b, site).Where(e => e.Yard?.Equals(cell) == true).Select(e => (double?)e.Heading).FirstOrDefault();
            }
            catch (Exception e)
            {
                Failed("looked over", e);
                return null;
            }
        }

        // ------------------------------------------------------------------ a look

        /// <summary>The ways of the body within <paramref name="reachM"/> of the vessel; <paramref name="star"/> — by it the lamps are lit; null — they are not.</summary>
        internal void Refresh(Vessel v, double reachM, CelestialBody star)
        {
            if (Time.unscaledTime < _asleep) return;
            try
            {
                Look(v, reachM, star);
            }
            catch (Exception e)
            {
                Failed("looked over", e);
            }
        }

        void Look(Vessel v, double reachM, CelestialBody star)
        {
            var b = v.mainBody;
            var near = new HashSet<int>();
            if (BasesOptions.BuildingsOn && RoadsScenario.IsLoaded)
                foreach (var p in RoadsScenario.Pieces)
                {
                    if (p.Body != b.name || Bad(p)) continue;
                    try
                    {
                        if (Look(v, b, p, reachM, star)) near.Add(p.Id);
                    }
                    catch (Exception e)
                    {
                        Failed(p, e);
                    }
                }
            foreach (int id in _ways.Keys.Where(i => !near.Contains(i)).ToList())
            {
                _ways[id].Destroy();
                _ways.Remove(id);
            }
            foreach (int id in _of.Keys.Where(i => RoadsScenario.Piece(i) == null).ToList()) _of.Remove(id);
            Posts(v, b, reachM, star);
        }

        /// <summary>The piece as it is seen now; false — it is not: too far from the vessel, no way.</summary>
        bool Look(Vessel v, CelestialBody b, RoadPiece p, double reachM, CelestialBody star)
        {
            var (line, a, z) = LineOf(b, p);
            if (line == null) return false;
            double m = line.Nearest(v.latitude, v.longitude);
            var (lat, lon) = line.At(m);
            if ((b.GetWorldSurfacePosition(lat, lon, b.TerrainAltitude(lat, lon, true)) - v.GetWorldPos3D()).magnitude > reachM) return false;
            if (!_ways.TryGetValue(p.Id, out var look) || look.Line != line)
            {
                look?.Destroy();
                Func<SitePlanes.Block> Yard(string name, End? end) => end?.Yard is GridCell c ? () => BasePlan.SiteOf(b.name, name) is BaseSite s ? _block(s, c) : null : (Func<SitePlanes.Block>)null;
                // at a stock site of Kerbin (it has no base, only a point) nothing is shown near
                double from = a == null ? SiteLines.StockM : 0, to = line.LengthM - (z == null ? SiteLines.StockM : 0);
                _ways[p.Id] = look = p.Kind == WayKind.Road ? new SiteRoad(b, p, line, from, to, _buildings, _around)
                    : (WayLook)new SiteRopeway(b, p, line, from, to, Yard(p.A, a), Yard(p.B, z), _buildings, _around);
            }
            var net = NetOf(b.name);
            var piece = net?.Piece(p.Id);
            look.Refresh(new WaySight
            {
                At = m, Star = star, Ready = p.Ready, Built = Stands(p) * line.LengthM, CapKg = piece == null ? 0 : RoadSites.Rules.CapOf(p.Kind, p.Km, p.Lanes) * 1000,
                ForthKg = piece == null ? 0 : net.SideKg(piece, true), BackKg = piece == null ? 0 : net.SideKg(piece, false),
            });
            return true;
        }

        /// <summary>The way of the piece on the ground, from its end at the one base to its end at the other as they are now; null — none.</summary>
        (WayLine Line, End? A, End? Z) LineOf(CelestialBody b, RoadPiece p)
        {
            End? a = EndAt(b, p, p.A), z = EndAt(b, p, p.B);
            bool Same(End? x, End? y) => x.HasValue == y.HasValue && (!x.HasValue || Math.Abs(x.Value.E - y.Value.E) + Math.Abs(x.Value.N - y.Value.N) < 0.01 && x.Value.Yard.Equals(y.Value.Yard));
            if (_of.TryGetValue(p.Id, out var of) && ReferenceEquals(of.Path, p.Path) && Same(of.A, a) && Same(of.Z, z)) return (of.Line, a, z);
            var points = PointsOf(b, p);
            WayLine line = null;
            if (points != null)
            {
                double[] from = Place(b, p.A, a) ?? points[0], to = Place(b, p.B, z) ?? points[points.Count - 1];
                var between = points.Skip(1).Take(points.Count - 2).Where(q => Far(b, q, points[0]) > NearM && Far(b, q, points[points.Count - 1]) > NearM);
                points = new[] { from }.Concat(between).Concat(new[] { to }).ToList();
                line = p.Kind == WayKind.Road ? new WayLine(points, b.Radius, RoundM) : new WayLine(WayLine.Straight(points, b.Radius, StraightM), b.Radius, 0);
            }
            _of[p.Id] = (p.Path, a, z, line);
            return (line, a, z);
        }

        End? EndAt(CelestialBody b, RoadPiece p, string name) =>
            BasePlan.SiteOf(b.name, name) is BaseSite s ? EndsOf(b, s).Where(e => e.Piece == p.Id).Select(e => (End?)e).FirstOrDefault() : null;

        static double[] Place(CelestialBody b, string name, End? end)
        {
            if (!(end is End e) || !(BasePlan.SiteOf(b.name, name) is BaseSite s)) return null;
            var (lat, lon) = PlanGrid.At(s.Latitude, s.Longitude, e.E, e.N, b.Radius);
            return new[] { lat, lon };
        }

        /// <summary>What goes over the ways of the body.</summary>
        RoadNet NetOf(string body)
        {
            if (_netBody == body && Time.unscaledTime - _netAt < FlowsEvery) return _net;
            (_netBody, _netAt) = (body, Time.unscaledTime);
            return _net = RoadSites.Rules == null ? null : RoadNets.Of(body);
        }

        // ------------------------------------------------------------------ the recharging posts

        void Posts(Vessel v, CelestialBody b, double reachM, CelestialBody star)
        {
            var look = BasesOptions.BuildingsOn ? SiteBuildings.OfWay("ROAD/POST") : null;
            var want = new HashSet<BaseSite>();
            if (look != null)
                foreach (var p in RoadsScenario.Posts)
                {
                    var site = p.Body == b.name ? BasePlan.SiteOf(p.Body, p.Biome) : null;
                    if (site == null || (b.GetWorldSurfacePosition(site.Latitude, site.Longitude, b.TerrainAltitude(site.Latitude, site.Longitude, true)) - v.GetWorldPos3D()).magnitude > site.Radius + reachM) continue;
                    var corner = CornerOf(b, site);
                    if (_posts.TryGetValue(site, out var post) && post.At != corner)
                    {
                        UnityEngine.Object.Destroy(post.Go);
                        _posts.Remove(site);
                    }
                    if (!_posts.ContainsKey(site) && !(Make(b, site, corner, look) is Post made && Add(site, made))) continue;
                    want.Add(site);
                    Look(_posts[site], look, v, star);
                }
            foreach (var site in _posts.Keys.Where(s => !want.Contains(s)).ToList())
            {
                UnityEngine.Object.Destroy(_posts[site].Go);
                _posts.Remove(site);
            }
        }

        bool Add(BaseSite site, Post p)
        {
            _posts[site] = p;
            return true;
        }

        /// <summary>The corner of the depot's yard nearest to where the first way goes out, off the landing pads.</summary>
        (double E, double N) CornerOf(CelestialBody b, BaseSite site)
        {
            double heading = EndsOf(b, site).Select(e => e.Heading).DefaultIfEmpty(45).First();
            var pads = SiteAround.PadsRound(b, site);
            var corners = new[] { (E: PostM, N: PostM), (E: PostM, N: -PostM), (E: -PostM, N: PostM), (E: -PostM, N: -PostM) }.OrderByDescending(c => Along(c, heading)).ToList();
            return corners.Where(c => pads.All(p => Math.Max(Math.Abs(p.E - c.E), Math.Abs(p.N - c.N)) > AroundRules.PadHalfM + p.Reach + 1)).DefaultIfEmpty(corners[0]).First();
        }

        Post Make(CelestialBody b, BaseSite site, (double E, double N) at, BuildingLook look)
        {
            var go = new GameObject("HomesteadPost " + site.Name);
            var p = new Post { Go = go, Model = _buildings.Make(look.Model, go.transform, false), Body = b, At = at };
            if (p.Model == null)
            {
                UnityEngine.Object.Destroy(go);
                return null;
            }
            (p.Lat, p.Lon) = PlanGrid.At(site.Latitude, site.Longitude, at.E, at.N, b.Radius);
            // its front, −z, to the middle of the yard
            (p.BackLat, p.BackLon) = PlanGrid.At(site.Latitude, site.Longitude, at.E * 1.1, at.N * 1.1, b.Radius);
            p.Alt = b.TerrainAltitude(p.Lat, p.Lon, true);
            p.Lamps = p.Model.GetComponentsInChildren<Light>(true).Where(l => l.name == look.Light).ToList();
            return p;
        }

        void Look(Post p, BuildingLook look, Vessel v, CelestialBody star)
        {
            Place(p);
            var t = p.Go.transform;
            float ground = SitePlanes.GroundAt(t.position, t.up, out _);
            if (!float.IsNaN(ground) && Math.Abs(ground) > SitePlanes.OffM)
            {
                p.Alt += ground;
                Place(p);
            }
            p.Under = _around.Stands((Vector3d)t.position, (Vector3d)t.up, PostUnderM, p.Under);
            if (p.Go.activeSelf == p.Under) p.Go.SetActive(!p.Under);
            bool lit = star != null && BuildingRules.Lit(p.Lit, SitePlanes.HeightOf(star, p.Body, p.Lat, p.Lon, p.Alt));
            if (lit != p.Lit) _buildings.Light(p.Model, look.Model, p.Lit = lit);
            bool shines = lit && (v.GetWorldPos3D() - (Vector3d)t.position).magnitude < PostShinesM;
            foreach (var l in p.Lamps)
                if (l.enabled != shines) l.enabled = shines;
        }

        // ------------------------------------------------------------------ tests (MCP)

        internal IEnumerable<string> McpState()
        {
            foreach (var w in _ways.Values)
                yield return $"{RoadRules.IdOf(w.Piece.Kind)} {w.Piece.Id} {w.Piece.A} – {w.Piece.B}, {w.Line.LengthM:0} m, built {Stands(w.Piece):0.##}: {w.McpState()}";
            foreach (var kv in _posts)
                yield return $"post of {kv.Key.Name} at {kv.Value.At.E:0.#},{kv.Value.At.N:0.#} alt {kv.Value.Alt:0.##}, {(kv.Value.Under ? "not seen, " : "")}{(kv.Value.Lit ? "lit" : "dark")}{(kv.Value.Lamps.Any(l => l.enabled) ? ", shines" : "")}";
        }

        internal string McpWhole(int piece) => _ways.TryGetValue(piece, out var w) ? (w as SiteRopeway)?.McpWhole() ?? "a road" : "not seen now";
    }
}
