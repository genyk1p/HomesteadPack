using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// What the window needs besides the payday (Ф-9, rules_finance.txt section 11): every change of the account with its
    /// reason for the journal («каждый приход и расход с причиной и датой»), the launches for the line «на ракеты» (ФН67) and
    /// the science studied per month for the history.
    /// </summary>
    public partial class FinanceScenario
    {
        const int LaunchesKept = 30;

        /// <summary>Launches, oldest first: the vessel's price at the rollout and its launch fee (ФН67).</summary>
        public readonly List<LaunchRecord> Launches = new List<LaunchRecord>();
        /// <summary>Science given to R&amp;D since the last payday (the month report and the history).</summary>
        public double ScienceMonth;

        double lastFunds = double.NaN;
        /// <summary>True while this module moves money itself: those changes are journaled with their own articles.</summary>
        bool ownChange;
        /// <summary>A vessel's name waiting for the journal line of its money (rollout, recovery): the stock handler of the
        /// same event may run before or after ours. Article -> (name, game time); used within a few seconds or dropped.</summary>
        readonly Dictionary<string, KeyValuePair<string, double>> pendingNames = new Dictionary<string, KeyValuePair<string, double>>();
        const double NameWaitSeconds = 5;
        /// <summary>The last fee booked: where it went, when and how much (a rollout deposit booked a moment before the
        /// rollout's own launch record is moved onto it).</summary>
        LaunchRecord lastFeeTarget;
        double lastFeeAt = double.NaN;
        int lastFeeAmount;

        void HookRecords(bool add)
        {
            if (add)
            {
                GameEvents.OnFundsChanged.Add(OnFundsChanged);
                GameEvents.OnVesselRollout.Add(OnRolloutRecord);
                GameEvents.onVesselRecoveryProcessing.Add(OnRecovering);
            }
            else
            {
                GameEvents.OnFundsChanged.Remove(OnFundsChanged);
                GameEvents.OnVesselRollout.Remove(OnRolloutRecord);
                GameEvents.onVesselRecoveryProcessing.Remove(OnRecovering);
            }
        }

        void LoadRecords(ConfigNode node)
        {
            Launches.Clear();
            var ln = node.GetNode("LAUNCHES");
            if (ln != null)
                foreach (var l in ln.GetNodes("LAUNCH"))
                    Launches.Add(new LaunchRecord { Time = D(l, "t"), Price = D(l, "price"), Fee = D(l, "fee") });
            ScienceMonth = Saved(node, "scienceMonth", 0);
        }

        void SaveRecords(ConfigNode node)
        {
            var ln = node.AddNode("LAUNCHES");
            foreach (var l in Launches)
            {
                var n = ln.AddNode("LAUNCH");
                n.AddValue("t", l.Time.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("price", l.Price.ToString("R", CultureInfo.InvariantCulture));
                n.AddValue("fee", l.Fee.ToString("R", CultureInfo.InvariantCulture));
            }
            node.AddValue("scienceMonth", ScienceMonth.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>The account as last seen; set in every scene's first frame (before that a change is not journaled).</summary>
        void WatchFunds()
        {
            if (double.IsNaN(lastFunds) && Funding.Instance != null)
                lastFunds = Funding.Instance.Funds;
        }

        /// <summary>Move money as this module (payday, a department sum): not journaled as a stock operation.</summary>
        void OwnFunds(double delta)
        {
            ownChange = true;
            try
            {
                Funding.Instance.AddFunds(delta, TransactionReasons.None);
            }
            finally
            {
                ownChange = false;
                lastFunds = Funding.Instance.Funds;
            }
        }

        /// <summary>Every other change of the account goes to the journal with the game's reason (article «stock_Reason»);
        /// money with the game's reason VesselRollout (the stock charge at the rollout, and whatever another mod books so) is the
        /// article «rocket», as are the list of ships' own charges and refunds (booked by FinanceScenario.Ships).</summary>
        void OnFundsChanged(double funds, TransactionReasons reason)
        {
            double was = lastFunds;
            lastFunds = funds;
            if (ownChange || double.IsNaN(was) || !Finances.Enabled) return;
            double delta = funds - was;
            if (Math.Abs(delta) < 0.5) return;
            string article = StartSettings.SettingFunds ? "start"   // the start window set the starting funds (Ф-22)
                : Colonies.DepotRewards.Paying ? "colony_reward"            // a depot reward of the model's table (stage 1 WOLF, А6)
                : reason == TransactionReasons.VesselRollout ? "rocket" : "stock_" + reason;
            string note = "";
            if (pendingNames.TryGetValue(article, out var pending))
            {
                pendingNames.Remove(article);
                if (Math.Abs(pending.Value - Now()) < NameWaitSeconds) note = pending.Key;
            }
            AddJournal(new MoneyLine { Time = Now(), Article = article, Amount = delta, Note = note });
        }

        /// <summary>Put a vessel's name on the line of <paramref name="article"/> just journaled without one, or on the next.</summary>
        void NameLine(string article, string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            double now = Now();
            var last = Journal.Count > 0 ? Journal[Journal.Count - 1] : null;
            if (last != null && last.Article == article && last.Note == "" && Math.Abs(last.Time - now) < NameWaitSeconds)
                last.Note = name;
            else
                pendingNames[article] = new KeyValuePair<string, double>(name, now);
        }

        void OnRecovering(ProtoVessel pv, KSP.UI.Screens.MissionRecoveryDialog dialog, float score) =>
            NameLine("stock_VesselRecovery", pv?.vesselName);

        static bool warnedStamp;

        /// <summary>For the career log only: the parts of a rolled-out ship get the id of its ship of the list (null — a rollout
        /// past the list) and «not left the ground», or «not known» while the takeoff is not watched (the finance module off;
        /// Ships.ShipCopies.StampLaunch). A failure loses the log's fields, nothing else: KSP.log once per run, the career log
        /// a line «launch_marks» with «error» each time (the parts may keep the marks of an older launch).</summary>
        static void StampLaunch(ShipConstruct ship, string listId)
        {
            try
            {
                Homestead.Ships.ShipCopies.StampLaunch(ship, listId, LaunchFees.Enabled);
            }
            catch (Exception e)
            {
                string name = ship?.shipName, why = e.GetType().Name + ": " + e.Message;
                Diagnostics.CareerEvents.Fire("launch_marks", () => Diagnostics.CareerEvents.F("ship", name, "id", listId, "error", why));
                if (warnedStamp) return;
                warnedStamp = true;
                Debug.LogWarning($"[Homestead] career log: the rollout of «{name}» not marked with its ship of the list (logged once; the career log's line «launch_marks» says it each time; money and rules do not use it): {e}");
            }
        }

        /// <summary>The stock game charges the vessel's price at the rollout (Funding.onVesselRollout; the money itself is
        /// journaled by <see cref="OnFundsChanged"/>): the name on that line and a launch for the line «на ракеты». The rollout
        /// deposit is booked by another handler of the same event (LaunchFeeSetup), before or after this one: either way it
        /// ends on this launch.</summary>
        void OnRolloutRecord(ShipConstruct ship)
        {
            if (ship == null) return;
            string listId = Yard.LaunchingShip?.Id;   // RefundListRollout takes it out of the list
            // A launch from the list (Ф-12) leaves the list whatever the switch (else the ship would stay «launching» and
            // come back on its site): the queued price + the crew's pockets; the game's charge is given back.
            double listPrice = RefundListRollout(ship);
            StampLaunch(ship, double.IsNaN(listPrice) ? null : listId);
            if (!Finances.Enabled) return;
            try
            {
                double price = listPrice;
                if (double.IsNaN(price))
                    price = ship.GetShipCosts(out _, out _, ShipConstruction.ShipManifest);
                double now = Now();
                NameLine("rocket", ship.shipName);
                var last = Launches.LastOrDefault();
                if (last != null && last.Price == 0 && Math.Abs(last.Time - now) < 1)
                {
                    last.Price = price;   // the deposit came first, into a new launch of the game's first rollout
                    return;
                }
                var launch = new LaunchRecord { Time = now, Price = price };
                AddLaunch(launch);
                if (lastFeeTarget != null && lastFeeTarget != launch && Math.Abs(lastFeeAt - now) < 1)
                {
                    // The deposit came first and went to the previous launch: move it here.
                    lastFeeTarget.Fee -= lastFeeAmount;
                    launch.Fee += lastFeeAmount;
                    lastFeeTarget = launch;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] finance: rollout not recorded for the line «на ракеты»: {e}");
            }
        }

        /// <summary>A booked launch fee goes to the latest launch: its rollout deposit and takeoff, but also a transfer
        /// between vessels (Г2) or another vessel's later takeoff (the sum spent on launches stays right, the split per launch is
        /// approximate). Before any rollout of the game a fee starts a launch of price 0.</summary>
        void RecordFee(int amount)
        {
            var last = Launches.LastOrDefault();
            if (last == null)
                AddLaunch(last = new LaunchRecord { Time = Now() });
            last.Fee += amount;
            lastFeeTarget = last;
            lastFeeAt = Now();
            lastFeeAmount = amount;
        }

        void AddLaunch(LaunchRecord r)
        {
            Launches.Add(r);
            while (Launches.Count > LaunchesKept) Launches.RemoveAt(0);
        }

        /// <summary>A launch fee given back (a rollout deposit of a vessel recovered without a takeoff): off the latest launch
        /// that holds that much (as <see cref="RecordFee"/>, the split per launch is approximate), else off the latest ones in turn.</summary>
        void UnrecordFee(double amount)
        {
            if (!(amount > 0)) return;
            var holder = Launches.LastOrDefault(l => l.Fee >= amount);
            if (holder != null)
            {
                holder.Fee -= amount;
                return;
            }
            for (int i = Launches.Count - 1; i >= 0 && amount > 0; i--)
            {
                double take = Math.Min(amount, Math.Max(0, Launches[i].Fee));
                Launches[i].Fee -= take;
                amount -= take;
            }
        }

        /// <summary>What the kept paydays paid by these articles, oldest first (averages of the summary, ФН67).</summary>
        public List<double> PaidByArticle(params string[] articles) =>
            Reports.Select(r => -r.Lines.Where(l => articles.Contains(l.Article)).Sum(l => l.Amount)).ToList();

        /// <summary>The numbers of the window section «Сводка» now; <paramref name="leaves"/> — funds a month that would go off the
        /// roster's wages and Aevumin (a crew about to settle into a node).</summary>
        public Overview Summary(double leaves = 0)
        {
            double wages = WagesNow(), evumin = AevuminForecast(), left = Math.Max(0, leaves - wages);   // the rest of it was Aevumin
            var i = new OverviewInput
            {
                Now = Now(), MonthSeconds = MonthSeconds,
                Funds = Funding.Instance?.Funds ?? 0, WolfDebt = WolfDebt, Reputation = Reputation.CurrentRep,
                NextPaydayNumber = NextPaydayNumber,   // ДН14: the next payday's income, the end of the grace
                Upkeep = UpkeepTotalNow(), Wages = Math.Max(0, wages - leaves), Evumin = Math.Max(0, evumin - left), WolfRate = WolfRate(), ContractRate = ContractRate(),
                RepInflow = RepInflow, FeesPaid = PaidByArticle("launch_fee"), OtherPaid = PaidByArticle("bonus"),
                Launches = Launches,
            };
            foreach (var d in Depts) i.Sums[(int)d.Kind] = d.Sum;
            return Core.Overview.Compute(Model, i);
        }
    }
}
