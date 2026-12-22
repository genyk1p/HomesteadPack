using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// Modules that take more ground than a cell of the plan (7.5; ECONOMY_draft.txt 24.11 Р88; the economy's answer to Д-build-7, 2026-12-12):
// no KSP or Unity types, compiled into Homestead.Tests too. The game's side — Construction/BasePlan.cs.
namespace Homestead.Construction.Core
{
    /// <summary>The ground a solar station takes on a body, cells of the plan: a fixed one, one that follows the Sun.</summary>
    public struct StationCells
    {
        public int Fixed, Tracking;
    }

    /// <summary>
    /// The field of a module: the cells it holds round its own — a reactor's radiators, the rest of a solar station's panels; no slab
    /// under them. They are the free cells nearest to the module's, so the field flows round what stands there (решено разработчиком,
    /// 7.5), looked for in a square of twice the radius a round field would have each way: past that there is no room.
    /// </summary>
    public static class AreaRules
    {
        /// <summary>A station this near to a pole (degrees of latitude) stands on masts, the Sun along the horizon: one cell (Р88 «мачта
        /// полюса — одна клетка»; the bound — решено разработчиком, 7.5).</summary>
        public const double PoleLatitude = 85;

        static readonly Dictionary<int, List<GridCell>> Near = new Dictionary<int, List<GridCell>>();

        /// <summary>The cells of a field of <paramref name="count"/> cells round <paramref name="core"/>, the nearest of those
        /// <paramref name="free"/> first; fewer than asked — there is no room.</summary>
        public static List<GridCell> Field(GridCell core, int count, Func<GridCell, bool> free)
        {
            var field = new List<GridCell>();
            if (count <= 0) return field;
            int rings = (int)Math.Ceiling(2 * Math.Sqrt(count / Math.PI)) + 1;
            if (!Near.TryGetValue(rings, out var near)) Near[rings] = near = PlanGrid.Around(new GridCell(0, 0), rings);
            foreach (var d in near)
            {
                var c = new GridCell(core.X + d.X, core.Y + d.Y);
                if (d.X == 0 && d.Y == 0 || !free(c)) continue;
                field.Add(c);
                if (field.Count == count) break;
            }
            return field;
        }

        /// <summary>«3,4 3,5 -1,0» — a field in the save.</summary>
        public static string Text(IEnumerable<GridCell> cells) =>
            string.Join(" ", cells.Select(c => c.X.ToString(CultureInfo.InvariantCulture) + "," + c.Y.ToString(CultureInfo.InvariantCulture)).ToArray());

        /// <summary>The field of the save; null or "" — none; false — it does not read.</summary>
        public static bool TryParse(string text, out List<GridCell> cells)
        {
            cells = new List<GridCell>();
            foreach (string item in (text ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var xy = item.Split(',');
                if (xy.Length != 2 || !int.TryParse(xy[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int x)
                    || !int.TryParse(xy[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int y)) return false;
                cells.Add(new GridCell(x, y));
            }
            return true;
        }
    }
}
