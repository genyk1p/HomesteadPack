using System;
using System.Collections.Generic;
using System.Linq;

// Where the stations of a field of solar stations away from a base are shown (todo/look-fields-tz.md). No KSP or Unity types, compiled into
// Homestead.Tests too. The game's side - Construction/SitePlanes.cs. The designer's sketch of the same rule — concepts/around/fields.py: a
// change here belongs there too.
namespace Homestead.Construction.Core
{
    /// <summary>
    /// A field (Solar/SolarFields, 7.5) has no plan, only a circle and a list of stations: the cells they are shown in are made up here, of the
    /// grid of a base's plan. Rows two cells deep with a way of one cell between them; a station is a solid block of its row, its own cell in
    /// front, at the way; the nearest to the middle first. The square of 3 × 3 cells round the middle stays empty: a ship may stand there, and
    /// there the pipes go into the ground, as at a depot. A mast of one cell (a pole) keeps an empty cell beside it, or they would shade each
    /// other. Only a look: the work of a station does not ask where it is shown.
    /// </summary>
    public static class FieldRules
    {
        /// <summary>The empty square: this many cells each way from the middle; how deep a row is and how often one comes, cells.</summary>
        const int Yard = PlanGrid.DepotZoneCells, Deep = 2, Every = 3;
        /// <summary>From the middle of a cell to its corner, m.</summary>
        const double CornerM = 7.1;

        /// <summary>The yard is in the row that begins at the cell <paramref name="row"/>.</summary>
        static bool AtYard(int row) => row <= Yard && row + Deep > -Yard;

        static int Floor(int a, int b) => (a >= 0 ? a : a - b + 1) / b * b;

        /// <summary>The cells of every station by its number, the first is its own. <paramref name="wanted"/> — the numbers of the stations in
        /// their order, how many cells each holds; <paramref name="stood"/> — what this gave before in the same flight: those stay where they
        /// are; <paramref name="south"/> — the field is south of the equator: all of it mirrored, for the stations to look north. What finds no
        /// room in the circle of <paramref name="radiusM"/> is left out.</summary>
        public static Dictionary<int, List<GridCell>> Place(IEnumerable<(int Id, int Cells)> wanted, IDictionary<int, List<GridCell>> stood, bool south, double radiusM)
        {
            int s = south ? -1 : 1;
            var all = wanted.Where(w => w.Cells > 0).ToList();
            var numbers = new HashSet<int>(all.Select(w => w.Id));
            var placed = (stood ?? new Dictionary<int, List<GridCell>>()).Where(kv => numbers.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
            // from where to where a row is full
            var rows = new Dictionary<int, (int From, int To)>();
            foreach (var cells in placed.Values)
                foreach (var c in cells)
                {
                    int row = Floor(s * c.Y, Every);
                    var (a, b) = rows.TryGetValue(row, out var has) ? has : (c.X, c.X);
                    rows[row] = (Math.Min(a, c.X), Math.Max(b, c.X + (cells.Count == 1 ? 1 : 0)));
                }
            foreach (int row in rows.Keys.Where(AtYard).ToList()) rows[row] = (Math.Min(rows[row].From, -Yard), Math.Max(rows[row].To, Yard));
            int most = (int)(radiusM / PlanGrid.CellM);
            foreach (var (id, n) in all)
            {
                if (placed.ContainsKey(id)) continue;
                int wide = n == 1 ? 2 : (n + Deep - 1) / Deep;
                (double Far, int Way, int Row, int X, List<GridCell> Cells)? best = null;
                for (int row = Floor(-most, Every); row <= most; row += Every)
                    foreach (var (x, way) in Free(row, wide, rows))
                    {
                        double across = x + way * (wide - 1) / 2.0, deep = row + (Deep - 1) / 2.0, far = Math.Round(Math.Sqrt(across * across + deep * deep), 3);
                        if (best != null && !(far < best.Value.Far || far == best.Value.Far && (way > best.Value.Way || way == best.Value.Way && row < best.Value.Row))) continue;
                        var cells = n == 1 ? new List<GridCell> { new GridCell(Math.Min(x, x + way), row) }
                            : Enumerable.Range(0, n).Select(i => new GridCell(x + way * (i / Deep), row + i % Deep)).ToList();
                        if (cells.All(c => PlanGrid.CellM * Math.Sqrt(c.X * c.X + c.Y * c.Y) + CornerM <= radiusM)) best = (far, way, row, x, cells);
                    }
                if (best == null) continue;
                var (_, w, r, at, block) = best.Value;
                int end = at + w * (wide - 1);
                var (from, to) = rows.TryGetValue(r, out var full) ? full : AtYard(r) ? (-Yard, Yard) : (at, at);
                rows[r] = (Math.Min(from, Math.Min(at, end)), Math.Max(to, Math.Max(at, end)));
                placed[id] = block.Select(c => new GridCell(c.X, s * c.Y)).ToList();
            }
            return placed;
        }

        /// <summary>The places a block of <paramref name="wide"/> cells may take in the row: next to what stands there, on both sides; in an empty
        /// row — at the yard or over the middle. X — its cell nearest to the middle, Way — the way out from it: 1 — east, -1 — west.</summary>
        static IEnumerable<(int X, int Way)> Free(int row, int wide, Dictionary<int, (int From, int To)> rows)
        {
            if (!rows.TryGetValue(row, out var full))
            {
                if (!AtYard(row)) return new[] { (-((wide - 1) / 2), 1) };
                full = (-Yard, Yard);
            }
            return new[] { (full.To + 1, 1), (full.From - 1, -1) };
        }
    }
}
