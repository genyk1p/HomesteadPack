using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Bases.Core
{
    public class SiteCandidate
    {
        public double Latitude;
        public double Longitude;
        public double Altitude;
        /// <summary>Slope at the point, degrees (worse of a short and a longer base line).</summary>
        public double Slope;
        /// <summary>Radius of the flat area around the point, metres (0 = not flat even close by).</summary>
        public double FlatRadius;
    }

    /// <summary>
    /// Flat site search (roadmap item 3). Terrain comes in as a height function (metres above datum) so the logic
    /// runs without the game: Homestead.Tests feeds synthetic terrain, the game feeds CelestialBody.TerrainAltitude.
    /// </summary>
    public static class FlatSites
    {
        /// <summary>Ring radii, metres, at which the flat area is measured.</summary>
        public static readonly double[] Rings = { 100, 200, 300, 500, 750, 1000, 1500, 2000, 3000, 5000 };

        private const double ToRad = Math.PI / 180d;
        private const double ToDeg = 180d / Math.PI;

        /// <summary>Point at a distance and bearing (degrees from north) along the surface of a sphere.</summary>
        public static void Offset(double lat, double lon, double bearing, double distance, double bodyRadius,
            out double lat2, out double lon2)
        {
            var d = distance / bodyRadius;
            var la1 = lat * ToRad;
            var lo1 = lon * ToRad;
            var b = bearing * ToRad;
            var la2 = Math.Asin(Math.Sin(la1) * Math.Cos(d) + Math.Cos(la1) * Math.Sin(d) * Math.Cos(b));
            var lo2 = lo1 + Math.Atan2(Math.Sin(b) * Math.Sin(d) * Math.Cos(la1), Math.Cos(d) - Math.Sin(la1) * Math.Sin(la2));
            lat2 = la2 * ToDeg;
            lon2 = (lo2 * ToDeg + 540d) % 360d - 180d;
        }

        /// <summary>Terrain slope at a point, degrees, from heights a distance d to the four sides.</summary>
        public static double Slope(Func<double, double, double> height, double lat, double lon, double bodyRadius, double d)
        {
            Offset(lat, lon, 0, d, bodyRadius, out var nLat, out var nLon);
            Offset(lat, lon, 180, d, bodyRadius, out var sLat, out var sLon);
            Offset(lat, lon, 90, d, bodyRadius, out var eLat, out var eLon);
            Offset(lat, lon, 270, d, bodyRadius, out var wLat, out var wLon);
            var gy = (height(nLat, nLon) - height(sLat, sLon)) / (2d * d);
            var gx = (height(eLat, eLon) - height(wLat, wLon)) / (2d * d);
            return Math.Atan(Math.Sqrt(gx * gx + gy * gy)) * ToDeg;
        }

        /// <summary>
        /// Largest ring radius (up to <paramref name="maxRadius"/>) out to which every point of every ring (8
        /// directions) is within <paramref name="maxSlope"/> degrees of the centre's height, seen from the centre.
        /// </summary>
        public static double FlatRadius(Func<double, double, double> height, double lat, double lon, double bodyRadius,
            double maxSlope, double maxRadius)
        {
            var h0 = height(lat, lon);
            var limit = Math.Tan(maxSlope * ToRad);
            var flat = 0d;
            foreach (var r in Rings)
            {
                if (r > maxRadius)
                    break;
                for (var i = 0; i < 8; i++)
                {
                    Offset(lat, lon, i * 45d, r, bodyRadius, out var la, out var lo);
                    if (Math.Abs(height(la, lo) - h0) / r > limit)
                        return flat;
                }
                flat = r;
            }
            return flat;
        }

        /// <summary>
        /// Flattest sites among the given points (cell centres of a biome): a coarse slope pass over all points
        /// (at most <paramref name="maxPoints"/>), a closer look around the best ones, then the flat radius.
        /// Sites closer than <paramref name="spacing"/> metres to a better one are dropped. Best first: biggest flat
        /// radius, then smallest slope.
        /// </summary>
        public static List<SiteCandidate> Find(
            IList<KeyValuePair<double, double>> points,
            Func<double, double, double> height,
            Func<double, double, bool> usable,
            double bodyRadius, double maxSlope, double maxRadius,
            int maxPoints = 600, int refine = 60, int count = 10, double spacing = 2000)
        {
            var stride = Math.Max(1, points.Count / Math.Max(1, maxPoints));
            var coarse = new List<SiteCandidate>();
            for (var i = 0; i < points.Count; i += stride)
            {
                var p = points[i];
                var site = Measure(height, usable, p.Key, p.Value, bodyRadius);
                if (site != null)
                    coarse.Add(site);
            }
            coarse.Sort((a, b) => a.Slope.CompareTo(b.Slope));

            // Closer look: the flattest point of a 5×5 grid (0.2° apart) around each of the best cells.
            var refined = new List<SiteCandidate>();
            foreach (var centre in coarse.Take(refine))
            {
                var best = centre;
                for (var a = -2; a <= 2; a++)
                {
                    for (var b = -2; b <= 2; b++)
                    {
                        if (a == 0 && b == 0)
                            continue;
                        var cosLat = Math.Max(Math.Cos(centre.Latitude * ToRad), 0.05);
                        var site = Measure(height, usable, centre.Latitude + a * 0.2, centre.Longitude + b * 0.2 / cosLat, bodyRadius);
                        if (site != null && site.Slope < best.Slope)
                            best = site;
                    }
                }
                best.FlatRadius = FlatRadius(height, best.Latitude, best.Longitude, bodyRadius, maxSlope, maxRadius);
                refined.Add(best);
            }

            var ordered = refined
                .OrderByDescending(s => s.FlatRadius)
                .ThenBy(s => s.Slope)
                .ToList();
            var result = new List<SiteCandidate>();
            foreach (var site in ordered)
            {
                if (result.Any(r => BaseGeometry.SurfaceDistance(r.Latitude, r.Longitude, site.Latitude, site.Longitude, bodyRadius) < spacing))
                    continue;
                result.Add(site);
                if (result.Count >= count)
                    break;
            }
            return result;
        }

        private static SiteCandidate Measure(Func<double, double, double> height, Func<double, double, bool> usable,
            double lat, double lon, double bodyRadius)
        {
            if (lat <= -89d || lat >= 89d)
                return null;
            lon = (lon + 540d) % 360d - 180d;
            if (!usable(lat, lon))
                return null;
            var small = Slope(height, lat, lon, bodyRadius, 100);
            var large = Slope(height, lat, lon, bodyRadius, 400);
            return new SiteCandidate
            {
                Latitude = lat,
                Longitude = lon,
                Altitude = height(lat, lon),
                Slope = Math.Max(small, large),
            };
        }
    }
}
