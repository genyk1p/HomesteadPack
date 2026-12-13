using System.Collections.Generic;
using Homestead.Finance.Core;
using Homestead.Trials.Core;
using UnityEngine;

namespace Homestead.Trials
{
    /// <summary>
    /// The field trials of a save (todo/trials-tz.md, Т1, Т6): the node SCENARIO name = TrialsScenario —
    ///   open = GROUP, recipe = RecipeKey, license = RecipeKey (a reactor license passed), seeded = GROUP | RecipeKey,
    ///   deployed = RecipeKey, TRIAL { group, done_kg }, REACTOR { recipe, part, vessel, seconds } (the vessel testing a license),
    ///   CREDITED { recipe, share } (the share of a license's trial whose science was given).
    /// «journal = True» marks a save that has kept the journal since it got
    /// this scenario: a save without it may have had depots before (they seed nothing, ИС-К11) — written once the first
    /// seeding has said how many (FieldTrials.EnsureSeeded).
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames, GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION,
        GameScenes.EDITOR)]
    public class TrialsScenario : ScenarioModule
    {
        const string JournalKey = "journal";

        public static TrialsScenario Instance { get; private set; }

        internal readonly TrialState State = new TrialState();
        /// <summary>OnLoad has run: the journal is read (seeding before it would seed from nothing — for good).</summary>
        internal bool Loaded { get; private set; }
        /// <summary>Seeding was tried since the load (Trials.EnsureSeeded).</summary>
        internal bool SeedTried;
        /// <summary>The loaded save had no journal yet (its node lacked «journal = True»).</summary>
        internal bool NoJournal;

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
            var errors = new List<string>();
            State.Load(ToRaw(node), errors);   // TrialState.Load: the node's keys
            foreach (var e in errors)
                Debug.LogError("[Homestead] trials: " + e);
            // a save that has not kept the journal yet (a new game, or one from before the trials): the depots it has then are
            // counted once, at the first seeding (FieldTrials.EnsureSeeded) — the registry may not be loaded yet here
            NoJournal = !(bool.TryParse(node.GetValue(JournalKey), out var journal) && journal);
            Loaded = true;
            SeedTried = false;
            FieldTrials.Invalidate();
            FieldTrials.OnScenarioLoaded();
        }

        public override void OnSave(ConfigNode node)
        {
            base.OnSave(node);
            // until the first seeding has counted the depots of a save from before the journal, it stays such a save
            if (!NoJournal)
                node.AddValue(JournalKey, true);
            var raw = new RawNode();
            State.Save(raw);
            Write(raw, node);
        }

        internal static RawNode ToRaw(ConfigNode node)
        {
            var raw = new RawNode();
            foreach (ConfigNode.Value v in node.values)
                raw.Values.Add(new KeyValuePair<string, string>(v.name, v.value));
            foreach (ConfigNode child in node.nodes)
                raw.Nodes.Add(new KeyValuePair<string, RawNode>(child.name, ToRaw(child)));
            return raw;
        }

        static void Write(RawNode raw, ConfigNode node)
        {
            foreach (var v in raw.Values)
                node.AddValue(v.Key, v.Value);
            foreach (var c in raw.Nodes)
                Write(c.Value, node.AddNode(c.Key));
        }
    }
}
