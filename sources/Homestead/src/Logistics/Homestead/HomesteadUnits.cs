using System.Globalization;

namespace Homestead
{
    /// <summary>
    /// Depot quantities are the economy model's (ECONOMY.md, section 3; stage 1, А1, Homestead 0.8.0): a whole number is one
    /// STEP of the resource a day — one unit of the game's resource, except the absurdly big ones (EnrichedUranium 1/10 000 of a
    /// unit...; Economy/Units.cfg, Colonies.Units); Power 1 = 1 kW; a kerbal needs 1 LifeSupport and 1 Habitation and gives his
    /// crew points (0★ = 1, L★ = 2L). Recipes, hoppers and containers come from the model (tools/gen_economy.py).
    /// Before 0.8.0 Homestead counted 1/100 of upstream's unit (SCALE = 100, 2026-11-01): saves of that time are not converted —
    /// the new career starts without colonies.
    /// </summary>
    public static class HomesteadUnits
    {
        private static readonly NumberFormatInfo GroupedFormat = new NumberFormatInfo
        {
            NumberGroupSeparator = " ",
            NumberGroupSizes = new[] { 3 },
            NegativeSign = "-",
        };

        /// <summary>A quantity for display, digits grouped by three: 37 000.</summary>
        public static string Format(int quantity)
        {
            return quantity.ToString("#,0", GroupedFormat);
        }

        /// <summary>Parses what the player typed: spaces and group separators are ignored.</summary>
        public static bool TryParse(string text, out int quantity)
        {
            var cleaned = (text ?? string.Empty)
                .Replace(" ", string.Empty)
                .Replace(" ", string.Empty)
                .Replace(",", string.Empty);
            return int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out quantity);
        }
    }
}
