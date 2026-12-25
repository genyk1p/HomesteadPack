using System;
using System.Collections.Generic;
using System.Linq;

// Where the things round the buildings of a base stand: the depot, the floodlight towers, the landing pad's ground (todo/look-around-tz.md).
// No KSP or Unity types, compiled into Homestead.Tests too. The game's side - Construction/SitePlanes.cs (the depot), SiteAround.cs. The
// designer's sketch of the same rules — concepts/around/rules.py: a change here belongs there too. Only here: a ship takes a place by its
// parts, not by whole cells; the depot and the towers keep off the landing pads, the towers — off the fields too.
namespace Homestead.Construction.Core
{
    /// <summary>Metres east and north of the base's centre, as on the plan (<see cref="PlanGrid"/>).</summary>
    public static class AroundRules
    {
        // ------------------------------------------------------------------ the depot

        /// <summary>The deck of the depot, m: its foot on the ground.</summary>
        public const double DepotAcrossM = 9, DepotAlongM = 8.4;

        /// <summary>The cells of the depot's square it may stand in, the first that is free. The middle is the yard: ships are aimed at it and
        /// unload there.</summary>
        public static readonly IList<GridCell> DepotPlots = new[] { new GridCell(0, 1), new GridCell(-1, 0), new GridCell(1, 0), new GridCell(0, -1) };

        /// <summary>The cell of the depot; null — it is not shown. It stays where it is (<paramref name="now"/>; null — nowhere yet) until
        /// something stands there (<paramref name="full"/>); a new place is where nothing stands and nothing goes by
        /// (<paramref name="passed"/>) either.</summary>
        public static GridCell? DepotPlot(GridCell? now, ICollection<GridCell> full, ICollection<GridCell> passed)
        {
            if (now is GridCell n && !full.Contains(n)) return n;
            foreach (var p in DepotPlots)
                if (!full.Contains(p) && !passed.Contains(p)) return p;
            return null;
        }

        /// <summary>The door of the depot looks to the yard: the model is turned by 180° south of it.</summary>
        public static bool DepotTurned(GridCell plot) => plot.Y < 0;

        /// <summary>A part of a ship with its middle there (<paramref name="e"/>, <paramref name="n"/>) stands where the deck would: the part itself is
        /// <see cref="PartM"/> wide about. Not the whole cell: its border is 5 m from the middle of the yard, and a ship in the yard would drive
        /// the depot out of all four.</summary>
        public static bool ShipTakes(GridCell plot, double e, double n)
        {
            var (pe, pn) = PlanGrid.Middle(plot);
            return Math.Abs(e - pe) < DepotAcrossM / 2 + PartM && Math.Abs(n - pn) < DepotAlongM / 2 + PartM;
        }

        public const double PartM = 1;

        /// <summary>A landing pad with its middle there and ramps so wide leaves no room for the depot in the cell.</summary>
        public static bool PadTakes(GridCell plot, (double E, double N, double Reach) pad)
        {
            var (e, n) = PlanGrid.Middle(plot);
            return Math.Abs(pad.E - e) < PadHalfM + pad.Reach + DepotAcrossM / 2 && Math.Abs(pad.N - n) < PadHalfM + pad.Reach + DepotAlongM / 2;
        }

        // ------------------------------------------------------------------ the floodlights

        /// <summary>So many towers a base; so many of them, the nearest to the vessel, give real light.</summary>
        public const int MostTowers = 12, TowersLit = 4;
        /// <summary>The towers of the depot's square stand at (±, ±) this; no other one nearer to a tower than the second; a tower is the third
        /// from the pipes of a camp, the fourth — how far its feet reach, m.</summary>
        const double SquareM = 12.5, ApartM = 28, ClearM = 1.3, FeetM = 2;

        /// <summary>The towers of a base with buildings in the cells <paramref name="built"/> (without the cells of their fields): four in the
        /// depot's square, then at corners of cells that two buildings or more come to, the nearest to the depot first; none on the pipes
        /// <paramref name="spans"/>, at a cell of the <paramref name="fields"/> (the panels reach its very border) or on a landing pad
        /// (<paramref name="pads"/> — their middles, how far their ramps go). Heading — where the back of the tower looks
        /// (its front — to the depot), degrees from the north to the east. No buildings — no towers.</summary>
        public static List<(double E, double N, double Heading)> Towers(IEnumerable<GridCell> built, ICollection<GridCell> fields, IEnumerable<CampNet.Span> spans,
            ICollection<(double E, double N, double Reach)> pads)
        {
            var full = new HashSet<GridCell>(built);
            var towers = new List<(double E, double N)>();
            if (full.Count == 0) return new List<(double, double, double)>();
            bool OffPads((double E, double N) p) => pads.All(a => Math.Max(Math.Abs(a.E - p.E), Math.Abs(a.N - p.N)) >= PadHalfM + a.Reach + FeetM);
            foreach (int e in new[] { 1, -1 })
                foreach (int n in new[] { 1, -1 })
                    if (OffPads((e * SquareM, n * SquareM))) towers.Add((e * SquareM, n * SquareM));
            // the corners are counted in halves of a cell: whole numbers
            var corners = new Dictionary<(int E, int N), int>();
            foreach (var c in full)
                foreach (int e in new[] { 1, -1 })
                    foreach (int n in new[] { 1, -1 })
                    {
                        var at = (2 * c.X + e, 2 * c.Y + n);
                        corners[at] = corners.TryGetValue(at, out int k) ? k + 1 : 1;
                    }
            bool OffFields((int E, int N) c) => !fields.Contains(new GridCell((c.E - 1) / 2, (c.N - 1) / 2)) && !fields.Contains(new GridCell((c.E + 1) / 2, (c.N - 1) / 2))
                                                && !fields.Contains(new GridCell((c.E - 1) / 2, (c.N + 1) / 2)) && !fields.Contains(new GridCell((c.E + 1) / 2, (c.N + 1) / 2));
            const int Edge = 2 * PlanGrid.DepotZoneCells + 1;
            var line = spans.ToList();
            foreach (var kv in corners.OrderBy(k => (long)k.Key.E * k.Key.E + (long)k.Key.N * k.Key.N).ThenBy(k => k.Key.E).ThenBy(k => k.Key.N))
            {
                if (towers.Count >= MostTowers) break;
                if (kv.Value < 2 || Math.Max(Math.Abs(kv.Key.E), Math.Abs(kv.Key.N)) <= Edge || !OffFields(kv.Key)) continue;
                var p = (E: kv.Key.E * PlanGrid.CellM / 2, N: kv.Key.N * PlanGrid.CellM / 2);
                if (towers.All(t => Far(t, p) >= ApartM) && line.All(s => Far(p, s.From, s.To) >= ClearM) && OffPads(p)) towers.Add(p);
            }
            return towers.Select(t => (t.E, t.N, Math.Atan2(t.E, t.N) * 180 / Math.PI)).ToList();
        }

        static double Far((double E, double N) a, (double E, double N) b) => Math.Sqrt((a.E - b.E) * (a.E - b.E) + (a.N - b.N) * (a.N - b.N));

        /// <summary>How far the point is from the piece of a line from <paramref name="a"/> to <paramref name="b"/>.</summary>
        internal static double Far((double E, double N) p, (double E, double N) a, (double E, double N) b)
        {
            double de = b.E - a.E, dn = b.N - a.N, l = de * de + dn * dn;
            double t = l == 0 ? 0 : Math.Max(0, Math.Min(1, ((p.E - a.E) * de + (p.N - a.N) * dn) / l));
            return Far(p, (a.E + t * de, a.N + t * dn));
        }

        // ------------------------------------------------------------------ the landing pad

        /// <summary>Half of the pad's side, m (TerminalRules.PadHalfSideM: a test holds them together).</summary>
        public const double PadHalfM = 10;
        /// <summary>The pad lies on the ground, every point of it over the ground there: the ground is asked by a net of so many points a side, so
        /// many metres apart, its middle the pad's; the pad is this much over it, m.</summary>
        public const int PadPoints = 11;
        public const double PadStepM = 2.5, PadOverM = 0.03;

        /// <summary>Where a point of the net is from the pad's middle, m: <paramref name="i"/> — its number along the side.</summary>
        public static double PadPoint(int i) => (i - (PadPoints - 1) / 2) * PadStepM;

        /// <summary>The ground at a place of the pad between the points of the <paramref name="net"/> (row by row to the north, in a row — to the
        /// east); past its edge — as at the edge.</summary>
        public static double PadGround(double[] net, double east, double north)
        {
            (int, double) Along(double x)
            {
                double at = Math.Max(0, Math.Min(PadPoints - 1, (x - PadPoint(0)) / PadStepM));
                int i = Math.Min(PadPoints - 2, (int)at);
                return (i, at - i);
            }
            var (e, u) = Along(east);
            var (n, w) = Along(north);
            double At(int x, int y) => net[y * PadPoints + x];
            return (At(e, n) * (1 - u) + At(e + 1, n) * u) * (1 - w) + (At(e, n + 1) * (1 - u) + At(e + 1, n + 1) * u) * w;
        }
    }
}
