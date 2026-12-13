using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace LauncherRating.Core
{
    /// <summary>The name of a saved launcher and the line of its description (todo/launcher-rating-tz.md, items 3–4).</summary>
    public static class Naming
    {
        /// <summary>The name for <paramref name="tonnes"/> by the template of the game's language: «Ракетоноситель_90т» /
        /// «Launcher_90t».</summary>
        public static string Base(int tonnes, bool ru) =>
            (ru ? "Ракетоноситель_" : "Launcher_") + tonnes.ToString(CultureInfo.InvariantCulture) + (ru ? "т" : "t");

        /// <summary>The name to save under: the base one if no file of the folder has it, else the next version after the
        /// highest there — «_v2», «_v3»… (a deleted middle version is not reused). <paramref name="existing"/> — the names
        /// of the folder's crafts without «.craft»; letter case is ignored, as by the Windows file system.</summary>
        public static string Next(string baseName, IEnumerable<string> existing)
        {
            int highest = 0;
            string prefix = baseName + "_v";
            foreach (var name in existing ?? Enumerable.Empty<string>())
            {
                if (name == null) continue;
                if (string.Equals(name, baseName, StringComparison.OrdinalIgnoreCase))
                    highest = Math.Max(highest, 1);
                else if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                         && int.TryParse(name.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v >= 1)
                    highest = Math.Max(highest, v);
            }
            return highest == 0 ? baseName : prefix + (highest + 1).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>A rating line of either language, as <see cref="WithLine"/> writes it: «Выводит 90 т на круговую 100 км…» /
        /// «Lifts 90 t to a 100 km circular orbit…».</summary>
        public static readonly Regex RatingLine = new Regex(@"^\s*(Выводит\s+(?<t>\d+)\s*т\s+на\s+круговую|Lifts\s+(?<t>\d+)\s*t\s+to\s+a\s+\d+\s*km\s+circular)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The line break of a description inside a craft file: ShipConstruct.SaveShip writes «\n» as «¨» (U+00A8),
        /// LoadShip reads it back.</summary>
        public const char FileLineBreak = '\u00A8';

        /// <summary>The tonnes of the first rating line of <paramref name="description"/> (either language; as typed in the
        /// editor or as read from a craft file, with «¨» for line breaks); −1 — no rating line.</summary>
        public static int TonnesOf(string description)
        {
            if (string.IsNullOrEmpty(description)) return -1;
            foreach (var line in description.Replace(FileLineBreak, '\n').Replace("\r\n", "\n").Split('\n'))
            {
                var m = RatingLine.Match(line);
                if (m.Success && int.TryParse(m.Groups["t"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int t)) return t;
            }
            return -1;
        }

        /// <summary>The description with the rating <paramref name="line"/>: in place of the first rating line written
        /// before (others of them dropped), else added at the end. The player's own text is kept.</summary>
        public static string WithLine(string description, string line)
        {
            var lines = (description ?? "").Replace("\r\n", "\n").Split('\n').ToList();
            bool placed = false;
            var result = new List<string>();
            foreach (var l in lines)
            {
                if (RatingLine.IsMatch(l))
                {
                    if (!placed) result.Add(line);
                    placed = true;
                }
                else result.Add(l);
            }
            // Trailing empty lines go: the rating line closes the text.
            while (result.Count > 0 && string.IsNullOrWhiteSpace(result[result.Count - 1])) result.RemoveAt(result.Count - 1);
            if (!placed) result.Add(line);
            return string.Join("\n", result);
        }
    }
}
