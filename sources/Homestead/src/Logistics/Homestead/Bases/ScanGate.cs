using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Homestead.Bases.Core;
using UnityEngine;
using Homestead;

namespace Homestead.Bases
{
    /// <summary>
    /// SCANsat admission (roadmap item 2, decided 2026-11-01): a base can be founded only where SCANsat has covered
    /// at least 95 % of the base's biome with high-resolution altimetry and with the biome scan. Without SCANsat
    /// installed there is no check. SCANsat is read by reflection, Homestead does not depend on it.
    /// </summary>
    public static class ScanGate
    {
        private const int ALTIMETRY_HIRES = 2;   // SCANtype.AltimetryHiRes
        private const int BIOME = 8;             // SCANtype.Biome

        private static bool _looked;
        private static Func<double, double, CelestialBody, int, bool> _isCovered;
        private static readonly Dictionary<string, string[,]> BiomeGrids = new Dictionary<string, string[,]>();

        private static bool Available
        {
            get
            {
                if (!_looked)
                {
                    _looked = true;
                    var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "SCANsat")?.assembly;
                    var method = assembly?.GetType("SCANsat.SCANUtil")?.GetMethod("isCovered",
                        BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(double), typeof(double), typeof(CelestialBody), typeof(int) }, null);
                    if (method != null)
                        _isCovered = (Func<double, double, CelestialBody, int, bool>)Delegate.CreateDelegate(
                            typeof(Func<double, double, CelestialBody, int, bool>), method);
                    Debug.Log("[Homestead] bases: SCANsat " + (_isCovered != null ? "found, scan admission on" : "not found, no scan admission"));
                }
                return _isCovered != null;
            }
        }

        /// <summary>Null if a base may be founded in this biome, else what is missing.</summary>
        public static string Check(CelestialBody body, string biome, double latitude, double longitude)
        {
            if (!BasesOptions.RequireScanOn || !Available || body == null)
                return null;
            try
            {
                var threshold = BasesOptions.ScanThreshold;
                Coverage(body, biome, latitude, longitude, out var altimetry, out var biomes);
                if (altimetry >= threshold && biomes >= threshold)
                    return null;
                return Loc.T("#LOC_Homestead_Bases_NeedScan", ScienceUtil.GetBiomedisplayName(body, biome), Percent(altimetry), Percent(biomes), Percent(threshold));
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] bases: SCANsat check failed, base allowed: " + e);
                return null;
            }
        }

        public static string Percent(double share) => (share * 100).ToString("0");

        /// <summary>
        /// Shares of the biome covered by high-resolution altimetry and by the biome scan, 0..1. Without SCANsat both
        /// are 1 (nothing to check). Point = where a base would be (used for biomes too small for a cell).
        /// </summary>
        public static void Coverage(CelestialBody body, string biome, double latitude, double longitude,
            out double altimetry, out double biomes)
        {
            altimetry = biomes = 1d;
            if (!Available || body == null)
                return;
            var grid = Grid(body);
            altimetry = BiomeCoverage.Share(grid, biome, (lat, lon) => Covered(body, lat, lon, ALTIMETRY_HIRES), latitude, longitude, out _);
            biomes = BiomeCoverage.Share(grid, biome, (lat, lon) => Covered(body, lat, lon, BIOME), latitude, longitude, out _);
        }

        private static bool Covered(CelestialBody body, double lat, double lon, int type)
        {
            return _isCovered(lon, lat, body, type);
        }

        /// <summary>Biome names of a body, from the 1° grid.</summary>
        public static List<string> Biomes(CelestialBody body)
        {
            var grid = Grid(body);
            var names = new HashSet<string>();
            foreach (var name in grid)
            {
                if (!string.IsNullOrEmpty(name))
                    names.Add(name);
            }
            return names.OrderBy(n => n).ToList();
        }

        /// <summary>Centres (lat, lon) of the 1° cells of a biome.</summary>
        public static List<KeyValuePair<double, double>> Cells(CelestialBody body, string biome)
        {
            var grid = Grid(body);
            var cells = new List<KeyValuePair<double, double>>();
            for (var x = 0; x < BiomeCoverage.LON_CELLS; x++)
                for (var y = 0; y < BiomeCoverage.LAT_CELLS; y++)
                    if (grid[x, y] == biome)
                        cells.Add(new KeyValuePair<double, double>(BiomeCoverage.CellLatitude(y), BiomeCoverage.CellLongitude(x)));
            return cells;
        }

        /// <summary>Biome of every 1° cell of a body; biomes don't change, so once per body per game session.</summary>
        public static string[,] Grid(CelestialBody body)
        {
            if (!BiomeGrids.TryGetValue(body.name, out var grid))
            {
                grid = BiomeCoverage.BiomeGrid((lat, lon) => ScienceUtil.GetExperimentBiome(body, lat, lon));
                BiomeGrids[body.name] = grid;
            }
            return grid;
        }
    }
}
