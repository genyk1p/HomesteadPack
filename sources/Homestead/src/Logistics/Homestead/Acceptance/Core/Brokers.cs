using System;
using System.Collections.Generic;

namespace Homestead.Acceptance.Core
{
    /// <summary>
    /// ПМ8: who moved a resource — the crew with its life support, or the station — by Kerbalism's brokers: a record [category,
    /// id, title] and a rate for everyone who gave or took the resource in the step (ПМ-Ф1).
    /// </summary>
    public sealed class Brokers
    {
        /// <summary>Kerbalism shows a rule that acts at intervals (drinking, eating) twice: the meal itself and its average under
        /// the rule's name with this ending (Ar2-1) — only the meal moved anything.</summary>
        public const string AverageEnding = "Avg";
        const string Kerbal = "Kerbal", Converter = "Converter";

        readonly HashSet<string> lifeSupport;

        public Brokers(IEnumerable<string> lifeSupportProcesses)
        {
            lifeSupport = new HashSet<string>(lifeSupportProcesses ?? new string[0], StringComparer.Ordinal);
        }

        /// <summary>The broker is a rule of the crew or a life support process; <paramref name="average"/> — only the average of
        /// one (nothing moved).</summary>
        public bool IsCrew(string category, string id, out bool average)
        {
            average = category == Kerbal && id != null && id.EndsWith(AverageEnding, StringComparison.Ordinal);
            return category == Kerbal || category == Converter && id != null && lifeSupport.Contains(id);
        }

        /// <summary>What the crew with its life support moved, units a second (signed): the meals as they came.</summary>
        public double CrewRate(IEnumerable<KeyValuePair<string[], double>> brokers)
        {
            double rate = 0;
            foreach (var b in brokers)
                if (IsCrew(b.Key[0], b.Key[1], out bool average) && !average) rate += b.Value;
            return rate;
        }

        /// <summary>The same on the average: for how long the crew's supplies last — the interval rules by their average, the
        /// meals themselves left out.</summary>
        public double CrewAverageRate(IList<KeyValuePair<string[], double>> brokers)
        {
            var interval = new HashSet<string>(StringComparer.Ordinal);
            foreach (var b in brokers)
                if (IsCrew(b.Key[0], b.Key[1], out bool average) && average)
                    interval.Add(b.Key[1].Substring(0, b.Key[1].Length - AverageEnding.Length));
            double rate = 0;
            foreach (var b in brokers)
                if (IsCrew(b.Key[0], b.Key[1], out bool average) && (average || !interval.Contains(b.Key[1]))) rate += b.Value;
            return rate;
        }

        /// <summary>What the crew eats and drinks at intervals, on the average, units a second (what its recycler gives back is not
        /// taken off: a meal is whole).</summary>
        public double MealRate(IEnumerable<KeyValuePair<string[], double>> brokers)
        {
            double rate = 0;
            foreach (var b in brokers)
                if (IsCrew(b.Key[0], b.Key[1], out bool average) && average && b.Value < 0) rate -= b.Value;
            return rate;
        }

        /// <summary>What the station's processes take of a resource, units a second (of the batteries' charge — kW): Kerbalism's processes and
        /// greenhouses, and the one it knows by <paramref name="alsoId"/> (the tanks of KSPIE that turn a gas into liquid). The crew, its
        /// life support, the ship's systems and the drills are not they.</summary>
        public double PlantsRate(IEnumerable<KeyValuePair<string[], double>> brokers, string alsoId)
        {
            double rate = 0;
            foreach (var b in brokers)
                if (b.Value < 0 && b.Key[0] != "Harvester" && (ProcessOf(b.Key[0], b.Key[1]) != null || !string.IsNullOrEmpty(alsoId) && b.Key[1] == alsoId))
                    rate -= b.Value;
            return rate;
        }

        /// <summary>What Kerbalism's drills and pumps give, units a second.</summary>
        public static double MinedRate(IEnumerable<KeyValuePair<string[], double>> brokers)
        {
            double rate = 0;
            foreach (var b in brokers)
                if (b.Key[0] == "Harvester" && b.Value > 0) rate += b.Value;
            return rate;
        }

        /// <summary>The station's process behind a broker, by the name of the config (ПМ13): «kerbalism:the process», «harvest:drill»;
        /// null — the crew, the ship's systems, or a broker of many (KSPIE and the stock: «Others»).</summary>
        public string ProcessOf(string category, string id)
        {
            if (string.IsNullOrEmpty(id) || IsCrew(category, id, out _)) return null;
            if (category == "Harvester") return "harvest:drill";
            if (id == "Greenhouse") return "kerbalism:Greenhouse";
            return category == Converter && id != "StockConverter" && id != "FissionReactor" ? "kerbalism:" + id : null;
        }

        /// <summary>A rule of the crew lives by the resource (food, water, oxygen): without it the kerbals die.</summary>
        public static bool CrewLivesBy(IEnumerable<KeyValuePair<string[], double>> brokers)
        {
            foreach (var b in brokers)
                if (b.Key[0] == Kerbal && b.Value < 0) return true;
            return false;
        }

        /// <summary>The life support processes named in the mod's config that Kerbalism's profile does not have: their words
        /// changed, and the crew's water would pass for the station's input.</summary>
        public List<string> Missing(ICollection<string> profileProcesses)
        {
            var missing = new List<string>();
            foreach (var p in lifeSupport)
                if (!profileProcesses.Contains(p)) missing.Add(p);
            missing.Sort(StringComparer.Ordinal);
            return missing;
        }
    }
}
