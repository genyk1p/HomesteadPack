using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Debug = UnityEngine.Debug;

namespace Homestead.Prospect
{
    /// <summary>
    /// Map veins that came to the mod when saves were already played (КТР-2, todo/contracts-tz.md). A survey writes the veins of a biome into its bases once, and
    /// a later base of the biome shares them (BiomeSurvey.Veins, А3) — so in a biome surveyed before the update neither an old base nor a new one would ever see the
    /// new vein. Once after every load (<see cref="BasesScenario"/>) each surveyed biome without the vein is asked of the map at the point of one of its bases: more
    /// than zero goes to that base and to the pool all bases of the biome share. Zero writes nothing (asked again after the next load: one call of the map a
    /// biome), and a vein that is there is left as it is — so the save needs no mark.
    /// </summary>
    public static class LateVeins
    {
        /// <summary>The late veins by the map's resource names, all taken from the ground: the next one is one word more here.</summary>
        static readonly string[] Resources = { "MeteoricMetal" };

        static readonly HarvestTypes[] Ground = { HarvestTypes.Planetary };
        static readonly HashSet<string> _noPoint = new HashSet<string>();   // said once a game session

        public static void CatchUp(IDepotRegistry registry)
        {
            if (registry == null) return;
            var keys = new HashSet<string>(registry.GetDepots().Where(d => !string.IsNullOrEmpty(d.VeinKey)).Select(d => d.VeinKey));
            foreach (var key in keys) Add(registry, key);
        }

        /// <summary>The late veins of one biome, «body|real biome» (IDepot.VeinKey): for the whole save above, and after a new base joined the veins of a biome
        /// surveyed earlier (BiomeSurvey.Veins) — its point may be the first the biome has. Never throws: a survey and the load go on without the vein.</summary>
        public static void Add(IDepotRegistry registry, string key)
        {
            try
            {
                int bar = key?.IndexOf('|') ?? -1;
                if (registry == null || bar <= 0) return;
                if (ResourceMap.Instance == null || ResourceScenario.Instance == null)
                {
                    if (_noPoint.Add("map")) Debug.LogWarning("[Homestead] late veins: the game's map of resources is not up — the veins added later are not asked in this scene");
                    return;
                }
                string body = key.Substring(0, bar);
                if (key.Substring(bar + 1).StartsWith("Orbit", StringComparison.Ordinal)) return;
                foreach (var resource in Resources) Add(registry, key, body, resource);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] late veins: {key}: not asked of the map (the next load tries again): {e}");
            }
        }

        static void Add(IDepotRegistry registry, string key, string bodyName, string resource)
        {
            string vein = resource + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX;
            var depots = registry.GetDepots().Where(d => d.VeinKey == key).ToList();
            if (depots.Count == 0 || depots.Any(d => d.GetResources().Any(r => r.ResourceName == vein))) return;
            var body = FlightGlobals.GetBodyByName(bodyName);
            var depot = depots.FirstOrDefault(d => BasesScenario.Catalog.Get(d.Body, d.Biome) != null);
            if (body == null || depot == null)
            {
                if (_noPoint.Add(key + "|" + resource))
                    Debug.Log($"[Homestead] late veins: {key}: {(body == null ? "no such body in the game" : "no base with coordinates")} — {resource} not asked of the map");
                return;
            }
            var site = BasesScenario.Catalog.Get(depot.Body, depot.Biome);
            var found = ResourceManager.GetResourceAbundance(body.flightGlobalsIndex, 0, site.Latitude, site.Longitude, Ground,
                UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>()?.Configuration, body.isHomeWorld, _ => new[] { resource }, false);
            if (!found.TryGetValue(vein, out int steps) || steps <= 0) return;
            depot.NegotiateProvider(new Dictionary<string, int> { [vein] = steps });
            // the base first: its new stream becomes the pool's, then every other base of the biome takes it
            registry.ShareVeins(depot, key);
            foreach (var other in depots.Where(d => d != depot)) registry.ShareVeins(other, key);
            Debug.Log($"[Homestead] late veins: {key} (surveyed before {resource} came to the map): {steps} steps a day at {depot.Biome}, {depots.Count} base(s)");
        }
    }
}
