using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The money of Kerbin's contracts (КТР-4, todo/contracts-tz.md; rules_contracts.txt ЗК3–ЗК5): what they have earned since the last payday, by goods, and what they pay
    /// a month now. The payday covers the colonies' lines with it first, the rest is income of the day (Core.Payday). The contracts themselves are the registry's
    /// (Homestead.Exports), joined by two functions.
    /// </summary>
    public partial class FinanceScenario
    {
        /// <summary>Earned since the last payday: resource -> funds.</summary>
        public readonly Dictionary<string, double> ContractMonth = new Dictionary<string, double>(StringComparer.Ordinal);
        public double ContractMonthTotal => ContractMonth.Values.Sum();

        /// <summary>Funds a month the signed contracts pay (set by Exports.ExportMoney at the start of the game).</summary>
        public static Func<double> ContractSource;
        /// <summary>(upTo, book): what they have earned from their clock to upTo; with book — given to <see cref="AccrueContract"/>, the clock moved.</summary>
        public static Func<double, bool, double> ContractAccrual;
        /// <summary>Failures said already (<see cref="SayContractError"/>): two sources may fail in turn.</summary>
        readonly HashSet<string> contractErrors = new HashSet<string>();
        /// <summary>Sums of the save that did not read: saved back as they were.</summary>
        readonly List<KeyValuePair<string, string>> unreadContractMonth = new List<KeyValuePair<string, string>>();

        /// <summary>The contracts pay and may be signed: the finances and the switch «Контракты Кербина» both on.</summary>
        public static bool ContractsOn => Finances.Enabled && Finances.KerbinContracts;

        /// <summary>
        /// The switch as it was up to now (<see cref="WatchContracts"/>). What has run since the clock belongs to it, not to the switch of this moment: turned off for a
        /// year and on again, the year is not paid; turned off in the middle of a month, its first half is.
        /// </summary>
        bool? contractsWereOn;
        public bool ContractsAccrue => contractsWereOn ?? ContractsOn;

        /// <summary>Every frame out of the editor, the module on or off: the switch changed — the clock is closed at <paramref name="now"/>, with money only if they were
        /// on. The first frame of a scene only remembers.</summary>
        void WatchContracts(double now)
        {
            bool on = ContractsOn;
            if (contractsWereOn == on) return;
            if (contractsWereOn.HasValue)
            {
                double earned = BookContracts(now);
                Debug.Log($"[Homestead] contracts: switched {(on ? "on" : "off")} at UT {now:F0}, {earned:F0} earned up to it");
            }
            contractsWereOn = on;
        }

        /// <summary>What the contracts have earned up to <paramref name="upTo"/>, booked or only counted; a failure — 0, said in KSP.log: the payday goes on without it.</summary>
        public double BookContracts(double upTo, bool book = true)
        {
            try
            {
                double v = ContractAccrual?.Invoke(upTo, book) ?? 0;
                return v > 0 && !double.IsInfinity(v) ? v : 0;
            }
            catch (Exception e)
            {
                SayContractError(book, $"the contracts failed to {(book ? "book" : "forecast")} up to UT {upTo:F0}", e);
                return 0;
            }
        }

        /// <summary>Funds a month they pay now; 0 — switched off, or the source failed (said in KSP.log): the threshold is then the careful one.</summary>
        public double ContractRate()
        {
            if (!ContractsOn) return 0;
            try
            {
                double v = ContractSource?.Invoke() ?? 0;
                return v > 0 && !double.IsInfinity(v) ? v : 0;
            }
            catch (Exception e)
            {
                SayContractError(false, "what the contracts pay is not counted, taken as nothing", e);
                return 0;
            }
        }

        void SayContractError(bool always, string what, Exception e)
        {
            if (contractErrors.Add(e.ToString()) || always) Debug.LogError($"[Homestead] finance: {what}: {e}");
        }

        /// <summary>Gives the month <paramref name="funds"/> of a good's contracts; false — not a sum above zero or no resource, nothing taken. While they are switched off
        /// nothing is taken either, and that is done (true).</summary>
        public bool AccrueContract(string resource, double funds)
        {
            if (!(funds > 0) || double.IsInfinity(funds) || string.IsNullOrEmpty(resource)) return false;
            if (!ContractsAccrue) return true;
            ContractMonth.TryGetValue(resource, out double had);
            ContractMonth[resource] = had + funds;
            return true;
        }

        void LoadContractMonth(ConfigNode node)
        {
            ContractMonth.Clear();
            unreadContractMonth.Clear();
            var cn = node.GetNode("CONTRACT_MONTH");
            if (cn == null) return;
            foreach (ConfigNode.Value v in cn.values)
                if (double.TryParse(v.value, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) && x >= 0 && !double.IsInfinity(x)) ContractMonth[v.name] = x;
                else
                {
                    unreadContractMonth.Add(new KeyValuePair<string, string>(v.name, v.value));
                    Debug.LogError($"[Homestead] finance: saved contract money {v.name} = '{v.value}' is not a sum — kept as it was, not paid");
                }
        }

        void SaveContractMonth(ConfigNode node)
        {
            if (ContractMonth.Count == 0 && unreadContractMonth.Count == 0) return;
            var cn = node.AddNode("CONTRACT_MONTH");
            foreach (var kv in ContractMonth) cn.AddValue(kv.Key, kv.Value.ToString("R", CultureInfo.InvariantCulture));
            foreach (var kv in unreadContractMonth) cn.AddValue(kv.Key, kv.Value);
        }

        /// <summary>
        /// ЗК5: when nothing is allowed and no contract is signed yet, a refusal of a route or of settlers names the ways out with their numbers: how much to cut from the
        /// departments (only if that is enough), how many points of reputation a year are short (only if it is the inflow that holds). <paramref name="allowed"/>,
        /// <paramref name="need"/> — funds a month allowed, and of all the obligations with the new one; <paramref name="leaves"/> — what leaves the roster with it (the
        /// settlers' wages). "" — nothing to add.
        /// </summary>
        public static string FirstContractHint(double allowed, double need, double leaves = 0)
        {
            var fin = Instance;
            if (fin == null || !ContractsOn || allowed >= 1 || fin.ContractRate() > 0) return "";
            var o = fin.Summary(leaves);
            Core.Obligations.WaysOut(fin.Model, Reputation.CurrentRep, o.RepInflowAvg, o.Upkeep + o.Wages + o.Evumin, o.Sums, o.Contracts, need, out double cut, out double points);
            string text = "";
            if (cut > 0) text += " " + UI.HsText.Format("#LOC_Homestead_Contracts_WayCut", Money(cut));
            if (points > 0) text += " " + UI.HsText.Format("#LOC_Homestead_Contracts_WayPoints", FinTab.N(Math.Ceiling(points), 0));
            return text;
        }
    }
}
