using System.Collections.Generic;
using System.Linq;
using Homestead.Colonies;
using Homestead.Colonies.Core;

namespace Homestead
{
    public class Homestead_CrewModule : VesselModule
    {
        // The model's units (ECONOMY.md, section 7, 7.1): a kerbal of a depot needs 1 LifeSupport and 1 Habitation and gives his
        // crew points (ResidentRules.Points). What he eats, breathes and leaves is in the life support recipe (LifeSupport на
        // 10 кербалов), not here — upstream's zero CO2 / Mulch / WasteWater outputs are gone (Mulch is not in the model).
        private const int REQUIRED_LIFE_SUPPORT = 1;
        private const int REQUIRED_HABITATION = 1;
        private static readonly string RESOURCE_NAME_LIFESUPPORT = "LifeSupport";
        private static readonly string RESOURCE_NAME_HABITATION = "Habitation";

        public static readonly string CREW_RESOURCE_SUFFIX = "CrewPoint";

        public IRecipe GetCrewRecipe()
        {
            return GetCrewRecipe(vessel.GetVesselCrew());
        }

        public static IRecipe GetCrewRecipe(List<ProtoCrewMember> roster)
        {
            return GetCrewRecipe(roster.Select(k => new KeyValuePair<string, int>(k.trait, k.experienceLevel)));
        }

        /// <summary>The crew recipe of a node's residents (Ф-18 «очки из списка»): the same points as when they settled — trait
        /// and stars as the names list keeps them.</summary>
        public static IRecipe GetCrewRecipe(IEnumerable<Resident> residents)
        {
            return GetCrewRecipe(residents.Select(r => new KeyValuePair<string, int>(r.Trait, r.Level)));
        }

        /// <summary>Crew recipe of kerbals given as trait -> stars: per kerbal 1 LifeSupport and 1 Habitation in, its points
        /// (ResidentRules.Points: 0★ = 1, L★ = 2L) of «trait + CrewPoint» out.</summary>
        static IRecipe GetCrewRecipe(IEnumerable<KeyValuePair<string, int>> crew)
        {
            var roster = crew.ToList();
            if (roster.Count < 1)
                return new Recipe();

            var inputs = new Dictionary<string, int>
            {
                { RESOURCE_NAME_LIFESUPPORT, 0 },
                { RESOURCE_NAME_HABITATION, 0 }
            };
            var outputs = new Dictionary<string, int>();
            foreach (var kerbal in roster)
            {
                inputs[RESOURCE_NAME_LIFESUPPORT] += REQUIRED_LIFE_SUPPORT;
                inputs[RESOURCE_NAME_HABITATION] += REQUIRED_HABITATION;

                var resourceName = kerbal.Key + CREW_RESOURCE_SUFFIX;
                var stars = ResidentRules.Points(kerbal.Value);
                if (!outputs.ContainsKey(resourceName))
                {
                    outputs.Add(resourceName, stars);
                }
                else
                {
                    outputs[resourceName] += stars;
                }
            }

            return new Recipe(inputs, outputs);
        }

        /// <summary>
        /// Determine if crew members are eligible for Homestead
        /// </summary>
        /// <returns></returns>
        public bool IsCrewEligible()
        {
            var roster = vessel.GetVesselCrew();
            if (roster.Count < 1)
                return true;

            //return !roster.Any(c => c.experienceLevel < 1);
            return true;
        }
    }
}
