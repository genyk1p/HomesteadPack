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
    /// A base seen on the ground (todo/base-look-tz.md, todo/base-look-2-tz.md): in flight, round the bases near the active vessel, a concrete
    /// block of the slab's size (4 × 8 m, the long side turned by the plan) for every slab of the plans — one being cast (its work begun)
    /// darker, still wet —, and on it the building of the module that stands there, when its recipe has a model
    /// (<see cref="SiteBuildings"/>), its door to the depot, its windows lit in the dark. A module without a slab (a camp, a drill, a solar
    /// station) — the same over the bare ground, on the legs of <see cref="SiteFrames"/>, which joins such buildings by pipes too; the cells
    /// of its field — a piece of panels or radiators each. The depot — as such a building too, the landing pads and the floodlights — by
    /// <see cref="SiteAround"/>. The solar stations of the fields away from the bases — as the buildings without a slab, in the cells of
    /// <see cref="SiteFields"/>. The power lines — <see cref="SiteLines"/>, their end stations as such buildings too; the roads and the
    /// ropeways — <see cref="Roads.SiteWays"/>. The block's top is level at the highest of the slab's 25 points and its slab's
    /// least thickness above it (Р90), it reaches down to the lowest — of the ground as it is drawn: the game draws it by a net of tens of
    /// metres, up to 2 m off its own formula (CelestialBody.TerrainAltitude, the concrete is counted by it), so the points are felt by rays
    /// (<see cref="Feel"/>), the formula is only the first guess. Only a look: no collider, nothing in the save. Nothing under the
    /// sea: neither a base whose centre is there, nor such a cell of a base at a shore. Looked over once a second; placed every frame (the
    /// floating origin, the body's turn).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class SitePlanes : MonoBehaviour
    {
        const float Every = 1f;
        /// <summary>The blocks are shown while the active vessel is within this of a base's circle, m.</summary>
        const double ReachM = 3000;
        /// <summary>The block reaches this far below the lowest point of its ground, m (no gap at its foot).</summary>
        const double FootM = 0.1;
        /// <summary>The rays to the ground start this far over the block's top and reach as far under it, m; a block is shaped anew when the
        /// ground is this far from it, m; so many blocks, and so many pieces of fields, are felt in one look (the ground changes as the vessel
        /// comes near).</summary>
        const float RayM = 100;
        internal const float OffM = 0.02f;
        const int FeltAtOnce = 10, FieldsFeltAtOnce = 30;
        /// <summary>So many cells of the modules' fields are shown (a tokamak alone holds 471; 500 of them cost 0.3 ms a frame) —
        /// BuildingRules.FieldsShown —, so many new ones are made in one look (500 at once — a tenth of a second), but while the scene is just
        /// loaded: the seconds of it.</summary>
        const int MostFields = 500, FieldsAtOnce = 40;
        const float LoadS = 10;
        /// <summary>The ground under a piece of a field is felt over this square, m.</summary>
        const double FieldFootM = 9;
        /// <summary>The deck of the end station of a power line, m.</summary>
        const double StationAcrossM = 4.7, StationAlongM = 3.9;
        /// <summary>The end of the names of the models' parts that turn after the star, their −z to it.</summary>
        const string TurnEnd = "_turn";
        /// <summary>The layer of the ground («Local Scenery»); buildings of other mods are there too.</summary>
        const int GroundLayer = 15;
        /// <summary>The picture of the concrete is this wide, m.</summary>
        internal const float TileM = 4;
        /// <summary>After a failure the blocks are taken away and tried again this much later, s (real time).</summary>
        const float Retry = 30f;

        /// <summary>Over the picture; without one — over white.</summary>
        static readonly Color Wet = new Color(0.55f, 0.53f, 0.5f), Set = Color.white, Plain = new Color(0.62f, 0.62f, 0.6f);

        internal enum BlockKind
        {
            /// <summary>A slab of concrete, with a building on it or bare.</summary>
            Slab,
            /// <summary>A building over the bare ground.</summary>
            Open,
            /// <summary>A piece of a module's field.</summary>
            Field,
            /// <summary>The depot of the base, over the bare ground.</summary>
            Depot,
            /// <summary>The station at an end of a power line, over the bare ground.</summary>
            Station,
        }

        /// <summary>A cell that is shown — a slab and what stands on it, a building without one, a piece of a field: <see cref="Go"/> — the
        /// middle of its floor, its z along the long side.</summary>
        internal sealed class Block
        {
            public BlockKind Kind;
            public BaseSite Site;
            /// <summary>The number of the cell on the plan (a piece of a field — of its module's); 0 — a slab being cast, the depot. In a
            /// field — the number of the station at its node, of an end of a power line — the number of the line.</summary>
            public int Id;
            public GridCell Cell;
            /// <summary>Its middle from the depot, m; the long side from the north to the east, degrees; half of the foot, m; the floor over the
            /// highest point of the ground under it, m.</summary>
            public double East, North, Angle, HalfX, HalfZ, OverM;
            public GameObject Go, Building;
            /// <summary>What turns after the star in the building.</summary>
            public List<Transform> Turning = new List<Transform>();
            /// <summary>The concrete; null — none.</summary>
            public MeshRenderer Slab;
            public Mesh Mesh;
            public CelestialBody Body;
            public BuildingLook Look;
            /// <summary>Its middle, the top's altitude; a point a metre along its long side.</summary>
            public double Lat, Lon, Top, NorthLat, NorthLon;
            /// <summary>From the top to the foot, m.</summary>
            public double ThickM;
            /// <summary>The ground drawn under it was felt; else its formula.</summary>
            public bool Felt;
            public bool Casting, Turned, Lit;
            public string Model;
            /// <summary>The highest point of the ground under it is below the sea: not seen. At a shore the ground is drawn metres off the formula
            /// the cell was asked by (BasePlan.Wet); it may come out of the water as the vessel comes near.</summary>
            public bool Sunk => Body.ocean && Top - OverM < 0;
        }

        struct Wanted
        {
            public BlockKind Kind;
            public BaseSite Site;
            public int Id;
            public GridCell Cell;
            public bool Casting, Turned;
            public double Angle, OverM;
            public BuildingLook Look;
            /// <summary>Its middle, m east and north of the centre; null — the cell's.</summary>
            public (double E, double N)? At;

            public (double E, double N) Middle => At ?? PlanGrid.Middle(Cell);
            public string Model => Kind == BlockKind.Field ? Look?.Field : Look?.Model;
        }

        readonly Dictionary<string, Block> _blocks = new Dictionary<string, Block>(StringComparer.Ordinal);
        /// <summary>Keys not shown this flight: the ground did not read, or the cell is under the sea.</summary>
        readonly HashSet<string> _unread = new HashSet<string>(StringComparer.Ordinal), _wet = new HashSet<string>(StringComparer.Ordinal);
        readonly SiteBuildings _buildings = new SiteBuildings();
        /// <summary>What stands under and between the buildings without a slab, by the base.</summary>
        readonly Dictionary<BaseSite, SiteFrames> _frames = new Dictionary<BaseSite, SiteFrames>();
        /// <summary>The landing pads, the floodlights, the place of the depot.</summary>
        SiteAround _around;
        /// <summary>The cells of the stations in the fields.</summary>
        readonly SiteFields _stations = new SiteFields();
        SiteLines _lines;
        /// <summary>The roads and the ropeways.</summary>
        Roads.SiteWays _ways;
        Material _casting, _set;
        float _next;
        int _feelFrom, _feelFieldsFrom;
        static readonly RaycastHit[] Hits = new RaycastHit[8];
        /// <summary>How long the last look took and the longest one of the flight (McpState).</summary>
        double _lookMs, _longestMs;
        /// <summary>The last failure said in KSP.log (the same one is not said again every retry).</summary>
        string _said;

        void Awake()
        {
            _around = new SiteAround(_buildings);
            CampNet Pipes(BaseSite s) => _frames.TryGetValue(s, out var f) ? f.Net : null;
            _lines = new SiteLines(_buildings, _stations, Pipes);
            _ways = new Roads.SiteWays(_buildings, _around, _lines, _stations, Pipes,
                (site, cell) => _blocks.Values.FirstOrDefault(x => x.Site == site && x.Cell.Equals(cell) && (x.Kind == BlockKind.Slab || x.Kind == BlockKind.Open)));
        }

        void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            var took = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Refresh();
            }
            catch (Exception e)
            {
                Failed("looked over", e);
            }
            _lookMs = took.Elapsed.TotalMilliseconds;
            _longestMs = Math.Max(_longestMs, _lookMs);
        }

        void LateUpdate()
        {
            try
            {
                foreach (var b in _blocks.Values)
                    Place(b);
                foreach (var f in _frames.Values)
                    f.Place();
                _around.Place();
                _lines.Place();
                _ways.Place();
            }
            catch (Exception e)
            {
                Failed("placed", e);
            }
        }

        /// <summary>A failure: the blocks taken away (none left drifting with the floating origin), tried again in <see cref="Retry"/> s;
        /// KSP.log says it once until it changes.</summary>
        void Failed(string what, Exception e)
        {
            Clear();
            _next = Time.unscaledTime + Retry;
            // the whole of it: every null reference has the same words
            if (_said == e.ToString()) return;
            _said = e.ToString();
            Debug.LogError($"[Homestead] plan: the slabs in flight not {what} — not shown, tried again in {Retry:0} s: {e}");
        }

        void OnDestroy()
        {
            Clear();
            _buildings.Destroy();
            if (_casting != null) Destroy(_casting);
            if (_set != null) Destroy(_set);
        }

        void Clear()
        {
            foreach (var b in _blocks.Values) TakeAway(b);
            _blocks.Clear();
            foreach (var f in _frames.Values) f.Destroy();
            _frames.Clear();
            _around.Clear();
            _lines.Clear();
            _ways.Clear();
        }

        /// <summary>The block and its building (its child) go; the mesh is the block's own.</summary>
        static void TakeAway(Block b)
        {
            if (b.Go != null) Destroy(b.Go);
            if (b.Mesh != null) Destroy(b.Mesh);
        }

        /// <summary>What to show now — the plans' cast slabs and the begun slab works of the bases near the active vessel, the modules on them
        /// and without them, the fields of these; made, changed or taken away to match.</summary>
        void Refresh()
        {
            var v = FlightGlobals.ActiveVessel;
            var n = BasePlan.Numbers;
            if (v == null || v.mainBody == null || n == null || !ConstructionScenario.IsLoaded)
            {
                Clear();
                return;
            }
            var b = v.mainBody;
            var want = new Dictionary<string, Wanted>(StringComparer.Ordinal);
            var near = new Dictionary<string, BaseSite>(StringComparer.Ordinal);
            BaseSite Near(string body, string biome)
            {
                string node = body + ":" + biome;
                if (near.TryGetValue(node, out var s)) return s;
                s = body == b.name ? BasePlan.SiteOf(body, biome) : null;
                if (s != null)
                {
                    double ground = b.TerrainAltitude(s.Latitude, s.Longitude, true);
                    if (b.ocean && ground < 0 || (b.GetWorldSurfacePosition(s.Latitude, s.Longitude, ground) - v.GetWorldPos3D()).magnitude > s.Radius + ReachM) s = null;
                }
                near[node] = s;
                return s;
            }
            void Want(Wanted w)
            {
                string key = Key(b.name, w);
                if (_unread.Contains(key) || _wet.Contains(key)) return;
                if (!_blocks.ContainsKey(key) && BasePlan.Wet(b, w.Site, w.Cell)) _wet.Add(key);
                else want[key] = w;
            }
            bool buildings = BasesOptions.BuildingsOn;
            var records = new Dictionary<string, Dictionary<int, Valve.Core.ModuleRecord>>(StringComparer.Ordinal);
            var fields = new List<(Wanted Cell, double Far)>();
            void Panels(BaseSite site, int id, IEnumerable<GridCell> cells, double angle, bool turned, BuildingLook look)
            {
                var (ve, vn) = PlanGrid.Local(site.Latitude, site.Longitude, v.latitude, v.longitude, b.Radius);
                foreach (var f in cells)
                {
                    var (fe, fn) = PlanGrid.Middle(f);
                    fields.Add((new Wanted
                    {
                        Kind = BlockKind.Field, Site = site, Id = id, Cell = f, Angle = angle, Turned = turned, Look = look, OverM = BuildingRules.OwnFloorM,
                    }, (fe - ve) * (fe - ve) + (fn - vn) * (fn - vn)));
                }
            }
            _around.See();
            _lines.See();
            _ways.See();
            var slabs = new Dictionary<BaseSite, List<GridCell>>();
            var panels = new Dictionary<BaseSite, HashSet<GridCell>>();
            foreach (var c in ConstructionScenario.AllCells)
            {
                if (!c.HasCell || !c.HasSlab && !(buildings && c.HasModule)) continue;
                var site = Near(c.Body, c.Biome);
                if (site == null) continue;
                BuildingLook look = null;
                if (buildings && c.HasModule)
                {
                    if (!records.TryGetValue(c.Node, out var of)) records[c.Node] = of = SiteBuildings.RecordsOf(c.Body, c.Biome);
                    look = SiteBuildings.LookOf(c, of);
                }
                if (c.HasSlab)
                {
                    if (!slabs.TryGetValue(site, out var s)) slabs[site] = s = new List<GridCell>();
                    s.Add(c.Cell);
                }
                else if (look == null) continue;
                // the line of pipes goes along the plan's grid: a building without a slab stands along it too
                double angle = c.HasSlab ? c.Angle : 0;
                var (me, mn) = PlanGrid.Middle(c.Cell);
                bool turned = look?.ToEquator == true ? BuildingRules.TurnedToEquator(angle, site.Latitude) : BuildingRules.Turned(angle, me, mn);
                // the ropes of a ropeway come out of the yard's front: it looks along them — on a slab, one way or the other along it
                if (look?.HasRope == true && _ways.FrontOf(b, site, c.Cell) is double front)
                    if (c.HasSlab) turned = Math.Cos((angle - front) * Math.PI / 180) > 0;
                    else (angle, turned) = (front + 180, false);
                Want(new Wanted
                {
                    Kind = c.HasSlab ? BlockKind.Slab : BlockKind.Open, Site = site, Id = c.Id, Cell = c.Cell, Angle = angle, Turned = turned, Look = look,
                    OverM = c.HasSlab ? n.MinM : look.Own ? BuildingRules.OwnFloorM : BuildingRules.FrameFloorM,
                });
                if (look?.Field == null || c.Field.Count == 0) continue;
                if (!panels.TryGetValue(site, out var held)) panels[site] = held = new HashSet<GridCell>();
                held.UnionWith(c.Field);
                Panels(site, c.Id, c.Field, BuildingRules.FieldAngle(angle), turned, look);
            }
            if (buildings && SiteBuildings.Depot is BuildingLook depot)
                foreach (var s in BasesScenario.Catalog.Bases)
                {
                    if (s.Body != b.name || !PowerLines.Founded(s.Body, s.Name)) continue;
                    var site = Near(s.Body, s.Name);
                    if (site == null || !(_around.DepotPlot(b, site) is GridCell plot)) continue;
                    Want(new Wanted { Kind = BlockKind.Depot, Site = site, Cell = plot, Turned = AroundRules.DepotTurned(plot), Look = depot, OverM = BuildingRules.OwnFloorM });
                }
            if (buildings)
                foreach (var s in BasesScenario.Catalog.Fields)
                {
                    var site = s.Body == b.name ? Near(s.Body, s.Name) : null;
                    if (site == null) continue;
                    var under = _around.Under(b, site);
                    bool south = SiteFields.South(site);
                    foreach (var (station, cells) in _stations.Of(site))
                    {
                        var look = SiteBuildings.LookOfRecipe(station.Key);
                        if (look == null) continue;
                        if (!under.Contains(cells[0]))
                            Want(new Wanted
                            {
                                Kind = BlockKind.Open, Site = site, Id = station.Id, Cell = cells[0], Turned = south, Look = look,
                                OverM = look.Own ? BuildingRules.OwnFloorM : BuildingRules.FrameFloorM,
                            });
                        if (look.Field != null) Panels(site, station.Id, cells.Skip(1).Where(c => !under.Contains(c)), 0, south, look);
                    }
                }
            if (buildings && SiteBuildings.LineEnd is BuildingLook end)
                foreach (string name in ConstructionScenario.AllLines.Where(l => l.Body == b.name).SelectMany(l => new[] { l.A, l.B }).Distinct())
                {
                    var site = Near(b.name, name);
                    if (site == null) continue;
                    foreach (var e in _lines.EndsOf(b, site))
                    {
                        // its front, −z, to the line
                        var w = new Wanted
                        {
                            Kind = BlockKind.Station, Site = site, Id = e.Line, Cell = PlanGrid.CellAt(e.E, e.N), At = (e.E, e.N), Angle = e.Heading + 180, Look = end,
                            OverM = BuildingRules.OwnFloorM,
                        };
                        // not under a vessel that stands there; once so — until it is gone
                        if (!_around.Stands(b, site, e.E, e.N, StationAcrossM / 2 + AroundRules.PartM, !_blocks.ContainsKey(Key(b.name, w)))) Want(w);
                    }
                }
            foreach (var f in BuildingRules.FieldsShown(fields, f => (f.Cell.Site.Name, f.Cell.Id), f => f.Far, MostFields)) Want(f.Cell);
            foreach (var j in ConstructionScenario.AllJobs)
            {
                if (!j.IsSlab || !j.HasCell || !j.Started) continue;
                var site = Near(j.Body, j.Biome);
                if (site != null) Want(new Wanted { Kind = BlockKind.Slab, Site = site, Cell = j.Cell, Casting = true, Angle = j.Angle, OverM = n.MinM });
            }
            foreach (var key in _blocks.Keys.Where(k => !want.TryGetValue(k, out var w) || w.OverM != _blocks[k].OverM || Math.Abs(w.Angle - _blocks[k].Angle) > 0.05).ToList())
            {
                TakeAway(_blocks[key]);
                _blocks.Remove(key);
            }
            var star = StarOf(b);
            int fieldsLeft = Time.timeSinceLevelLoad < LoadS ? int.MaxValue : FieldsAtOnce;
            foreach (var kv in want)
            {
                if (!_blocks.TryGetValue(kv.Key, out var block))
                {
                    if (kv.Value.Kind == BlockKind.Field && fieldsLeft-- <= 0) continue;
                    block = Make(b, n, kv.Value);
                    if (block == null)
                    {
                        _unread.Add(kv.Key);
                        Debug.LogError($"[Homestead] plan: the ground under the cell {kv.Key} did not read — not shown in flight");
                        continue;
                    }
                    _blocks[kv.Key] = block;
                    Feel(block, n);
                }
                if (block.Go.activeSelf == block.Sunk) block.Go.SetActive(!block.Sunk);
                block.Id = kv.Value.Id;
                block.Site = kv.Value.Site;
                if (block.Casting != kv.Value.Casting) Colour(block, kv.Value.Casting);
                if (block.Model != kv.Value.Model || block.Turned != kv.Value.Turned) Build(block, kv.Value);
                if (block.Building == null || star == null) continue;
                Turn(block, star);
                bool lit = BuildingRules.Lit(block.Lit, HeightOf(star, block));
                if (lit == block.Lit) continue;
                block.Lit = lit;
                _buildings.Light(block.Building, block.Model, lit);
            }
            var all = _blocks.Values.ToList();
            FeelNext(all.Where(x => x.Kind != BlockKind.Field).ToList(), FeltAtOnce, ref _feelFrom, n);
            FeelNext(all.Where(x => x.Kind == BlockKind.Field).ToList(), FieldsFeltAtOnce, ref _feelFieldsFrom, n);
            Frames(b, all, slabs, star);
            // no people in a field: no floodlights
            var built = all.Where(x => x.Building != null && !x.Sunk && !x.Site.IsField && (x.Kind == BlockKind.Slab || x.Kind == BlockKind.Open)).GroupBy(x => x.Site)
                .ToDictionary(g => g.Key, g => (new HashSet<GridCell>(g.Select(x => x.Cell)), panels.TryGetValue(g.Key, out var held) ? held : new HashSet<GridCell>(),
                    _frames.TryGetValue(g.Key, out var f) ? f.Net : null));
            _around.Refresh(v, ReachM, built, star);
            _lines.Refresh(v, ReachM, all.Where(x => x.Kind == BlockKind.Station).ToList(), star);
            _ways.Refresh(v, ReachM, star);
        }

        /// <summary>The ground under the next <paramref name="count"/> of the blocks, round and round.</summary>
        void FeelNext(List<Block> blocks, int count, ref int from, SlabNumbers n)
        {
            for (int i = 0; i < Math.Min(count, blocks.Count); i++) Feel(blocks[(from + i) % blocks.Count], n);
            from = blocks.Count == 0 ? 0 : (from + count) % blocks.Count;
        }

        /// <summary>The frames, the legs and the pipes of every base with a building that needs them.</summary>
        void Frames(CelestialBody b, List<Block> all, Dictionary<BaseSite, List<GridCell>> slabs, CelestialBody star)
        {
            // on a slab only a building with legs of its own has any
            var camps = all.Where(x => x.Building != null && !x.Sunk && x.Kind != BlockKind.Field && (x.Kind != BlockKind.Slab || x.Look.Own))
                .GroupBy(x => x.Site).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Id).ToList());
            foreach (var site in _frames.Keys.Where(s => !camps.ContainsKey(s)).ToList())
            {
                _frames[site].Destroy();
                _frames.Remove(site);
            }
            foreach (var kv in camps)
            {
                if (!_frames.TryGetValue(kv.Key, out var f)) _frames[kv.Key] = f = new SiteFrames(b, kv.Key, _buildings);
                f.Refresh(kv.Value, slabs.TryGetValue(kv.Key, out var s) ? s : new List<GridCell>(), star == null ? double.NaN : HeightOf(star, kv.Value[0]));
            }
        }

        /// <summary>The parts of the building that follow the star turned to it round the vertical; under the horizon they stay.</summary>
        static void Turn(Block block, CelestialBody star)
        {
            if (block.Turning.Count == 0 || !(HeightOf(star, block) > 0)) return;
            Place(block);
            var up = block.Go.transform.up;
            var to = Vector3.ProjectOnPlane((star.position - block.Go.transform.position).normalized, up);
            if (to.sqrMagnitude < 1e-6f) return;
            foreach (var t in block.Turning) t.rotation = Quaternion.LookRotation(-to, up);
        }

        /// <summary>The ground drawn under the block, by rays at the 25 points of its foot; it is off the block's — the block is shaped anew. One
        /// of them finds no ground (far away the game has none to hit) — the block stays as it is.</summary>
        void Feel(Block block, SlabNumbers n)
        {
            Place(block);
            var t = block.Go.transform;
            float hi = float.NegativeInfinity, lo = float.PositiveInfinity;
            foreach (var (across, along) in SlabRules.Points(2 * block.HalfX, 2 * block.HalfZ, 0))
            {
                float ground = GroundAt(t.position + t.right * (float)across + t.forward * (float)along, t.up, out _);
                if (float.IsNaN(ground)) return;
                hi = Mathf.Max(hi, ground);
                lo = Mathf.Min(lo, ground);
            }
            block.Felt = true;
            double up = hi + block.OverM, thick = hi + block.OverM - lo + FootM;
            if (Math.Abs(up) < OffM && (block.Slab == null || Math.Abs(thick - block.ThickM) < OffM)) return;
            block.Top += up;
            if (block.Slab != null) Shape(block, n, thick);
            Place(block);
        }

        /// <summary>The ground as it is drawn over or under a point, m up from it; NaN — none within the ray (far from the vessel the game has
        /// none to hit).</summary>
        internal static float GroundAt(Vector3 at, Vector3 up, out Vector3 normal)
        {
            normal = up;
            float ground = float.NaN;
            int hits = Physics.RaycastNonAlloc(at + up * RayM, -up, Hits, 2 * RayM, 1 << GroundLayer);
            for (int i = 0; i < hits; i++)
            {
                float h = RayM - Hits[i].distance;
                if (h <= ground || Hits[i].collider.GetComponentInParent<PQ>() == null) continue;
                ground = h;
                normal = Hits[i].normal;
            }
            return ground;
        }

        /// <summary>The block's mesh of the thickness, its top where the block stands.</summary>
        static void Shape(Block block, SlabNumbers n, double thick)
        {
            if (block.Mesh != null) Destroy(block.Mesh);
            block.ThickM = thick;
            block.Mesh = SlabMesh((float)n.FootShortM, (float)thick, (float)n.FootLongM);
            block.Go.GetComponent<MeshFilter>().sharedMesh = block.Mesh;
        }

        static string Key(string body, Wanted w) =>
            $"{body}|{w.Site.Name}|{w.Site.Latitude:R}|{w.Site.Longitude:R}|{w.Cell}{(w.Kind == BlockKind.Slab ? "" : " " + w.Kind.ToString().ToLowerInvariant())}{(w.At == null ? "" : $" {w.Id} {w.Middle.E:0.0},{w.Middle.N:0.0}")}";

        internal static CelestialBody StarOf(CelestialBody b)
        {
            var star = Discovery.Discoveries.TheSky.StarOf(b.name);
            return star == null ? null : FlightGlobals.Bodies.FirstOrDefault(x => x != null && x.name == star.Name);
        }

        /// <summary>The star over the horizon at the block, degrees (a level one: the hills round it are not asked).</summary>
        static double HeightOf(CelestialBody star, Block block) => HeightOf(star, block.Body, block.Lat, block.Lon, block.Top);

        internal static double HeightOf(CelestialBody star, CelestialBody body, double lat, double lon, double alt)
        {
            var at = body.GetWorldSurfacePosition(lat, lon, alt);
            double sin = Vector3d.Dot((at - body.position).normalized, (star.position - at).normalized);
            return Math.Asin(Math.Max(-1, Math.Min(1, sin))) * 180 / Math.PI;
        }

        /// <summary>The block of a base's cell: the ground at the 25 points of its foot — its top level at the highest and so much above it, a
        /// slab's foot at the lowest; its long side turned by the angle from the north to the east; null — the ground did not read.</summary>
        Block Make(CelestialBody b, SlabNumbers n, Wanted w)
        {
            var site = w.Site;
            var (footX, footZ) = w.Kind == BlockKind.Field ? (FieldFootM, FieldFootM) : w.Kind == BlockKind.Depot ? (AroundRules.DepotAcrossM, AroundRules.DepotAlongM)
                : w.Kind == BlockKind.Station ? (StationAcrossM, StationAlongM) : (n.FootShortM, n.FootLongM);
            double halfX = footX / 2, halfZ = footZ / 2;
            var (me, mn) = w.Middle;
            double hi = double.NegativeInfinity, lo = double.PositiveInfinity;
            foreach (var (e, no) in SlabRules.Points(2 * halfX, 2 * halfZ, w.Angle))
            {
                var (la, lo2) = PlanGrid.At(site.Latitude, site.Longitude, me + e, mn + no, b.Radius);
                double h = b.TerrainAltitude(la, lo2, true);
                if (double.IsNaN(h) || double.IsInfinity(h)) return null;
                hi = Math.Max(hi, h);
                lo = Math.Min(lo, h);
            }
            double top = hi + w.OverM;
            var (lat, lon) = PlanGrid.At(site.Latitude, site.Longitude, me, mn, b.Radius);
            double turn = w.Angle * Math.PI / 180;
            var (nlat, nlon) = PlanGrid.At(site.Latitude, site.Longitude, me + Math.Sin(turn), mn + Math.Cos(turn), b.Radius);
            var go = new GameObject($"Homestead{w.Kind} {w.Cell}");
            var block = new Block
            {
                Kind = w.Kind, Site = site, Id = w.Id, Cell = w.Cell, East = me, North = mn, Angle = w.Angle, HalfX = halfX, HalfZ = halfZ, OverM = w.OverM,
                Go = go, Body = b, Lat = lat, Lon = lon, Top = top, NorthLat = nlat, NorthLon = nlon, Turned = w.Turned,
            };
            if (w.Kind == BlockKind.Slab)
            {
                go.AddComponent<MeshFilter>();
                block.Slab = go.AddComponent<MeshRenderer>();
                Shape(block, n, top - lo + FootM);
                Colour(block, w.Casting);
            }
            Place(block);
            return block;
        }

        /// <summary>The building asked for on the block instead of the one there; no model — none.</summary>
        void Build(Block block, Wanted w)
        {
            if (block.Building != null) Destroy(block.Building);
            block.Look = w.Look;
            block.Model = w.Model;
            block.Turned = w.Turned;
            block.Lit = false;
            block.Building = w.Model == null ? null : _buildings.Make(w.Model, block.Go.transform, w.Turned);
            block.Turning = block.Building == null ? new List<Transform>()
                : block.Building.GetComponentsInChildren<Transform>(true).Where(t => t.name.EndsWith(TurnEnd, StringComparison.Ordinal)).ToList();
        }

        void Colour(Block block, bool casting)
        {
            block.Casting = casting;
            if (_casting == null) _casting = Concrete(Wet);
            if (_set == null) _set = Concrete(Set);
            block.Slab.sharedMaterial = casting ? _casting : _set;
        }

        internal static void Place(Block block) => Place(block.Go, block.Body, block.Lat, block.Lon, block.Top, block.NorthLat, block.NorthLon);

        /// <summary>Put at a place of the body upright, its z to the point <paramref name="northLat"/>, <paramref name="northLon"/>.</summary>
        internal static void Place(GameObject go, CelestialBody body, double lat, double lon, double alt, double northLat, double northLon)
        {
            if (go == null || body == null) return;
            var at = body.GetWorldSurfacePosition(lat, lon, alt);
            var north = body.GetWorldSurfacePosition(northLat, northLon, alt) - at;
            var up = (at - body.position).normalized;
            go.transform.position = at;
            go.transform.rotation = Quaternion.LookRotation(Vector3d.Exclude(up, north).normalized, up);
        }

        /// <summary>A block with its top's middle at the origin, the picture of the concrete on it in metres: every slab has its own thickness,
        /// a stretched cube would stretch it at the sides. No underside.</summary>
        static Mesh SlabMesh(float x, float height, float z)
        {
            float hx = x / 2, hz = z / 2;
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            void Face(Vector3 origin, Vector3 right, Vector3 up)
            {
                int i = vertices.Count;
                var normal = Vector3.Cross(up, right).normalized;
                foreach (var p in new[] { Vector3.zero, right, right + up, up })
                {
                    vertices.Add(origin + p);
                    normals.Add(normal);
                }
                foreach (var t in new[] { new Vector2(0, 0), new Vector2(right.magnitude, 0), new Vector2(right.magnitude, up.magnitude), new Vector2(0, up.magnitude) })
                    uv.Add(t / TileM);
                triangles.AddRange(new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
            }
            Vector3 X = new Vector3(x, 0, 0), Y = new Vector3(0, height, 0), Z = new Vector3(0, 0, z);
            Face(new Vector3(-hx, 0, -hz), X, Z);
            Face(new Vector3(-hx, -height, -hz), X, Y);
            Face(new Vector3(hx, -height, hz), -X, Y);
            Face(new Vector3(hx, -height, -hz), Z, Y);
            Face(new Vector3(-hx, -height, hz), -Z, Y);
            var mesh = new Mesh { name = "HomesteadSlab" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static Material Concrete(Color c)
        {
            var picture = SiteBuildings.SlabTexture;
            Shader shader = null;
            foreach (var name in new[] { "KSP/Specular", "KSP/Diffuse", "Legacy Shaders/Diffuse", "Diffuse", "KSP/Unlit" })
            {
                shader = Shader.Find(name);
                if (shader != null) break;
            }
            if (shader == null) throw new InvalidOperationException("no shader for the slabs (KSP/Specular, KSP/Diffuse, Diffuse, KSP/Unlit)");
            var m = new Material(shader) { color = picture != null ? c : c * Plain };
            if (picture != null) m.mainTexture = picture;
            // the gloss is the picture's alpha, a little of it
            if (m.HasProperty("_SpecColor")) m.SetColor("_SpecColor", new Color(0.25f, 0.25f, 0.25f, 1));
            if (m.HasProperty("_Shininess")) m.SetFloat("_Shininess", 0.15f);
            return m;
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP): the cells shown now — key, what it is, where, how thick, the building, its turn and light; the camps.</summary>
        public static string McpState()
        {
            var me = FindObjectOfType<SitePlanes>();
            if (me == null) return "no SitePlanes (not in flight?)";
            var lines = new List<string>
            {
                $"{me._blocks.Values.Count(b => b.Kind == BlockKind.Slab)} slabs, {me._blocks.Values.Count(b => b.Kind == BlockKind.Open)} places without one, " +
                $"{me._blocks.Values.Count(b => b.Kind == BlockKind.Field)} cells of fields, {me._blocks.Values.Count(b => b.Building != null && b.Kind != BlockKind.Field && b.Kind != BlockKind.Depot && b.Kind != BlockKind.Station)} buildings " +
                $"({me._blocks.Values.Count(b => b.Building != null && b.Kind == BlockKind.Open && b.Site.IsField)} of them in fields), {me._blocks.Values.Count(b => b.Kind == BlockKind.Station)} ends of lines, " +
                $"{me._blocks.Values.Count(b => b.Kind == BlockKind.Depot && b.Building != null)} depots, " +
                $"unread {me._unread.Count}, under the sea {me._wet.Count} by the formula, {me._blocks.Values.Count(b => b.Sunk)} as it is drawn, " +
                $"buildings on {BasesOptions.BuildingsOn}, last failure {me._said?.Split('\n')[0] ?? "none"}; a look takes {me._lookMs:0.0} ms, the longest {me._longestMs:0}",
            };
            lines.AddRange(me._frames.Values.Select(f => f.McpState()));
            lines.AddRange(me._around.McpState());
            lines.AddRange(me._lines.McpState());
            lines.AddRange(me._ways.McpState());
            foreach (var kv in me._blocks)
            {
                var b = kv.Value;
                var star = StarOf(b.Body);
                string slab = b.Slab == null ? "" : $"{(b.Casting ? "being cast" : "cast")}, thick {b.ThickM:0.##}, shader {b.Slab.sharedMaterial?.shader?.name}, picture {b.Slab.sharedMaterial?.mainTexture?.name ?? "none"}; ";
                lines.Add($"{kv.Key}: at {b.Lat:0.######}, {b.Lon:0.######} top {b.Top:0.##} {(b.Felt ? "on the drawn ground" : "by the formula")}; {slab}" +
                          $"building {(b.Building == null ? "none" : b.Model + (b.Turned ? " turned" : "") + (b.Lit ? ", lit" : ", dark") + ", heading of the door " + $"{Heading(b, b.Building.transform):0.#}")}" +
                          $"{string.Concat(b.Turning.Select(x => $", {x.name} to {Heading(b, x):0.#}").ToArray())}, " +
                          $"{star?.name} at {(star == null ? double.NaN : HeightOf(star, b)):0.#}°");
            }
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>Test (MCP): the masts of a whole ropeway (its piece; one end of it seen now).</summary>
        public static string McpRopes(int piece) => FindObjectOfType<SitePlanes>()?._ways.McpWhole(piece) ?? "no SitePlanes (not in flight?)";

        /// <summary>Where the −z of a part of the block looks (a door, panels), degrees from the north to the east.</summary>
        static double Heading(Block b, Transform of)
        {
            var at = b.Body.GetWorldSurfacePosition(b.Lat, b.Lon, b.Top);
            var up = (at - b.Body.position).normalized;
            var north = Vector3d.Exclude(up, b.Body.GetWorldSurfacePosition(b.Lat + 1e-4, b.Lon, b.Top) - at).normalized;
            Vector3d door = -of.forward;
            return (Math.Atan2(Vector3d.Dot(door, Vector3d.Cross(up, north).normalized), Vector3d.Dot(door, north)) * 180 / Math.PI + 360) % 360;
        }
    }
}
