using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Contracts;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// Contract money becomes reputation (todo/finance-module-tz.md, Ф-4; rules_finance.txt ФН24; moved from Bureaucracy 1.8.14,
    /// ContractInterceptor and ContractConfiguratorBridge, MIT, Finance/NOTICE.txt): contract_funds_per_rep funds = 1 point,
    /// at least 1 point for completion. The advance goes into the completion reward only; the failure penalty is what the
    /// failure would cost in money in stock, the failure money less the advance (<see cref="Core.ContractMoney.FailureRep"/>;
    /// СКВ4, todo/scan-milestones-tz.md СВ-8), and a parameter's failure money is its penalty. A contract is converted when it is offered and,
    /// once per loaded game, every contract when Mission Control opens (stock and Contract Configurator's). The reputation is
    /// still paid by the stock contract code (AddReputation with its curve, T10). Milestones: MilestoneRewards.cfg.
    /// Change against Bureaucracy: a contract is converted when it has any money (advance, completion, failure or a
    /// parameter's), not only a completion reward, and the parameters' failure money becomes reputation too — otherwise such
    /// a contract would still pay or take money. Converting again finds no money and does nothing.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class ContractRewards : MonoBehaviour
    {
        static bool listDone;
        static Func<IEnumerable<object>> ccContracts;
        static bool ccTried;

        void Awake()
        {
            DontDestroyOnLoad(this);
            GameEvents.Contract.onOffered.Add(OnOffered);
            GameEvents.onGUIMissionControlSpawn.Add(OnMissionControl);
            GameEvents.onGameStateLoad.Add(OnGameLoad);
            GameEvents.onGameNewStart.Add(OnNewGame);
            GameEvents.Contract.onContractsLoaded.Add(OnContractsLoaded);
        }

        void OnDestroy()
        {
            GameEvents.Contract.onOffered.Remove(OnOffered);
            GameEvents.onGUIMissionControlSpawn.Remove(OnMissionControl);
            GameEvents.onGameStateLoad.Remove(OnGameLoad);
            GameEvents.onGameNewStart.Remove(OnNewGame);
            GameEvents.Contract.onContractsLoaded.Remove(OnContractsLoaded);
        }

        void OnGameLoad(ConfigNode _) => listDone = false;
        void OnNewGame() => listDone = false;

        /// <summary>The contracts of the loaded game: the exploration ones paid once (<see cref="OneReward"/>) — also those
        /// accepted before Homestead 0.8.34, before Mission Control is opened.</summary>
        void OnContractsLoaded()
        {
            if (!Finances.Enabled || ContractSystem.Instance == null) return;
            int n = 0;
            foreach (var c in ContractSystem.Instance.Contracts.ToList())
                try
                {
                    if (OneReward(c)) n++;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] finance: exploration contract {c?.Title}: reputation not set to one reward: {e}");
                }
            if (n > 0) Debug.Log($"[Homestead] finance: {n} exploration contracts pay their reputation once (contract, not its parameters)");
        }

        void OnOffered(Contract contract)
        {
            if (!Finances.Enabled) return;
            try
            {
                OneReward(contract);
                if (Convert(contract))
                    Debug.Log($"[Homestead] finance: offered contract «{contract.Title}»: money -> reputation " +
                              $"(completion {contract.ReputationCompletion:F2}, failure {contract.ReputationFailure:F2})");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: contract {contract?.Title} not converted to reputation: {e}");
            }
        }

        void OnMissionControl()
        {
            if (!Finances.Enabled || listDone) return;
            listDone = true;
            int n = 0;
            var all = new List<Contract>();
            if (ContractSystem.Instance != null) all.AddRange(ContractSystem.Instance.Contracts);
            all.AddRange(CcContracts());
            foreach (var c in all.Distinct())
                try
                {
                    OneReward(c);
                    if (Convert(c)) n++;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] finance: contract {c?.Title} not converted to reputation: {e}");
                }
            Debug.Log($"[Homestead] finance: Mission Control: {all.Count} contracts, {n} converted to reputation");
        }

        /// <summary>
        /// Move the contract's money into reputation; false when it had no money. A contract already accepted (Active —
        /// offered while the module was off) has had its advance paid in money, and its completed parameters their reward:
        /// those are not counted again, only zeroed (review 2026-11-12).
        /// </summary>
        public static bool Convert(Contract c)
        {
            var m = Finances.Model;
            if (c == null || m == null) return false;
            bool accepted = c.ContractState == Contract.State.Active;
            var parameters = c.AllParameters.ToList();
            var open = parameters.Where(p => p.State != ParameterState.Complete).ToList();
            // an exploration contract's own money is already the sum of its parameters' (OneReward): not counted twice
            double paramFunds = c is FinePrint.Contracts.ExplorationContract ? 0 : open.Sum(p => p.FundsCompletion);
            double paramFail = parameters.Sum(p => p.FundsFailure);
            if (c.FundsAdvance <= 0 && c.FundsCompletion <= 0 && c.FundsFailure <= 0 && parameters.Sum(p => p.FundsCompletion) <= 0
                && paramFail <= 0)
                return false;
            double per = m.ContractFundsPerRep;
            double advance = accepted ? 0 : c.FundsAdvance;
            float completion = (float)((advance + c.FundsCompletion + paramFunds) / per);
            // Stock takes −|ReputationFailure| on failure (Contract.Fail): keep it a positive penalty and add the money's —
            // the failure money less the advance, which it already holds (stock and Contract Configurator; СКВ4, СВ-8).
            float failure = (float)Core.ContractMoney.FailureRep(c.FundsFailure, advance, per);
            c.ReputationCompletion = Math.Max(1f, c.ReputationCompletion + completion);
            c.ReputationFailure = Math.Abs(c.ReputationFailure) + failure;
            foreach (var p in parameters)
            {
                if (p.FundsFailure > 0)
                    p.ReputationFailure = Math.Abs(p.ReputationFailure) + (float)(p.FundsFailure / per);
                p.FundsCompletion = 0;
                p.FundsFailure = 0;
            }
            c.FundsAdvance = 0;
            c.FundsCompletion = 0;
            c.FundsFailure = 0;
            return true;
        }

        /// <summary>
        /// The game's exploration contracts (FinePrint ExplorationContract, the «world firsts» of the record-keeping society)
        /// pay their reputation twice: each milestone parameter gets its reward and the contract gets the sum of them again
        /// (ExplorationContract.SetRewards, AC :888789-888824) — the career log of kerbalizm2 has two equal ContractReward
        /// lines at each completion (circle «careerlog», Н7; the player: pay it once, ФН24 counts the contract's reward). Here
        /// the contract keeps the sum and the parameters pay no reputation: an open parameter's reward goes to 0; a milestone
        /// already reached (a contract accepted before Homestead 0.8.34) was paid — the game zeroes a parameter's reward when it
        /// pays it (ContractParameter.AwardCompletion, AC :918486-918487), so what it paid is counted again by the game's own
        /// formula (SetRewards, AC :888801) and comes off the contract's. Its science is left as the game pays it. Done once: a
        /// contract is unprocessed while an open milestone still has a reward (an active contract always has an open one);
        /// after the pass all are 0 and a second call changes nothing. True when something changed.
        /// </summary>
        public static bool OneReward(Contract c)
        {
            if (!(c is FinePrint.Contracts.ExplorationContract)) return false;
            if (c.ContractState != Contract.State.Offered && c.ContractState != Contract.State.Active) return false;
            var milestones = c.AllParameters.OfType<FinePrint.Contracts.Parameters.ProgressTrackingParameter>().ToList();
            if (!milestones.Any(p => p.State != ParameterState.Complete && p.ReputationCompletion != 0)) return false;
            foreach (var p in milestones)
            {
                if (p.State == ParameterState.Complete)
                {
                    float paid = PaidMilestone(p);
                    c.ReputationCompletion = Math.Max(0f, c.ReputationCompletion - paid);
                    Debug.Log($"[Homestead] finance: «{c.Title}»: milestone reached before 0.8.34 paid {paid:F1} reputation — off the contract's");
                }
                p.ReputationCompletion = 0;
            }
            return true;
        }

        /// <summary>The reputation a reached milestone of an exploration contract paid: the game's own formula of its reward
        /// (ExplorationContract.SetRewards: ceil(world-first contract reward ÷ 2)).</summary>
        static float PaidMilestone(FinePrint.Contracts.Parameters.ProgressTrackingParameter p)
        {
            var ms = p.milestone;
            if (ms == null) return 0;
            return Mathf.Ceil(FinePrint.Utilities.ProgressUtilities.WorldFirstStandardReward(FinePrint.Utilities.ProgressRewardType.CONTRACT,
                Currency.Reputation, ms.type, ms.body) / 2f);
        }

        /// <summary>Contract Configurator's current contracts (ConfiguredContract.CurrentContracts) by reflection; empty
        /// without the mod.</summary>
        static IEnumerable<Contract> CcContracts()
        {
            if (!ccTried)
            {
                ccTried = true;
                try
                {
                    Type t = null;
                    AssemblyLoader.loadedAssemblies.TypeOperation(x =>
                    {
                        if (x.FullName == "ContractConfigurator.ConfiguredContract") t = x;
                    });
                    var getter = t?.GetProperty("CurrentContracts", BindingFlags.Static | BindingFlags.Public)?.GetGetMethod();
                    if (getter != null)
                        ccContracts = (Func<IEnumerable<object>>)Delegate.CreateDelegate(typeof(Func<IEnumerable<object>>), getter);
                    else if (t != null)
                        Debug.LogWarning("[Homestead] finance: Contract Configurator found without CurrentContracts — its contracts are converted only when offered");
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Homestead] finance: Contract Configurator not reachable ({e.Message}) — its contracts are converted only when offered");
                }
            }
            if (ccContracts == null) return Enumerable.Empty<Contract>();
            try
            {
                return ccContracts()?.OfType<Contract>().ToList() ?? new List<Contract>();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] finance: Contract Configurator contracts not read: {e.Message}");
                return Enumerable.Empty<Contract>();
            }
        }
    }
}
