using System;
using System.Globalization;

namespace Homestead.Ships.Core
{
    /// <summary>
    /// The type of a copy in an edit of a ship of the store (RefitCopy.Type, РЕД3): «name», «name@size» (TweakScale) and, for a battery
    /// whose cells are chosen in the editor, «…#fill» (БТ-К1): another size or another fill is another part — the old copy is scrap, the new
    /// one is bought. Lives only while an edit is counted: no save, counter or order holds it.
    /// </summary>
    public static class CopyType
    {
        /// <param name="scale">NaN — the part has no size of its own.</param>
        /// <param name="fill">Null or empty — the part has no choice of cells.</param>
        public static string Make(string name, double scale, string fill) =>
            name + (double.IsNaN(scale) ? "" : "@" + Math.Round(scale, 4).ToString("R", CultureInfo.InvariantCulture)) +
            (string.IsNullOrEmpty(fill) ? "" : "#" + fill);

        /// <summary>The part's name.</summary>
        public static string Name(string type) => type.Split('@', '#')[0];

        /// <summary>The fill, or null.</summary>
        public static string Fill(string type)
        {
            int i = type.IndexOf('#');
            return i < 0 ? null : type.Substring(i + 1);
        }
    }
}
