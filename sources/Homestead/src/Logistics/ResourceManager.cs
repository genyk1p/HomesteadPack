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
            bool forHomeworld = false) =>
            GetResourceAbundance(bodyIndex, altitude, latitude, longitude, harvestTypes, config, forHomeworld, null, true);

        /// <summary>
        /// The veins a survey measures at a point. <paramref name="names"/> — the map's resource names of a harvest type (null —
        /// ResourceMap.FetchAllResourceNames, which walks the whole resource cache every call: the prospecting count of a body,
        /// Prospect/VeinMaps, asks 64 800 points and keeps them); <paramref name="bodyVeins"/> — with the veins of the whole body
        /// (<see cref="BodyVeins"/>; the prospecting tab shows them apart).
        /// </summary>
        internal static Dictionary<string, int> GetResourceAbundance(
            int bodyIndex,
            double altitude,
            double latitude,
            double longitude,
            HarvestTypes[] harvestTypes,
            Configuration config,
            bool forHomeworld,
            Func<HarvestTypes, IList<string>> names,
            bool bodyVeins)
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

                var harvestableResources = names != null ? names(harvestType) : ResourceMap.Instance.FetchAllResourceNames(harvestType);
                foreach (var resource in harvestableResources)
                {
                    // a resource the depot would not take is not asked of the map (the map's call is the dear part; the result
                    // is the same — the test stood after the call before). Y-16 б: some veins are not taken from the map's air
                    // (Nitrogen: the ground only, Ammonia: ground and oceans) — the air of a body is its ATMOSPHERE vein
                    if (!allowedResources.Contains(resource) || !Colonies.Units.Table.VeinTakenFrom(resource, harvestType.ToString()))
                        continue;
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
                    var homesteadResourceName = resource + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX;
                    resourceList.TryGetValue(homesteadResourceName, out var had);
                    resourceList[homesteadResourceName] = (int)Math.Min(int.MaxValue, (long)had + steps);
                }
            }

            if (bodyVeins)
                AddBodyVeins(resourceList, FlightGlobals.Bodies[bodyIndex].name, harvestTypes);
            return resourceList;
        }

        /// <summary>The veins of the whole body a survey looking at <paramref name="harvestTypes"/> finds (by vein name, «AirVein»...);
        /// empty — none.</summary>
        internal static Dictionary<string, int> BodyVeins(string body, HarvestTypes[] harvestTypes)
        {
            var veins = new Dictionary<string, int>();
            AddBodyVeins(veins, body, harvestTypes);
            return veins;
        }

        /// <summary>
        /// Veins of the whole body (Economy/Units.cfg): the air (ATMOSPHERE, Y-16 а; whatever the pressure, assumption А7) and He-3
        /// of the regolith (REGOLITH, ВЭ2) — the same vein at every surface depot of the body, which looks at the air and the
        /// ground; not in orbit (Exospheric only there).
        /// </summary>
        static void AddBodyVeins(Dictionary<string, int> resourceList, string body, HarvestTypes[] harvestTypes)
        {
            CheckBodyVeinBodies();
            foreach (var harvestType in harvestTypes.Distinct())
            {
                foreach (var v in Colonies.Units.Table.VeinsOfBody(body, harvestType.ToString()))
                {
                    var name = v.Resource + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX;
                    resourceList.TryGetValue(name, out var have);
                    resourceList[name] = (int)Math.Min(int.MaxValue, (long)have + v.Steps);
                }
            }
        }
    }
}
