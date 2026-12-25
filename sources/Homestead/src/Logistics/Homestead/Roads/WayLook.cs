using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases.Core;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Roads.Core;
using UnityEngine;

namespace Homestead.Roads
{
    /// <summary>What a look at the ways round the active vessel has for each of them.</summary>
    internal struct WaySight
    {
        /// <summary>The point of the way nearest to the vessel, m along it.</summary>
        public double At;
        /// <summary>By it the lamps are lit; null — they are not.</summary>
        public CelestialBody Star;
        /// <summary>So much of the way stands, m along it from its beginning; it carries.</summary>
        public double Built;
        public bool Ready;
        /// <summary>What goes over it now each way, kg a day, and what it could carry.</summary>
        public double ForthKg, BackKg, CapKg;
    }

    /// <summary>
    /// One piece of road or ropeway as it is seen round the active vessel (<see cref="SiteRoad"/>, <see cref="SiteRopeway"/>): what stands on the ground at places of its way,
    /// under one root that every frame is put where the way is (the floating origin, the body's turn). The root's own place follows the vessel: thousands of metres from it the
    /// scene's numbers would shake. Only a look: no collider, nothing in the save.
    /// </summary>
    internal abstract class WayLook
    {
        /// <summary>The root is moved after the vessel when the nearest point of the way has gone so far from it, m.</summary>
        const double FollowM = 1000;

        /// <summary>Which of the points of the ground under a thing it stands on.</summary>
        protected enum Foot
        {
            Middle,
            Highest,
            Lowest,
            /// <summary>It lies on them: tilted as the ground is.</summary>
            Laid,
        }

        /// <summary>Something that stands on the ground.</summary>
        protected sealed class Thing
        {
            public GameObject Go, Model;
            public string Name;
            public double Lat, Lon, Alt, AheadLat, AheadLon;
            /// <summary>The points of the ground asked: m to the right of its +z and along it, the first — the middle; the ground there over <see cref="Alt"/>'s level.</summary>
            public (double X, double Z)[] Points;
            public Foot Foot;
            /// <summary>Put so much over (below) the ground, m; not shown under a vessel nearer than this, m (0 — always).</summary>
            public double OverM, ClearM;
            public Vector3 Tilt = Vector3.up;
            public bool Felt, Lit, Under;
            public bool Seen => !Under;
        }

        protected readonly CelestialBody Body;
        protected readonly SiteBuildings Buildings;
        readonly SiteAround _around;
        protected readonly GameObject Root;
        double _lat, _lon, _alt, _northLat, _northLon, _anchor = double.NaN;

        public readonly RoadPiece Piece;
        /// <summary>From the end at its first base (a gate, a station, the front of a yard) to the end at the second.</summary>
        public readonly WayLine Line;
        /// <summary>It is seen between these places of it only, m: near a stock site of Kerbin it is not.</summary>
        protected readonly double First, Last;

        protected readonly Dictionary<string, Thing> Things = new Dictionary<string, Thing>(StringComparer.Ordinal);
        readonly HashSet<string> _kept = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The night of the whole piece: told by its point nearest to the vessel.</summary>
        protected bool Lit;

        protected WayLook(CelestialBody body, RoadPiece piece, WayLine line, double first, double last, SiteBuildings buildings, SiteAround around)
        {
            (Body, Piece, Line, First, Last, Buildings, _around) = (body, piece, line, first, last, buildings, around);
            Root = new GameObject($"Homestead{piece.Kind} {piece.Id}");
        }

        internal virtual void Destroy()
        {
            // the things are its children
            UnityEngine.Object.Destroy(Root);
            Things.Clear();
        }

        /// <summary>Every frame.</summary>
        internal void Place()
        {
            SitePlanes.Place(Root, Body, _lat, _lon, _alt, _northLat, _northLon);
            Move();
        }

        /// <summary>Every frame, the root in its place: what goes along the way.</summary>
        protected virtual void Move() { }

        /// <summary>Once a second.</summary>
        internal void Refresh(WaySight s)
        {
            bool moved = double.IsNaN(_anchor) || Math.Abs(s.At - _anchor) > FollowM;
            if (moved)
            {
                _anchor = s.At;
                (_lat, _lon) = Line.At(s.At);
                _alt = Ground(_lat, _lon);
                (_northLat, _northLon) = PlanGrid.At(_lat, _lon, 0, 1, Body.Radius);
            }
            SitePlanes.Place(Root, Body, _lat, _lon, _alt, _northLat, _northLon);
            Lit = s.Star != null && BuildingRules.Lit(Lit, SitePlanes.HeightOf(s.Star, Body, _lat, _lon, _alt));
            if (moved)
                foreach (var t in Things.Values) Put(t);
            _kept.Clear();
            Show(s, moved);
            foreach (var gone in Things.Keys.Where(k => !_kept.Contains(k)).ToList()) TakeAway(gone);
        }

        /// <summary>What is seen of it now; <paramref name="moved"/> — the root has another place: whatever is held in its frame is counted anew.</summary>
        protected abstract void Show(WaySight s, bool moved);

        internal abstract string McpState();

        // ---------------------------------------------------------------- the ground

        protected double Ground(double lat, double lon) => Body.TerrainAltitude(lat, lon, true);

        protected double Ground(double m)
        {
            var (lat, lon) = Line.At(m);
            return Ground(lat, lon);
        }

        /// <summary>The place of the root's frame.</summary>
        protected Vector3 Local(double lat, double lon, double alt) => Root.transform.InverseTransformPoint(Body.GetWorldSurfacePosition(lat, lon, alt));

        protected Vector3 Up(Vector3 local) => Root.transform.InverseTransformDirection(((Vector3d)Root.transform.TransformPoint(local) - Body.position).normalized);

        /// <summary>The ground as it is drawn over a place of the root's frame, m; NaN — none is drawn there yet.</summary>
        protected float Drawn(Vector3 local) => SitePlanes.GroundAt(Root.transform.TransformPoint(local), Root.transform.TransformDirection(Up(local)), out _);

        // ---------------------------------------------------------------- the things

        /// <summary>The thing of this name stands at a place of the way, its +z by <paramref name="heading"/>; new or the one that stands there already. Null — no such
        /// model.</summary>
        protected Thing Stand(string name, BuildingLook look, double m, double aside, double heading, Foot foot, double overM, double clearM, params (double X, double Z)[] points)
        {
            _kept.Add(name);
            if (!Things.TryGetValue(name, out var t))
            {
                var go = new GameObject(name);
                go.transform.SetParent(Root.transform, false);
                t = new Thing { Go = go, Name = name, Foot = foot, OverM = overM, ClearM = clearM, Points = points.Length > 0 ? points : new[] { (0.0, 0.0) }, Model = Buildings.Make(look.Model, go.transform, false) };
                if (t.Model == null)
                {
                    UnityEngine.Object.Destroy(go);
                    return null;
                }
                (t.Lat, t.Lon) = Line.At(m, aside);
                double a = heading * Math.PI / 180;
                (t.AheadLat, t.AheadLon) = PlanGrid.At(t.Lat, t.Lon, Math.Sin(a), Math.Cos(a), Body.Radius);
                double middle = Ground(t.Lat, t.Lon);
                On(t, t.Points.Select(p =>
                {
                    var (lat, lon) = PlanGrid.At(t.Lat, t.Lon, p.X * Math.Cos(a) + p.Z * Math.Sin(a), p.Z * Math.Cos(a) - p.X * Math.Sin(a), Body.Radius);
                    return Ground(lat, lon) - middle;
                }).ToArray(), middle);
                Things[name] = t;
            }
            Feel(t);
            if (t.ClearM > 0)
            {
                Vector3d at = t.Go.transform.position;
                // once under a vessel that stood — until it is gone, not only moves
                t.Under = _around.Stands(at, (at - Body.position).normalized, t.ClearM, t.Under);
            }
            if (t.Go.activeSelf != t.Seen) t.Go.SetActive(t.Seen);
            if (t.Lit != Lit)
            {
                t.Lit = Lit;
                Buildings.Light(t.Model, look.Model, Lit);
            }
            return t;
        }

        void TakeAway(string name)
        {
            UnityEngine.Object.Destroy(Things[name].Go);
            Things.Remove(name);
        }

        /// <summary>The thing on the ground that is <paramref name="ground"/> metres over the level <paramref name="level"/> at its points.</summary>
        static void On(Thing t, double[] ground, double level)
        {
            t.Alt = level + t.OverM + (t.Foot == Foot.Highest ? ground.Max() : t.Foot == Foot.Lowest ? ground.Min() : t.Foot == Foot.Laid ? ground.Average() : ground[0]);
            if (t.Foot != Foot.Laid) return;
            // the plane through the points (they lie even round the middle)
            double x = 0, z = 0, xx = 0, zz = 0;
            for (int i = 0; i < ground.Length; i++)
            {
                x += t.Points[i].X * ground[i];
                z += t.Points[i].Z * ground[i];
                xx += t.Points[i].X * t.Points[i].X;
                zz += t.Points[i].Z * t.Points[i].Z;
            }
            t.Tilt = new Vector3(xx > 0 ? (float)(-x / xx) : 0, 1, zz > 0 ? (float)(-z / zz) : 0).normalized;
        }

        void Put(Thing t)
        {
            SitePlanes.Place(t.Go, Body, t.Lat, t.Lon, t.Alt, t.AheadLat, t.AheadLon);
            if (t.Foot == Foot.Laid) t.Go.transform.rotation *= Quaternion.FromToRotation(Vector3.up, t.Tilt);
        }

        /// <summary>The ground drawn under the thing; one of its points has none (far away the game has none to hit) — it stays as it is.</summary>
        void Feel(Thing t)
        {
            Put(t);
            // upright again: the points are told on the level
            if (t.Foot == Foot.Laid) SitePlanes.Place(t.Go, Body, t.Lat, t.Lon, t.Alt, t.AheadLat, t.AheadLon);
            var at = t.Go.transform;
            var ground = new double[t.Points.Length];
            for (int i = 0; i < ground.Length; i++)
            {
                ground[i] = SitePlanes.GroundAt(at.TransformPoint(new Vector3((float)t.Points[i].X, 0, (float)t.Points[i].Z)), at.up, out _);
                if (double.IsNaN(ground[i])) break;
            }
            if (!ground.Any(double.IsNaN))
            {
                double was = t.Alt;
                var tilt = t.Tilt;
                On(t, ground, was);
                if (t.Felt && Math.Abs(t.Alt - was) < SitePlanes.OffM && (t.Tilt - tilt).sqrMagnitude < 1e-5f) (t.Alt, t.Tilt) = (was, tilt);
                t.Felt = true;
            }
            Put(t);
        }

        /// <summary>The state of the things for McpState.</summary>
        protected string McpThings() => string.Join("; ", Things.Values.Select(t => $"{t.Name} at {t.Lat:0.#####},{t.Lon:0.#####} alt {t.Alt:0.##}{(t.Felt ? "" : " by the formula")}{(t.Seen ? "" : " not seen")}").ToArray());
    }
}
