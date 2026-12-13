using System;
using System.Collections.Generic;
using System.Globalization;

namespace SurveyedLanding.Core
{
    /// <summary>A unit vector of a point on a sphere (body-fixed: x to lon 0, y to lon 90° E, z to the north pole).</summary>
    public struct Unit
    {
        public double X, Y, Z;

        public static Unit Of(double latDeg, double lonDeg)
        {
            double la = latDeg * Geo.Rad, lo = lonDeg * Geo.Rad;
            double c = Math.Cos(la);
            return new Unit { X = c * Math.Cos(lo), Y = c * Math.Sin(lo), Z = Math.Sin(la) };
        }

        public double Dot(Unit o) => X * o.X + Y * o.Y + Z * o.Z;
    }

    /// <summary>Sphere geometry and SCANsat's 1° cell grid, without the game: the unit tests run it.</summary>
    public static class Geo
    {
        public const double Rad = Math.PI / 180.0;

        /// <summary>Longitude in [-180, 180).</summary>
        public static double NormLon(double lon) => ((lon + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;

        /// <summary>SCANsat's longitude index of a point, 0…359 (as SCANUtil.icLON: lon -180 is 0).</summary>
        public static int CellLon(double lon) => ((int)Math.Floor(lon + 180.0) % 360 + 360) % 360;

        /// <summary>SCANsat's latitude index of a point, 0…179 (as SCANUtil.icLAT; the pole itself goes to the last row).</summary>
        public static int CellLat(double lat) => Math.Max(0, Math.Min(179, (int)Math.Floor(lat + 90.0)));

        /// <summary>Centre of a SCANsat cell, degrees.</summary>
        public static double CellCentreLat(int ilat) => ilat - 89.5;
        public static double CellCentreLon(int ilon) => ilon - 179.5;

        /// <summary>Great-circle distance between two points, m.</summary>
        public static double Distance(double radius, double lat1, double lon1, double lat2, double lon2)
        {
            double la1 = lat1 * Rad, la2 = lat2 * Rad;
            double dla = la2 - la1, dlo = (lon2 - lon1) * Rad;
            double h = Math.Sin(dla / 2) * Math.Sin(dla / 2) + Math.Cos(la1) * Math.Cos(la2) * Math.Sin(dlo / 2) * Math.Sin(dlo / 2);
            return 2.0 * radius * Math.Asin(Math.Min(1.0, Math.Sqrt(h)));
        }

        /// <summary>Distance between two unit vectors on a sphere of the radius, m.</summary>
        public static double Distance(double radius, Unit a, Unit b) => radius * Math.Acos(Math.Max(-1.0, Math.Min(1.0, a.Dot(b))));

        /// <summary>The point a distance away along a bearing (0 north, 90 east), degrees.</summary>
        public static void Offset(double radius, double latDeg, double lonDeg, double bearingDeg, double metres,
            out double lat, out double lon)
        {
            double d = metres / radius, b = bearingDeg * Rad, la = latDeg * Rad, lo = lonDeg * Rad;
            double la2 = Math.Asin(Math.Sin(la) * Math.Cos(d) + Math.Cos(la) * Math.Sin(d) * Math.Cos(b));
            double lo2 = lo + Math.Atan2(Math.Sin(b) * Math.Sin(d) * Math.Cos(la), Math.Cos(d) - Math.Sin(la) * Math.Sin(la2));
            lat = la2 / Rad;
            lon = NormLon(lo2 / Rad);
        }

        /// <summary>
        /// SCANsat cells a circle of the radius around a point can touch: every cell of the box from the circle's lowest to its
        /// highest latitude, as wide as the circle is at its poleward edge (a little more than the circle, never less). Near a
        /// pole the whole row. Pairs (lon index, lat index), each once.
        /// </summary>
        public static List<KeyValuePair<int, int>> CellsAround(double bodyRadius, double latDeg, double lonDeg, double metres)
        {
            var cells = new List<KeyValuePair<int, int>>();
            double dLat = metres / bodyRadius / Rad;
            double south = latDeg - dLat, north = latDeg + dLat;
            int rowFrom = CellLat(south), rowTo = CellLat(north);
            bool polar = south <= -90.0 || north >= 90.0;
            double edge = Math.Min(90.0, Math.Max(Math.Abs(south), Math.Abs(north)));
            double cos = Math.Cos(edge * Rad);
            double dLon = cos > 1e-9 ? dLat / cos : 360.0;
            bool wholeRow = polar || dLon >= 180.0;
            int colFrom = 0, count = 360;
            if (!wholeRow)
            {
                colFrom = CellLon(lonDeg - dLon);
                int colTo = CellLon(lonDeg + dLon);
                count = (colTo - colFrom + 360) % 360 + 1;
            }
            for (int row = rowFrom; row <= rowTo; row++)
                for (int k = 0; k < count; k++)
                    cells.Add(new KeyValuePair<int, int>((colFrom + k) % 360, row));
            return cells;
        }

        /// <summary>Speed at the surface of a fall without thrust from radius r at speed v (vis-viva), m/s.</summary>
        public static double ImpactSpeed(double mu, double r, double v, double surfaceRadius) =>
            Math.Sqrt(Math.Max(0.0, v * v + 2.0 * mu * (1.0 / surfaceRadius - 1.0 / r)));

        /// <summary>
        /// Δv to move the landing point sideways by a distance in the time left: speed up across and stop again, m/s.
        /// No time left (or less than a second) — infinite.
        /// </summary>
        public static double DivertDv(double metres, double seconds) => seconds > 1.0 ? 2.0 * metres / seconds : double.PositiveInfinity;

        /// <summary>
        /// Degrees, minutes, seconds as MechJeb's landing guidance takes them: «43° 30' 0" N»; seconds whole, 60 carried up.
        /// </summary>
        public static string Dms(double deg, bool latitude)
        {
            string hemi = latitude ? (deg < 0 ? "S" : "N") : (deg < 0 ? "W" : "E");
            long total = (long)Math.Round(Math.Abs(deg) * 3600.0);
            long d = total / 3600, m = total / 60 % 60, s = total % 60;
            return string.Format(CultureInfo.InvariantCulture, "{0}° {1}' {2}\" {3}", d, m, s, hemi);
        }
    }
}
