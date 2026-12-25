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

        private static bool _looked, _installed;
        private static Func<double, double, CelestialBody, int, bool> _isCovered;
        /// <summary>SCANcontroller.controller (static property): the scenario that holds the maps; null in a scene without it.</summary>
        private static PropertyInfo _controller;
        private static readonly Dictionary<string, string[,]> BiomeGrids = new Dictionary<string, string[,]>();

        private static bool Available
        {
            get
            {
                if (!_looked)
                {
                    _looked = true;
                    var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "SCANsat")?.assembly;
                    _installed = assembly != null;
                    try
                    {
                        var method = assembly?.GetType("SCANsat.SCANUtil")?.GetMethod("isCovered",
                            BindingFlags.Public | BindingFlags.Static, null,
                            new[] { typeof(double), typeof(double), typeof(CelestialBody), typeof(int) }, null);
                        if (method != null)
                            _isCovered = (Func<double, double, CelestialBody, int, bool>)Delegate.CreateDelegate(
                                typeof(Func<double, double, CelestialBody, int, bool>), method);
                        _controller = assembly?.GetType("SCANsat.SCANcontroller")?.GetProperty("controller",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    }
                    catch (Exception e)
                    {
                        _isCovered = null;
                        Debug.LogError("[Homestead] bases: SCANsat's coverage not readable: " + e);
                    }
                    if (_isCovered != null)
                        Debug.Log("[Homestead] bases: SCANsat found, scan admission on");
                    else if (_installed)
                        // another SCANsat: the bases are founded without the scan, the prospecting tab says it cannot read the scan
                        Debug.LogError("[Homestead] bases: SCANsat is installed but SCANUtil.isCovered(double, double, CelestialBody, int) " +
                                       "is not there (another version?) — no scan admission, the prospecting tab reads no scan");
                    else
                        Debug.Log("[Homestead] bases: SCANsat not found, no scan admission");
                }
                return _isCovered != null;
            }
        }

        /// <summary>SCANsat's assembly is loaded (whether or not its coverage can be read).</summary>
        public static bool Installed
        {
            get
            {
                _ = Available;
                return _installed;
            }
        }

        /// <summary>Whether a base on this body needs the scan: the setting on, and not on the home world — it is known (ФН46).</summary>
        public static bool Needed(CelestialBody body) => BasesOptions.RequireScanOn && body != null && !Colonies.Places.IsHome(body);

        /// <summary>Null if a base may be founded in this biome, else what is missing.</summary>
        public static string Check(CelestialBody body, string biome, double latitude, double longitude)
        {
            if (!Needed(body) || !Available)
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

        /// <summary>
        /// «Is the place covered by high-resolution altimetry?» for a way over the ground (ТС39, Roads/RoadSites.Ground), by the rule and the switch of a base's founding;
        /// null — no survey is needed: the setting is off, the home world, no SCANsat. Its controller is not in this scene — null too: without it every place reads as not
        /// covered, and the whole body would be closed.
        /// </summary>
        public static Func<double, double, bool> Altimetry(CelestialBody body)
        {
            if (!Needed(body) || !Available || _controller != null && _controller.GetValue(null, null) == null) return null;
            return (lat, lon) => Covered(body, lat, lon, ALTIMETRY_HIRES);
        }

        private static bool Covered(CelestialBody body, double lat, double lon, int type)
        {
            return _isCovered(lon, lat, body, type);
        }

        public const int RESOURCE_LORES = 128;   // SCANtype.ResourceLoRes — the M700 (SurveyScanner)
        public const int RESOURCE_HIRES = 256;   // SCANtype.ResourceHiRes — the narrow-band scanner (OrbitalScanner)

        /// <summary>SCANsat is installed and its coverage readable.</summary>
        public static bool Present => Available;

        /// <summary>
        /// The share of every biome of the body (the 1° grid) covered by a scan of <paramref name="type"/> (SCANtype), 0..1, in one
        /// pass (the prospecting tab, todo/homestead-scan-deposits.md). Null without SCANsat.
        /// </summary>
        public static Dictionary<string, double> Shares(CelestialBody body, int type)
        {
            if (!Available || body == null) return null;
            // without its controller SCANsat answers «not covered» for every cell: a 0 % that is no scan, so not counted at all
            if (_controller != null && _controller.GetValue(null, null) == null)
                throw new InvalidOperationException("SCANsat has no controller in this scene — its coverage is not readable");
            return BiomeCoverage.Shares(Grid(body), (lat, lon) => Covered(body, lat, lon, type));
        }

        /// <summary>
        /// Test (MCP): cover the western <paramref name="share"/> of the body's longitudes with a scan of <paramref name="type"/>
        /// (SCANtype, one kind), or take that kind away from the whole body (share 0) — SCANsat's map of the body by reflection
        /// (SCANcontroller.controller.body_data[name].coverage, short[360, 180]; SCANsat 22.3), then its percentages counted again.
        /// The body must have been scanned before (SCANsat keeps no map of a body it never saw). Null — done, else why not.
        /// </summary>
        public static string McpFill(string bodyName, int type, double share)
        {
            try
            {
                var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "SCANsat")?.assembly;
                var controllerType = assembly?.GetType("SCANsat.SCANcontroller");
                if (controllerType == null) return "no SCANsat";
                const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
                var controller = controllerType.GetProperty("controller", any)?.GetValue(null, null)
                                 ?? controllerType.GetField("controller", any)?.GetValue(null);
                if (controller == null) return "no SCANcontroller in this scene";
                var getData = controllerType.GetMethod("getData", any, null, new[] { typeof(string) }, null);
                var data = getData?.Invoke(controller, new object[] { bodyName });
                if (data == null) return "SCANsat has no map of " + bodyName + " (scan it once first)";
                var field = data.GetType().GetField("coverage", any);
                if (!(field?.GetValue(data) is short[,] coverage)) return "no coverage array in SCANdata";
                short bit = (short)type;
                int columns = (int)Math.Round(Math.Max(0, Math.Min(1, share)) * BiomeCoverage.LON_CELLS);
                for (int x = 0; x < BiomeCoverage.LON_CELLS; x++)
                    for (int y = 0; y < BiomeCoverage.LAT_CELLS; y++)
                        coverage[x, y] = x < columns ? (short)(coverage[x, y] | bit) : (short)(coverage[x, y] & ~bit);
                var update = data.GetType().GetMethod("updateCoverage", any);
                if (update == null) return "filled, but SCANdata.updateCoverage is not there: SCANsat's own percentages are stale";
                update.Invoke(data, null);
                Debug.Log($"[Homestead] MCP: SCANsat {bodyName} type {type} covered west {columns}° of longitude");
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] MCP: SCANsat fill failed: " + e);
                return "failed: " + e.Message;
            }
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

        /// <summary>The body's grid if it was built this session; null — not yet (the prospecting count builds it a few cells a frame:
        /// Grid takes a couple of seconds at once).</summary>
        public static string[,] Cached(CelestialBody body) => BiomeGrids.TryGetValue(body.name, out var grid) ? grid : null;

        /// <summary>A grid built elsewhere, cell by cell the same way (Prospect/VeinMaps).</summary>
        public static void Remember(CelestialBody body, string[,] grid)
        {
            if (!BiomeGrids.ContainsKey(body.name)) BiomeGrids[body.name] = grid;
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
