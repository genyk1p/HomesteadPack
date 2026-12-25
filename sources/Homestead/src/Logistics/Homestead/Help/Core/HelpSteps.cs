using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Help.Core
{
    /// <summary>The steps of the guide «С чего начать» (СП-4) the mod marks by itself: their ids, as «@step id» of the page, and the rule that is more than a look into a register.</summary>
    public static class HelpSteps
    {
        public const string Settings = "settings", Payday = "payday", Map = "map", Depot = "depot", Power = "power", People = "people",
            Production = "production", Route = "route";

        public static readonly string[] All = { Settings, Payday, Map, Depot, Power, Production, Route, People };

        /// <summary>
        /// A node makes something of its own: a resource comes to it a day that no route or road brings (<paramref name="brought"/>) and that is a product of a drill or a plant.
        /// Not products: veins, crew points and <paramref name="notMade"/> — services of the base (power, places, work) and what is left over from them (<see cref="Leftovers"/>).
        /// </summary>
        public static bool Makes(IEnumerable<KeyValuePair<string, int>> incoming, IDictionary<string, int> brought, ICollection<string> notMade) =>
            incoming.Any(r => r.Value - (brought.TryGetValue(r.Key, out int b) ? b : 0) > 0 && !notMade.Contains(r.Key)
                              && !r.Key.EndsWith("Vein", StringComparison.Ordinal) && !r.Key.EndsWith("CrewPoint", StringComparison.Ordinal));

        /// <summary>The services and all that comes out of the same recipes with them: spent fuel of a power station, waste water and carbon dioxide of a life support. So a base that only
        /// gathers carbon dioxide from the air is not taken for one that makes something: by its streams it cannot be told from a base with people.</summary>
        public static HashSet<string> Leftovers(IEnumerable<string> services, IEnumerable<ICollection<string>> outputsOfRecipes)
        {
            var given = new HashSet<string>(services, StringComparer.Ordinal);
            var all = new HashSet<string>(given, StringComparer.Ordinal);
            foreach (var o in outputsOfRecipes.Where(o => o.Any(given.Contains))) all.UnionWith(o);
            return all;
        }
    }
}
