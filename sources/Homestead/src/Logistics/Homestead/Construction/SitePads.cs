using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Construction.Core;
using Homestead.Passengers;
using Homestead.Passengers.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The landing pads as hard ground (todo/pad-tz.md З3; rules_pad.txt ПЛ19–ПЛ21): in flight, round the active vessel, each pad has a level square
    /// of 20 × 20 m at the height written in the save and ramps down into the ground, one convex body on the ground's own layer — vessels, wheels,
    /// kerbals, the radar altimeter and MechJeb take it for the ground. Made 3 km from the vessel, before any vessel on it is loaded (2,25 km)
    /// or let off the rails, and again whenever a scene begins. It keeps its place against the floating origin and the turn of the body as the
    /// pieces of the terrain do. Never made round a vessel that stands on the ground there. Made, it is tried by rays; a failure — a plain box
    /// instead, then a word to the player. Its look is here too: the model level with the surface, the ramps of soil; without the buildings of
    /// the bases a grey slab — a hard pad is never unseen. A pad that is not hard is a cloth on the ground, as before 0.9.48 (<see cref="SiteAround"/>).
    /// Apart from <see cref="SitePlanes"/>: a failure there takes everything away for half a minute.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal sealed class SitePads : MonoBehaviour
    {
        /// <summary>A pad is made nearer to the active vessel than the first, taken away farther than the second, m.</summary>
        const double NearM = 3000, FarM = 3500;
        /// <summary>A vessel whose own ground is this much under the surface stands on the ground, not on the pad, m.</summary>
        const double UnderM = 0.05;
        /// <summary>The surface is put anew when it is off its place by this, m; a ray finds it within the second of its height.</summary>
        const double DriftM = 0.001, HeightM = 0.02;
        /// <summary>While the vessel is farther than this from the scene's origin, m, the scene is not in its place yet: for the first steps the body lies
        /// hundreds of kilometres off, and a place in it is known to centimetres only.</summary>
        const double OriginM = 8000;
        /// <summary>A vessel in flight lower than this over a pad: the pad is not made under it, m.</summary>
        const double LowM = 30;
        /// <summary>The pads are looked over so often; one that did not come out is tried again after the second; the ground of another detail is waited for
        /// at every step of the first seconds of the scene (the third), then by the fourth, s.</summary>
        const float Every = 1f, AgainS = 20, SceneS = 10, SoonS = 0.2f;

        /// <summary>Why a pad near the vessel is not hard.</summary>
        internal enum NotHard
        {
            None,
            /// <summary>Not looked at yet, or its ground is not drawn.</summary>
            Unread,
            /// <summary>A pad of before 0.9.48 on ground too steep for a hard one.</summary>
            Steep,
            /// <summary>A vessel, a kerbal or a flag stands on the ground in its square.</summary>
            Occupied,
            /// <summary>The surface did not come out.</summary>
            Failed,
        }

        sealed class Hard
        {
            public Pad Pad;
            public CelestialBody Body;
            public GameObject Go, Look, RampsGo;
            public Collider Solid;
            public Mesh Shape, Ramps, Top;
            public double NorthLat, NorthLon;
            public string Model;
            /// <summary>How much lower than the surface the ramps are drawn now, m.</summary>
            public double Lower;
            /// <summary>Of its own: each pad has the colour of the ground round it. Coloured — that ground was read.</summary>
            public Material Soil;
            public bool Lit, Box, Coloured;
            public int Frame;
            /// <summary>How far off its place it was found at the most, m (tests).</summary>
            public double Drift;
            public int Put;
        }

        static SitePads _me;
        readonly Dictionary<int, Hard> _pads = new Dictionary<int, Hard>();
        /// <summary>The pads near the vessel that are not hard, and who stands in the way.</summary>
        readonly Dictionary<int, (NotHard Why, string Who)> _not = new Dictionary<int, (NotHard, string)>();
        /// <summary>The pads the player was told of this scene; those said in KSP.log, by their words.</summary>
        readonly HashSet<int> _told = new HashSet<int>();
        readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>When a pad that did not come out is tried again (unscaled time of the scene).</summary>
        readonly Dictionary<int, float> _again = new Dictionary<int, float>();
        SiteBuildings _buildings;
        Material _grey;
        float _next;
        bool _begun;

        /// <summary>Test (MCP): 1 — the body does not come out (the box is tried), 2 — nothing does.</summary>
        static int _break;

        // ------------------------------------------------------------------ what others ask

        /// <summary>The pad is hard ground now (near the active vessel).</summary>
        internal static bool IsHard(Pad p) => _me != null && _me._pads.ContainsKey(p.Id);

        /// <summary>Why a pad is not hard, for the list; None — it is, or it is far and nothing speaks against it.</summary>
        internal static NotHard WhyNot(Pad p, out string who)
        {
            who = null;
            if (p.Soft) return NotHard.Steep;
            if (IsHard(p) || _me == null || !_me._not.TryGetValue(p.Id, out var why)) return NotHard.None;
            who = why.Who;
            return why.Why;
        }

        /// <summary>A pad was just laid or is ready to be looked at: at the next step of the physics, not within a second.</summary>
        internal static void LookSoon()
        {
            if (_me != null) _me._next = 0;
        }

        // ------------------------------------------------------------------ the life of the surfaces

        void Awake()
        {
            _me = this;
            _buildings = new SiteBuildings();
            // methods of the instance: a static handler breaks EventData.Add
            GameEvents.onFloatingOriginShift.Add(OnShift);
            GameEvents.onRotatingFrameTransition.Add(OnFrame);
            GameEvents.onVesselLoaded.Add(OnLoaded);
        }

        void OnDestroy()
        {
            GameEvents.onFloatingOriginShift.Remove(OnShift);
            GameEvents.onRotatingFrameTransition.Remove(OnFrame);
            GameEvents.onVesselLoaded.Remove(OnLoaded);
            foreach (var h in _pads.Values) TakeAway(h);
            _pads.Clear();
            _buildings.Destroy();
            if (_grey != null) Destroy(_grey);
            if (_me == this) _me = null;
        }

        void OnShift(Vector3d offset, Vector3d nonFrame) => PlaceAll();

        void OnFrame(GameEvents.HostTargetAction<CelestialBody, bool> change) => PlaceAll();

        void OnLoaded(Vessel v)
        {
            if (_begun) LookSafe();
        }

        void PlaceAll()
        {
            foreach (var h in _pads.Values) Place(h);
        }

        void FixedUpdate()
        {
            if (!_begun)
            {
                // the first step that has the pads and the vessel: it is let off the rails 75 frames after the scene begins
                if (!PassengersScenario.IsLoaded || FlightGlobals.fetch == null || FlightGlobals.ActiveVessel == null) return;
                _begun = true;
                _next = 0;
            }
            if (Time.unscaledTime >= _next) LookSafe();
            foreach (var h in _pads.Values)
            {
                double off = (h.Go.transform.position - At(h)).magnitude;
                h.Drift = Math.Max(h.Drift, off);
                if (off > DriftM) Place(h);
            }
        }

        void LookSafe()
        {
            _next = Time.unscaledTime + Every;
            try
            {
                Look();
            }
            catch (Exception e)
            {
                // what is made stays: vessels may stand on it
                SayOnce("look " + e, $"[Homestead] pads: the pads near the vessel not looked over (logged once a kind): {e}");
            }
        }

        void SayOnce(string key, string text)
        {
            if (_said.Add(key)) Debug.LogError(text);
        }

        static Vector3 At(Hard h) => h.Body.GetWorldSurfacePosition(h.Pad.Latitude, h.Pad.Longitude, h.Pad.Top);

        static void Place(Hard h)
        {
            SitePlanes.Place(h.Go, h.Body, h.Pad.Latitude, h.Pad.Longitude, h.Pad.Top, h.NorthLat, h.NorthLon);
            h.Put++;
        }

        void Look()
        {
            var v = FlightGlobals.ActiveVessel;
            var b = v == null ? null : v.mainBody;
            var n = CampSites.Pads;
            Vector3d from = v == null ? Vector3d.zero : v.GetWorldPos3D();
            if (from.magnitude > OriginM)
            {
                _next = 0;
                return;
            }
            double Far(Pad p) => b == null || p.Body != b.name ? double.PositiveInfinity
                : (b.GetWorldSurfacePosition(p.Latitude, p.Longitude, p.HasTop ? p.Top : b.TerrainAltitude(p.Latitude, p.Longitude, true)) - from).magnitude;
            var all = PassengersScenario.AllPads.ToDictionary(p => p.Id);
            foreach (int id in _pads.Keys.Where(id => !all.TryGetValue(id, out var p) || p != _pads[id].Pad || Far(p) > FarM).ToList())
            {
                TakeAway(_pads[id]);
                _pads.Remove(id);
            }
            if (b == null || n == null) return;
            _not.Clear();
            bool wait = false;
            foreach (var p in all.Values)
            {
                bool there = _pads.TryGetValue(p.Id, out var h);
                if (!there && Far(p) > NearM) continue;
                if (!there && _again.TryGetValue(p.Id, out float at) && Time.unscaledTime < at)
                {
                    _not[p.Id] = (NotHard.Failed, null);
                    continue;
                }
                try
                {
                    if (!there) Make(p, b, n);
                    if (Stale(p, b) && _pads.TryGetValue(p.Id, out h)) wait |= Relevel(h, n);
                }
                catch (Exception e)
                {
                    Failed(p, e.ToString());
                }
            }
            foreach (var h in _pads.Values)
                try
                {
                    Dress(h);
                }
                catch (Exception e)
                {
                    // hard, but not seen: the others are dressed all the same
                    SayOnce("dress " + h.Pad.Id, $"[Homestead] pads: pad {h.Pad.Id} of {h.Pad.Body}:{h.Pad.Biome} is hard but not drawn (logged once): {e}");
                }
            // the ground of another detail is felt as soon as it is drawn, while the vessels on the pad are still on the rails
            if (wait) _next = Time.timeSinceLevelLoad < SceneS ? 0 : Time.unscaledTime + SoonS;
        }

        /// <summary>The top was written over ground of another detail (the player changed it in the settings).</summary>
        static bool Stale(Pad p, CelestialBody b) =>
            p.HasTop && b.pqsController != null && (p.PqsMin != b.pqsController.minLevel || p.PqsMax != b.pqsController.maxLevel);

        /// <summary>The pad made hard, or a word in <see cref="_not"/> why it is not.</summary>
        void Make(Pad p, CelestialBody b, PadNumbers n)
        {
            if (p.Soft)
            {
                _not[p.Id] = (NotHard.Steep, null);
                return;
            }
            if (!p.HasTop)
            {
                // a pad of before 0.9.48 (ПЛ21): its ground is felt when nobody is in its square
                string who = StandsIn(p, b, n, true);
                if (who != null)
                {
                    _not[p.Id] = (NotHard.Occupied, who);
                    return;
                }
                var shape = PadGround.Shape(b, p.Latitude, p.Longitude, p.Kind, n);
                var fault = shape.FaultOf(n.ConcreteDropM);
                if (fault == PadFault.Unread)
                {
                    _not[p.Id] = (NotHard.Unread, null);
                    return;
                }
                if (fault != PadFault.None)
                {
                    p.Soft = true;
                    _not[p.Id] = (NotHard.Steep, null);
                    Debug.Log($"[Homestead] pads: pad {p.Id} of {p.Body}:{p.Biome}, laid before 0.9.48, stays a cloth on the ground: {fault}, the drop of its ground {shape.DropM:0.00} m");
                    return;
                }
                PadGround.Write(p, shape, b);
                Debug.Log($"[Homestead] pads: pad {p.Id} of {p.Body}:{p.Biome}, laid before 0.9.48, gets its surface: the drop of its ground {shape.DropM:0.00} m, top {p.Top:0.000} m");
            }
            string under = StandsIn(p, b, n, false);
            if (under != null)
            {
                _not[p.Id] = (NotHard.Occupied, under);
                SayLog(p, $"«{under}» stands on the ground in its square — not made until it is gone");
                return;
            }
            var h = new Hard { Pad = p, Body = b, Go = new GameObject($"HomesteadPad {p.Id}") { layer = PadGround.Layer }, Frame = Time.frameCount };
            (h.NorthLat, h.NorthLon) = PlanGrid.At(p.Latitude, p.Longitude, 0, 1, b.Radius);
            try
            {
                Place(h);
                string why = _break > 0 ? "a test" : Body(h, n);
                if (why != null)
                {
                    SayOnce("body " + p.Id, $"[Homestead] pads: pad {p.Id} of {p.Body}:{p.Biome}: the body with ramps did not come out ({why}) — a plain box is tried");
                    why = _break > 1 ? "a test" : Box(h);
                }
                if (why != null)
                {
                    TakeAway(h);
                    Failed(p, why);
                    return;
                }
            }
            catch
            {
                TakeAway(h);
                throw;
            }
            _pads[p.Id] = h;
            _again.Remove(p.Id);
            if (_told.Remove(p.Id)) Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Pad_NowHard", PassengersScenario.NameOf(p), PlaceName(p)));
            if (!p.Checked)
            {
                p.Checked = true;
                Debug.Log($"[Homestead] pads: pad {p.Id} of {p.Body}:{p.Biome} is checked: its surface is where it should be");
            }
            Debug.Log($"[Homestead] pads: pad {p.Id} solid at frame {h.Frame} ({Time.timeSinceLevelLoad:0.0} s of the scene), top {p.Top:0.000} m{(h.Box ? ", a plain box" : "")}");
        }

        void SayLog(Pad p, string what)
        {
            if (_said.Add(p.Id + what)) Debug.Log($"[Homestead] pads: pad {p.Id} of {p.Body}:{p.Biome}: {what}");
        }

        void Failed(Pad p, string why)
        {
            _not[p.Id] = (NotHard.Failed, null);
            _again[p.Id] = Time.unscaledTime + AgainS;
            SayOnce("failed " + p.Id, $"[Homestead] pads: pad {p.Id} of {p.Body}:{p.Biome} is NOT solid (logged once, tried again every {AgainS:0} s): {why}, top {p.Top:0.000}, bottom {p.Bottom:0.000}");
            if (!_told.Add(p.Id)) return;
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Pad_NotMade", PassengersScenario.NameOf(p), PlaceName(p)));
        }

        static string PlaceName(Pad p) => p.Biome;

        // ------------------------------------------------------------------ the body

        /// <summary>The convex body: the square at the top, the round foot in the ground (PadShape.Body). Null — it is there and a ray finds it;
        /// else what is wrong.</summary>
        static string Body(Hard h, PadNumbers n)
        {
            var points = PadShape.Body(h.Pad.Top - h.Pad.Bottom, n.RampRun);
            h.Shape = new Mesh { name = "HomesteadPadBody" };
            h.Shape.SetVertices(points.Select(p => new Vector3((float)p.E, (float)p.Up, (float)p.N)).ToList());
            var faces = new List<int> { 0, 2, 1, 0, 3, 2 };
            const int arc = PadShape.ArcPoints;
            for (int c = 0; c < 4; c++)
            {
                int next = (c + 1) % 4, foot = 4 + c * arc;
                faces.AddRange(new[] { c, next, 4 + next * arc, c, 4 + next * arc, foot + arc - 1 });
                for (int i = 0; i < arc - 1; i++) faces.AddRange(new[] { c, foot + i + 1, foot + i });
            }
            for (int i = 5; i < points.Count - 1; i++) faces.AddRange(new[] { 4, i, i + 1 });
            h.Shape.SetTriangles(faces, 0);
            h.Shape.RecalculateBounds();
            var c0 = h.Go.AddComponent<MeshCollider>();
            c0.convex = true;
            c0.sharedMesh = h.Shape;
            h.Solid = c0;
            return Try(h);
        }

        /// <summary>The spare: a box under the square, no ramps.</summary>
        static string Box(Hard h)
        {
            if (h.Solid != null)
            {
                // at once: the box is tried by rays in the same step
                DestroyImmediate(h.Solid);
                h.Solid = null;
            }
            float deep = (float)(h.Pad.Top - h.Pad.Bottom), side = (float)(2 * AroundRules.PadHalfM);
            var box = h.Go.AddComponent<BoxCollider>();
            box.size = new Vector3(side, deep, side);
            box.center = new Vector3(0, -deep / 2, 0);
            h.Solid = box;
            h.Box = true;
            return Try(h);
        }

        /// <summary>The stuff of the terrain on it, then a ray from above in its middle and at its four corners must find it at its height.</summary>
        static string Try(Hard h)
        {
            h.Solid.sharedMaterial = h.Body.pqsController == null ? null
                : h.Body.pqsController.GetComponentsInChildren<PQSMod_QuadMeshColliders>(true).Select(m => m.physicsMaterial).FirstOrDefault(m => m != null);
            Physics.SyncTransforms();
            const float over = 5, edge = 9.5f;
            var t = h.Go.transform;
            foreach (var (e, n) in new[] { (0f, 0f), (edge, edge), (edge, -edge), (-edge, edge), (-edge, -edge) })
            {
                if (!h.Solid.Raycast(new Ray(t.TransformPoint(new Vector3(e, over, n)), -t.up), out var hit, 2 * over)) return $"no ray hits it at {e:0.#}, {n:0.#}";
                if (Math.Abs(hit.distance - over) > HeightM) return $"at {e:0.#}, {n:0.#} a ray hits {over - hit.distance:0.000} m off its top";
            }
            return null;
        }

        void TakeAway(Hard h)
        {
            if (h.Go != null) Destroy(h.Go);
            foreach (var o in new UnityEngine.Object[] { h.Shape, h.Ramps, h.Top, h.Soil })
                if (o != null) Destroy(o);
        }

        /// <summary>
        /// The ground is drawn in another detail than when the top was written: it is felt again as soon as it is there, while every vessel on
        /// the pad is on the rails — the game then sets them on the new top itself (Vessel.CheckGroundCollision); one off the rails — the old top
        /// stays till the square is empty. True — somebody waits on it for the ground to be drawn: to be tried at the very next step.
        /// </summary>
        bool Relevel(Hard h, PadNumbers n)
        {
            var p = h.Pad;
            var on = InSquare(p, h.Body, p.ReachM).Where(v => v.loaded).ToList();
            if (on.Any(v => !v.packed)) return false;
            if (double.IsNaN(PadGround.At(h.Body, p.Latitude, p.Longitude, p.Top))) return on.Count > 0;
            var shape = PadGround.Shape(h.Body, p.Latitude, p.Longitude, p.Kind, n);
            if (shape.Fault == PadFault.Unread) return on.Count > 0;
            double was = p.Top;
            PadGround.Write(p, shape, h.Body);
            Debug.Log($"[Homestead] pads: pad {p.Id} of {p.Body}:{p.Biome}: the ground is drawn in another detail ({p.PqsMin}..{p.PqsMax}), top {was:0.000} -> {p.Top:0.000} m, fault {shape.Fault}");
            TakeAway(h);
            _pads.Remove(p.Id);
            Make(p, h.Body, n);
            return false;
        }

        // ------------------------------------------------------------------ who is there

        /// <summary>The vessels, kerbals and flags on the ground whose box comes within <paramref name="reach"/> m of the square of the pad — loaded or not.</summary>
        static IEnumerable<Vessel> InSquare(Pad p, CelestialBody b, double reach) =>
            (FlightGlobals.Vessels ?? new List<Vessel>()).Where(v => v != null && v.mainBody == b && v.state != Vessel.State.DEAD && Comes(v, p, b, reach));

        static bool Comes(Vessel v, Pad p, CelestialBody b, double reach)
        {
            if (!v.LandedOrSplashed && !(v.loaded && v.situation != Vessel.Situations.ORBITING)) return false;
            var (lat, lon) = Where(v);
            TerminalRules.Offset(p.Latitude, p.Longitude, lat, lon, b.Radius, out double north, out double east);
            if (Math.Abs(north) > 200 || Math.Abs(east) > 200) return false;
            var box = v.isEVA || v.vesselType == VesselType.Flag ? new Footprint(-1, 1, -1, 1)
                : ConstructionScenario.SizeOf(v.id) ?? new Footprint(-5, 5, -5, 5);
            return PadPlaces.InSquare(east, north, new Footprint(box.E0 - reach, box.E1 + reach, box.N0 - reach, box.N1 + reach));
        }

        static (double Lat, double Lon) Where(Vessel v) =>
            v.loaded || v.protoVessel == null ? (v.latitude, v.longitude) : (v.protoVessel.latitude, v.protoVessel.longitude);

        /// <summary>
        /// Who is in the way of the pad: <paramref name="anybody"/> — whoever is in its square (its ground is to be felt), else who stands on the
        /// ground under its surface there, by the height of the ground each has under it (the snapshot keeps it too); a vessel in flight low
        /// over it. One on the rails since the ground was drawn in another detail does not count: its height is of that other ground, and the
        /// game sets it by a ray from above on whatever is there (Vessel.CheckGroundCollision) — on the pad. Null — nobody.
        /// </summary>
        static string StandsIn(Pad p, CelestialBody b, PadNumbers n, bool anybody)
        {
            // the reach of an old pad is not known: the widest there may be
            double reach = p.HasTop ? p.ReachM : PadShape.NetPoints * PadShape.StepM / 2 - AroundRules.PadHalfM;
            foreach (var v in InSquare(p, b, reach))
            {
                string name = v.vesselName ?? "";
                double height = v.loaded ? v.heightFromTerrain : -1, alt = v.altitude;
                if (height < 0 && v.protoVessel != null) (height, alt) = (v.protoVessel.height, v.protoVessel.altitude);
                if (!v.LandedOrSplashed)
                {
                    if (alt - (p.HasTop ? p.Top : b.TerrainAltitude(p.Latitude, p.Longitude, true)) < LowM) return name;
                    continue;
                }
                if (anybody) return name;
                if (ToBeSet(v, b)) continue;
                var (lat, lon) = Where(v);
                TerminalRules.Offset(p.Latitude, p.Longitude, lat, lon, b.Radius, out double north, out double east);
                double surface = PadShape.SurfaceAt(p.Top, n.RampRun, east, north);
                // a small thing whose own point lies on the surface: the ray of its height begins inside the pad and finds the ground under it
                if (Small.Contains(v.vesselType) && alt >= surface - UnderM) continue;
                if (height < 0 || alt - height < surface - UnderM) return name;
            }
            return null;
        }

        static readonly HashSet<VesselType> Small = new HashSet<VesselType>
            { VesselType.Flag, VesselType.EVA, VesselType.DeployedScienceController, VesselType.DeployedSciencePart, VesselType.DeployedGroundPart, VesselType.DroppedPart };

        /// <summary>The game will set the vessel on the ground anew when it lets it off the rails (Vessel.GoOffRails): the detail of the ground it stood on is not
        /// the present one, or is wiped (0 — so it is carried by the brigades and brought back by a fleet). One on the pad (PRELAUNCH) is not set.</summary>
        static bool ToBeSet(Vessel v, CelestialBody b)
        {
            if (b.pqsController == null || v.loaded && !v.packed || v.situation == Vessel.Situations.PRELAUNCH) return false;
            var (min, max) = v.loaded || v.protoVessel == null ? (v.PQSminLevel, v.PQSmaxLevel) : (v.protoVessel.PQSminLevel, v.protoVessel.PQSmaxLevel);
            return min != b.pqsController.minLevel || max != b.pqsController.maxLevel;
        }

        /// <summary>Another pad of the body whose square or ramps come over those of a pad to be laid there; null — none. For a node with no plan: with one, the
        /// cells under the pads are held (<see cref="BasePlan.Taken"/>).</summary>
        internal static Pad PadThere(CelestialBody b, double lat, double lon, double reach) =>
            PassengersScenario.AllPads.FirstOrDefault(p =>
            {
                if (p.Body != b.name) return false;
                TerminalRules.Offset(p.Latitude, p.Longitude, lat, lon, b.Radius, out double north, out double east);
                return Math.Max(Math.Abs(north), Math.Abs(east)) < 2 * AroundRules.PadHalfM + reach + (p.HasTop ? p.ReachM : 0);
            });

        /// <summary>Somebody on the ground — a vessel, a kerbal, a flag, loaded or not — in the square of a place or its ramps; null — nobody.
        /// For a pad to be laid: a hard body would come out inside them (ПЛ8).</summary>
        internal static string Somebody(CelestialBody b, double lat, double lon, double reach, Guid? except)
        {
            var place = new Pad { Body = b.name, Latitude = lat, Longitude = lon };
            foreach (var v in InSquare(place, b, reach))
                if (v.id != except && v.LandedOrSplashed) return v.vesselName ?? "";
            return null;
        }

        // ------------------------------------------------------------------ the look

        /// <summary>How the pad is seen: the model level with its surface and the ramps of soil; concrete that sets — wet in its forms, on the soil under
        /// it; no model or the buildings switched off — a slab of concrete or a grey one. The lamps by the star.</summary>
        void Dress(Hard h)
        {
            var look = !BasesOptions.BuildingsOn ? null : h.Pad.Kind == PadKind.Concrete ? SiteBuildings.ConcretePad : SiteBuildings.Pad;
            var stage = PadStages.OfPad(h.Pad.Kind == PadKind.Concrete, h.Pad.CuredUT, Planetarium.GetUniversalTime());
            string wet = look == null || h.Box ? null : SiteBuildings.ConcretePadAt(stage), model = wet ?? look?.Model;
            double lower = wet == null ? 0 : look.TopM;
            if (h.RampsGo == null || h.Lower != lower) Ramps(h, lower);
            // when the pad is made the ground round it may not be drawn yet
            if (!h.Coloured) h.Coloured = PadSoil.Colour(h.Soil, h.Body, h.Pad.Latitude, h.Pad.Longitude, h.Pad.Top);
            if (h.Look == null || h.Model != model)
            {
                if (h.Look != null) Destroy(h.Look);
                h.Model = model;
                h.Lit = false;
                h.Look = model == null ? null : _buildings.Make(model, h.Go.transform, false);
                if (h.Look != null) h.Look.transform.localPosition = new Vector3(0, -(float)look.TopM, 0);
                else h.Look = Slab(h);
            }
            if (look == null || h.Look == null) return;
            var star = SitePlanes.StarOf(h.Body);
            bool lit = star != null && BuildingRules.Lit(h.Lit, SitePlanes.HeightOf(star, h.Body, h.Pad.Latitude, h.Pad.Longitude, h.Pad.Top));
            if (lit == h.Lit) return;
            h.Lit = lit;
            _buildings.Light(h.Look, h.Model, lit);
        }

        /// <summary>The ramps of soil: the sides of the body. While the concrete sets they are lower by it, for its forms are seen; the body is not (a
        /// wheel on the ramp stands over the soil by the concrete's thickness for these days).</summary>
        void Ramps(Hard h, double lower)
        {
            if (h.RampsGo == null)
            {
                h.Soil = PadSoil.Stuff();
                h.RampsGo = PadSoil.Object(h.Go.transform, h.Soil);
            }
            if (h.Ramps != null) Destroy(h.Ramps);
            h.Lower = lower;
            // the box has no ramps
            h.Ramps = h.Box ? null : PadSoil.Shape(h.Pad.Top - h.Pad.Bottom - lower, CampSites.Pads.RampRun, lower > 0);
            h.RampsGo.GetComponent<MeshFilter>().sharedMesh = h.Ramps;
            h.RampsGo.transform.localPosition = new Vector3(0, -(float)lower, 0);
        }

        /// <summary>The square alone, of concrete.</summary>
        GameObject Slab(Hard h)
        {
            if (h.Top == null)
            {
                float a = (float)AroundRules.PadHalfM;
                h.Top = new Mesh { name = "HomesteadPadTop" };
                var v = new List<Vector3> { new Vector3(-a, 0, -a), new Vector3(-a, 0, a), new Vector3(a, 0, a), new Vector3(a, 0, -a) };
                h.Top.SetVertices(v);
                h.Top.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
                h.Top.SetUVs(0, v.Select(p => new Vector2(p.x, p.z) / SitePlanes.TileM).ToList());
                h.Top.RecalculateNormals();
                h.Top.RecalculateBounds();
            }
            if (_grey == null) _grey = SitePlanes.Concrete(Color.white);
            var go = new GameObject("slab") { layer = PadGround.Layer };
            go.transform.SetParent(h.Go.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = h.Top;
            go.AddComponent<MeshRenderer>().sharedMaterial = _grey;
            return go;
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP): what does not come out — 0 nothing, 1 the body with ramps (the box is tried), 2 the box either. The pads near are made anew.</summary>
        public static string McpBreak(int what)
        {
            _break = what;
            if (_me == null) return $"break {what} (not in flight)";
            foreach (var h in _me._pads.Values) _me.TakeAway(h);
            _me._pads.Clear();
            _me._told.Clear();
            _me._said.Clear();
            _me._again.Clear();
            _me.LookSafe();
            return $"break {what}\n" + McpPads();
        }

        /// <summary>Test (MCP): a pad of the kind (Kit, Concrete — setting for <paramref name="days"/>) laid at the place of the node of the active vessel's body now,
        /// as a kit or a brigade would; its number, or why not.</summary>
        public static string McpLay(string biome, double lat, double lon, string kind, double days)
        {
            var b = FlightGlobals.ActiveVessel?.mainBody;
            var n = CampSites.Pads;
            if (b == null || n == null || !Enum.TryParse(kind, out PadKind k)) return "no vessel, no numbers of the pads or no such kind";
            var shape = PadGround.Shape(b, lat, lon, k, n);
            string text = $"drop {shape.DropM:0.000}, fault {shape.FaultOf(n.ConcreteDropM)}, top {shape.Top:0.000}, bottom {shape.Bottom:0.000}, reach {shape.ReachM:0.0}, soil {shape.SoilM3 * n.SoilTPerM3:0} t";
            if (shape.FaultOf(n.ConcreteDropM) != PadFault.None) return "not laid: " + text;
            double now = Planetarium.GetUniversalTime();
            var p = new Pad { Body = b.name, Biome = biome, Latitude = lat, Longitude = lon, DeployedUT = now, Kind = k, CuredUT = k == PadKind.Concrete ? now + days * KSPUtil.dateTimeFormatter.Day : 0 };
            PadGround.Write(p, shape, b);
            if (!PassengersScenario.AddPad(p)) return "the scenario is not loaded";
            LookSoon();
            return $"pad {p.Id}: {text}, cells {string.Join(" ", p.Cells.Select(c => c.ToString()).ToArray())}";
        }

        /// <summary>Test (MCP): a pad taken away; the concrete of one sets in so many days (NaN — it is taken away).</summary>
        public static string McpPad(int id, double days)
        {
            var p = PassengersScenario.AllPads.FirstOrDefault(x => x.Id == id);
            if (p == null) return $"no pad {id}";
            if (double.IsNaN(days)) PassengersScenario.Instance.PadList.Remove(p);
            else p.CuredUT = Planetarium.GetUniversalTime() + days * KSPUtil.dateTimeFormatter.Day;
            LookSoon();
            return double.IsNaN(days) ? $"pad {id} is no more" : $"pad {id} sets in {days} days";
        }

        /// <summary>Test (MCP): every pad of the body — its numbers, whether it is hard now, how far off its place it is and was, the height of its
        /// surface by a ray and by the save, the formula of the ground; the altimeters of the active vessel.</summary>
        public static string McpPads()
        {
            var lines = new List<string>();
            var v = FlightGlobals.fetch == null ? null : FlightGlobals.ActiveVessel;
            if (_me == null || v == null) return "no SitePads (not in flight?)";
            foreach (var p in PassengersScenario.AllPads.Where(p => p.Body == v.mainBody.name))
            {
                var b = v.mainBody;
                string s = $"pad {p.Id} {p.Kind} of {p.Biome} at {p.Latitude:0.000000},{p.Longitude:0.000000}: top {p.Top:0.000} bottom {p.Bottom:0.000} reach {p.ReachM:0.0} levels {p.PqsMin}..{p.PqsMax} " +
                           $"soft {p.Soft} checked {p.Checked} cells {p.Cells.Count}; formula {b.TerrainAltitude(p.Latitude, p.Longitude, true):0.000}, drawn {PadGround.At(b, p.Latitude, p.Longitude, p.HasTop ? p.Top : b.TerrainAltitude(p.Latitude, p.Longitude, true)):0.000}; ";
                if (_me._pads.TryGetValue(p.Id, out var h))
                {
                    var t = h.Go.transform;
                    string ray = h.Solid.Raycast(new Ray(t.TransformPoint(new Vector3(9, 5, -9)), -t.up), out var hit, 10) ? (p.Top + 5 - hit.distance).ToString("0.000") : "NO HIT";
                    s += $"HARD{(h.Box ? " (box)" : "")} since frame {h.Frame}, off now {(t.position - At(h)).magnitude * 1000:0.00} mm, at most {h.Drift * 1000:0.00} mm, put {h.Put} times, by a ray {ray}, " +
                         $"stuff {h.Solid.sharedMaterial?.name ?? "none"}, soil {(h.Coloured ? "of the ground" : "grey")}, model {h.Model ?? "none"}, {(h.Lit ? "lit" : "dark")}";
                }
                else s += _me._not.TryGetValue(p.Id, out var why) ? $"not hard: {why.Why} {why.Who}" : "far";
                lines.Add(s);
            }
            lines.Add($"«{v.vesselName}» {v.situation} {(v.packed ? "packed" : "free")} heightFromTerrain {v.heightFromTerrain:0.000} pqsAltitude {v.pqsAltitude:0.000} altitude {v.altitude:0.000} srf {v.srfSpeed:0.000} m/s; frame {Time.frameCount}");
            return string.Join("\n", lines.ToArray());
        }
    }
}
