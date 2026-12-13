using System;
using System.Collections.Generic;
using SCANsat;

namespace FlightSheet
{
    internal sealed class Spot
    {
        public double Lat, Lon, Altitude, Slope;
    }

    /// <summary>Scanned part of one biome and the landing spots found in it (spots are searched when first asked for).</summary>
    internal sealed class BiomeArea
    {
        public int Biome;
        /// <summary>Centres of SCANsat 1° cells with biome data, in this biome: (lat, lon).</summary>
        public readonly List<KeyValuePair<double, double>> Cells = new List<KeyValuePair<double, double>>();
        /// <summary>
        /// The cells where an autopilot may land (<see cref="Landing.HiResAround"/>): with SurveyedLanding's ban, only those
        /// with SCANsat's high-resolution altimetry; spots are searched only here. Without the ban — all <see cref="Cells"/>.
        /// </summary>
        public readonly List<KeyValuePair<double, double>> LandCells = new List<KeyValuePair<double, double>>();
        public int NorthCells;
        public List<Spot> Spots;
        /// <summary>Spots already given to MechJeb, the next press gives another one.</summary>
        public readonly List<Spot> Used = new List<Spot>();
        public bool North => NorthCells * 2 >= Cells.Count;
    }

    /// <summary>SCANsat biome coverage of a body and landing spot search in it.</summary>
    internal static class Landing
    {
        private static int _biomeType = -1, _hiResType = -1;

        /// <summary>SCANsat's "Biome" scan type, or 0 if this SCANsat does not know it.</summary>
        public static int BiomeType
        {
            get
            {
                if (_biomeType < 0)
                {
                    try { _biomeType = SCANUtil.GetSCANtype("Biome"); }
                    catch (Exception e)
                    {
                        _biomeType = 0;
                        Log.Error($"SCANsat has no Biome scan type: {e.Message}");
                    }
                }
                return _biomeType;
            }
        }

        /// <summary>
        /// SCANsat's "AltimetryHiRes" scan type, or 0 if this SCANsat does not know it (then spots are not limited by it).
        /// A spot is only where the high-resolution altimetry is: SurveyedLanding does not let an autopilot land elsewhere
        /// (todo/surveyed-landing-tz.md, item 6).
        /// </summary>
        public static int HiResType
        {
            get
            {
                if (_hiResType < 0)
                {
                    try { _hiResType = SCANUtil.GetSCANtype("AltimetryHiRes"); }
                    catch (Exception e)
                    {
                        _hiResType = 0;
                        Log.Error($"SCANsat has no AltimetryHiRes scan type: {e.Message}");
                    }
                }
                return _hiResType;
            }
        }

        /// <summary>
        /// SurveyedLanding's ban is on (its node SURVEYED_LANDING in the game database, Enabled not false) on this body (not the
        /// home one), and this SCANsat knows the scan: then a landing spot needs high-resolution altimetry around it.
        /// </summary>
        public static bool Restricted(CelestialBody body) => Ban.Active && HiResType != 0 && body != FlightGlobals.GetHomeBody();

        /// <summary>
        /// The point and the ground <see cref="Ban.MarginKm"/> around it have SCANsat's high-resolution altimetry, or the ban is
        /// off here. The same rule as SurveyedLanding's ban, so «Set target» never gives a target it refuses.
        /// </summary>
        public static bool HiResAround(CelestialBody body, double lat, double lon)
        {
            if (!Restricted(body))
                return true;
            foreach (KeyValuePair<int, int> cell in Core.Cells.Around(body.Radius, lat, lon, Ban.MarginKm * 1000.0))
                if (!SCANUtil.isCovered(cell.Key, cell.Value, body, HiResType))
                    return false;
            return true;
        }

        /// <summary>Biome scan of the body, %.</summary>
        public static double Coverage(CelestialBody body)
        {
            if (BiomeType == 0)
                return 0.0;
            try { return SCANUtil.GetCoverage(BiomeType, body); }
            catch (Exception e)
            {
                Log.Error($"SCANsat coverage failed: {e.Message}");
                return 0.0;
            }
        }

        /// <summary>
        /// Scanned cells of every biome. Only cells SCANsat has biome data for: the player knows what is there. Those where an
        /// autopilot may land (<see cref="BiomeArea.LandCells"/>) apart.
        /// </summary>
        public static Dictionary<int, BiomeArea> Areas(BodyModel model)
        {
            var areas = new Dictionary<int, BiomeArea>();
            if (BiomeType == 0 || !model.HasBiomes)
                return areas;
            CelestialBody body = model.Body;
            bool restricted = Restricted(body);
            for (int la = 0; la < 180; la++)
            {
                double lat = la - 89.5;
                for (int lo = 0; lo < 360; lo++)
                {
                    double lon = lo - 179.5;
                    if (!SCANUtil.isCovered(lon, lat, body, BiomeType))
                        continue;
                    int biome = model.BiomeAt(lat, lon);
                    if (biome < 0)
                        continue;
                    if (!areas.TryGetValue(biome, out BiomeArea area))
                        areas[biome] = area = new BiomeArea { Biome = biome };
                    area.Cells.Add(new KeyValuePair<double, double>(lat, lon));
                    if (!restricted || SCANUtil.isCovered(lon, lat, body, HiResType))
                        area.LandCells.Add(new KeyValuePair<double, double>(lat, lon));
                    if (lat > 0.0)
                        area.NorthCells++;
                }
            }
            return areas;
        }

        /// <summary>
        /// Flattest dry spots of the biome, best first: scanned cells away from the biome's edge, slope measured over a
        /// short and a 4x longer distance (the worse of the two), a small preference for low latitudes.
        /// </summary>
        public static List<Spot> FindSpots(BodyModel model, BiomeArea area)
        {
            var scored = new List<KeyValuePair<double, Spot>>();
            int stride = Math.Max(1, area.LandCells.Count / Math.Max(1, Settings.MaxSpotCells));
            for (int i = 0; i < area.LandCells.Count; i += stride)
            {
                KeyValuePair<double, double> cell = area.LandCells[i];
                if (Score(model, area.Biome, cell.Key, cell.Value, 0.4, out Spot spot, out double score))
                    scored.Add(new KeyValuePair<double, Spot>(score, spot));
            }
            scored.Sort((a, b) => a.Key.CompareTo(b.Key));

            // Look closer around the best cells: the flattest point of a 5x5 grid inside the cell.
            var refined = new List<KeyValuePair<double, Spot>>();
            for (int i = 0; i < scored.Count && i < 15; i++)
            {
                Spot centre = scored[i].Value;
                KeyValuePair<double, Spot> bestHere = scored[i];
                for (int a = -2; a <= 2; a++)
                    for (int b = -2; b <= 2; b++)
                    {
                        if (a == 0 && b == 0)
                            continue;
                        if (Score(model, area.Biome, centre.Lat + a * 0.2, centre.Lon + b * 0.2, 0.2, out Spot spot, out double score) && score < bestHere.Key)
                            bestHere = new KeyValuePair<double, Spot>(score, spot);
                    }
                refined.Add(bestHere);
            }
            for (int i = 15; i < scored.Count; i++)
                refined.Add(scored[i]);
            refined.Sort((a, b) => a.Key.CompareTo(b.Key));

            var spots = new List<Spot>();
            foreach (KeyValuePair<double, Spot> pair in refined)
                spots.Add(pair.Value);
            return spots;
        }

        private static bool Score(BodyModel model, int biome, double lat, double lon, double edgeDeg, out Spot spot, out double score)
        {
            spot = null;
            score = double.MaxValue;
            if (lat <= -89.0 || lat >= 89.0)
                return false;
            lon = (lon + 540.0) % 360.0 - 180.0;
            if (model.BiomeAt(lat, lon) != biome)
                return false;
            CelestialBody body = model.Body;
            double alt = body.TerrainAltitude(lat, lon, true);
            if (body.ocean && alt < 1.0)
                return false;   // water
            if (!HiResAround(body, lat, lon))
                return false;   // the margin around is not surveyed

            double small = Slope(body, lat, lon, Settings.SlopeBaseMetres);
            double large = Slope(body, lat, lon, Settings.SlopeBaseMetres * 4.0);
            double cosLat = Math.Max(Math.Cos(lat * Math.PI / 180.0), 0.05);
            int edge = 0;
            if (model.BiomeAt(lat + edgeDeg, lon) != biome) edge++;
            if (model.BiomeAt(lat - edgeDeg, lon) != biome) edge++;
            if (model.BiomeAt(lat, lon + edgeDeg / cosLat) != biome) edge++;
            if (model.BiomeAt(lat, lon - edgeDeg / cosLat) != biome) edge++;

            score = Math.Max(small, large) + edge * 3.0 + Math.Abs(lat) * 0.03;
            spot = new Spot { Lat = lat, Lon = lon, Altitude = alt, Slope = Math.Max(small, large) };
            return true;
        }

        /// <summary>Terrain slope at a point, degrees, from heights a distance d to the four sides.</summary>
        private static double Slope(CelestialBody body, double lat, double lon, double d)
        {
            double dLat = d / body.Radius * 180.0 / Math.PI;
            double dLon = dLat / Math.Max(Math.Cos(lat * Math.PI / 180.0), 0.05);
            double n = body.TerrainAltitude(lat + dLat, lon, true);
            double s = body.TerrainAltitude(lat - dLat, lon, true);
            double e = body.TerrainAltitude(lat, lon + dLon, true);
            double w = body.TerrainAltitude(lat, lon - dLon, true);
            double gx = (e - w) / (2.0 * d), gy = (n - s) / (2.0 * d);
            return Math.Atan(Math.Sqrt(gx * gx + gy * gy)) * 180.0 / Math.PI;
        }

        /// <summary>Next spot to give: the best one not closer than SpotSpacingKm to any spot given before.</summary>
        public static Spot Next(BodyModel model, BiomeArea area)
        {
            if (area.Spots == null)
                area.Spots = FindSpots(model, area);
            foreach (Spot spot in area.Spots)
            {
                bool near = false;
                foreach (Spot used in area.Used)
                    near |= Distance(model.Radius, spot, used) < Settings.SpotSpacingKm * 1000.0;
                if (!near)
                    return spot;
            }
            // All spots used: start over from the best.
            area.Used.Clear();
            return area.Spots.Count > 0 ? area.Spots[0] : null;
        }

        private static double Distance(double radius, Spot a, Spot b)
        {
            double la1 = a.Lat * Math.PI / 180.0, la2 = b.Lat * Math.PI / 180.0;
            double dla = la2 - la1, dlo = (b.Lon - a.Lon) * Math.PI / 180.0;
            double h = Math.Sin(dla / 2) * Math.Sin(dla / 2) + Math.Cos(la1) * Math.Cos(la2) * Math.Sin(dlo / 2) * Math.Sin(dlo / 2);
            return 2.0 * radius * Math.Asin(Math.Min(1.0, Math.Sqrt(h)));
        }
    }
}
