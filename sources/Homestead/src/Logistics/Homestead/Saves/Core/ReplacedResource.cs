using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Homestead.Saves.Core
{
    /// <summary>
    /// Hydrazine and MonoPropellant are one substance, only MonoPropellant stays in the game (todo/hydrazine-tz.md, 0.9.50). What the saves of the older versions
    /// keep: steps — whole, a step of Hydrazine was 1.004 kg, one of MonoPropellant is 4 kg, — amounts in units, of the same masses, kilograms, which are only renamed.
    /// The tanks themselves are turned over by the fork of KSPIE (Interstellar Fuel Switch). Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class ReplacedResource
    {
        public const string From = "Hydrazine", To = "MonoPropellant";
        /// <summary>1.004 kg / 4 kg.</summary>
        public const double Share = 0.251;
        /// <summary>A tank holds a fifth as many units: 5 litres each instead of 1 (as Interstellar Fuel Switch of the fork turns it over).</summary>
        public const double RoomShare = 0.2;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Down to a whole step: the parts of a sum never come to more than the sum, and what went out never to more than what came in.</summary>
        public static int Steps(int old) => old <= 0 ? 0 : (int)Math.Floor(old * Share + 1e-9);

        /// <summary>«name=amount» items by <paramref name="separator"/>; the amounts of the old resource times <paramref name="share"/> (1 — kilograms), added to the new
        /// one's if it is there. A text without the old resource, or one that does not read, stays as it is.</summary>
        public static string Amounts(string text, char separator, double share)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(From, StringComparison.Ordinal) < 0) return text;
            var items = new List<KeyValuePair<string, double>>();
            foreach (var item in text.Split(separator))
            {
                int eq = item.LastIndexOf('=');
                if (eq <= 0 || !double.TryParse(item.Substring(eq + 1), NumberStyles.Float, Inv, out double v)) return text;
                string name = item.Substring(0, eq);
                Add(items, name == From ? To : name, name == From ? v * share : v);
            }
            return string.Join(separator.ToString(), items.Select(p => p.Key + "=" + p.Value.ToString("R", Inv)).ToArray());
        }

        /// <summary>«name,steps,name,steps», the recipe of a hopper. Empty — nothing is left of it (less than a step); a text that does not read stays.</summary>
        public static string Recipe(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(From, StringComparison.Ordinal) < 0) return text;
            var tokens = text.Split(',');
            if (tokens.Length % 2 != 0) return text;
            var items = new List<KeyValuePair<string, double>>();
            for (int i = 0; i < tokens.Length; i += 2)
            {
                if (!int.TryParse(tokens[i + 1], NumberStyles.Integer, Inv, out int steps)) return text;
                bool old = tokens[i].Trim() == From;
                if (old) steps = Steps(steps);
                if (!old || steps > 0) Add(items, old ? To : tokens[i], steps);
            }
            return string.Join(",", items.Select(p => p.Key + "," + p.Value.ToString(Inv)).ToArray());
        }

        static void Add(List<KeyValuePair<string, double>> items, string name, double v)
        {
            int at = items.FindIndex(p => p.Key == name);
            if (at < 0) items.Add(new KeyValuePair<string, double>(name, v));
            else items[at] = new KeyValuePair<string, double>(name, items[at].Value + v);
        }
    }
}
