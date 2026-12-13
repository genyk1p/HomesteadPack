using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using SurveyedLanding.Core;

namespace SurveyedLanding
{
    /// <summary>A landing spot found in surveyed ground.</summary>
    internal sealed class Site
    {
        public double Lat, Lon, Height;
        /// <summary>The worse slope over 25 and 100 m (settings), degrees.</summary>
        public double Slope;
        /// <summary>The worst slope within <see cref="Settings.RoughRadiusMetres"/> around, degrees (room for a miss).</summary>
        public double Rough = double.NaN;
        /// <summary>To the nearest other biome, km (NaN until counted).</summary>
        public double EdgeKm = double.NaN;
        /// <summary>Lower is better.</summary>
        public double Score;
    }

    /// <summary>The surveyed part of one biome and the spots found in it.</summary>
    internal sealed class BiomeSites
    {
        public int Index;
        public string Title;
        /// <summary>Area of the biome and of its surveyed part, in cells weighted by cos(latitude) (cells shrink to the poles).</summary>
        public double TotalWeight, SurveyedWeight;
        /// <summary>Centres of the surveyed cells of the biome: (lat, lon).</summary>
        public readonly List<KeyValuePair<double, double>> Cells = new List<KeyValuePair<double, double>>();
        /// <summary>Best spots, best first; null until searched.</summary>
        public List<Site> Sites;
        public double Share => TotalWeight > 0.0 ? SurveyedWeight / TotalWeight : 0.0;
    }

    /// <summary>
    /// Surveyed ground of one body by biome and the landing spots in it. Counted a bit each frame (<see cref="Step"/>, a few
    /// milliseconds) so the game does not stall: the biome of every cell, the survey, then the spots biome by biome —
    /// the biome the player chose first.
    /// </summary>
    internal sealed class BodySites
    {
        public readonly CelestialBody Body;
        public readonly bool Home;
        /// <summary>SCANsat coverage when the count began, %.</summary>
        public readonly double HiResPercent, BiomePercent;
        /// <summary>At least one cell with the high-resolution altimetry / with it and the biome scan too.</summary>
        public bool AnyHiRes, AnySurveyed;
        /// <summary>Biomes with surveyed cells, by title.</summary>
        public readonly List<BiomeSites> Biomes = new List<BiomeSites>();
        /// <summary>The distance to a biome's edge is looked for this far, km (the window shows «30+» then).</summary>
        public const double EdgeLimitKm = 30.0;
        public bool SurveyDone, Done, Failed;
        /// <summary>The biome to search next (the chosen one), -1 none.</summary>
        public int Priority = -1;
        public int Searched;
        /// <summary>When the count began (real time, s).</summary>
        public readonly float Started = UnityEngine.Time.realtimeSinceStartup;

        // The biome of each cell centre, per body: the map does not change, the survey does.
        private static readonly Dictionary<int, int[,]> BiomeGrids = new Dictionary<int, int[,]>();
        private readonly IEnumerator _work;

        public BodySites(CelestialBody body)
        {
            Body = body;
            Home = Survey.IsHome(body);
            HiResPercent = Survey.HiResPercent(body);
            BiomePercent = Survey.BiomePercent(body);
            _work = Work();
        }

        public void Step(double budgetMs)
        {
            if (Done)
                return;
            Stopwatch watch = Stopwatch.StartNew();
            try
            {
                while (watch.Elapsed.TotalMilliseconds < budgetMs)
                    if (!_work.MoveNext())
                    {
                        Done = true;
                        Log.Info($"{Body.bodyName}: {Biomes.Count} biomes with surveyed ground, spots in {Searched}");
                        return;
                    }
            }
            catch (Exception e)
            {
                Done = Failed = true;
                Log.Error($"spot search on {Body.bodyName} failed: {e}");
            }
        }

        private IEnumerator Work()
        {
            int index = Body.flightGlobalsIndex;
            if (!BiomeGrids.TryGetValue(index, out int[,] grid))
            {
                grid = new int[360, 180];
                for (int ilat = 0; ilat < 180; ilat++)
                {
                    for (int ilon = 0; ilon < 360; ilon++)
                        grid[ilon, ilat] = Terrain.BiomeAt(Body, Geo.CellCentreLat(ilat), Geo.CellCentreLon(ilon));
                    yield return null;
                }
                BiomeGrids[index] = grid;
            }

            var byIndex = new Dictionary<int, BiomeSites>();
            for (int ilat = 0; ilat < 180; ilat++)
            {
                double lat = Geo.CellCentreLat(ilat);
                double weight = Math.Cos(lat * Geo.Rad);
                for (int ilon = 0; ilon < 360; ilon++)
                {
                    int biome = grid[ilon, ilat];
                    if (biome < 0)
                        continue;
                    if (!byIndex.TryGetValue(biome, out BiomeSites b))
                        byIndex[biome] = b = new BiomeSites { Index = biome, Title = Terrain.BiomeTitle(Body, biome) };
                    b.TotalWeight += weight;
                    if (!Survey.HiRes(Body, ilon, ilat))
                        continue;
                    AnyHiRes = true;
                    // A body without a biome map has one «biome», no biome scan is needed to choose it.
                    if (Terrain.HasBiomes(Body) && !Survey.Biome(Body, ilon, ilat))
                        continue;
                    AnySurveyed = true;
                    b.SurveyedWeight += weight;
                    b.Cells.Add(new KeyValuePair<double, double>(lat, Geo.CellCentreLon(ilon)));
                }
                yield return null;
            }
            foreach (BiomeSites b in byIndex.Values)
                if (b.Cells.Count > 0)
                    Biomes.Add(b);
            Biomes.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCulture));
            SurveyDone = true;

            while (true)
            {
                BiomeSites next = null;
                foreach (BiomeSites b in Biomes)
                    if (b.Sites == null && (next == null || b.Index == Priority))
                        next = b;
                if (next == null)
                    yield break;
                IEnumerator search = Search(next);
                while (search.MoveNext())
                    yield return null;
                Searched++;
            }
        }

        /// <summary>
        /// Flattest dry spots of the biome in its surveyed cells, best first, at least <see cref="Settings.SpotSpacingKm"/>
        /// apart. Cell centres first (slope, the biome's edge, a small preference for low latitudes), a 5x5 grid inside the
        /// best cells, then roughness around and the distance to the edge for the best ones.
        /// </summary>
        private IEnumerator Search(BiomeSites biome)
        {
            var scored = new List<Site>();
            int stride = Math.Max(1, biome.Cells.Count / Math.Max(1, Settings.MaxSpotCells));
            for (int i = 0; i < biome.Cells.Count; i += stride)
            {
                KeyValuePair<double, double> cell = biome.Cells[i];
                Site site = Score(biome.Index, cell.Key, cell.Value, 0.4);
                if (site != null)
                    scored.Add(site);
                yield return null;
            }
            scored.Sort((a, b) => a.Score.CompareTo(b.Score));

            int deep = Math.Max(15, 3 * Settings.SpotsPerBiome);
            var finals = new List<Site>();
            for (int i = 0; i < scored.Count && i < deep; i++)
            {
                Site best = scored[i];
                for (int a = -2; a <= 2; a++)
                    for (int b = -2; b <= 2; b++)
                    {
                        if (a == 0 && b == 0)
                            continue;
                        Site site = Score(biome.Index, scored[i].Lat + a * 0.2, scored[i].Lon + b * 0.2, 0.2);
                        if (site != null && site.Score < best.Score)
                            best = site;
                    }
                yield return null;
                best.Rough = Terrain.Rough(Body, best.Lat, best.Lon, Settings.RoughRadiusMetres);
                best.EdgeKm = Terrain.EdgeKm(Body, biome.Index, best.Lat, best.Lon, EdgeLimitKm);
                double edge = best.EdgeKm < 2.0 ? (2.0 - best.EdgeKm) * 3.0 : 0.0;
                best.Score = best.Slope + 0.5 * best.Rough + edge + Math.Abs(best.Lat) * 0.03;
                finals.Add(best);
                yield return null;
            }
            finals.Sort((a, b) => a.Score.CompareTo(b.Score));

            var picked = new List<Site>();
            foreach (Site site in finals)
            {
                if (picked.Count >= Settings.SpotsPerBiome)
                    break;
                bool near = false;
                foreach (Site p in picked)
                    near |= Geo.Distance(Body.Radius, site.Lat, site.Lon, p.Lat, p.Lon) < Settings.SpotSpacingKm * 1000.0;
                if (!near)
                    picked.Add(site);
            }
            biome.Sites = picked;
        }

        /// <summary>A spot at the point, or null: another biome, water, near a pole, or not surveyed with the margin around.</summary>
        private Site Score(int biome, double lat, double lon, double edgeDeg)
        {
            if (lat <= -89.0 || lat >= 89.0)
                return null;
            lon = Geo.NormLon(lon);
            if (Terrain.BiomeAt(Body, lat, lon) != biome)
                return null;
            double height = Terrain.Height(Body, lat, lon);
            if (Terrain.Water(Body, height))
                return null;
            if (!Survey.MarginSurveyed(Body, lat, lon))
                return null;
            double slope = Terrain.SpotSlope(Body, lat, lon);
            double cosLat = Math.Max(Math.Cos(lat * Geo.Rad), 0.05);
            int edge = 0;
            if (Terrain.BiomeAt(Body, lat + edgeDeg, lon) != biome) edge++;
            if (Terrain.BiomeAt(Body, lat - edgeDeg, lon) != biome) edge++;
            if (Terrain.BiomeAt(Body, lat, lon + edgeDeg / cosLat) != biome) edge++;
            if (Terrain.BiomeAt(Body, lat, lon - edgeDeg / cosLat) != biome) edge++;
            return new Site { Lat = lat, Lon = lon, Height = height, Slope = slope, Score = slope + edge * 3.0 + Math.Abs(lat) * 0.03 };
        }
    }

    /// <summary>The count for the body the window shows (one at a time).</summary>
    internal static class Sites
    {
        public static BodySites Current;

        public static BodySites For(CelestialBody body)
        {
            if (Current == null || Current.Body != body)
                Current = new BodySites(body);
            return Current;
        }

        /// <summary>Count again (the survey changed), keeping the chosen biome first.</summary>
        public static void Recount()
        {
            if (Current == null)
                return;
            int priority = Current.Priority;
            Current = new BodySites(Current.Body) { Priority = priority };
        }
    }
}
