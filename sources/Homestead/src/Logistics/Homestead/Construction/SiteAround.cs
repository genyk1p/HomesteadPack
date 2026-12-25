using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction.Core;
using Homestead.Passengers;
using Homestead.Passengers.Core;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// What is seen round the buildings of the bases in flight (todo/look-around-tz.md): the landing pads that are not hard (yet) — laid on the
    /// ground as a cloth, for a vessel stands on the ground itself there; the hard ones — <see cref="SitePads"/> —, the floodlight towers, the four nearest to the vessel with real light in the dark; and where
    /// there is room for the depot, which <see cref="SitePlanes"/> shows as a building (<see cref="DepotPlot"/>). The rules of the places —
    /// <see cref="AroundRules"/>. Only a look: no collider, nothing in the save. Lives with <see cref="SitePlanes"/>.
    /// </summary>
    internal sealed class SiteAround
    {
        /// <summary>A vessel slower than this stands, m/s; a tower with a part of a standing vessel within the second is not shown, m.</summary>
        const double StillMs = 0.5, UnderM = 3;

        sealed class Laid
        {
            public Pad Pad;
            public CelestialBody Body;
            public GameObject Go, Building;
            public double Alt, NorthLat, NorthLon;
            /// <summary>The ground at the points of the net, m over the plane of <see cref="Go"/>.</summary>
            public double[] Net;
            public bool Felt, Lit;
            public int Shaped;
            /// <summary>The meshes of this pad, their points as in the model and the way from them to the frame of <see cref="Go"/>.</summary>
            public List<(Mesh Mesh, Vector3[] Own, Matrix4x4 ToPad)> Meshes = new List<(Mesh, Vector3[], Matrix4x4)>();

            public bool Sunk => Body.ocean && Alt + Net[Net.Length / 2] < 0;
        }

        sealed class Tower
        {
            public (double E, double N, double Heading) Place;
            public CelestialBody Body;
            public GameObject Go, Building;
            public double Lat, Lon, Alt, BackLat, BackLon;
            public List<Light> Lamps;
            public bool Felt, Lit, Shines;
            /// <summary>A vessel stands over it.</summary>
            public bool Under;

            public bool Seen => !Under && !(Body.ocean && Alt < 0);
        }

        /// <summary>The towers of a base and what they were placed by.</summary>
        sealed class Towers
        {
            public HashSet<GridCell> Cells, Fields;
            public List<(double E, double N, double Reach)> Pads;
            public CampNet Net;
            public List<Tower> All = new List<Tower>();
        }

        readonly SiteBuildings _buildings;
        readonly Dictionary<string, Laid> _pads = new Dictionary<string, Laid>(StringComparer.Ordinal);
        readonly Dictionary<BaseSite, Towers> _towers = new Dictionary<BaseSite, Towers>();
        readonly Dictionary<BaseSite, GridCell> _depots = new Dictionary<BaseSite, GridCell>();
        /// <summary>The cells of the fields a vessel stands in.</summary>
        readonly Dictionary<BaseSite, HashSet<GridCell>> _under = new Dictionary<BaseSite, HashSet<GridCell>>();
        /// <summary>The parts of the loaded vessels on the ground at this look; whether the vessel stands.</summary>
        readonly List<(Vector3d At, bool Still)> _parts = new List<(Vector3d, bool)>();
        int _padFrom;

        /// <summary>The landing pads of concrete being built.</summary>
        readonly SitePadWorks _works;

        internal SiteAround(SiteBuildings buildings)
        {
            _buildings = buildings;
            _works = new SitePadWorks(buildings, this);
        }

        /// <summary>The four stakes of a mark of a landing place (rules_pad.txt ПЛ1) or of a pad of concrete that is ordered and not begun, at the corners of its
        /// square, each on the ground.</summary>
        sealed class Stakes
        {
            /// <summary>The mark (PadMark) or the work (JobRecord).</summary>
            public object Of;
            public CelestialBody Body;
            public bool Lit;
            /// <summary><see cref="Model"/> — the mod's model in each, null — a plain post.</summary>
            public GameObject[] Go = new GameObject[4], Model = new GameObject[4];
            public double[] Lat = new double[4], Lon = new double[4], Alt = new double[4], NorthLat = new double[4], NorthLon = new double[4];
        }

        readonly Dictionary<string, Stakes> _stakes = new Dictionary<string, Stakes>(StringComparer.Ordinal);
        /// <summary>The post and the head of a plain stake.</summary>
        static Material _post, _head;

        internal void Clear()
        {
            foreach (var p in _pads.Values) TakeAway(p);
            _pads.Clear();
            foreach (var g in _stakes.Values.SelectMany(s => s.Go)) UnityEngine.Object.Destroy(g);
            _stakes.Clear();
            _works.Clear();
            foreach (var t in _towers.Values.SelectMany(t => t.All)) UnityEngine.Object.Destroy(t.Go);
            _towers.Clear();
            _depots.Clear();
            _under.Clear();
        }

        static void TakeAway(Laid p)
        {
            if (p.Go != null) UnityEngine.Object.Destroy(p.Go);
            foreach (var m in p.Meshes)
                if (m.Mesh != null) UnityEngine.Object.Destroy(m.Mesh);
        }

        /// <summary>Every frame: the floating origin, the body's turn.</summary>
        internal void Place()
        {
            foreach (var p in _pads.Values) Place(p);
            foreach (var s in _stakes.Values)
                for (int i = 0; i < 4; i++) SitePlanes.Place(s.Go[i], s.Body, s.Lat[i], s.Lon[i], s.Alt[i], s.NorthLat[i], s.NorthLon[i]);
            _works.Place();
            foreach (var t in _towers.Values)
                foreach (var one in t.All) Place(one);
        }

        static void Place(Laid p) => SitePlanes.Place(p.Go, p.Body, p.Pad.Latitude, p.Pad.Longitude, p.Alt, p.NorthLat, p.NorthLon);
        static void Place(Tower t) => SitePlanes.Place(t.Go, t.Body, t.Lat, t.Lon, t.Alt, t.BackLat, t.BackLon);

        // ------------------------------------------------------------------ the vessels on the ground

        /// <summary>A look begins: where the parts of the vessels on the ground are.</summary>
        internal void See()
        {
            _parts.Clear();
            foreach (var v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || v.isEVA || v.vesselType == VesselType.Flag || !v.LandedOrSplashed) continue;
                bool still = v.srfSpeed < StillMs;
                foreach (var p in v.parts)
                    if (p != null) _parts.Add((p.transform.position, still));
            }
        }

        /// <summary>The parts near the base or the field, m east and north of its centre.</summary>
        List<(double E, double N, bool Still)> PartsRound(CelestialBody b, BaseSite site)
        {
            var list = new List<(double, double, bool)>();
            if (_parts.Count == 0) return list;
            var at = b.GetWorldSurfacePosition(site.Latitude, site.Longitude, b.TerrainAltitude(site.Latitude, site.Longitude, true));
            var (nlat, nlon) = PlanGrid.At(site.Latitude, site.Longitude, 0, 1, b.Radius);
            var up = (at - b.position).normalized;
            var north = Vector3d.Exclude(up, b.GetWorldSurfacePosition(nlat, nlon, 0) - b.GetWorldSurfacePosition(site.Latitude, site.Longitude, 0)).normalized;
            var east = Vector3d.Cross(up, north);
            foreach (var (part, still) in _parts)
            {
                var d = part - at;
                double e = Vector3d.Dot(d, east), n = Vector3d.Dot(d, north);
                if (e * e + n * n < (site.Radius + 20) * (site.Radius + 20)) list.Add((e, n, still));
            }
            return list;
        }

        /// <summary>A vessel stands within <paramref name="within"/> m of the place of the base or the field; <paramref name="moving"/> — one that
        /// only goes by counts too.</summary>
        internal bool Stands(CelestialBody b, BaseSite site, double east, double north, double within, bool moving) =>
            PartsRound(b, site).Any(p => (p.Still || moving) && (p.E - east) * (p.E - east) + (p.N - north) * (p.N - north) < within * within);

        /// <summary>The same for a place of the scene, <paramref name="up"/> — out of the body there.</summary>
        internal bool Stands(Vector3d at, Vector3d up, double within, bool moving) =>
            _parts.Any(p => (p.Still || moving) && Vector3d.Exclude(up, p.At - at).sqrMagnitude < within * within);

        /// <summary>The cells of a field that are not shown, for a vessel stands there; once so — until it is gone, not only moves.</summary>
        internal HashSet<GridCell> Under(CelestialBody b, BaseSite field)
        {
            _under.TryGetValue(field, out var was);
            var now = new HashSet<GridCell>();
            foreach (var (e, n, still) in PartsRound(b, field))
                foreach (var c in PlanGrid.Covered(e, n, AroundRules.PartM))
                    if (still || was != null && was.Contains(c)) now.Add(c);
            return _under[field] = now;
        }

        // ------------------------------------------------------------------ the depot

        /// <summary>The cell of the base's depot now; null — there is no room for it.</summary>
        internal GridCell? DepotPlot(CelestialBody b, BaseSite site)
        {
            HashSet<GridCell> full = new HashSet<GridCell>(), passed = new HashSet<GridCell>();
            var pads = PadsRound(b, site);
            foreach (var p in AroundRules.DepotPlots)
                if (BasePlan.Wet(b, site, p) || pads.Any(a => AroundRules.PadTakes(p, a))) full.Add(p);
            foreach (var (e, n, still) in PartsRound(b, site))
                foreach (var p in AroundRules.DepotPlots)
                    if (AroundRules.ShipTakes(p, e, n)) (still ? full : passed).Add(p);
            var plot = AroundRules.DepotPlot(_depots.TryGetValue(site, out var now) ? now : (GridCell?)null, full, passed);
            if (plot is GridCell c) _depots[site] = c;
            else _depots.Remove(site);
            return plot;
        }

        /// <summary>The middles of the body's pads on the plan of the base and how far their ramps go from the square, m.</summary>
        internal static List<(double E, double N, double Reach)> PadsRound(CelestialBody b, BaseSite site) =>
            PassengersScenario.AllPads.Where(p => p.Body == b.name).Select(p => (At: PlanGrid.Local(site.Latitude, site.Longitude, p.Latitude, p.Longitude, b.Radius), p.ReachM))
                .Where(p => !double.IsNaN(p.At.East) && Math.Abs(p.At.East) < site.Radius + 100 && Math.Abs(p.At.North) < site.Radius + 100)
                .Select(p => (p.At.East, p.At.North, p.ReachM)).ToList();

        // ------------------------------------------------------------------ a look

        /// <summary>The pads within <paramref name="reachM"/> of the vessel, the towers of the bases <paramref name="built"/> (the cells of
        /// their buildings, of the panels and radiators of these, the pipes of their camps); <paramref name="star"/> — by it the lamps are lit;
        /// null — they are not.</summary>
        internal void Refresh(Vessel v, double reachM, Dictionary<BaseSite, (HashSet<GridCell> Cells, HashSet<GridCell> Fields, CampNet Net)> built, CelestialBody star)
        {
            Pads(v, reachM, star);
            var works = SitePadWorks.Near(v, reachM);
            Marks(v, reachM, works, star);
            _works.Refresh(v.mainBody, works);
            var look = SiteBuildings.Tower;
            foreach (var site in _towers.Keys.Where(s => look == null || !built.ContainsKey(s)).ToList())
            {
                foreach (var t in _towers[site].All) UnityEngine.Object.Destroy(t.Go);
                _towers.Remove(site);
            }
            if (look == null) return;
            foreach (var kv in built) Stand(v.mainBody, kv.Key, kv.Value.Cells, kv.Value.Fields, kv.Value.Net, look);
            foreach (var t in _towers.Values.SelectMany(t => t.All)) Look(t, look, star);
            Shine(v);
        }

        // ------------------------------------------------------------------ the towers

        /// <summary>The towers of the base stand where its buildings ask; the ones that stand there already stay.</summary>
        void Stand(CelestialBody b, BaseSite site, HashSet<GridCell> cells, HashSet<GridCell> fields, CampNet net, BuildingLook look)
        {
            var pads = PadsRound(b, site);
            if (!_towers.TryGetValue(site, out var towers)) _towers[site] = towers = new Towers();
            else if (towers.Net == net && towers.Pads.SequenceEqual(pads) && towers.Cells.SetEquals(cells) && towers.Fields.SetEquals(fields)) return;
            var places = AroundRules.Towers(cells, fields, net?.Spans ?? new List<CampNet.Span>(), pads);
            foreach (var t in towers.All.Where(t => !places.Contains(t.Place))) UnityEngine.Object.Destroy(t.Go);
            var stay = towers.All.Where(t => places.Contains(t.Place)).ToList();
            towers.All = places.Select(p => stay.FirstOrDefault(t => t.Place.Equals(p)) ?? Make(b, site, p, look)).Where(t => t != null).ToList();
            towers.Cells = cells;
            towers.Fields = fields;
            towers.Pads = pads;
            towers.Net = net;
        }

        Tower Make(CelestialBody b, BaseSite site, (double E, double N, double Heading) p, BuildingLook look)
        {
            var go = new GameObject($"HomesteadTower {p.E:0.#},{p.N:0.#}");
            var t = new Tower { Place = p, Body = b, Go = go, Building = _buildings.Make(look.Model, go.transform, false) };
            if (t.Building == null)
            {
                UnityEngine.Object.Destroy(go);
                return null;
            }
            double turn = p.Heading * Math.PI / 180;
            (t.Lat, t.Lon) = PlanGrid.At(site.Latitude, site.Longitude, p.E, p.N, b.Radius);
            (t.BackLat, t.BackLon) = PlanGrid.At(site.Latitude, site.Longitude, p.E + Math.Sin(turn), p.N + Math.Cos(turn), b.Radius);
            t.Alt = b.TerrainAltitude(t.Lat, t.Lon, true);
            t.Lamps = t.Building.GetComponentsInChildren<Light>(true).Where(l => l.name == look.Light).ToList();
            return t;
        }

        /// <summary>The tower on the ground as it is drawn, out of sight under a vessel, its lamps lit or not.</summary>
        void Look(Tower t, BuildingLook look, CelestialBody star)
        {
            Place(t);
            float ground = SitePlanes.GroundAt(t.Go.transform.position, t.Go.transform.up, out _);
            if (!float.IsNaN(ground) && (!t.Felt || Math.Abs(ground) > SitePlanes.OffM))
            {
                t.Felt = true;
                t.Alt += ground;
                Place(t);
            }
            Vector3d at = t.Go.transform.position, up = t.Go.transform.up;
            // once under a vessel that stood - until it is gone, not only moves
            t.Under = _parts.Any(p => (p.Still || t.Under) && Vector3d.Exclude(up, p.At - at).sqrMagnitude < UnderM * UnderM);
            if (t.Go.activeSelf != t.Seen) t.Go.SetActive(t.Seen);
            bool lit = star != null && BuildingRules.Lit(t.Lit, SitePlanes.HeightOf(star, t.Body, t.Lat, t.Lon, t.Alt));
            if (lit == t.Lit) return;
            t.Lit = lit;
            _buildings.Light(t.Building, look.Model, lit);
        }

        /// <summary>Real light — from the lit towers nearest to the vessel.</summary>
        void Shine(Vessel v)
        {
            Vector3d from = v.GetWorldPos3D();
            var shine = new HashSet<Tower>(_towers.Values.SelectMany(t => t.All).Where(t => t.Lit && t.Seen)
                .OrderBy(t => ((Vector3d)t.Go.transform.position - from).sqrMagnitude).Take(AroundRules.TowersLit));
            foreach (var t in _towers.Values.SelectMany(t => t.All))
            {
                bool on = shine.Contains(t);
                if (on == t.Shines) continue;
                t.Shines = on;
                foreach (var l in t.Lamps) l.enabled = on;
            }
        }

        // ------------------------------------------------------------------ the marks of landing places

        void Marks(Vessel v, double reachM, List<SitePadWorks.Seen> works, CelestialBody star)
        {
            var b = v.mainBody;
            var want = PassengersScenario.AllMarks.Where(m => m.Body == b.name
                && (b.GetWorldSurfacePosition(m.Latitude, m.Longitude, b.TerrainAltitude(m.Latitude, m.Longitude, true)) - v.GetWorldPos3D()).magnitude < reachM)
                .ToDictionary(m => $"mark {m.Id}", m => (Of: (object)m, Lat: m.Latitude, Lon: m.Longitude));
            foreach (var w in works.Where(w => w.Stage == PadStage.Staked)) want[$"work {w.Pour.Id}"] = (w.Pour, w.Pour.PadLat, w.Pour.PadLon);
            foreach (string key in _stakes.Keys.Where(k => !want.TryGetValue(k, out var m) || m.Of != _stakes[k].Of).ToList())
            {
                foreach (var g in _stakes[key].Go) UnityEngine.Object.Destroy(g);
                _stakes.Remove(key);
            }
            foreach (var kv in want)
            {
                var (of, lat, lon) = kv.Value;
                if (!_stakes.TryGetValue(kv.Key, out var s))
                {
                    _stakes[kv.Key] = s = new Stakes { Of = of, Body = b };
                    for (int i = 0; i < 4; i++)
                    {
                        double e = (i < 2 ? 1 : -1) * AroundRules.PadHalfM, n = (i % 2 == 0 ? 1 : -1) * AroundRules.PadHalfM;
                        (s.Lat[i], s.Lon[i]) = PlanGrid.At(lat, lon, e, n, b.Radius);
                        (s.NorthLat[i], s.NorthLon[i]) = PlanGrid.At(lat, lon, e, n + 1, b.Radius);
                        s.Alt[i] = b.TerrainAltitude(s.Lat[i], s.Lon[i], true);
                        s.Go[i] = Stake(out s.Model[i]);
                    }
                }
                for (int i = 0; i < 4; i++)
                {
                    SitePlanes.Place(s.Go[i], b, s.Lat[i], s.Lon[i], s.Alt[i], s.NorthLat[i], s.NorthLon[i]);
                    float ground = SitePlanes.GroundAt(s.Go[i].transform.position, s.Go[i].transform.up, out _);
                    if (!float.IsNaN(ground) && Math.Abs(ground) > SitePlanes.OffM) s.Alt[i] += ground;
                }
                bool lit = star != null && BuildingRules.Lit(s.Lit, SitePlanes.HeightOf(star, b, lat, lon, s.Alt[0]));
                if (lit == s.Lit) continue;
                s.Lit = lit;
                // a plain post has no lamp
                foreach (var stake in s.Model.Where(x => x != null)) _buildings.Light(stake, SiteBuildings.Stake.Model, lit);
            }
        }

        /// <summary>A stake: the model of the mod (<paramref name="model"/>), or a post a man high with an orange head.</summary>
        GameObject Stake(out GameObject model)
        {
            var go = new GameObject("HomesteadStake");
            model = SiteBuildings.Stake is BuildingLook look ? _buildings.Make(look.Model, go.transform, false) : null;
            if (model != null) return go;
            if (_post == null) _post = new Material(Shader.Find("KSP/Diffuse") ?? Shader.Find("Diffuse")) { color = new Color(0.75f, 0.75f, 0.72f) };
            if (_head == null) _head = new Material(_post) { color = new Color(0.95f, 0.42f, 0.08f) };
            void Bar(float y, float height, float width, Material of)
            {
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.DestroyImmediate(bar.GetComponent<Collider>());
                bar.transform.SetParent(go.transform, false);
                bar.transform.localPosition = new Vector3(0, y + height / 2, 0);
                bar.transform.localScale = new Vector3(width, height, width);
                bar.GetComponent<Renderer>().sharedMaterial = of;
            }
            Bar(-0.3f, 1.7f, 0.07f, _post);
            Bar(1.4f, 0.35f, 0.16f, _head);
            return go;
        }

        // ------------------------------------------------------------------ the landing pads

        void Pads(Vessel v, double reachM, CelestialBody star)
        {
            var b = v.mainBody;
            var look = BasesOptions.BuildingsOn ? SiteBuildings.Pad : null;
            var want = new Dictionary<string, Pad>(StringComparer.Ordinal);
            if (look != null)
                foreach (var p in PassengersScenario.AllPads)
                {
                    // a hard one is dressed by SitePads
                    if (p.Body != b.name || SitePads.IsHard(p)) continue;
                    var at = b.GetWorldSurfacePosition(p.Latitude, p.Longitude, b.TerrainAltitude(p.Latitude, p.Longitude, true));
                    if ((at - v.GetWorldPos3D()).magnitude < reachM) want[$"{p.Biome}|{p.Latitude:R}|{p.Longitude:R}"] = p;
                }
            foreach (var key in _pads.Keys.Where(k => !want.ContainsKey(k)).ToList())
            {
                TakeAway(_pads[key]);
                _pads.Remove(key);
            }
            foreach (var kv in want)
            {
                if (_pads.ContainsKey(kv.Key)) continue;
                var p = Lay(b, kv.Value, look);
                if (p == null) continue;
                _pads[kv.Key] = p;
                Feel(p);
            }
            var all = _pads.Values.ToList();
            if (all.Count > 0) Feel(all[_padFrom++ % all.Count]);
            foreach (var p in all)
            {
                if (p.Go.activeSelf == p.Sunk) p.Go.SetActive(!p.Sunk);
                bool lit = star != null && BuildingRules.Lit(p.Lit, SitePlanes.HeightOf(star, b, p.Pad.Latitude, p.Pad.Longitude, p.Alt));
                if (lit == p.Lit) continue;
                p.Lit = lit;
                _buildings.Light(p.Building, look.Model, lit);
            }
        }

        /// <summary>A pad as the ground's formula has it; null — no model.</summary>
        Laid Lay(CelestialBody b, Pad pad, BuildingLook look)
        {
            var go = new GameObject("HomesteadPad " + pad.Biome);
            var p = new Laid { Pad = pad, Body = b, Go = go, Building = _buildings.Make(look.Model, go.transform, false) };
            if (p.Building == null)
            {
                UnityEngine.Object.Destroy(go);
                return null;
            }
            // the frame is still at the scene's origin: the way from a mesh to it is exact
            foreach (var f in p.Building.GetComponentsInChildren<MeshFilter>(true))
            {
                if (f.sharedMesh == null || !f.sharedMesh.isReadable) continue;
                var own = f.sharedMesh.vertices;
                f.sharedMesh = UnityEngine.Object.Instantiate(f.sharedMesh);
                p.Meshes.Add((f.sharedMesh, own, go.transform.worldToLocalMatrix * f.transform.localToWorldMatrix));
            }
            p.Alt = b.TerrainAltitude(pad.Latitude, pad.Longitude, true);
            (p.NorthLat, p.NorthLon) = PlanGrid.At(pad.Latitude, pad.Longitude, 0, 1, b.Radius);
            p.Net = new double[AroundRules.PadPoints * AroundRules.PadPoints];
            for (int i = 0; i < p.Net.Length; i++)
            {
                var (lat, lon) = PlanGrid.At(pad.Latitude, pad.Longitude, AroundRules.PadPoint(i % AroundRules.PadPoints), AroundRules.PadPoint(i / AroundRules.PadPoints), b.Radius);
                p.Net[i] = b.TerrainAltitude(lat, lon, true) - p.Alt;
            }
            Shape(p);
            return p;
        }

        /// <summary>The ground drawn under the points of the pad's net; it is not where it was taken to be — the pad is laid anew. One of them
        /// finds no ground (far away the game has none to hit) — it stays as it is.</summary>
        static void Feel(Laid p)
        {
            Place(p);
            var t = p.Go.transform;
            var net = new double[p.Net.Length];
            bool off = false;
            for (int i = 0; i < net.Length; i++)
            {
                var at = new Vector3((float)AroundRules.PadPoint(i % AroundRules.PadPoints), (float)p.Net[i], (float)AroundRules.PadPoint(i / AroundRules.PadPoints));
                float ground = SitePlanes.GroundAt(t.TransformPoint(at), t.up, out _);
                if (float.IsNaN(ground)) return;
                net[i] = p.Net[i] + ground;
                off |= Math.Abs(ground) > SitePlanes.OffM;
            }
            p.Felt = true;
            if (!off) return;
            p.Net = net;
            Shape(p);
        }

        /// <summary>Every point of the pad's meshes over the ground under it.</summary>
        static void Shape(Laid p)
        {
            p.Shaped++;
            foreach (var (mesh, own, toPad) in p.Meshes)
            {
                var up = toPad.inverse.MultiplyVector(Vector3.up);
                var points = new Vector3[own.Length];
                for (int i = 0; i < own.Length; i++)
                {
                    var at = toPad.MultiplyPoint3x4(own[i]);
                    points[i] = own[i] + up * (float)(AroundRules.PadGround(p.Net, at.x, at.z) + AroundRules.PadOverM);
                }
                mesh.vertices = points;
                mesh.RecalculateBounds();
            }
        }

        /// <summary>Test (MCP).</summary>
        internal IEnumerable<string> McpState()
        {
            foreach (var p in _pads.Values)
                yield return $"pad of {p.Pad.Body}:{p.Pad.Biome} at {p.Pad.Latitude:0.######}, {p.Pad.Longitude:0.######}: the ground {p.Alt + p.Net.Min():0.##} to {p.Alt + p.Net.Max():0.##} m " +
                             $"{(p.Felt ? "as it is drawn" : "by the formula")}, {p.Meshes.Count} meshes of {p.Meshes.Sum(m => m.Own.Length)} points laid {p.Shaped} times; {(p.Sunk ? "under the sea, " : "")}{(p.Lit ? "lit" : "dark")}";
            foreach (var kv in _stakes)
                yield return $"stakes of {kv.Key} of {kv.Value.Body.name} at {string.Join(", ", kv.Value.Alt.Select(a => a.ToString("0.##")).ToArray())} m, " +
                             $"{kv.Value.Model.Count(m => m != null)} models, {(kv.Value.Lit ? "lit" : "dark")}";
            foreach (string w in _works.McpState()) yield return w;
            foreach (var kv in _towers)
                yield return $"towers of {kv.Key.Name}: {kv.Value.All.Count}, {kv.Value.All.Count(t => t.Lit)} lit, {kv.Value.All.Count(t => t.Shines)} shine: " +
                             string.Join("; ", kv.Value.All.Select(t => $"{t.Place.E:0.#},{t.Place.N:0.#} alt {t.Alt:0.##}{(t.Felt ? "" : " by the formula")}{(t.Seen ? "" : " not seen")}" +
                                                                          $"{(t.Lamps.Any(l => l.enabled) ? " shines" : "")}").ToArray());
        }
    }
}
