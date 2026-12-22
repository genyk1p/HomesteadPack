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
    /// What stands under and between the buildings of one base that stand on no slab (todo/base-look-2-tz.md, Лаг-2, Лаг-3): the common frame
    /// under a building with no floor of its own, legs down to the ground each of its own length, feet lying on the ground, and the line of
    /// pipes from building to building (<see cref="CampNet"/>). All of it has one material, so it is one mesh a base, put together anew only when
    /// the buildings changed or the ground under it was felt to be elsewhere. Only a look. Lives with <see cref="SitePlanes"/>.
    /// </summary>
    internal sealed class SiteFrames
    {
        /// <summary>The axis of the pipes over the ground, m.</summary>
        const float AxisM = 0.45f;
        /// <summary>The length of the model of a pipe, m.</summary>
        const float SpanM = 2.5f;
        /// <summary>So many points of the ground are felt in one look.</summary>
        const int FeltAtOnce = 400;

        /// <summary>A point of the ground something stands on: <see cref="At"/> — its place at the altitude of the base's middle, the frame of
        /// <see cref="_go"/>.</summary>
        sealed class Spot
        {
            public Vector3 At, Up, Normal;
            public double Alt;
            public bool Felt;
            /// <summary>The top of a slab, not the ground.</summary>
            public bool OnSlab;
        }

        sealed class Leg
        {
            public SitePlanes.Block Under;
            public LegSocket Socket;
            public Spot Spot;
        }

        /// <summary>A piece of the line standing on a spot, the way it looks.</summary>
        struct Piece
        {
            public string Name;
            public Spot Spot;
            public Vector3 Way;
        }

        /// <summary>A pipe: its ends on the plan (as spots, never felt) and the spots that say how high they are.</summary>
        struct Pipe
        {
            public Spot From, To, AtFrom, AtTo;
        }

        readonly CelestialBody _body;
        readonly BaseSite _site;
        readonly SiteBuildings _buildings;
        readonly GameObject _go;
        readonly MeshRenderer _renderer;
        readonly double _alt, _northLat, _northLon;
        readonly List<Spot> _spots = new List<Spot>();
        readonly List<Leg> _legs = new List<Leg>();
        readonly List<Piece> _pieces = new List<Piece>();
        readonly List<Pipe> _pipes = new List<Pipe>();
        /// <summary>The buildings as the mesh was put together: what stands where, the floors.</summary>
        List<SitePlanes.Block> _blocks = new List<SitePlanes.Block>();
        readonly Dictionary<SitePlanes.Block, double> _floors = new Dictionary<SitePlanes.Block, double>();
        string _what;
        Mesh _mesh;
        CampNet _net = new CampNet();
        /// <summary>The pipes of the camp; another one as soon as it is laid anew.</summary>
        internal CampNet Net => _net;
        bool _lit;
        int _feelFrom, _builds;
        float _longest;
        double _buildMs;

        internal SiteFrames(CelestialBody body, BaseSite site, SiteBuildings buildings)
        {
            _body = body;
            _site = site;
            _buildings = buildings;
            _alt = body.TerrainAltitude(site.Latitude, site.Longitude, true);
            (_northLat, _northLon) = PlanGrid.At(site.Latitude, site.Longitude, 0, 1, body.Radius);
            _go = new GameObject("HomesteadFrames " + site.Name);
            _go.AddComponent<MeshFilter>();
            _renderer = _go.AddComponent<MeshRenderer>();
            Place();
        }

        internal void Destroy()
        {
            if (_go != null) UnityEngine.Object.Destroy(_go);
            if (_mesh != null) UnityEngine.Object.Destroy(_mesh);
        }

        internal void Place() => SitePlanes.Place(_go, _body, _site.Latitude, _site.Longitude, _alt, _northLat, _northLon);

        /// <summary>Made to match the base's shown buildings <paramref name="blocks"/> and its cells with a slab; the lamps —
        /// <paramref name="starDeg"/>, the star over the horizon.</summary>
        internal void Refresh(List<SitePlanes.Block> blocks, List<GridCell> slabs, double starDeg)
        {
            var pieces = _buildings.Camp;
            if (pieces == null) return;
            // a block is made anew when its cell changes: the same blocks with the same models — the same camp
            string what = string.Join(";", blocks.Select(b => $"{b.Id} {b.Cell} {b.Model} {b.Turned} {b.Kind}").ToArray()) + "|" + string.Join(";", slabs.Select(c => c.ToString()).ToArray());
            Place();
            bool anew = what != _what || !blocks.SequenceEqual(_blocks);
            if (anew)
            {
                Plan(blocks, slabs);
                _what = what;
                _blocks = blocks;
            }
            bool moved = Feel(anew ? _spots.Count : FeltAtOnce);
            if (anew || moved || _blocks.Any(b => _floors[b] != b.Top)) Build(pieces);
            bool lit = BuildingRules.Lit(_lit, starDeg);
            if (!anew && lit == _lit) return;
            _lit = lit;
            _renderer.sharedMaterial = lit ? pieces.Lit : pieces.Dark;
        }

        // ------------------------------------------------------------------ what is there

        void Plan(List<SitePlanes.Block> blocks, List<GridCell> slabs)
        {
            _spots.Clear();
            _legs.Clear();
            _pieces.Clear();
            _pipes.Clear();
            var line = new List<CampBuilding>();
            foreach (var b in blocks)
            {
                bool slab = b.Kind == SitePlanes.BlockKind.Slab;
                foreach (var s in b.Look.Own ? b.Look.Legs : BuildingRules.FrameLegs)
                {
                    double turn = b.Angle * Math.PI / 180, x = b.Turned ? -s.X : s.X, z = b.Turned ? -s.Z : s.Z;
                    var spot = Feeling(b.East + x * Math.Cos(turn) + z * Math.Sin(turn), b.North + z * Math.Cos(turn) - x * Math.Sin(turn));
                    spot.OnSlab = slab && Math.Abs(x) <= b.HalfX && Math.Abs(z) <= b.HalfZ;
                    _legs.Add(new Leg { Under = b, Socket = s, Spot = spot });
                }
                if (!slab && b.Look.Port is LinePort port) line.Add(new CampBuilding { Id = b.Id, Cell = b.Cell, Port = port, Turned = b.Turned });
            }
            _net = CampNet.Of(line, slabs);
            // the points the line stands on: one spot each, however many pieces meet there
            var at = new Dictionary<(long, long), Spot>();
            Spot On((double E, double N) p)
            {
                var key = ((long)Math.Round(p.E * 1000), (long)Math.Round(p.N * 1000));
                return at.TryGetValue(key, out var s) ? s : at[key] = Feeling(p.E, p.N);
            }
            void Stand(string name, double e, double n, double way) =>
                _pieces.Add(new Piece { Name = name, Spot = On((e, n)), Way = new Vector3((float)Math.Cos(way), 0, (float)Math.Sin(way)) });
            foreach (var (e, n) in _net.Nodes) Stand("line_node", e, n, Math.PI / 2);
            foreach (var (e, n, way) in _net.Stands) Stand("line_stand", e, n, way);
            foreach (var (e, n, way) in _net.Ends) Stand("line_end", e, n, way);
            foreach (var (e, n, way) in _net.Dives) Stand("line_dive", e, n, way);
            foreach (var s in _net.Spans)
                _pipes.Add(new Pipe { From = SpotAt(s.From.E, s.From.N), To = SpotAt(s.To.E, s.To.N), AtFrom = On(s.AtFrom), AtTo = On(s.AtTo) });
        }

        /// <summary>A spot whose ground is asked: by the formula now, by rays from then on.</summary>
        Spot Feeling(double east, double north)
        {
            var s = SpotAt(east, north);
            var (lat, lon) = PlanGrid.At(_site.Latitude, _site.Longitude, east, north, _body.Radius);
            s.Alt = _body.TerrainAltitude(lat, lon, true);
            _spots.Add(s);
            return s;
        }

        /// <summary>A place on the plan, its altitude not known.</summary>
        Spot SpotAt(double east, double north)
        {
            var (lat, lon) = PlanGrid.At(_site.Latitude, _site.Longitude, east, north, _body.Radius);
            var origin = _body.GetWorldSurfacePosition(_site.Latitude, _site.Longitude, _alt);
            var world = _body.GetWorldSurfacePosition(lat, lon, _alt);
            var back = Quaternion.Inverse(_go.transform.rotation);
            Vector3 up = back * (Vector3)(world - _body.position).normalized;
            return new Spot { At = back * (Vector3)(world - origin), Up = up, Normal = up };
        }

        /// <summary>The place of the spot at an altitude, the frame of <see cref="_go"/>.</summary>
        Vector3 At(Spot s, double alt) => s.At + s.Up * (float)(alt - _alt);

        /// <summary>The drawn ground under the next <paramref name="count"/> spots; true — some of it is not where it was taken to be.</summary>
        bool Feel(int count)
        {
            bool moved = false;
            var t = _go.transform;
            for (int i = 0; i < Math.Min(count, _spots.Count); i++)
            {
                var s = _spots[(_feelFrom + i) % _spots.Count];
                if (s.OnSlab) continue;
                float ground = SitePlanes.GroundAt(t.TransformPoint(At(s, s.Alt)), t.rotation * s.Up, out var normal);
                if (float.IsNaN(ground)) continue;
                if (s.Felt && Math.Abs(ground) < SitePlanes.OffM) continue;
                s.Felt = true;
                s.Alt += ground;
                s.Normal = Quaternion.Inverse(t.rotation) * normal;
                moved = true;
            }
            _feelFrom = _spots.Count == 0 ? 0 : (_feelFrom + count) % _spots.Count;
            return moved;
        }

        // ------------------------------------------------------------------ the mesh

        void Build(SiteBuildings.CampPieces pieces)
        {
            var took = System.Diagnostics.Stopwatch.StartNew();
            var parts = new List<CombineInstance>();
            void Put(string name, Vector3 at, Quaternion turn, Vector3 scale)
            {
                var p = pieces.Of[name];
                parts.Add(new CombineInstance { mesh = p.Mesh, transform = Matrix4x4.TRS(at, turn, scale) * p.Own });
            }
            _floors.Clear();
            _longest = 0;
            var inside = Quaternion.Inverse(_go.transform.rotation);
            foreach (var b in _blocks)
            {
                _floors[b] = b.Top;
                // the origin of the scene may have moved since the blocks were placed: the frame is put by the block's transform
                SitePlanes.Place(b);
                if (b.Look.Own || b.Kind == SitePlanes.BlockKind.Slab) continue;
                var t = b.Go.transform;
                Put("camp_frame", inside * (t.position - _go.transform.position), inside * t.rotation, Vector3.one);
            }
            foreach (var l in _legs)
            {
                var s = l.Spot;
                double ground = s.OnSlab ? l.Under.Top : s.Alt, top = l.Under.Top + l.Socket.Y;
                float length = (float)(top - ground), thick = (float)l.Socket.Thick;
                var upright = inside * l.Under.Go.transform.rotation;
                if (length >= BuildingRules.ShortLegM)
                {
                    Put("camp_leg", At(s, top), upright, new Vector3(thick, length, thick));
                    _longest = Mathf.Max(_longest, length);
                }
                Put("camp_foot", At(s, ground), Quaternion.FromToRotation(s.Up, s.OnSlab ? s.Up : s.Normal) * upright, new Vector3(thick, 1, thick));
            }
            foreach (var p in _pieces)
                if (!Wet(p.Spot)) Put(p.Name, At(p.Spot, p.Spot.Alt + AxisM), Quaternion.LookRotation(Vector3.ProjectOnPlane(p.Way, p.Spot.Up), p.Spot.Up), Vector3.one);
            foreach (var p in _pipes)
            {
                if (Wet(p.AtFrom) || Wet(p.AtTo)) continue;
                Vector3 from = At(p.From, p.AtFrom.Alt + AxisM), way = At(p.To, p.AtTo.Alt + AxisM) - from;
                if (way.sqrMagnitude < 1e-6f) continue;
                Put("line_span", from, Quaternion.LookRotation(way, p.From.Up), new Vector3(1, 1, way.magnitude / SpanM));
            }
            if (_mesh == null)
            {
                _mesh = new Mesh { name = "HomesteadFrames" };
                _go.GetComponent<MeshFilter>().sharedMesh = _mesh;
            }
            _mesh.Clear();
            // a base of twenty buildings is over the 65 thousand points of a common mesh
            _mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            if (parts.Count > 0) _mesh.CombineMeshes(parts.ToArray(), true, true);
            _builds++;
            _buildMs = took.Elapsed.TotalMilliseconds;
        }

        bool Wet(Spot s) => _body.ocean && s.Alt < 0;

        /// <summary>Test (MCP).</summary>
        internal string McpState()
        {
            double pipes = _pipes.Sum(p => (double)(At(p.To, p.AtTo.Alt) - At(p.From, p.AtFrom.Alt)).magnitude);
            return $"camp of {_site}: {_blocks.Count} buildings, {_legs.Count} legs (the longest {_longest:0.##} m), line: {_net.Nodes.Count} nodes, {_net.Stands.Count} stands, {_net.Ends.Count} ends, " +
                   $"{_net.Dives.Count} dives, {_pipes.Count} pipes {pipes:0} m; {_spots.Count(s => s.Felt)} of {_spots.Count} points on the drawn ground; mesh {(_mesh == null ? 0 : _mesh.vertexCount)} points, " +
                   $"put together {_builds} times, {_buildMs:0} ms; {(_lit ? "lit" : "dark")}";
        }
    }
}
