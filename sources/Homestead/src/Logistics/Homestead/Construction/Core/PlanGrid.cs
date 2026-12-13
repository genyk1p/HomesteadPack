using System;
using System.Collections.Generic;
using System.Linq;

// The plan of a base (ECONOMY_draft.txt 24.11, Р87–Р89; stage 7, portion 7.2): its circle seen from above as a grid of 10 m cells. No KSP
// or Unity types, compiled into Homestead.Tests too. The game's side — Construction/BasePlan.cs.
namespace Homestead.Construction.Core
{
    /// <summary>A cell of a base's plan: its index east and north of the base's centre (0, 0 — the cell of the centre).</summary>
    public struct GridCell : IEquatable<GridCell>
    {
        public readonly int X, Y;

        public GridCell(int x, int y)
        {
            X = x;
            Y = y;
        }

        public bool Equals(GridCell o) => X == o.X && Y == o.Y;
        public override bool Equals(object obj) => obj is GridCell o && Equals(o);
        public override int GetHashCode() => unchecked(X * 73856093 ^ Y * 19349663);
        public override string ToString() => $"{X},{Y}";
    }

    /// <summary>
    /// Р87: the plan is the base's circle on the plane touching the body at its centre (east, north, metres), cut into cells of
    /// 10 × 10 m (a module's 4 × 8 m and a way round it); the cell of the centre is (0, 0). The plane is the gnomonic one — a point
    /// of it goes to the body along its radius: inside a circle of a kilometre on the smallest body the distortion is far below a
    /// metre, and the poles need nothing of their own (east and north there come from the centre's longitude).
    /// </summary>
    public static class PlanGrid
    {
        /// <summary>Р87: a cell's side, m.</summary>
        public const double CellM = 10;

        /// <summary>Р89 «зона склада у депо»: the cells within this many of the centre's are the depot's and its warehouse's (решено
        /// разработчиком, 7.2: the centre's cell and the eight round it, 30 × 30 m).</summary>
        public const int DepotZoneCells = 1;

        const double Deg = Math.PI / 180;

        /// <summary>The point <paramref name="eastM"/>, <paramref name="northM"/> of the plane of (<paramref name="lat0"/>,
        /// <paramref name="lon0"/>) on a body of <paramref name="radiusM"/>: its latitude and longitude, degrees.</summary>
        public static (double Lat, double Lon) At(double lat0, double lon0, double eastM, double northM, double radiusM)
        {
            Basis(lat0, lon0, out var c, out var e, out var n);
            double x = c[0] * radiusM + e[0] * eastM + n[0] * northM;
            double y = c[1] * radiusM + e[1] * eastM + n[1] * northM;
            double z = c[2] * radiusM + e[2] * eastM + n[2] * northM;
            // atan2, not asin: near a pole asin loses the last digits
            return (Math.Atan2(z, Math.Sqrt(x * x + y * y)) / Deg, Math.Atan2(y, x) / Deg);
        }

        /// <summary>The point (<paramref name="lat"/>, <paramref name="lon"/>) on the plane of (<paramref name="lat0"/>,
        /// <paramref name="lon0"/>), m east and north; NaN — on the body's far half.</summary>
        public static (double East, double North) Local(double lat0, double lon0, double lat, double lon, double radiusM)
        {
            Basis(lat0, lon0, out var c, out var e, out var n);
            var q = Unit(lat, lon);
            double qc = Dot(q, c);
            if (!(qc > 1e-9)) return (double.NaN, double.NaN);
            return (radiusM * Dot(q, e) / qc, radiusM * Dot(q, n) / qc);
        }

        /// <summary>The cell holding the point <paramref name="eastM"/>, <paramref name="northM"/> of the plane.</summary>
        public static GridCell CellAt(double eastM, double northM) =>
            new GridCell((int)Math.Round(eastM / CellM, MidpointRounding.AwayFromZero), (int)Math.Round(northM / CellM, MidpointRounding.AwayFromZero));

        /// <summary>The middle of a cell on the plane, m.</summary>
        public static (double East, double North) Middle(GridCell c) => (c.X * CellM, c.Y * CellM);

        /// <summary>The whole cell lies in the base's circle of <paramref name="radiusM"/> (its farthest corner too).</summary>
        public static bool Inside(GridCell c, double radiusM)
        {
            double fx = (Math.Abs(c.X) + 0.5) * CellM, fy = (Math.Abs(c.Y) + 0.5) * CellM;
            return fx * fx + fy * fy <= radiusM * radiusM;
        }

        /// <summary>Р89: the cell is the depot's and its warehouse's.</summary>
        public static bool DepotZone(GridCell c) => Math.Abs(c.X) <= DepotZoneCells && Math.Abs(c.Y) <= DepotZoneCells;

        /// <summary>A disc of <paramref name="r"/> m round the point <paramref name="eastM"/>, <paramref name="northM"/> touches the
        /// cell (its edge counts).</summary>
        public static bool Touches(GridCell c, double eastM, double northM, double r)
        {
            var (mx, my) = Middle(c);
            double dx = Math.Max(0, Math.Abs(eastM - mx) - CellM / 2), dy = Math.Max(0, Math.Abs(northM - my) - CellM / 2);
            return dx * dx + dy * dy <= Math.Max(0, r) * Math.Max(0, r);
        }

        /// <summary>The cells a disc of <paramref name="r"/> m round the point touches.</summary>
        public static List<GridCell> Covered(double eastM, double northM, double r)
        {
            var list = new List<GridCell>();
            if (double.IsNaN(eastM) || double.IsNaN(northM)) return list;
            r = Math.Max(0, r);
            // a cell more each side: Touches decides (a disc's edge on a cell's edge touches it)
            int x0 = (int)Math.Floor((eastM - r) / CellM + 0.5) - 1, x1 = (int)Math.Ceiling((eastM + r) / CellM - 0.5) + 1;
            int y0 = (int)Math.Floor((northM - r) / CellM + 0.5) - 1, y1 = (int)Math.Ceiling((northM + r) / CellM - 0.5) + 1;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var c = new GridCell(x, y);
                    if (Touches(c, eastM, northM, r)) list.Add(c);
                }
            return list;
        }

        static readonly Dictionary<long, List<GridCell>> Rings = new Dictionary<long, List<GridCell>>();

        /// <summary>Every cell inside a circle of <paramref name="radiusM"/>, the nearest to the centre first (a tie: south to north,
        /// west to east). Kept for each radius (the circle of 1 000 m has about 31 000 cells).</summary>
        public static IReadOnlyList<GridCell> ByDistance(double radiusM)
        {
            radiusM = radiusM > 0 && !double.IsInfinity(radiusM) ? radiusM : 0;
            long key = (long)Math.Round(radiusM * 1000);
            lock (Rings)
            {
                if (Rings.TryGetValue(key, out var have)) return have;
                int n = (int)Math.Ceiling(radiusM / CellM) + 1;
                var cells = new List<GridCell>();
                var keys = new List<long>();
                long side = 2L * n + 1;
                for (int y = -n; y <= n; y++)
                    for (int x = -n; x <= n; x++)
                    {
                        var c = new GridCell(x, y);
                        if (!Inside(c, radiusM)) continue;
                        cells.Add(c);
                        // the distance first, then south to north, west to east — one key, one array sort (a circle of 5 km has
                        // about 785 000 cells)
                        keys.Add(((long)x * x + (long)y * y) * side * side + (y + n) * side + (x + n));
                    }
                var ka = keys.ToArray();
                var ca = cells.ToArray();
                Array.Sort(ka, ca);
                var list = new List<GridCell>(ca);
                Rings[key] = list;
                return list;
            }
        }

        /// <summary>Р88 «система доцентрирует»: the cells within <paramref name="rings"/> of <paramref name="from"/> (a square of
        /// 2 × rings + 1 a side), the nearest to it first (a tie: south to north, west to east).</summary>
        public static List<GridCell> Around(GridCell from, int rings)
        {
            rings = Math.Max(0, rings);
            var list = new List<GridCell>((2 * rings + 1) * (2 * rings + 1));
            for (int dy = -rings; dy <= rings; dy++)
                for (int dx = -rings; dx <= rings; dx++)
                    list.Add(new GridCell(from.X + dx, from.Y + dy));
            return list.OrderBy(c => (long)(c.X - from.X) * (c.X - from.X) + (long)(c.Y - from.Y) * (c.Y - from.Y))
                .ThenBy(c => c.Y).ThenBy(c => c.X).ToList();
        }

        static void Basis(double lat0, double lon0, out double[] c, out double[] e, out double[] n)
        {
            double sl = Math.Sin(lat0 * Deg), cl = Math.Cos(lat0 * Deg), so = Math.Sin(lon0 * Deg), co = Math.Cos(lon0 * Deg);
            c = new[] { cl * co, cl * so, sl };
            e = new[] { -so, co, 0 };
            n = new[] { -sl * co, -sl * so, cl };
        }

        static double[] Unit(double lat, double lon)
        {
            double sl = Math.Sin(lat * Deg), cl = Math.Cos(lat * Deg), so = Math.Sin(lon * Deg), co = Math.Cos(lon * Deg);
            return new[] { cl * co, cl * so, sl };
        }

        static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    }
}
