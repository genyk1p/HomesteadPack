using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Colonies;
using Homestead.Finance.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The wages of those who live in the nodes (ECONOMY.md 7: 500 funds a month × a crew point, so the roster's wage of the same
    /// stars; tourists get none) — the colony line «depot_wages»: an integral over time (В1), paid after everything, into the
    /// colonies' debt too (ФН19), one of the obligations of the threshold (В4). A ship with a crew joining a node asks the threshold
    /// first (<see cref="SettleRefusal"/>). And what the planner and the summary tell of the colonies' money (В5,
    /// <see cref="ColonyLines"/>).
    /// </summary>
    public partial class FinanceScenario
    {
        public const string WagesLine = "depot_wages";

        /// <summary>The residents' wages are booked up to here; NaN — a save from before them (0.9.6): they run from the first look.</summary>
        double depotWagesAt = double.NaN;

        /// <summary>Funds a month of one resident.</summary>
        public static double WageOf(Resident r) => r == null || !r.Crew || Finances.Model == null ? 0 : Costs.Wage(Finances.Model, r.Level);

        static IEnumerable<Resident> AllResidents() =>
            Routes.Fleets.Registry?.GetDepots().OfType<Depot>().SelectMany(d => d.Residents) ?? Enumerable.Empty<Resident>();

        public double DepotWagesPerMonth() => AllResidents().Sum(WageOf);

        /// <summary>What the residents have earned since the last booking up to <paramref name="upTo"/>, each from the day of settling;
        /// with <paramref name="book"/> — charged (<see cref="AccrueWolf"/>) and the clock moved there. Whoever leaves a node must be
        /// booked before (Colonies/Unsettling.Leave). The colonies not loaded — nothing, the clock stays.</summary>
        public double BookDepotWages(double upTo, bool book)
        {
            if (Routes.Fleets.Registry == null || double.IsNaN(upTo) || double.IsInfinity(upTo)) return 0;
            double month = MonthSeconds, at = depotWagesAt, sum = 0;
            if (!double.IsNaN(at) && month > 0)
                foreach (var r in AllResidents())
                    sum += WageOf(r) * Math.Max(0, upTo - Math.Max(at, r.SettledAt)) / month;
            if (!book) return sum;
            if (sum > 0) AccrueWolf(WagesLine, sum);
            if (double.IsNaN(at) || upTo > at) depotWagesAt = upTo;
            return sum;
        }

        /// <summary>The first look at a save without the clock: what was before it is not charged.</summary>
        void StartWages(double now)
        {
            if (double.IsNaN(depotWagesAt)) depotWagesAt = now;
        }

        void LoadWages(ConfigNode node) => depotWagesAt = Saved(node, "depotWagesAt", double.NaN);

        void SaveWages(ConfigNode node)
        {
            if (!double.IsNaN(depotWagesAt)) node.AddValue("depotWagesAt", depotWagesAt.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>В3, В4: why these may not settle into a node now (the account below zero; the colonies' lines with their wages over
        /// the threshold), for the player; null — they may. Their wages (and Aevumin) leave the roster's, the threshold grows by it
        /// (the Aevumin not of those without life support in the node). <paramref name="polled"/> — asked by a window all the time: a failure of a
        /// source goes to KSP.log once, not at every look.</summary>
        public static string SettleRefusal(List<Resident> crew, bool polled = false)
        {
            var fin = Instance;
            double add = crew?.Sum(WageOf) ?? 0;
            if (fin == null || !(add > 0)) return null;
            double leaves = add + crew.Count(r => r.Crew && !r.NoLifeSupport) * fin.AevuminPerKerbal();
            string F(double v) => UI.Core.NumberFormat.Whole(v, Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru")) ?? "?";
            switch (fin.CanTakeObligation(add, out double allowed, out double taken, leaves, !polled))
            {
                case Obligations.Refusal.Minus: return Localizer.Format("#LOC_Homestead_Wages_Minus", F(add));
                case Obligations.Refusal.AboveThreshold: return Localizer.Format("#LOC_Homestead_Wages_Threshold", F(add), F(taken + add), F(allowed))
                    + FirstContractHint(allowed, taken + add, leaves) + Training.TrainingScenario.PromisedText();
                case Obligations.Refusal.Unknown: return Localizer.Format("#LOC_Homestead_Wages_Unknown");
                default: return null;
            }
        }

        /// <summary>В5: the colonies' money as it is, or with <paramref name="add"/> funds a month more (a ship's crew that would settle;
        /// <paramref name="leaves"/> — what their leaving takes off the roster's wages).</summary>
        public ColonyLines ColonyMoney(double add = 0, double leaves = 0)
        {
            var o = Summary(leaves);
            double costs = o.Upkeep + o.Wages + o.Evumin, lines = o.Taken + Math.Max(0, add);
            // what really comes a month: over the months recorded, not the threshold's average (В4 divides a young record by 12)
            double inflow = o.RepInflowMonths > 0 ? o.RepInflowSum / o.RepInflowMonths : 0;
            var i = new ColonyForecastInput
            {
                Funds = o.Funds, WolfDebt = WolfDebt, Reputation = Reputation.CurrentRep, Costs = costs, Lines = lines, Contracts = o.Contracts, NextPaydayNumber = NextPaydayNumber,
            };
            foreach (var d in Depts)
            {
                i.Sums[(int)d.Kind] = d.Sum;
                i.Floors[(int)d.Kind] = SumFloor(d.Kind);
            }
            return new ColonyLines
            {
                Lines = lines, Added = Math.Max(0, add), Allowed = o.Allowed, Inflow = inflow, Minus = o.Funds < 0,
                NeedInflow = ColonyForecast.NeedInflow(Model, costs, o.Sums, lines, o.Contracts),
                MinusNoInflow = ColonyForecast.MinusMonth(Model, i, 0), MinusNow = ColonyForecast.MinusMonth(Model, i, inflow),
            };
        }
    }

    /// <summary>В5: the five numbers of the colonies' money (the summary of the finance window, the planner of the VAB).</summary>
    public sealed class ColonyLines
    {
        /// <summary>Funds a month: all the colonies' lines; of them by the ship planned; allowed (В4).</summary>
        public double Lines, Added, Allowed;
        /// <summary>Points a month: needed to pay for all (<see cref="ColonyForecast.NeedInflow"/>); the average of the recorded months.</summary>
        public double NeedInflow, Inflow;
        /// <summary>The payday the account goes below zero (<see cref="ColonyForecast.MinusMonth"/>): the inflow stopped, the inflow as it is.</summary>
        public int MinusNoInflow, MinusNow;

        /// <summary>В3: the account is below zero — no new obligation, whatever is allowed.</summary>
        public bool Minus;

        public double Left => Allowed - Lines;
        public bool Short => NeedInflow > Inflow + 1e-9;

        static string L(string key, params object[] args) => FinTab.L(key, args);

        public string LeftText => FinTab.F(Minus ? 0 : Math.Max(0, Left));
        public string NeedText => double.IsInfinity(NeedInflow) ? L("ColNeedNever") : FinTab.N(NeedInflow, 1);
        /// <summary>«через 26 мес.», «никогда», «уже».</summary>
        public static string When(int month) => month < 0 ? L("Never") : month == 0 ? L("ColNow") : L("ColInMonths", month);

        /// <summary>The lines of the VAB planner (ColonyUI.PlannerTab): text and whether it is red.</summary>
        public IEnumerable<(string text, bool red)> Planner()
        {
            yield return (Added > 0 ? L("PlanLinesAdded", FinTab.F(Lines), FinTab.F(Added)) : L("PlanLines", FinTab.F(Lines)), false);
            const string indent = "    ";   // not in the keys: a config value loses its first spaces
            if (Minus) yield return (indent + L(Added > 0 ? "PlanMinus" : "PlanMinusNow"), true);
            else yield return (indent + (Left < 0 ? L(Added > 0 ? "PlanOver" : "PlanOverNow", FinTab.F(-Left)) : L("PlanLeft", LeftText)), Left < 0);
            yield return (indent + L("PlanNeed", NeedText, FinTab.N(Inflow, 1)), Short && Lines > 0);
            if (!(Lines > 0)) yield break;
            yield return (indent + L("PlanNoInflow", When(MinusNoInflow)), false);
            yield return (indent + L("PlanNow", When(MinusNow)), MinusNow >= 0);
        }
    }

    /// <summary>The residents' wages among the colonies' running lines and obligations. Registered once, at the start.</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class WagesMoney : MonoBehaviour
    {
        void Awake()
        {
            FinanceScenario.WolfRateSources.Add(() => FinanceScenario.Instance?.DepotWagesPerMonth() ?? 0);
            FinanceScenario.WolfAccruals.Add((upTo, book) => FinanceScenario.Instance?.BookDepotWages(upTo, book) ?? 0);
            Destroy(this);
        }
    }
}
