using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Homestead.Colonies
{
    /// <summary>
    /// Recipes of which a real biome holds one (Homestead_RecipeOption.OnePerBiome; Е2, r4-Q2 A: the small fission plant — «одна на
    /// БИОМ», «в игре — навсегда»): keys «recipe key|body|real biome» (А4, DepotRewards.PlaceKey) of the modules joined to a depot.
    /// A module that joined stays for good — but for the debt's valve (Valve/DebtValve), which frees its key.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION,
        GameScenes.EDITOR)]
    public class OnePerBiomeScenario : ScenarioModule
    {
        const string TakenKey = "taken";

        public static OnePerBiomeScenario Instance { get; private set; }
        internal readonly HashSet<string> Taken = new HashSet<string>();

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
            Taken.Clear();
            foreach (var v in node.GetValues(TakenKey)) Taken.Add(v);
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            foreach (var k in Taken.OrderBy(k => k, StringComparer.Ordinal)) node.AddValue(TakenKey, k);
        }

        static string Key(string recipeKey, string placeKey) => recipeKey + "|" + placeKey;

        static bool _saidNotLoaded;

        /// <summary>The recipe is already in this place (null — the scenario is not loaded: the caller refuses, a second plant
        /// in a biome must not slip through).</summary>
        public static bool? IsTaken(string recipeKey, string placeKey)
        {
            if (Instance == null)
            {
                // the warehouse tab asks twice a second («развернуть»): said once a session
                if (!_saidNotLoaded)
                    Debug.LogError("[Homestead] OnePerBiomeScenario not loaded: a one-per-biome recipe cannot be checked");
                _saidNotLoaded = true;
                return null;
            }
            return Instance.Taken.Contains(Key(recipeKey, placeKey));
        }

        public static void Take(string recipeKey, string placeKey)
        {
            if (Instance == null)
            {
                Debug.LogError($"[Homestead] OnePerBiomeScenario not loaded: {recipeKey} in {placeKey} not recorded");
                return;
            }
            Instance.Taken.Add(Key(recipeKey, placeKey));
        }

        /// <summary>The module of this key was taken apart by the debt's valve: the place may take another.</summary>
        internal static void Free(string recipeKey, string placeKey)
        {
            if (Instance == null || !Instance.Taken.Remove(Key(recipeKey, placeKey)))
                Debug.LogError($"[Homestead] {recipeKey} in {placeKey}: no one-per-biome mark to free{(Instance == null ? " (the scenario is not loaded)" : "")}");
        }
    }
}
