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
    /// Р91 «с началом плиты — текстура стройплощадки (без физики)» (ECONOMY_draft.txt 24.11; stage 7, portion 7-2в; the textures come with
    /// the visual stage 4, З4 «до него — простая плоскость»): in flight, round the bases near the active vessel, a block of the slab's
    /// size (4 × 8 m, the long side along the plan's north) for every slab of the plans — a slab being cast (its work begun) in the
    /// site's colour, a cast one in the concrete's. Its top is level at the highest of the slab's 25 points and its slab's least
    /// thickness above it (Р90), it reaches down to the lowest; no collider, nothing in the save. Looked over once a second; placed every
    /// frame (the floating origin, the body's turn).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class SitePlanes : MonoBehaviour
    {
        const float Every = 1f;
        /// <summary>The blocks are shown while the active vessel is within this of a base's circle, m.</summary>
        const double ReachM = 3000;
        /// <summary>The block reaches this far below the lowest point of its ground, m (no gap at its foot).</summary>
        const double FootM = 0.1;
        /// <summary>After a failure the blocks are taken away and tried again this much later, s (real time).</summary>
        const float Retry = 30f;

        static readonly Color SiteColor = new Color(0.78f, 0.62f, 0.36f), SlabColor = new Color(0.62f, 0.62f, 0.6f);

        sealed class Block
        {
            public GameObject Go;
            public CelestialBody Body;
            public double Lat, Lon, Alt, NorthLat, NorthLon;
            public bool Site;
        }

        readonly Dictionary<string, Block> _blocks = new Dictionary<string, Block>(StringComparer.Ordinal);
        /// <summary>Keys whose ground did not read: not tried again this flight.</summary>
        readonly HashSet<string> _unread = new HashSet<string>(StringComparer.Ordinal);
        Mesh _cube;
        Material _site, _slab;
        float _next;
        /// <summary>The last failure said in KSP.log (the same one is not said again every retry).</summary>
        string _said;

        void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            try
            {
                Refresh();
            }
            catch (Exception e)
            {
                Failed("looked over", e);
            }
        }

        void LateUpdate()
        {
            if (_blocks.Count == 0) return;
            try
            {
                foreach (var b in _blocks.Values)
                    Place(b);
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
            if (_said == e.Message) return;
            _said = e.Message;
            Debug.LogError($"[Homestead] plan: the slabs in flight not {what} — not shown, tried again in {Retry:0} s: {e}");
        }

        void OnDestroy()
        {
            Clear();
            if (_site != null) Destroy(_site);
            if (_slab != null) Destroy(_slab);
        }

        void Clear()
        {
            foreach (var b in _blocks.Values)
                if (b.Go != null) Destroy(b.Go);
            _blocks.Clear();
        }

        /// <summary>The slabs to show now — the plans' cast slabs and the begun slab works of the bases near the active vessel; the
        /// blocks made, changed or taken away to match.</summary>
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
            var want = new Dictionary<string, (BaseSite Site, GridCell Cell, bool Building)>(StringComparer.Ordinal);
            var near = new Dictionary<string, BaseSite>(StringComparer.Ordinal);
            BaseSite Near(string body, string biome)
            {
                string node = body + ":" + biome;
                if (near.TryGetValue(node, out var s)) return s;
                s = body == b.name ? BasePlan.SiteOf(body, biome) : null;
                if (s != null)
                {
                    var centre = b.GetWorldSurfacePosition(s.Latitude, s.Longitude, b.TerrainAltitude(s.Latitude, s.Longitude, true));
                    if ((centre - v.GetWorldPos3D()).magnitude > s.Radius + ReachM) s = null;
                }
                near[node] = s;
                return s;
            }
            foreach (var c in ConstructionScenario.AllCells)
            {
                if (!c.HasCell || !c.HasSlab) continue;
                var site = Near(c.Body, c.Biome);
                if (site != null) want[Key(c.Body, site, c.Cell)] = (site, c.Cell, false);
            }
            foreach (var j in ConstructionScenario.AllJobs)
            {
                if (!j.IsSlab || !j.HasCell || !j.Started) continue;
                var site = Near(j.Body, j.Biome);
                if (site != null) want[Key(j.Body, site, j.Cell)] = (site, j.Cell, true);
            }
            foreach (var key in _blocks.Keys.Where(k => !want.ContainsKey(k)).ToList())
            {
                if (_blocks[key].Go != null) Destroy(_blocks[key].Go);
                _blocks.Remove(key);
            }
            foreach (var kv in want)
            {
                if (_blocks.TryGetValue(kv.Key, out var have))
                {
                    if (have.Site != kv.Value.Building) Colour(have, kv.Value.Building);
                    continue;
                }
                if (_unread.Contains(kv.Key)) continue;
                var block = Make(b, n, kv.Value.Site, kv.Value.Cell, kv.Value.Building);
                if (block == null)
                {
                    _unread.Add(kv.Key);
                    Debug.LogError($"[Homestead] plan: the ground under the slab {kv.Key} did not read — not shown in flight");
                    continue;
                }
                _blocks[kv.Key] = block;
            }
        }

        static string Key(string body, BaseSite site, GridCell c) => $"{body}|{site.Name}|{site.Latitude:R}|{site.Longitude:R}|{c}";

        /// <summary>The block of a slab of <paramref name="site"/>'s cell: the ground at its 25 points — its top level at the highest
        /// and the least thickness above it, its foot at the lowest; null — the ground did not read.</summary>
        Block Make(CelestialBody b, SlabNumbers n, BaseSite site, GridCell cell, bool building)
        {
            var (me, mn) = PlanGrid.Middle(cell);
            double hi = double.NegativeInfinity, lo = double.PositiveInfinity;
            foreach (var (e, no) in SlabRules.Points(n))
            {
                var (la, lo2) = PlanGrid.At(site.Latitude, site.Longitude, me + e, mn + no, b.Radius);
                double h = b.TerrainAltitude(la, lo2, true);
                if (double.IsNaN(h) || double.IsInfinity(h)) return null;
                hi = Math.Max(hi, h);
                lo = Math.Min(lo, h);
            }
            double top = hi + n.MinM, foot = lo - FootM;
            var (lat, lon) = PlanGrid.At(site.Latitude, site.Longitude, me, mn, b.Radius);
            var (nlat, nlon) = PlanGrid.At(site.Latitude, site.Longitude, me, mn + 1, b.Radius);
            var go = new GameObject("HomesteadSlab " + cell);
            go.AddComponent<MeshFilter>().sharedMesh = Cube();
            go.AddComponent<MeshRenderer>();
            go.transform.localScale = new Vector3((float)n.FootShortM, (float)(top - foot), (float)n.FootLongM);
            var block = new Block { Go = go, Body = b, Lat = lat, Lon = lon, Alt = (top + foot) / 2, NorthLat = nlat, NorthLon = nlon };
            Colour(block, building);
            Place(block);
            return block;
        }

        void Colour(Block block, bool building)
        {
            block.Site = building;
            var r = block.Go != null ? block.Go.GetComponent<MeshRenderer>() : null;
            if (r == null) return;
            if (_site == null) _site = NewMaterial(SiteColor);
            if (_slab == null) _slab = NewMaterial(SlabColor);
            r.sharedMaterial = building ? _site : _slab;
        }

        static void Place(Block block)
        {
            if (block.Go == null || block.Body == null) return;
            var at = block.Body.GetWorldSurfacePosition(block.Lat, block.Lon, block.Alt);
            var north = block.Body.GetWorldSurfacePosition(block.NorthLat, block.NorthLon, block.Alt) - at;
            var up = (at - block.Body.position).normalized;
            block.Go.transform.position = at;
            block.Go.transform.rotation = Quaternion.LookRotation(Vector3d.Exclude(up, north).normalized, up);
        }

        /// <summary>The cube's mesh of the game's primitive (its collider gone with it at once: no physics).</summary>
        Mesh Cube()
        {
            if (_cube != null) return _cube;
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _cube = tmp.GetComponent<MeshFilter>().sharedMesh;
            DestroyImmediate(tmp);
            return _cube;
        }

        static Material NewMaterial(Color c)
        {
            Shader shader = null;
            foreach (var name in new[] { "KSP/Diffuse", "Legacy Shaders/Diffuse", "Diffuse", "KSP/Unlit" })
            {
                shader = Shader.Find(name);
                if (shader != null) break;
            }
            if (shader == null) throw new InvalidOperationException("no shader for the slabs (KSP/Diffuse, Diffuse, KSP/Unlit)");
            return new Material(shader) { color = c };
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP): the slabs shown now — key, site or slab, where, size.</summary>
        public static string McpState()
        {
            var me = FindObjectOfType<SitePlanes>();
            if (me == null) return "no SitePlanes (not in flight?)";
            var lines = new List<string> { $"{me._blocks.Count} blocks, unread {me._unread.Count}, last failure {me._said ?? "none"}" };
            foreach (var kv in me._blocks)
            {
                var g = kv.Value.Go;
                lines.Add($"{kv.Key}: {(kv.Value.Site ? "site" : "slab")} at {kv.Value.Lat:0.######}, {kv.Value.Lon:0.######} alt {kv.Value.Alt:0.##} " +
                          $"scale {g?.transform.localScale} shader {g?.GetComponent<MeshRenderer>()?.sharedMaterial?.shader?.name}");
            }
            return string.Join("\n", lines.ToArray());
        }
    }
}
