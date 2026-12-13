using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead
{
    public static class ResourceManager
    {
        public const int RESOURCE_ABUNDANCE_CEILING = 1000;
        public const int RESOURCE_ABUNDANCE_FLOOR = 1;
        public const double RESOURCE_ABUNDANCE_MULTIPLIER = 100d;
        public const double RESOURCE_ABUNDANCE_RADIUS_MULT = 250d;
        static readonly HashSet<string> WarnedNoVein = new HashSet<string>();
        static bool _bodyVeinBodiesChecked;

        /// <summary>Y-16, ВЭ2: a body of a whole-body vein (Units.cfg ATMOSPHERE, REGOLITH) the game does not have — a typo, a
        /// planet mod changed — gives the real body no such vein; said once in KSP.log (tools/gen_economy.py --strict checks the
        /// names too).</summary>
        static void CheckBodyVeinBodies()
        {
            if (_bodyVeinBodiesChecked || FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0)
                return;
            _bodyVeinBodiesChecked = true;
            var names = new HashSet<string>(FlightGlobals.Bodies.Where(b => b != null).Select(b => b.name));
            var unknown = Colonies.Units.Table.BodyVeinBodies().Where(b => !names.Contains(b)).ToArray();
            if (unknown.Length > 0)
                UnityEngine.Debug.LogError("[Homestead] Economy/Units.cfg ATMOSPHERE / REGOLITH: no body " + string.Join(", ", unknown) +
                                           " in the game — their air and regolith are no vein anywhere");
        }

        public static Dictionary<string, int> GetResourceAbundance(
            int bodyIndex,
            double altitude,
            double latitude,
            double longitude,
            HarvestTypes[] harvestTypes,
            Configuration config,
            bool forHomeworld = false)
        {
            if (config == null)
            {
                config = new Configuration();
            }

            if (config.AllowedHarvestableResources == null
                || config.AllowedHarvestableResources.Count < 1)
            {
                config.SetHarvestableResources("");
            }

            var allowedResources = forHomeworld
                ? config.AllowedHarvestableResourcesOnHomeworld
                : config.AllowedHarvestableResources;
            var abundanceRequest = new AbundanceRequest
            {
                Altitude = altitude,
                BodyId = bodyIndex,
                CheckForLock = false,
                Latitude = latitude,
                Longitude = longitude
            };
            var radiusMultiplier = Math.Sqrt(FlightGlobals.Bodies[bodyIndex].Radius) / RESOURCE_ABUNDANCE_RADIUS_MULT;
            var bodyMultiplier = 5;
            // the body asked for, not the active vessel's: a survey ends in the background too (Surveys/BiomeSurvey)
            if (!FlightGlobals.Bodies[bodyIndex].isHomeWorld)
            {
                bodyMultiplier = Math.Max(5, Homestead_GameParameters.ResourceAbundanceMultiplierValue);
            }

            var resourceList = new Dictionary<string, int>();
            foreach (var harvestType in harvestTypes.Distinct())
            {
                abundanceRequest.ResourceType = harvestType;

                var harvestableResources = ResourceMap.Instance.FetchAllResourceNames(harvestType);
                foreach (var resource in harvestableResources)
                {
                    abundanceRequest.ResourceName = resource;

                    var baseAbundance = ResourceMap.Instance.GetAbundance(abundanceRequest);
                    int abundance = (int)Math.Round(
                        baseAbundance * RESOURCE_ABUNDANCE_MULTIPLIER * radiusMultiplier * bodyMultiplier,
                        MidpointRounding.AwayFromZero
                    );
                    if (abundance > RESOURCE_ABUNDANCE_FLOOR)
                    {
                        abundance = Math.Min(abundance, RESOURCE_ABUNDANCE_CEILING);
                    }
                    else
                    {
                        abundance = 0;
                    }

                    // Make abundance a multiple of 5
                    if (abundance > 0 && abundance % 5 != 0)
                    {
                        abundance = 5 * (int)Math.Round(abundance / 5d, MidpointRounding.AwayFromZero);
                    }

                    // Y-16 б: some veins are not taken from the map's air (Nitrogen: the ground only, Ammonia: ground and oceans) —
                    // the air of a body is its ATMOSPHERE vein below
                    if (allowedResources.Contains(resource) && Colonies.Units.Table.VeinTakenFrom(resource, harvestType.ToString()))
                    {
                        // Homestead (А3, 7т): the points above are upstream's (up to 1 000, a multiple of 5); a point is
                        // 0.1 t a day (xenon 0.0001 of it, 7к) — the depot gets the vein in steps of the resource a day
                        // (Economy/Units.cfg, VEIN), rounded down. A resource without a vein entry is not taken.
                        var steps = Colonies.Units.Table.VeinSteps(resource, abundance);
                        if (steps < 0)
                        {
                            if (WarnedNoVein.Add(resource))
                                UnityEngine.Debug.LogWarning($"[Homestead] map vein {resource}: no VEIN or no RESOURCE step in Economy/Units.cfg — the survey does not take it");
                            continue;
                        }
                        abundance = steps;
                        var homesteadResourceName = resource + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX;
                        if (resourceList.ContainsKey(homesteadResourceName))
                        {
                            resourceList[homesteadResourceName] += abundance;
                        }
                        else
                        {
                            resourceList.Add(homesteadResourceName, abundance);
                        }
                    }
                }
            }

            // Veins of the whole body (Economy/Units.cfg): the air (ATMOSPHERE, Y-16 а; whatever the pressure, assumption А7) and
            // He-3 of the regolith (REGOLITH, ВЭ2) — the same vein at every surface depot of the body, which looks at the air and
            // the ground; not in orbit (Exospheric only there)
            CheckBodyVeinBodies();
            foreach (var harvestType in harvestTypes.Distinct())
            {
                foreach (var v in Colonies.Units.Table.VeinsOfBody(FlightGlobals.Bodies[bodyIndex].name, harvestType.ToString()))
                {
                    var name = v.Resource + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX;
                    resourceList.TryGetValue(name, out var have);
                    resourceList[name] = (int)Math.Min(int.MaxValue, (long)have + v.Steps);
                }
            }

            return resourceList;
        }
    }
}
