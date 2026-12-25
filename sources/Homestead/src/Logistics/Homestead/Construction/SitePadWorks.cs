using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Construction.Core;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// A landing pad of concrete seen while it is built (todo/look-concrete_pad-tz.md, п. 4), by its two works in the queue (<see cref="Jobs"/>): the soil
    /// rises with the work, then the forms with the rebar on it, then the wet concrete in them. Before the soil is begun — four stakes, as of a mark
    /// (<see cref="SiteAround"/>); after the concrete is cast the pad is there and is dressed by <see cref="SitePads"/>, wet too until it has set. Only a
    /// look: no collider, nothing in the save; not under a vessel that stands there. Its height is the order's: if the player changes the terrain detail
    /// meanwhile, it is off the ground by the difference till the pad is there. Lives with <see cref="SiteAround"/>, looked over once a second.
    /// </summary>
    internal sealed class SitePadWorks
    {
        /// <summary>The soil rises by such shares of the work: a new shape each.</summary>
        const int Steps = 50;
        /// <summary>The soil is drawn so much higher than it is, m: on level ground its top is the ground's own plane, the two would flicker.</summary>
        const float OverM = 0.03f;
        /// <summary>From the middle of the square to its corner, m.</summary>
        static readonly double CornerM = AroundRules.PadHalfM * Math.Sqrt(2);

        /// <summary>A pad being built: the work of its concrete says where it is.</summary>
        internal struct Seen
        {
            public JobRecord Pour;
            public PadStage Stage;
            /// <summary>How much of the soil's work is done, 0…1.</summary>
            public double SoilShare;
        }

        sealed class Work
        {
            public JobRecord Pour;
            public CelestialBody Body;
            public PadStage Stage;
            /// <summary><see cref="Go"/> — at the top of the pad to be.</summary>
            public GameObject Go, Soil, Look;
            public Mesh Shape;
            public Material Stuff;
            public string Model;
            public double NorthLat, NorthLon, SoilTop = double.NaN;
            public bool Coloured, Under;
        }

        readonly SiteBuildings _buildings;
        readonly SiteAround _around;
        readonly Dictionary<int, Work> _works = new Dictionary<int, Work>();

        internal SitePadWorks(SiteBuildings buildings, SiteAround around) => (_buildings, _around) = (buildings, around);

        internal void Clear()
        {
            foreach (var w in _works.Values) TakeAway(w);
            _works.Clear();
        }

        static void TakeAway(Work w)
        {
            foreach (var o in new UnityEngine.Object[] { w.Go, w.Shape, w.Stuff })
                if (o != null) UnityEngine.Object.Destroy(o);
        }

        /// <summary>Every frame: the floating origin, the body's turn.</summary>
        internal void Place()
        {
            foreach (var w in _works.Values) Place(w);
        }

        static void Place(Work w) => SitePlanes.Place(w.Go, w.Body, w.Pour.PadLat, w.Pour.PadLon, w.Pour.PadTop, w.NorthLat, w.NorthLon);

        /// <summary>The pads being built within <paramref name="reachM"/> of the vessel; none — the buildings of the bases are switched off.</summary>
        internal static List<Seen> Near(Vessel v, double reachM)
        {
            var list = new List<Seen>();
            var b = v.mainBody;
            if (!BasesOptions.BuildingsOn || CampSites.Pads == null) return list;
            foreach (var pour in ConstructionScenario.AllJobs)
            {
                if (!pour.IsPadPour || pour.Body != b.name || (b.GetWorldSurfacePosition(pour.PadLat, pour.PadLon, pour.PadTop) - v.GetWorldPos3D()).magnitude > reachM) continue;
                var soil = Jobs.SoilOf(pour);
                list.Add(new Seen
                {
                    Pour = pour, Stage = PadStages.OfWorks(soil != null, soil?.Started == true, pour.Started), SoilShare = soil == null ? 1 : soil.Work > 0 ? soil.Done / soil.Work : 0,
                });
            }
            return list;
        }

        /// <summary>Those of <paramref name="near"/> whose work is begun shown as they are now.</summary>
        internal void Refresh(CelestialBody b, List<Seen> near)
        {
            var want = near.Where(s => s.Stage != PadStage.Staked).ToDictionary(s => s.Pour.Id);
            foreach (int id in _works.Keys.Where(id => !want.TryGetValue(id, out var s) || s.Pour != _works[id].Pour).ToList())
            {
                TakeAway(_works[id]);
                _works.Remove(id);
            }
            foreach (var s in want.Values)
            {
                if (!_works.TryGetValue(s.Pour.Id, out var w)) _works[s.Pour.Id] = w = Make(b, s.Pour);
                w.Stage = s.Stage;
                Place(w);
                Raise(w, Math.Floor(s.SoilShare * Steps) / Steps);
                if (!w.Coloured) w.Coloured = PadSoil.Colour(w.Stuff, b, s.Pour.PadLat, s.Pour.PadLon, s.Pour.PadTop);
                string model = SiteBuildings.ConcretePadAt(s.Stage);
                if (w.Model != model)
                {
                    if (w.Look != null) UnityEngine.Object.Destroy(w.Look);
                    w.Model = model;
                    w.Look = model == null ? null : _buildings.Make(model, w.Go.transform, false);
                    if (w.Look != null) w.Look.transform.localPosition = new Vector3(0, -(float)SiteBuildings.ConcretePad.TopM, 0);
                }
                // once under a vessel that stood — until it is gone, not only moves
                w.Under = _around.Stands(w.Go.transform.position, w.Go.transform.up, CornerM, w.Under);
                if (w.Go.activeSelf == w.Under) w.Go.SetActive(!w.Under);
            }
        }

        static Work Make(CelestialBody b, JobRecord pour)
        {
            var w = new Work { Pour = pour, Body = b, Go = new GameObject($"HomesteadPadWork {pour.Id}"), Stuff = PadSoil.Stuff() };
            (w.NorthLat, w.NorthLon) = PlanGrid.At(pour.PadLat, pour.PadLon, 0, 1, b.Radius);
            w.Soil = PadSoil.Object(w.Go.transform, w.Stuff);
            return w;
        }

        /// <summary>The soil as high as so much of its work makes it.</summary>
        static void Raise(Work w, double share)
        {
            var n = CampSites.Pads;
            double top = PadShape.SoilTop(w.Pour.PadTop, w.Pour.PadBottom, n.ThickM, share);
            if (top == w.SoilTop) return;
            w.SoilTop = top;
            if (w.Shape != null) UnityEngine.Object.Destroy(w.Shape);
            w.Shape = PadSoil.Shape(top - w.Pour.PadBottom, n.RampRun, true);
            w.Soil.GetComponent<MeshFilter>().sharedMesh = w.Shape;
            w.Soil.transform.localPosition = new Vector3(0, (float)(top - w.Pour.PadTop) + OverM, 0);
        }

        /// <summary>Test (MCP).</summary>
        internal IEnumerable<string> McpState() => _works.Values.Select(w =>
            $"pad being built by work {w.Pour.Id} at {w.Pour.Node}: {w.Stage}, the soil to {w.SoilTop:0.000} of {w.Pour.PadTop:0.000} m, {(w.Coloured ? "of the ground's colour" : "grey")}, " +
            $"model {w.Model ?? "none"}{(w.Look == null && w.Model != null ? " (not made)" : "")}{(w.Under ? ", not seen: a vessel stands there" : "")}");
    }
}
