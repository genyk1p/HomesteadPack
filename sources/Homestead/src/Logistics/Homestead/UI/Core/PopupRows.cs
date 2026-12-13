using System;

namespace Homestead.UI.Core
{
    /// <summary>Which rows of a drop-down list are seen and which one the mouse is on (<c>HsImguiDropdown</c>). Rows count from 0, the
    /// list shows <c>seen</c> of them from <c>first</c>.</summary>
    public static class PopupRows
    {
        /// <summary>How many rows fit into <paramref name="room"/> under the button: all, at most <paramref name="most"/>, and never fewer
        /// than three (or all) — a list at the window's very bottom still opens.</summary>
        public static int Seen(int count, float room, float rowHeight, int most)
        {
            if (count <= 0) return 0;
            int fit = rowHeight > 0 && room > 0 ? (int)(room / rowHeight) : 0;
            return Math.Min(count, Math.Max(Math.Min(fit, most), 3));
        }

        /// <summary>The first row seen after a turn of the wheel, kept inside the list.</summary>
        public static int First(int first, int count, int seen) => Math.Max(0, Math.Min(first, count - seen));

        /// <summary>The first row seen when the list opens: the picked row is among the seen ones, in their middle where it can be.</summary>
        public static int Around(int picked, int count, int seen) => First(picked - seen / 2, count, seen);

        /// <summary>The row <paramref name="y"/> points under the list's top; -1 — none.</summary>
        public static int At(float y, float rowHeight, int first, int count, int seen)
        {
            if (y < 0 || rowHeight <= 0) return -1;
            int row = (int)(y / rowHeight);
            return row < seen && first + row < count ? first + row : -1;
        }
    }
}
