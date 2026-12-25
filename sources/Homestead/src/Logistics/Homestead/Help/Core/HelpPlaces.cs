using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Help.Core
{
    /// <summary>
    /// Which page tells about a window or a tab: the «?» in its title opens it (todo/homestead-help-tz.md, СП-3). Every window of Homestead has a line here
    /// (a test reads the sources: a new window or a new tab without one is red); a null page — nothing to tell, no «?».
    /// </summary>
    public static class HelpPlaces
    {
        /// <summary>The folder of the pack's own pages, GameData/zzz_PackHelp/HomesteadHelp: the name of its part.</summary>
        public const string Pack = "zzz_PackHelp";

        const string Own = HelpBook.Own + "/";

        /// <summary>The guide «С чего начать».</summary>
        public const string Start = Own + "start";

        /// <summary>The help window itself.</summary>
        public const string HelpWindow = "help";

        /// <summary>The colonies window keeps its place apart for each scene by its id: «colonies-flight», «colonies-ts»…; here it is one.</summary>
        const string Colonies = "colonies";

        /// <summary>«window» or «window/tab» — its page; «a|b» — a, and without it b.</summary>
        static readonly Dictionary<string, string> Table = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { HelpWindow, null },
            { "start", Start },
            { "finance/summary", Own + "money" },
            { "finance/departments", Own + "departments" },
            { "finance/science", Own + "departments" },
            { "finance/report", Own + "money" },
            { "finance/journal", Own + "money" },
            { "finance/history", Own + "money" },
            { "finance/settings", Start },
            { "ships", Own + "ships" },
            { "ships_crew", Own + "ships" },
            { "refit", Own + "ships" },
            { Colonies + "/depots", Own + "colony" },
            { Colonies + "/veins", Own + "site" },
            { Colonies + "/prospect", Own + "site" },
            { Colonies + "/sites", Own + "pads" },
            { Colonies + "/planner", Own + "production" },
            { Colonies + "/store", Own + "build" },
            { Colonies + "/routes", Own + "routes" },
            { Colonies + "/passengers", Own + "passengers" },
            { Colonies + "/roads", Own + "roads" },
            { Colonies + "/training", Own + "crew" },
            { Colonies + "/yard", Own + "yard" },
            { Colonies + "/accept", Own + "yard" },
            { Colonies + "/milestones", Own + "milestones" },
            { Colonies + "/comm", Own + "comms" },
            { "residents", Own + "people" },
            { "baseplan", Own + "build" },
            { "powerlines", Own + "power" },
            { "trip", Own + "radiation" },
            { "parcels", Own + "routes" },
            { "transfers", Own + "routes" },
            { "routes", Own + "routes" },
            { "port", Own + "routes" },
            { "ksc-flights", Own + "passengers" },
            { "modulebuild", Own + "yard" },
            { "yard", Own + "yard" },
            { "supply", Own + "contracts" },
            { "contracts", Own + "contracts" },
            { "kerbinsites", Own + "contracts" },
            { "service", Own + "upkeep" },
            { "servicematerials", Own + "upkeep" },
            { "trials/closed", Own + "production" },
            { "trials/licenses", Own + "power" },
            { "trials/open", Own + "production" },
            { "valve", Own + "money" },
            { "messages/log", null },
            { "messages/hidden", null },
            { "messages/weather", Pack + "/radiation|" + Own + "radiation" },
        };

        public static IEnumerable<string> Places => Table.Keys;

        static string Place(string window, string tab)
        {
            string w = window != null && window.StartsWith(Colonies + "-", StringComparison.Ordinal) ? Colonies : window ?? "";
            return string.IsNullOrEmpty(tab) ? w : w + "/" + tab;
        }

        /// <summary>The place has a line in the table (a page or a null).</summary>
        public static bool Knows(string window, string tab) => Table.ContainsKey(Place(window, tab));

        /// <summary>The pages of a window's open tab, the first there is counts; null — no page.</summary>
        public static string[] Of(string window, string tab) => Table.TryGetValue(Place(window, tab), out string pages) ? pages?.Split('|') : null;
    }
}
