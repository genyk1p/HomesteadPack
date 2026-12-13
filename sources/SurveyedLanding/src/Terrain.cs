using System;
using System.Globalization;
using KSP.Localization;
using SurveyedLanding.Core;

namespace SurveyedLanding
{
    /// <summary>Numbers for the texts: decimal comma in Russian.</summary>
    internal static class Fmt
    {
        /// <summary>The number, or «?» when it is not one (SCANsat failed, nothing counted).</summary>
        public static string Num(double value, int decimals)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return "?";
            string s = value.ToString("F" + decimals, CultureInfo.InvariantCulture);
            return Localizer.CurrentLanguage == "ru" ? s.Replace('.', ',') : s;
        }

        /// <summary>«43° 30' 0" N, 127° 20' 6" W» — as MechJeb's landing guidance takes a target.</summary>
        public static string LatLon(double lat, double lon) => Geo.Dms(lat, true) + ", " + Geo.Dms(Geo.NormLon(lon), false);
    }

    /// <summary>Ground of a body at a point: height, slope, water, biome (the game's own maps).</summary>
    internal static class Terrain
    {
        /// <summary>Height of the ground above sea level, m (the sea bottom under water, negative).</summary>
        public static double Height(CelestialBody body, double lat, double lon) => body.TerrainAltitude(lat, lon, true);

        public static bool Water(CelestialBody body, double height) => body.ocean && height < 1.0;

        /// <summary>Terrain slope at a point, degrees, from heights a distance d to the four sides.</summary>
        public static double Slope(CelestialBody body, double lat, double lon, double d)
        {
            double dLat = d / body.Radius / Geo.Rad;
            double dLon = dLat / Math.Max(Math.Cos(lat * Geo.Rad), 0.05);
            double n = Height(body, lat + dLat, lon);
            double s = Height(body, lat - dLat, lon);
            double e = Height(body, lat, lon + dLon);
            double w = Height(body, lat, lon - dLon);
            double gx = (e - w) / (2.0 * d), gy = (n - s) / (2.0 * d);
            return Math.Atan(Math.Sqrt(gx * gx + gy * gy)) / Geo.Rad;
        }

        /// <summary>The worse slope over the short and the 4x longer base: small bumps and the wider area.</summary>
        public static double SpotSlope(CelestialBody body, double lat, double lon) =>
            Math.Max(Slope(body, lat, lon, Settings.SlopeBaseMetres), Slope(body, lat, lon, Settings.SlopeBaseMetres * 4.0));

        /// <summary>The worst short-base slope on two rings around the point (half the radius and the radius), degrees.</summary>
        public static double Rough(CelestialBody body, double lat, double lon, double radius)
        {
            double worst = 0.0;
            for (int ring = 1; ring <= 2; ring++)
                for (int k = 0; k < 8; k++)
                {
                    Geo.Offset(body.Radius, lat, lon, k * 45.0, radius * ring / 2.0, out double la, out double lo);
                    worst = Math.Max(worst, Slope(body, la, lo, Settings.SlopeBaseMetres));
                }
            return worst;
        }

        /// <summary>
        /// Biome index under a point, as the game finds it for a vessel; 0 for a body without a biome map (one «biome» —
        /// the whole body), -1 if the map has no such colour.
        /// </summary>
        public static int BiomeAt(CelestialBody body, double latDeg, double lonDeg)
        {
            CBAttributeMapSO map = body.BiomeMap;
            if (map == null || map.Attributes == null || map.Attributes.Length <= 1)
                return 0;
            double lat = ((latDeg + 180.0 + 90.0) % 180.0 - 90.0) * Geo.Rad;
            double lon = Geo.NormLon(lonDeg) * Geo.Rad;
            CBAttributeMapSO.MapAttribute att = map.GetAtt(lat, lon);
            for (int i = map.Attributes.Length - 1; i >= 0; i--)
                if (map.Attributes[i] == att)
                    return i;
            return -1;
        }

        public static bool HasBiomes(CelestialBody body) => body.BiomeMap != null && body.BiomeMap.Attributes != null && body.BiomeMap.Attributes.Length > 1;

        public static string BiomeTitle(CelestialBody body, int index)
        {
            if (!HasBiomes(body))
                return body.displayName.LocalizeRemoveGender();
            if (index < 0 || index >= body.BiomeMap.Attributes.Length)
                return "?";
            // the game's grammar mark of a Russian name («полюса^pm») off, as the game shows biome names
            return body.BiomeMap.Attributes[index].displayname.LocalizeRemoveGender();
        }

        /// <summary>
        /// Distance from the point to the nearest other biome, km: steps of 250 m in 8 directions up to the limit (the limit
        /// itself when no edge is nearer). A body without biomes — the limit.
        /// </summary>
        public static double EdgeKm(CelestialBody body, int biome, double lat, double lon, double limitKm)
        {
            if (!HasBiomes(body))
                return limitKm;
            const double step = 250.0;
            double nearest = limitKm * 1000.0;
            for (int k = 0; k < 8; k++)
                for (double d = step; d < nearest; d += step)
                {
                    Geo.Offset(body.Radius, lat, lon, k * 45.0, d, out double la, out double lo);
                    if (BiomeAt(body, la, lo) != biome)
                    {
                        nearest = d;
                        break;
                    }
                }
            return nearest / 1000.0;
        }
    }
}
