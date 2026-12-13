using System;
using System.Collections.Generic;

// Vessels on a base's plan (ECONOMY_draft.txt 24.11, Р89, Р92; stage 7, portion 7-2в): the size of a vessel on the ground and where
// «Отнести» sets it. No KSP or Unity types, compiled into Homestead.Tests too. The game's side — Construction/BasePlan.cs, JobsCarry.cs.
namespace Homestead.Construction.Core
{
    /// <summary>
    /// Р89 «незагруженные — по координатам и размеру, записанному при выгрузке»: the ground a vessel holds round its own point (its
    /// latitude and longitude), m east and north on the plane there — the box of its parts' places, each part's disc taken in. Recorded
    /// while the vessel is loaded and on the ground; an unloaded vessel holds the cells of the box round its place.
    /// </summary>
    public struct Footprint : IEquatable<Footprint>
    {
        /// <summary>A box wider than this, m, is no vessel's (a part's place read wrong): not kept.</summary>
        public const double MaxSideM = 2000;

        public readonly double E0, E1, N0, N1;

        public Footprint(double e0, double e1, double n0, double n1)
        {
            E0 = e0;
            E1 = e1;
            N0 = n0;
            N1 = n1;
        }

        /// <summary>Finite, not turned inside out, not wider than <see cref="MaxSideM"/>.</summary>
        public bool Valid =>
            Finite(E0) && Finite(E1) && Finite(N0) && Finite(N1) && E0 <= E1 && N0 <= N1 && E1 - E0 <= MaxSideM && N1 - N0 <= MaxSideM;

        static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>The box of the parts' places (m east and north of the vessel's point; a place not finite passes) with a disc of
        /// <paramref name="partM"/> m round each; null — no part placed, or the box is no vessel's.</summary>
        public static Footprint? Of(IEnumerable<(double East, double North)> parts, double partM)
        {
            double e0 = double.PositiveInfinity, e1 = double.NegativeInfinity, n0 = double.PositiveInfinity, n1 = double.NegativeInfinity;
            partM = Math.Max(0, partM);
            foreach (var (e, n) in parts ?? Array.Empty<(double, double)>())
            {
                if (!Finite(e) || !Finite(n)) continue;
                e0 = Math.Min(e0, e - partM);
                e1 = Math.Max(e1, e + partM);
                n0 = Math.Min(n0, n - partM);
                n1 = Math.Max(n1, n + partM);
            }
            var f = new Footprint(e0, e1, n0, n1);
            return f.Valid ? f : (Footprint?)null;
        }

        public bool Equals(Footprint o) => E0 == o.E0 && E1 == o.E1 && N0 == o.N0 && N1 == o.N1;
        public override bool Equals(object obj) => obj is Footprint o && Equals(o);
        public override int GetHashCode() => unchecked(E0.GetHashCode() * 31 ^ E1.GetHashCode() * 17 ^ N0.GetHashCode() * 7 ^ N1.GetHashCode());
        public override string ToString() => $"{E0:0.#}..{E1:0.#} E, {N0:0.#}..{N1:0.#} N";
    }

    /// <summary>Р89, Р92: the cells a vessel holds and the place «Отнести» finds for it.</summary>
    public static class CarryRules
    {
        /// <summary>The cells of the plan the box <paramref name="f"/> round the point <paramref name="eastM"/>,
        /// <paramref name="northM"/> touches (its edge on a cell's edge counts).</summary>
        public static List<GridCell> Covered(double eastM, double northM, Footprint f)
        {
            var list = new List<GridCell>();
            if (double.IsNaN(eastM) || double.IsNaN(northM) || double.IsInfinity(eastM) || double.IsInfinity(northM) || !f.Valid) return list;
            double c = PlanGrid.CellM;
            // a cell [x·10 − 5, x·10 + 5] touches the box [a, b] when x·10 − 5 ≤ b and x·10 + 5 ≥ a
            int x0 = (int)Math.Ceiling((eastM + f.E0 - c / 2) / c), x1 = (int)Math.Floor((eastM + f.E1 + c / 2) / c);
            int y0 = (int)Math.Ceiling((northM + f.N0 - c / 2) / c), y1 = (int)Math.Floor((northM + f.N1 + c / 2) / c);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    list.Add(new GridCell(x, y));
            return list;
        }

        /// <summary>
        /// Р92 «переносит его по координатам на ближайшую свободную клетку вне строек»: the shift, whole cells east and north, nearest
        /// to none (a tie: south to north, west to east) that sets every cell of <paramref name="cells"/> (the ones the vessel holds)
        /// on a cell where <paramref name="fits"/> (inside the base's circle and free); no longer than <paramref name="rings"/> cells.
        /// Null — none; no cells — none either (nothing to set).
        /// </summary>
        public static GridCell? Shift(IList<GridCell> cells, Func<GridCell, bool> fits, int rings)
        {
            if (cells == null || cells.Count == 0 || fits == null) return null;
            long most = (long)rings * rings;
            foreach (var s in PlanGrid.Around(new GridCell(0, 0), rings))
            {
                if (s.X == 0 && s.Y == 0) continue;
                // Around is a square, the nearest first: past its inscribed circle every shift is longer than allowed
                if ((long)s.X * s.X + (long)s.Y * s.Y > most) break;
                bool all = true;
                foreach (var c in cells)
                    if (!fits(new GridCell(c.X + s.X, c.Y + s.Y)))
                    {
                        all = false;
                        break;
                    }
                if (all) return s;
            }
            return null;
        }
    }
}
