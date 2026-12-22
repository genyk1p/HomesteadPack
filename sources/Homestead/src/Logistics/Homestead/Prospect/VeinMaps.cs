using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Prospect.Core;
using Debug = UnityEngine.Debug;

namespace Homestead.Prospect
{
    /// <summary>
    /// The spread of a body's map veins over its biomes (todo/homestead-scan-deposits.md, Э1): at the centre of every 1° cell
    /// (360 × 180) the veins a survey there would measure — Homestead_DepotModule's own count (ResourceManager), landed on dry
    /// ground, splashed on the sea of a body with an ocean and landed there too (an island, a shore), at the height of the ground —
    /// gathered by the cell's biome
    /// (Core/VeinSpread). The map does not change in a save, so once per body and save per game session; the count runs in steps of a few
    /// milliseconds a frame while the tab shows the body (a body takes seconds), the window never freezes.
    /// </summary>
    public sealed class VeinMap
    {
        const int Cells = BiomeCoverage.LON_CELLS * BiomeCoverage.LAT_CELLS;

        /// <summary>What a survey looks at landed and splashed (Homestead_DepotModule's DEFAULT and OCEANIC harvest types).</summary>
        internal static readonly HarvestTypes[] Land = { HarvestTypes.Atmospheric, HarvestTypes.Planetary };
        internal static readonly HarvestTypes[] Sea = { HarvestTypes.Atmospheric, HarvestTypes.Oceanic, HarvestTypes.Planetary };

        public readonly string Body;
        /// <summary>What the map's abundance depends on in a save (VeinMaps.Context): another save or another setting — another map.</summary>
        public readonly string Context;
        public readonly VeinSpread Spread = new VeinSpread();
        /// <summary>The veins of the whole body at a base on dry ground, by vein name («AirVein»); the same at every base.</summary>
        public Dictionary<string, int> Whole = new Dictionary<string, int>();
        /// <summary>Why the count stopped (the first error; KSP.log has it whole); null — none.</summary>
        public string Error { get; private set; }
        public bool Done { get; private set; }
        public double Progress => (double)next / Cells;

        int next;
        /// <summary>The biome of every cell, filled as the count goes (ScanGate's grid when it has the body already: building it
        /// takes a couple of seconds, too long for one frame); handed to ScanGate at the end.</summary>
        string[,] grid;
        bool gridGiven;
        Configuration config;
        /// <summary>The height of the ground changes a survey's veins: a sea (splashed or landed) on a body with an ocean, and
        /// the air's map veins (their abundance goes with the height). Neither — the height is not asked (it is the dear part).</summary>
        bool heightMatters;
        Dictionary<HarvestTypes, IList<string>> names;
        double workSeconds;
        /// <summary>Of the work: the biomes of the cells, the heights of the ground, the map's veins (the log line at the end says
        /// where the time went).</summary>
        readonly Stopwatch biomeClock = new Stopwatch(), terrainClock = new Stopwatch(), veinClock = new Stopwatch();
        float startedAt = -1;

        public VeinMap(string body, string context)
        {
            Body = body;
            Context = context;
        }

        /// <summary>Count on for at most <paramref name="budgetMs"/> milliseconds; true when the map is done (or failed).</summary>
        public bool Step(double budgetMs)
        {
            if (Done || Error != null) return true;
            var clock = Stopwatch.StartNew();
            var body = FlightGlobals.GetBodyByName(Body);
            try
            {
                if (body == null) throw new InvalidOperationException("no body " + Body);
                // a moment after a scene change the resource map or the colonies may not be up yet: try again next frame
                if (ResourceMap.Instance == null) return false;
                if (names == null)
                {
                    // once: FindObjectOfType walks every object of the scene (milliseconds — a whole frame's budget)
                    var scenario = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>();
                    if (scenario == null) return false;
                    config = scenario.Configuration ?? new Configuration();
                    startedAt = UnityEngine.Time.realtimeSinceStartup;
                    grid = ScanGate.Cached(body);
                    gridGiven = grid != null;
                    if (grid == null) grid = new string[BiomeCoverage.LON_CELLS, BiomeCoverage.LAT_CELLS];
                    var fetched = new Dictionary<HarvestTypes, IList<string>>();
                    foreach (var t in Sea)
                        fetched[t] = ResourceMap.Instance.FetchAllResourceNames(t);
                    heightMatters = body.ocean || AirVeins(body, fetched[HarvestTypes.Atmospheric]);
                    Whole = ResourceManager.BodyVeins(body.name, Land);
                    names = fetched;
                }
                Func<HarvestTypes, IList<string>> namesOf = t => names[t];
                // at least one cell a step, so a slow machine still gets there
                do
                {
                    int x = next / BiomeCoverage.LAT_CELLS, y = next % BiomeCoverage.LAT_CELLS;
                    next++;
                    double lat = BiomeCoverage.CellLatitude(y), lon = BiomeCoverage.CellLongitude(x);
                    if (!gridGiven)
                    {
                        biomeClock.Start();
                        grid[x, y] = ScienceUtil.GetExperimentBiome(body, lat, lon);
                        biomeClock.Stop();
                    }
                    var biome = grid[x, y];
                    if (string.IsNullOrEmpty(biome)) continue;
                    double height = 0;
                    if (heightMatters)
                    {
                        terrainClock.Start();
                        height = body.TerrainAltitude(lat, lon, true);
                        terrainClock.Stop();
                    }
                    bool sea = body.ocean && height < 0;
                    veinClock.Start();
                    var veins = ResourceManager.GetResourceAbundance(body.flightGlobalsIndex, sea ? 0 : height, lat, lon,
                        sea ? Sea : Land, config, body.isHomeWorld, namesOf, false);
                    // a sea cell may hold an island or a shore: a survey landed there measures without the ocean's veins — both
                    // count for the biome (a lake smaller than a cell is not seen, as a biome smaller than a cell)
                    var shore = sea ? ResourceManager.GetResourceAbundance(body.flightGlobalsIndex, 0, lat, lon, Land, config,
                        body.isHomeWorld, namesOf, false) : null;
                    veinClock.Stop();
                    Spread.AddCell(biome, veins);
                    if (shore != null) Spread.AddCell(biome, shore);
                }
                while (next < Cells && clock.Elapsed.TotalMilliseconds < budgetMs);
            }
            catch (Exception e)
            {
                // the tab says the count failed; the next game session (or a new body) tries again
                Error = e.Message;
                Debug.LogError($"[Homestead] prospecting: veins of {Body} not counted, stopped at cell {next} of {Cells}: {e}");
                return true;
            }
            finally
            {
                workSeconds += clock.Elapsed.TotalSeconds;
            }
            if (next >= Cells)
            {
                Done = true;
                if (!gridGiven) ScanGate.Remember(body, grid);
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[Homestead] prospecting: veins of {0} counted — {1} biomes, map veins {2}, whole-body {3}; {4:F1} s of work " +
                    "(biomes {8:F1} s, ground heights {6:F1} s, map veins {7:F1} s) in {5:F1} s",
                    Body, Spread.Biomes.Count(), string.Join(", ", Spread.Resources.Select(r => r + " ≤" + Spread.BodyMax(r)).ToArray()),
                    string.Join(", ", Whole.Select(kv => kv.Key + " " + kv.Value).ToArray()),
                    workSeconds, UnityEngine.Time.realtimeSinceStartup - startedAt, terrainClock.Elapsed.TotalSeconds,
                    veinClock.Elapsed.TotalSeconds, biomeClock.Elapsed.TotalSeconds));
            }
            return Done;
        }

        /// <summary>
        /// Whether a survey on this body takes a map vein from the air (HarvestTypes.Atmospheric): a resource of
        /// <paramref name="airNames"/> the depot takes from the air (Configuration, Units.cfg harvestTypes) with a map config for
        /// this body or for every body (ResourceCache: planetary, biome, global). The game's abundance of the air goes with the
        /// height — then the count asks the ground's height of every cell.
        /// </summary>
        bool AirVeins(CelestialBody body, IList<string> airNames)
        {
            if (config.AllowedHarvestableResources == null || config.AllowedHarvestableResources.Count < 1)
                config.SetHarvestableResources("");
            var allowed = body.isHomeWorld ? config.AllowedHarvestableResourcesOnHomeworld : config.AllowedHarvestableResources;
            var cache = ResourceCache.Instance;
            int air = (int)HarvestTypes.Atmospheric;
            foreach (var name in airNames)
            {
                if (!allowed.Contains(name) || !Colonies.Units.Table.VeinTakenFrom(name, HarvestTypes.Atmospheric.ToString())) continue;
                if (cache.GlobalResources.Any(r => r.ResourceName == name && r.ResourceType == air)) return true;
                if (cache.PlanetaryResources.Any(r => r.PlanetName == body.bodyName && r.ResourceName == name && r.ResourceType == air)) return true;
                if (cache.BiomeResources.Any(r => r.PlanetName == body.bodyName && r.ResourceName == name && r.ResourceType == air)) return true;
            }
            return false;
        }
    }

    /// <summary>The counted maps of this game session, by body (each for the save it was counted in); and the shares of the ranges
    /// (Prospect.cfg).</summary>
    public static class VeinMaps
    {
        public const string NodeName = "HOMESTEAD_PROSPECT";
        static readonly Dictionary<string, VeinMap> Maps = new Dictionary<string, VeinMap>(StringComparer.Ordinal);
        static ProspectSettings _settings;

        /// <summary>The body's map — counted, being counted or new: a new one when the save's resource map differs from the one it was
        /// counted for (another save loaded in the same game session, the abundance settings changed).</summary>
        public static VeinMap Of(CelestialBody body)
        {
            var context = Context();
            if (!Maps.TryGetValue(body.name, out var map) || map.Context != context)
                Maps[body.name] = map = new VeinMap(body.name, context);
            return map;
        }

        /// <summary>A failed count of the body is dropped: the next look counts it again (the player picked the body anew).</summary>
        public static void Retry(CelestialBody body)
        {
            if (Maps.TryGetValue(body.name, out var map) && map.Error != null) Maps.Remove(body.name);
        }

        /// <summary>What a body's map veins depend on besides the place (ResourceMap.GetAbundance, ResourceManager): the save's resource
        /// seed, its difficulty's resource abundance and Homestead's multiplier of veins.</summary>
        static string Context()
        {
            int seed = ResourceScenario.Instance?.gameSettings?.Seed ?? 0;
            float abundance = HighLogic.CurrentGame?.Parameters?.Difficulty?.ResourceAbundance ?? 1f;
            return seed.ToString(CultureInfo.InvariantCulture) + "|" + abundance.ToString("R", CultureInfo.InvariantCulture) + "|" +
                   Homestead_GameParameters.ResourceAbundanceMultiplierValue.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The shares of the ranges from GameData/Homestead/Prospect.cfg (read once; without the file — the defaults of
        /// ProspectSettings, and KSP.log says so).</summary>
        public static ProspectSettings Settings => _settings ?? (_settings = Load());

        static ProspectSettings Load()
        {
            var s = new ProspectSettings();
            var nodes = GameDatabase.Instance?.GetConfigNodes(NodeName);
            if (nodes == null || nodes.Length == 0)
            {
                Debug.LogWarning($"[Homestead] prospecting: no {NodeName} node (GameData/Homestead/Prospect.cfg) — the default shares");
                return s;
            }
            var n = nodes[0];
            var bad = new List<string>();
            Read(n, "loMin", ref s.LoMin, bad);
            Read(n, "loMax", ref s.LoMax, bad);
            Read(n, "hiMin", ref s.HiMin, bad);
            Read(n, "hiMax", ref s.HiMax, bad);
            Read(n, "smallMin", ref s.SmallMin, bad);
            Read(n, "smallMax", ref s.SmallMax, bad);
            Read(n, "frameMs", ref s.FrameMs, bad);
            if (bad.Count > 0)
                Debug.LogError($"[Homestead] prospecting: {NodeName}: not numbers, the defaults kept — {string.Join(", ", bad.ToArray())}");
            var fixes = s.Normalize();
            if (fixes.Count > 0)
                Debug.LogError($"[Homestead] prospecting: {NodeName} out of order, put right — {string.Join("; ", fixes.ToArray())}");
            return s;
        }

        static void Read(ConfigNode n, string key, ref double value, List<string> bad)
        {
            var text = n.GetValue(key);
            if (text == null) return;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) value = v;
            else bad.Add(key + " = " + text);
        }
    }
}
