using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Colonies.Core;
using Homestead.Finance;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Colonies
{
    /// <summary>
    /// Which biomes have had their depot rewards (stage 1, А6; rules — Colonies/Core/DepotRewardRules.cs): keys «body|real
    /// biome» of the first founding and of the first survey. A save that had depots before these marks existed gets them from
    /// its registry once, before the first reward (<see cref="DepotRewards.EnsureSeeded"/>), so it does not pay again.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION,
        GameScenes.EDITOR)]
    public class DepotRewardsScenario : ScenarioModule
    {
        const string SeededKey = "seeded", FoundedKey = "founded", SurveyedKey = "surveyed";

        public static DepotRewardsScenario Instance { get; private set; }
        internal readonly HashSet<string> Founded = new HashSet<string>();
        internal readonly HashSet<string> Surveyed = new HashSet<string>();
        internal bool Seeded;

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            Founded.Clear();
            Surveyed.Clear();
            Seeded = bool.TryParse(node.GetValue(SeededKey), out bool s) && s;
            foreach (var v in node.GetValues(FoundedKey)) Founded.Add(v);
            foreach (var v in node.GetValues(SurveyedKey)) Surveyed.Add(v);
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            node.AddValue(SeededKey, Seeded);
            foreach (var k in Founded.OrderBy(k => k, StringComparer.Ordinal)) node.AddValue(FoundedKey, k);
            foreach (var k in Surveyed.OrderBy(k => k, StringComparer.Ordinal)) node.AddValue(SurveyedKey, k);
        }
    }

    /// <summary>
    /// Pays the rewards of a depot's founding and of a biome's survey from the economy model's table (Finance/Model.cfg,
    /// balance.toml rep_rewards; А6, ФН44, КРБ-3): funds into the account (journal article «colony_reward»), science, reputation
    /// as an exact number up to the cap. Replaces upstream's reward for every depot and survey (difficulty settings, the stock
    /// reputation curve). Works with the finance module switched off in the difficulty settings and in a science game (the
    /// table is read from Model.cfg either way); a missing or broken Model.cfg turns off both the finance module and these
    /// rewards (one error in KSP.log).
    /// </summary>
    public static class DepotRewards
    {
        /// <summary>True while a depot reward's funds are being added: the finance journal books the change as «colony_reward»
        /// («Награда за депо»).</summary>
        internal static bool Paying { get; private set; }
        static bool warnedNoTable;

        /// <summary>The real biome of a depot (А4) from its name in the registry: «Orbit» for an orbit; a base with coordinates —
        /// its biome in the catalog (the biome at the base's centre, the same for every vessel inside the base); otherwise
        /// <paramref name="fallback"/> — for a vessel the science biome under it (the name is a plain biome then, or a landedAt
        /// place of the space center), for a depot of an old save its own name. Never the base's name.</summary>
        public static string RealBiome(string body, string depotBiome, Func<string> fallback)
        {
            depotBiome = depotBiome ?? "";
            if (depotBiome.StartsWith("Orbit")) return "Orbit";
            return Homestead.Bases.BasesScenario.Catalog.Get(body, depotBiome)?.Biome ?? fallback();
        }

        static string UnderVessel(Vessel vessel) =>
            vessel.situation == Vessel.Situations.ORBITING ? "Orbit"
                : ScienceUtil.GetExperimentBiome(vessel.mainBody, vessel.latitude, vessel.longitude);

        /// <summary>«body|real biome» (А4) of the depot <paramref name="depotBiome"/> the vessel founds or surveys: a base's biome
        /// from the catalog, otherwise the science biome under the vessel, «Orbit» in orbit. One key for the rewards and for the
        /// shared veins of a biome (А3).</summary>
        public static string PlaceKey(Vessel vessel, string depotBiome) =>
            DepotRewardRules.BiomeKey(vessel.mainBody.name, RealBiome(vessel.mainBody.name, depotBiome, () => UnderVessel(vessel)));

        /// <summary>The same for a module deployed at the depot <paramref name="body"/>:<paramref name="depotBiome"/> from a warehouse
        /// or an inventory (Construction/CampDeploy, Р7): <paramref name="vessel"/> — the vessel at the node, or null (then a
        /// surface depot without a base, an old save's, is its own name).</summary>
        public static string PlaceKey(string body, string depotBiome, Vessel vessel) =>
            DepotRewardRules.BiomeKey(body, RealBiome(body, depotBiome, () => vessel != null ? UnderVessel(vessel) : depotBiome));

        /// <summary>Marks for a save older than them (once): every established or surveyed depot of the registry has had its
        /// reward. Called before this founding or survey sets its own flag on the depot (the depot itself may already be in the
        /// registry from its other event): only what the save did before is marked. A base's biome is the one at its centre
        /// (the catalog); a depot of an old save that stood in a neighbouring biome inside its base radius leaves that biome
        /// unmarked — old saves only, a new game starts with no depots.</summary>
        public static void EnsureSeeded(IDepotRegistry registry)
        {
            var s = DepotRewardsScenario.Instance;
            if (s == null || s.Seeded || registry == null) return;
            var known = new List<DepotRewardRules.KnownDepot>();
            foreach (var d in registry.GetDepots())
            {
                string biome = d.Biome ?? "";
                string real = RealBiome(d.Body, biome, () => biome);
                known.Add(new DepotRewardRules.KnownDepot
                {
                    Body = d.Body, RealBiome = real, Established = d.IsEstablished, Surveyed = d.IsSurveyed,
                });
            }
            DepotRewardRules.Seed(known, s.Founded, s.Surveyed);
            s.Seeded = true;
            Debug.Log($"[Homestead] depot rewards: marks taken from {known.Count} depot(s) of the save — founded " +
                      $"{s.Founded.Count}, surveyed {s.Surveyed.Count} biome(s)");
        }

        /// <summary>The reward of <paramref name="ev"/> for the depot <paramref name="depotBiome"/> (its name in the registry: a
        /// base's name or a biome) the vessel founds or surveys, once per real biome and event.</summary>
        public static void Give(Vessel vessel, string depotBiome, DepotEvent ev)
        {
            var s = DepotRewardsScenario.Instance;
            var m = Finances.Model;
            if (s == null || m == null)
            {
                if (!warnedNoTable)
                    Debug.LogError("[Homestead] depot rewards: " + (m == null
                        ? "no economy model (GameData/Homestead/Finance/Model.cfg)" : "no DepotRewardsScenario in this game") +
                        " — depots and surveys give no reward");
                warnedNoTable = true;
                return;
            }
            bool orbit = vessel.situation == Vessel.Situations.ORBITING;
            bool home = Places.IsHome(vessel.mainBody);   // А5: «Кербин»
            string key = PlaceKey(vessel, depotBiome);
            var marks = ev == DepotEvent.Survey ? s.Surveyed : s.Founded;
            bool before = marks.Contains(key);
            var row = DepotRewardRules.ForEvent(DepotRewardRules.Row(home, orbit, before, m.DepotFirst, m.DepotRepeat,
                m.DepotHomeSurface, m.DepotHomeOrbit), ev);
            // The biome is marked once its reward is decided: a part the game has no place for (funds and reputation in a
            // science game) is not owed later. Each part is paid on its own; the log says what was really paid.
            marks.Add(key);
            double funds = 0, science = 0, rep = 0;
            var failed = new List<string>();
            if (row.Funds > 0 && Funding.Instance != null)
                Pay("funds", failed, () =>
                {
                    Paying = true;
                    try
                    {
                        Funding.Instance.AddFunds(row.Funds, TransactionReasons.ContractReward);
                    }
                    finally
                    {
                        Paying = false;
                    }
                    funds = row.Funds;
                    Message("#LOC_Homestead_REWARDS_FUNDS_ADDED_MESSAGE", row.Funds);
                });
            if (row.Science > 0 && ResearchAndDevelopment.Instance != null)
                Pay("science", failed, () =>
                {
                    ResearchAndDevelopment.Instance.AddScience((float)row.Science, TransactionReasons.ContractReward);
                    science = row.Science;
                    Message("#LOC_Homestead_REWARDS_SCIENCE_ADDED_MESSAGE", row.Science);
                });
            if (row.Rep > 0 && Reputation.Instance != null)
                Pay("reputation", failed, () =>
                {
                    float was = Reputation.Instance.reputation;
                    double add = DepotRewardRules.RepToAdd(row.Rep, was, m.RepMax);
                    if (!(add > 0)) return;   // at the cap
                    Reputation.Instance.SetReputation((float)(was + add), TransactionReasons.ContractReward);
                    rep = Reputation.Instance.reputation - was;
                    Message("#LOC_Homestead_REWARDS_REPUTATION_ADDED_MESSAGE", rep);
                });
            Debug.Log($"[Homestead] depot rewards: {ev} at {key}{(before ? " (biome rewarded before)" : "")}" +
                      $"{(home ? (orbit ? ", home orbit" : ", home surface") : "")}: table funds {row.Funds:F0}, " +
                      $"reputation {row.Rep:F2}, science {row.Science:F1}; paid funds {funds:F0}, reputation {rep:F2}, " +
                      $"science {science:F1}" + (failed.Count > 0 ? "; NOT paid (error): " + string.Join(", ", failed) : ""));
        }

        static void Pay(string what, List<string> failed, Action pay)
        {
            try
            {
                pay();
            }
            catch (Exception e)
            {
                failed.Add(what);
                Debug.LogError($"[Homestead] depot rewards: {what} not paid: {e}");
            }
        }

        /// <summary>The upstream messages («You gained {0} Funds!», ｢0｣ in the localization files): the amount with its digits
        /// grouped by three, as the colony windows show numbers.</summary>
        static void Message(string key, double amount)
        {
            string text = Localizer.Format(key);
            try
            {
                text = string.Format(text, HomesteadUnits.Format((int)Math.Round(amount)));
            }
            catch (FormatException)
            {
                Debug.LogWarning($"[Homestead] depot rewards: message {key} has no {{0}} for the amount: «{text}»");
            }
            Messenger.DisplayMessage(text);
        }
    }
}
