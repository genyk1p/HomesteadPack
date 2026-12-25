using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Passengers.Core;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The ground under the landing places as it is drawn (todo/pad-tz.md, З0, З3): rays down to the terrain's own pieces. A vessel stands on
    /// what is drawn, up to 2 m off the game's formula (<see cref="SitePlanes"/>). Only pieces drawn in full detail count: a coarser one, far
    /// from the vessel, is rebuilt as it comes near.
    /// </summary>
    internal static class PadGround
    {
        /// <summary>The layer of the ground («Local Scenery»); buildings of other mods and the hard pads are there too.</summary>
        internal const int Layer = 15;
        /// <summary>A ray starts this far over the height the ground is about, and ends as far under it, m.</summary>
        const double ReachM = 300;

        static readonly RaycastHit[] Hits = new RaycastHit[16];
        /// <summary>The terrain's piece of a collider (none — something else): the pieces are pooled with their colliders.</summary>
        static readonly Dictionary<int, PQ> Pieces = new Dictionary<int, PQ>();

        static PQ PieceOf(Collider c)
        {
            int id = c.GetInstanceID();
            if (Pieces.TryGetValue(id, out var piece) && piece != null) return piece;
            if (Pieces.Count > 5000) Pieces.Clear();   // those of the scenes before
            piece = c.GetComponentInParent<PQ>();
            if (piece != null) Pieces[id] = piece;
            return piece;
        }

        /// <summary>The drawn ground at the place, m over the sea level; NaN — none in full detail within 300 m of <paramref name="about"/>.</summary>
        static double Ray(CelestialBody b, double lat, double lon, double about)
        {
            var up = b.GetSurfaceNVector(lat, lon);
            double from = about + ReachM;
            Vector3 origin = b.position + up * (b.Radius + from);
            int hits = Physics.RaycastNonAlloc(origin, -(Vector3)up, Hits, (float)(2 * ReachM), 1 << Layer, QueryTriggerInteraction.Ignore);
            double ground = double.NaN;
            for (int i = 0; i < hits; i++)
            {
                double h = from - Hits[i].distance;
                if (h <= ground) continue;
                var piece = PieceOf(Hits[i].collider);
                if (piece == null || b.pqsController == null || piece.subdivision != b.pqsController.maxLevel) continue;
                ground = h;
            }
            return ground;
        }

        /// <summary>The drawn ground under one place; NaN — not drawn there in full. <paramref name="about"/> — the height it is about: farther than the ray
        /// reaches from it (the mountains round a base) the formula of the ground at the very place is asked.</summary>
        internal static double At(CelestialBody b, double lat, double lon, double about)
        {
            double h = Ray(b, lat, lon, about);
            if (!double.IsNaN(h)) return h;
            double own = b.TerrainAltitude(lat, lon, true);
            return Math.Abs(own - about) > ReachM / 2 ? Ray(b, lat, lon, own) : h;
        }

        /// <summary>The drawn ground at the points of a pad's net round the place (PadShape); NaN — not drawn there in full.</summary>
        internal static double[] Net(CelestialBody b, double lat, double lon, double about)
        {
            const int n = PadShape.NetPoints;
            var net = new double[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var (la, lo) = PlanGrid.At(lat, lon, PadShape.At(x), PadShape.At(y), b.Radius);
                    net[y * n + x] = Ray(b, la, lo, about);
                }
            return net;
        }

        /// <summary>The pad of a kind over the drawn ground at the place.</summary>
        internal static PadShape Shape(CelestialBody b, double lat, double lon, PadKind kind, PadNumbers n, double about = double.NaN)
        {
            double over = kind == PadKind.Concrete ? n.ThickM : n.KitOverM;
            return PadShape.Of(Net(b, lat, lon, double.IsNaN(about) ? b.TerrainAltitude(lat, lon, true) : about), over, over, n.RampRun, b.ocean);
        }

        /// <summary>The shape written into the pad: its height for good, the detail of the ground it was felt in, the cells of the base's plan under it.</summary>
        internal static void Write(Pad p, PadShape shape, CelestialBody b)
        {
            p.Top = shape.Top;
            p.Bottom = shape.Bottom;
            p.ReachM = shape.ReachM;
            p.PqsMin = b.pqsController.minLevel;
            p.PqsMax = b.pqsController.maxLevel;
            p.Cells = CellsOf(shape, b, p.Biome, p.Latitude, p.Longitude);
        }

        /// <summary>The cells of the plan of the base under a pad there; none — the node has no plan.</summary>
        internal static List<GridCell> CellsOf(PadShape shape, CelestialBody b, string biome, double lat, double lon)
        {
            var site = BasePlan.SiteOf(b.name, biome);
            if (site == null) return new List<GridCell>();
            var (e, n) = PlanGrid.Local(site.Latitude, site.Longitude, lat, lon, b.Radius);
            return double.IsNaN(e) ? new List<GridCell>() : shape.Cells(e, n, BasePlan.TurnAt(site, b, lat, lon));
        }

        /// <summary>The colour of the drawn ground at the place (its points' own); null — it does not read.</summary>
        internal static Color? ColourAt(CelestialBody b, double lat, double lon, double about)
        {
            // beside the pad: under it there may be a shadow of a crater the ramps do not have
            var (la, lo) = PlanGrid.At(lat, lon, 0, 2 * AroundRules.PadHalfM, b.Radius);
            var up = b.GetSurfaceNVector(la, lo);
            Vector3 origin = b.position + up * (b.Radius + about + ReachM);
            int hits = Physics.RaycastNonAlloc(origin, -(Vector3)up, Hits, (float)(2 * ReachM), 1 << Layer, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                var piece = PieceOf(Hits[i].collider);
                var mesh = piece == null ? null : piece.mesh;
                if (mesh == null || !mesh.isReadable) continue;
                var colours = mesh.colors;
                var triangles = mesh.triangles;
                int at = 3 * Hits[i].triangleIndex;
                if (at < 0 || at + 2 >= triangles.Length || colours.Length == 0) continue;
                var c = (colours[triangles[at]] + colours[triangles[at + 1]] + colours[triangles[at + 2]]) / 3;
                c.a = 1;
                return c;
            }
            return null;
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>
        /// Test (MCP; З0, the measurement T3): the drawn ground of a circle of <paramref name="radius"/> m round the place, by a net of 10 m — how
        /// much of it is not drawn, the share of places with the drop of a kit's and of any pad, the nearest of each to the middle, the least drop,
        /// how far the drawn ground is off the formula, on how many of the places the ramps do not come down, how long a thousand rays take.
        /// </summary>
        public static string McpGround(string body, double lat, double lon, double radius)
        {
            var b = FlightGlobals.GetBodyByName(body);
            var n = CampSites.Pads;
            if (b == null || n == null) return $"no body {body} or no numbers of the pads";
            double about = b.TerrainAltitude(lat, lon, true);
            var took = System.Diagnostics.Stopwatch.StartNew();
            var ground = new Dictionary<GridCell, double>();
            foreach (var c in PlanGrid.ByDistance(radius + 2 * PlanGrid.CellM))
            {
                var (e, no) = PlanGrid.Middle(c);
                var (la, lo) = PlanGrid.At(lat, lon, e, no, b.Radius);
                ground[c] = Ray(b, la, lo, about);
            }
            double ms = took.Elapsed.TotalMilliseconds * 1000 / ground.Count;
            int unread = ground.Values.Count(double.IsNaN);
            var off = ground.Where(k => !double.IsNaN(k.Value)).Where((k, i) => i % 7 == 0).Select(k =>
            {
                var (e, no) = PlanGrid.Middle(k.Key);
                var (la, lo) = PlanGrid.At(lat, lon, e, no, b.Radius);
                return Math.Abs(k.Value - b.TerrainAltitude(la, lo, true));
            }).ToList();
            double Drop(GridCell c)
            {
                double hi = double.NegativeInfinity, low = double.PositiveInfinity;
                for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        if (!ground.TryGetValue(new GridCell(c.X + x, c.Y + y), out double h) || double.IsNaN(h)) return double.NaN;
                        hi = Math.Max(hi, h);
                        low = Math.Min(low, h);
                    }
                return hi - low;
            }
            // a pad wants its nine cells in the circle
            var places = PlanGrid.ByDistance(radius).Where(c => Enumerable.Range(0, 9).All(i => PlanGrid.Inside(new GridCell(c.X + i % 3 - 1, c.Y + i / 3 - 1), radius)))
                .Select(c => (Cell: c, Drop: Drop(c))).Where(p => !double.IsNaN(p.Drop)).ToList();
            string Share(double limit) => places.Count == 0 ? "none" : $"{100.0 * places.Count(p => p.Drop <= limit) / places.Count:0.0} %";
            string First(double limit)
            {
                int i = places.FindIndex(p => p.Drop <= limit);
                if (i < 0) return "none";
                var (e, no) = PlanGrid.Middle(places[i].Cell);
                return $"{Math.Sqrt(e * e + no * no):0} m off";
            }
            // the ramps: by the full net, on a hundred and fifty of the places spread evenly
            var fit = places.Where(p => p.Drop <= n.ConcreteDropM).ToList();
            int step = Math.Max(1, fit.Count / 150), asked = 0, cliffs = 0, steep = 0, wet = 0, torn = 0;
            for (int i = 0; i < fit.Count; i += step)
            {
                var (e, no) = PlanGrid.Middle(fit[i].Cell);
                var (la, lo) = PlanGrid.At(lat, lon, e, no, b.Radius);
                var shape = PadShape.Of(Net(b, la, lo, about), n.ThickM, n.ThickM, n.RampRun, b.ocean);
                asked++;
                switch (shape.FaultOf(n.ConcreteDropM))
                {
                    case PadFault.Cliff: cliffs++; break;
                    case PadFault.Steep: steep++; break;
                    case PadFault.Water: wet++; break;
                    case PadFault.Unread: torn++; break;
                }
            }
            string firstGood = "none";
            foreach (var p in fit.Take(400))
            {
                var (e, no) = PlanGrid.Middle(p.Cell);
                var (la, lo) = PlanGrid.At(lat, lon, e, no, b.Radius);
                if (PadShape.Of(Net(b, la, lo, about), n.ThickM, n.ThickM, n.RampRun, b.ocean).FaultOf(n.ConcreteDropM) != PadFault.None) continue;
                firstGood = $"{Math.Sqrt(e * e + no * no):0} m off, drop {p.Drop:0.00}";
                break;
            }
            return $"{body} {lat:0.0000},{lon:0.0000} r{radius:0}: levels {b.pqsController?.minLevel}..{b.pqsController?.maxLevel}, rays {ground.Count}, not drawn {unread}, {ms:0.0} ms a 1000; " +
                   $"places {places.Count}: to {n.KitDropM} m {Share(n.KitDropM)}, nearest {First(n.KitDropM)}; to {n.ConcreteDropM} m {Share(n.ConcreteDropM)}, nearest {First(n.ConcreteDropM)}; " +
                   $"least drop {(places.Count == 0 ? double.NaN : places.Min(p => p.Drop)):0.00}; off the formula mean {(off.Count == 0 ? double.NaN : off.Average()):0.00} most {(off.Count == 0 ? double.NaN : off.Max()):0.00}; " +
                   $"the full net of {asked} places to {n.ConcreteDropM} m: cliff {cliffs}, steeper {steep}, wet {wet}, not drawn {torn}; first with ramps down {firstGood}";
        }
    }
}
