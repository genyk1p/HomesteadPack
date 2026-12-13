using System;
using Homestead.Finance.Core;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// What the start window remembers in a career (todo/finance-module-tz.md, Ф-22): it was shown (it opens by itself once),
    /// and anything was bought or launched (then the start funds line goes away). A career that has no record yet decides at
    /// its first look (<see cref="StartChecks.FirstLook"/>): one that launched a vessel already is an old career — no window;
    /// one whose account is no more its starting funds has spent. Until it has decided, both flags read «yes» — the safe
    /// side: no window by itself, no «Fix» of the funds. Spending is any change of the account by half a fund or more but
    /// the window's own setting of the start funds, and any rollout.
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToNewCareerGames | ScenarioCreationOptions.AddToExistingCareerGames,
        GameScenes.SPACECENTER, GameScenes.FLIGHT, GameScenes.EDITOR, GameScenes.TRACKSTATION)]
    public class StartScenario : ScenarioModule
    {
        public static StartScenario Instance { get; private set; }

        bool shown, spent, decided;
        /// <summary>The account as last seen (a change of nothing is no spending); NaN until the first frame.</summary>
        double seen = double.NaN;

        /// <summary>The window has been shown (or the career is an old one, or not decided yet).</summary>
        public bool Shown => !decided || shown;
        /// <summary>Anything was bought or launched (or not decided yet): the start funds can no more be set by the window.</summary>
        public bool Spent => !decided || spent;

        public override void OnAwake()
        {
            Instance = this;
            GameEvents.OnFundsChanged.Add(OnFundsChanged);
            GameEvents.OnVesselRollout.Add(OnRollout);
        }

        void OnDestroy()
        {
            GameEvents.OnFundsChanged.Remove(OnFundsChanged);
            GameEvents.OnVesselRollout.Remove(OnRollout);
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            if (Funding.Instance != null) seen = Funding.Instance.Funds;
        }

        public override void OnLoad(ConfigNode node)
        {
            bool s = false, p = false;
            if (node.TryGetValue("shown", ref s))
            {
                node.TryGetValue("spent", ref p);
                shown = s;
                spent = p;
                decided = true;
            }
        }

        public override void OnSave(ConfigNode node)
        {
            Decide(true);
            node.AddValue("shown", shown);
            node.AddValue("spent", spent);
        }

        /// <summary>
        /// A career without a record: launched before — old (no window, funds spent); the account moved from its starting
        /// funds — spent; else new. Needs the career's progress (its own scenario, loaded in the same scene): while it is not
        /// there, nothing is decided unless <paramref name="must"/> (a save) — then the career counts as old, the safe side.
        /// Returns whether it is decided.
        /// </summary>
        public bool Decide(bool must = false)
        {
            if (decided) return true;
            bool launched, moved = false;
            try
            {
                var p = ProgressTracking.Instance;
                if (p == null || p.firstLaunch == null)
                {
                    if (!must) return false;
                    Debug.LogWarning("[Homestead] start window: the career's progress not loaded when saving — taken as an old career, no window");
                    launched = true;
                }
                else launched = p.firstLaunch.IsReached || p.firstLaunch.IsComplete;
                var career = HighLogic.CurrentGame?.Parameters?.Career;
                if (Funding.Instance != null && career != null)
                    moved = StartChecks.Moved(career.StartingFunds, Funding.Instance.Funds);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] start window: the career's progress not read — taken as an old career, no window: {e}");
                launched = true;
            }
            decided = true;
            StartChecks.FirstLook(launched, moved, out shown, out spent);
            Debug.Log("[Homestead] start window: first look at this career — " +
                      (launched ? "launched before, no window" : moved ? "new, the window opens in the Space Center; the account " +
                          "is not its starting funds, no funds line" : "new, the window opens in the Space Center"));
            return true;
        }

        public void MarkShown()
        {
            Decide(true);
            shown = true;
        }

        void OnFundsChanged(double funds, TransactionReasons reason)
        {
            double before = seen;
            seen = funds;
            if (StartSettings.SettingFunds || !Decide() || spent) return;
            if (StartChecks.Moved(before, funds)) spent = true;
        }

        void OnRollout(ShipConstruct ship)
        {
            if (Decide()) spent = true;
        }
    }
}
