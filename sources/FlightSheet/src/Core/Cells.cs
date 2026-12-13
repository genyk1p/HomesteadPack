using System;
using System.Collections.Generic;

// No KSP or Unity types: compiled into FlightSheet.Tests too (tests/FlightSheet.Tests).
namespace FlightSheet.Core
{
    /// <summary>
    /// SCANsat's 1° cell grid: which cells a circle around a point can touch. The same as SurveyedLanding's Geo.CellsAround
    /// (its ban and this mod's «Set target» must agree on what is surveyed); a copy, the two mods do not depend on each other.
    /// </summary>
    public static class Cells
    {
        private const double Rad = Math.PI / 180.0;

        /// <summary>SCANsat's longitude index of a point, 0…359 (as SCANUtil.icLON: lon -180 is 0).</summary>
        public static int Lon(double lon) => ((int)Math.Floor(lon + 180.0) % 360 + 360) % 360;

        /// <summary>SCANsat's latitude index of a point, 0…179 (as SCANUtil.icLAT; the pole itself goes to the last row).</summary>
        public static int Lat(double lat) => Math.Max(0, Math.Min(179, (int)Math.Floor(lat + 90.0)));

        /// <summary>
        /// Every cell of the box from the circle's lowest to its highest latitude, as wide as the circle is at its poleward
        /// edge (a little more than the circle, never less); near a pole the whole row. Pairs (lon index, lat index), each once.
        /// </summary>
        public static List<KeyValuePair<int, int>> Around(double bodyRadius, double latDeg, double lonDeg, double metres)
        {
            var cells = new List<KeyValuePair<int, int>>();
            double dLat = metres / bodyRadius / Rad;
            double south = latDeg - dLat, north = latDeg + dLat;
            int rowFrom = Lat(south), rowTo = Lat(north);
            bool polar = south <= -90.0 || north >= 90.0;
            double edge = Math.Min(90.0, Math.Max(Math.Abs(south), Math.Abs(north)));
            double cos = Math.Cos(edge * Rad);
            double dLon = cos > 1e-9 ? dLat / cos : 360.0;
            bool wholeRow = polar || dLon >= 180.0;
            int colFrom = 0, count = 360;
            if (!wholeRow)
            {
                colFrom = Lon(lonDeg - dLon);
                int colTo = Lon(lonDeg + dLon);
                count = (colTo - colFrom + 360) % 360 + 1;
            }
            for (int row = rowFrom; row <= rowTo; row++)
                for (int k = 0; k < count; k++)
                    cells.Add(new KeyValuePair<int, int>((colFrom + k) % 360, row));
            return cells;
        }
    }
}
