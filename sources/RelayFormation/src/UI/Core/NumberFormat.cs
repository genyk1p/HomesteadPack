// Copied from FlightSheet 0.4.3 (KSPMods/FlightSheet/src/UI; there from Homestead 0.8.41, same author, GPL v3): the window kit of the
// Homestead windows, so this mod looks like them and does not need Homestead. A fix to the kit belongs in all copies
// (Homestead, NearbyTransfer, FlightSheet, ScanChecklist, LauncherRating, RelayFormation).
using System;
using System.Globalization;

// Numbers in the new Homestead windows (todo/homestead-ui-design.md, «Числа»; skill homestead-ui). No KSP or Unity types
// (Homestead tests the original: Homestead.Tests).
namespace RelayFormation.UI.Core
{
    public static class NumberFormat
    {
        /// <summary>Thousands separator: the no-break space U+00A0 (the game font has no thin spaces).</summary>
        public const char Nbsp = ' ';

        /// <summary>
        /// A number with <paramref name="decimals"/> digits after the point: thousands split by U+00A0, the minus a hyphen
        /// «-» (the font has no U+2212), the decimal mark a comma when <paramref name="comma"/> (Russian) or a point. A value
        /// that rounds to zero has no minus. NaN and infinity give null: the caller shows «нет».
        /// </summary>
        public static string Number(double v, int decimals, bool comma)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return null;
            decimals = Math.Max(0, Math.Min(6, decimals));
            double r = Math.Round(v, decimals, MidpointRounding.AwayFromZero);
            if (r == 0) r = 0;   // no «-0»
            string s = r.ToString("N" + decimals, CultureInfo.InvariantCulture);   // "-1,234.5"
            var chars = s.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] == ',') chars[i] = Nbsp;
                else if (chars[i] == '.') chars[i] = comma ? ',' : '.';
            }
            return new string(chars);
        }

        /// <summary>Whole funds: «412 000», «-29 300».</summary>
        public static string Whole(double v, bool comma) => Number(v, 0, comma);

        /// <summary>A signed change: «+38», «-2,5»; zero without a sign.</summary>
        public static string Signed(double v, int decimals, bool comma)
        {
            string s = Number(v, decimals, comma);
            if (s == null) return null;
            return Math.Round(v, Math.Max(0, decimals), MidpointRounding.AwayFromZero) > 0 ? "+" + s : s;
        }
    }
}
