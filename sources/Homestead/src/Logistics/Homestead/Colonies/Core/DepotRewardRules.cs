using System;
using System.Collections.Generic;

namespace Homestead.Colonies.Core
{
    /// <summary>One row of the economy model's rewards table (balance.toml rep_rewards, Finance/Model.cfg): funds, reputation,
    /// science.</summary>
    public struct DepotRewardRow
    {
        public double Funds, Rep, Science;

        public DepotRewardRow(double funds, double rep, double science)
        {
            Funds = funds;
            Rep = rep;
            Science = science;
        }

        public bool IsZero => !(Funds > 0) && !(Rep > 0) && !(Science > 0);
    }

    public enum DepotEvent
    {
        /// <summary>The survey of a biome (Homestead_SurveyModule).</summary>
        Survey,
        /// <summary>The founding of a depot (Homestead_DepotModule).</summary>
        Founding,
    }

    /// <summary>
    /// Rewards for depots (todo/wolf-economy-implementation.md, stage 1, А6, А4, А5; ECONOMY.md section 7 «Награды»;
    /// rules_finance.txt ФН44, decision КРБ-3). Pure rules, no KSP; the game side is Colonies/DepotRewards.cs.
    /// - Only the first depot of a biome — the real biome of the place (А4), the orbit of a body is one biome — gets the row
    ///   «первое депо биома вне Кербина»; the second and next get the row «второе и следующие».
    /// - The home world (А5: «Кербин» = isHomeWorld): its surface gets the row «депо на поверхности Кербина» whatever happened
    ///   before (ФН44: nothing, the survey included), its orbit the row «депо на орбите Кербина» once (КРБ-3: only science).
    /// - ECONOMY.md section 7: «наука 50 + 50» — the science of a row is half at the biome's first survey and half at its first
    ///   founding, each once; funds and reputation come with the founding.
    /// - Reputation is set as an exact number, never above the cap (А6: SetReputation(current + N), not the stock curve).
    /// </summary>
    public static class DepotRewardRules
    {
        /// <summary>The key of a biome for «first of the biome»: body and real biome («Orbit» for an orbit).</summary>
        public static string BiomeKey(string body, string realBiome) => (body ?? "") + "|" + (realBiome ?? "");

        /// <summary>The row of the table for this place: <paramref name="rewardedBefore"/> — the biome already had this event
        /// (a survey or a founding) rewarded.</summary>
        public static DepotRewardRow Row(bool homeWorld, bool orbit, bool rewardedBefore, DepotRewardRow first,
            DepotRewardRow repeat, DepotRewardRow homeSurface, DepotRewardRow homeOrbit)
        {
            if (homeWorld && !orbit) return homeSurface;
            if (rewardedBefore) return repeat;
            return homeWorld ? homeOrbit : first;
        }

        /// <summary>What of <paramref name="row"/> this event pays: the founding the funds, the reputation and half the science; the
        /// survey nothing (todo/survey-timed-tz.md п. 8.6, МГ-К3: its science is the Kerbalism file of the biome — the row's other
        /// half stands for it in the model, rep_rewards.REW «первое депо биома» 100 = 50 for the founding + the file).</summary>
        public static DepotRewardRow ForEvent(DepotRewardRow row, DepotEvent ev) =>
            ev == DepotEvent.Survey ? new DepotRewardRow(0, 0, 0) : new DepotRewardRow(row.Funds, row.Rep, row.Science / 2);

        /// <summary>Reputation to add to <paramref name="current"/>: <paramref name="rep"/>, never above <paramref name="max"/>.</summary>
        public static double RepToAdd(double rep, double current, double max)
        {
            if (!(rep > 0) || double.IsNaN(current) || double.IsNaN(max)) return 0;
            return Math.Max(0, Math.Min(rep, max - current));
        }

        /// <summary>A depot of the registry, for the marks of a save that had depots before the marks existed.</summary>
        public struct KnownDepot
        {
            public string Body, RealBiome;
            public bool Established, Surveyed;
        }

        /// <summary>The marks a save gets the first time the rewards run on it: every biome with an established depot has had
        /// its founding, every surveyed one its survey — so an old save does not pay again for biomes it has.</summary>
        public static void Seed(IEnumerable<KnownDepot> depots, ISet<string> founded, ISet<string> surveyed)
        {
            if (depots == null) return;
            foreach (var d in depots)
            {
                var key = BiomeKey(d.Body, d.RealBiome);
                if (d.Established) founded.Add(key);
                if (d.Surveyed) surveyed.Add(key);
            }
        }
    }
}
