using System;
using Homestead.Finance.Core;
using Homestead.UI;
using Homestead.UI.Core;
using TMPro;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// «Сводка» (section 11): the account, the month's income and expenses, what is left, how long the money lasts, the line
    /// «на ракеты» (ФН67), reputation with its inflow and equilibrium (ФН22), the colonies' threshold (ФН20) and the WOLF debt
    /// (ФН19). No decisions here.
    /// </summary>
    public class SummaryTab : FinTab
    {
        public override string Id => "summary";
        public override string Name => L("Tab_Summary");

        TextMeshProUGUI main, explain, payday;
        KeyValueTable month, rockets, rep, colonies;
        WarningBlock rocketWarning;
        /// <summary>D-6: «Разобрать модули» — while the colonies have a debt.</summary>
        HsRow valve;

        public override void Build(Transform body)
        {
            var root = Section(body);
            main = HsUi.Text(root, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            explain = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            payday = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.GroupGap);
            month = new KeyValueTable(root, L("Month"), L("UnitPerMonth"));
            HsUi.Gap(root, HsStyle.GroupGap);
            rocketWarning = new WarningBlock(root);
            rockets = new KeyValueTable(root, L("Rockets"), L("UnitPerMonth"));
            HsUi.Gap(root, HsStyle.GroupGap);
            rep = new KeyValueTable(root, L("Reputation"), L("UnitPoints"));
            HsUi.Gap(root, HsStyle.GroupGap);
            colonies = new KeyValueTable(root, L("Colonies"), L("UnitPerMonth"));
            valve = new HsRow(root, false, HsStyle.ButtonHeight + HsStyle.Step).FlushRight();
            valve.Label("", -1);
            HsButton.Create(valve.T, L("ValveOpen"), () => Valve.ValveWindow.Open(null, null), false, 180).SetTip(L("ValveOpenTip"));
            HsUi.Show(valve.Group, false);
        }

        public override bool Refresh(FinanceScenario s)
        {
            var m = s.Model;
            var o = s.Summary();
            double funds = Funding.Instance?.Funds ?? 0;
            bool changed = false;

            // The main figure (one per section, Wheat 22) and one phrase where it comes from. By MonthsLeft, not the sign of
            // the balance (М-4, money-Ar2-1): in the last months of the grace the balance is positive and the money still runs out
            // after it — «Денег хватит», as the forecast of a new sum says.
            if (o.Room <= 0 && o.Balance < 0)
                HsUi.Set(main, L("MainMinus", F(funds)), HsStyle.Ember);
            else if (!double.IsInfinity(o.MonthsLeft))
                HsUi.Set(main, L("MainMonths", Months(o.MonthsLeft)), o.MonthsLeft < 3 ? HsStyle.Ember : HsStyle.Wheat);
            else
                HsUi.Set(main, L("MainGrows", F(o.Balance)), HsStyle.Wheat);
            string why = o.Balance < 0 ? L("ExplainSpend", F(funds), F(-o.Balance)) : L("ExplainEarn", F(funds), F(o.Balance));
            if (o.Debt > 0) why += " " + L("ExplainDebt", F(o.Debt));
            HsUi.Set(explain, why);
            double now = FinanceScenario.Now(), day = Math.Max(1, KSPUtil.dateTimeFormatter.Day);
            HsUi.Set(payday, s.NextPayday < 0 ? L("PaydayNotStarted")
                : L("NextPayday", N(Math.Max(0, (s.NextPayday - now) / day), 1), Date(s.NextPayday)));

            month.Begin();
            bool grace = m.BaseIncomeStartPaydays > 0 && Math.Abs(m.BaseIncomeStart - m.BaseIncome) > 0.5;   // ДН14
            month.Row(L("RowIncome"), F(o.Income), hint: grace ? "Fin_Sum_Income" : "Fin_Sum_IncomeNoGrace");
            month.Row(L("RowUpkeep"), F(-o.Upkeep), hint: "Fin_Sum_Upkeep");
            month.Row(L("RowWages"), F(-o.Wages), hint: "Fin_Sum_Wages");
            if (o.Evumin > 0) month.Row(L("RowEvumin"), F(-o.Evumin), hint: "Fin_Sum_Evumin");
            month.Row(L("RowFeeAvg", N(m.FeeAvgMonths, 0)), F(-o.FeeAvg), hint: "Fin_Sum_LaunchFee");
            if (o.OtherAvg > 0) month.Row(L("RowOtherAvg", N(m.FeeAvgMonths, 0)), F(-o.OtherAvg), hint: "Fin_Sum_Other");
            month.Row(L("RowDepartments"), F(-o.Sums));
            if (o.WolfLines > 0) month.Row(L("RowColonies"), F(-o.WolfLines), hint: "Fin_Sum_Colonies");
            double promised = Training.TrainingScenario.Instance?.PromisedPerMonth() ?? 0;   // ТУ14: in «колонии» and in «занято»
            if (promised > 0) month.Row(L("RowPromised"), F(-promised), hint: "Fin_Sum_Promised");
            if (o.Contracts > 0) month.Row(L("RowContracts"), F(o.Contracts), hint: "Fin_Sum_Contracts");   // ЗК22: next to the lines they pay for first; what is left of the two — in the hint
            changed |= month.End();
            month.Total(L("RowLeft"), F(o.Balance), o.Balance < 0 ? HsStyle.Ember : HsStyle.Birch, "Fin_Sum_Left");

            changed |= RocketLines(o.Rockets, m, rocketWarning, rockets);

            rep.Begin();
            rep.Row(L("RepNow"), N(Reputation.CurrentRep, 1));
            rep.Row(L("RepInflow", o.RepInflowMonths), o.RepInflowMonths > 0 ? NumberFormat.Signed(o.RepInflowSum, 1, Ru) : None);
            rep.Row(L("RepDecay"), N(-Reputation.CurrentRep * m.RepDecay, 1), hint: "Fin_Rep_Decay");   // Ф37: what the next payday takes (ФН22)
            changed |= rep.End();

            colonies.Begin();
            colonies.Row(L("ColAllowed"), F(o.Allowed), hint: "Fin_Col_Allowed");
            if (o.AllowedByContracts > 0.5) colonies.Row(L("ColByContracts"), F(o.AllowedByContracts), hint: "Fin_Sum_Contracts");
            var money = s.ColonyMoney();   // В5
            colonies.Row(L("ColTaken"), F(o.Taken), hint: "Fin_Sum_Colonies");
            if (promised > 0) colonies.Row(L("RowPromised"), F(promised), hint: "Fin_Sum_Promised");
            colonies.Row(L("ColLeft"), money.LeftText, hint: "Fin_Col_Left");
            if (o.Sums > 0) colonies.Row(L("ColZero", F(o.SeveranceAtZeroSums)), F(o.AllowedAtZeroSums));
            colonies.Row(L("ColNeed"), money.NeedText, money.Short && o.Taken > 0 ? HsStyle.Ember : (Color?)null, hint: "Fin_Col_Need");
            if (o.Taken > 0)
            {
                colonies.Row(L("ColMinusNoInflow"), ColonyLines.When(money.MinusNoInflow), hint: "Fin_Col_MinusNoInflow");
                colonies.Row(L("ColMinusNow"), ColonyLines.When(money.MinusNow), money.MinusNow >= 0 ? HsStyle.Ember : (Color?)null, hint: "Fin_Col_MinusNow");
            }
            if (o.Debt > 0)
            {
                colonies.Row(L("ColDebt"), F(o.Debt), hint: "Fin_Col_Debt");
                colonies.Row(L("ColDebtShrinks"), o.DebtShrinksBelowSums < 0 ? L("Never") : F(o.DebtShrinksBelowSums));
            }
            changed |= colonies.End();
            bool takeApart = o.Debt > 0 && !HighLogic.LoadedSceneIsEditor;   // the valve's window is not in the editor
            if (valve.Group.gameObject.activeSelf != takeApart)
            {
                HsUi.Show(valve.Group, takeApart);
                changed = true;
            }
            return changed;
        }

        /// <summary>The line «на ракеты» (ФН67), shared with «Отделы»: silent before the first launch; a warning when the
        /// department sums are above zero, what is left is below the need and the account with WindowMonths of what is left
        /// does not cover the next rocket (RocketLine.Compute). The table shows only what is left; the need, the next rocket and
        /// the delay only in the warning (the need and next-rocket rows removed by the player's word 2026-11-14, the delay row
        /// «Суммы отделов отодвигают следующую ракету» 2026-11-29: without the rocket's price it read as nonsense).</summary>
        public static bool RocketLines(RocketLine r, FinanceModel m, WarningBlock warning, KeyValueTable table)
        {
            bool changed = false;
            if (r.Warning)
                changed |= warning.Set(L("RocketWarn", F(r.Left), F(r.Need)),
                    double.IsInfinity(r.MonthsDelay) ? L("RocketWarnNever", F(r.Next))
                    : r.MonthsDelay > 0 ? L("RocketWarnDelay", F(r.Next), Months(r.MonthsDelay))
                    : L("RocketWarnNow", F(r.Next), N(m.WindowMonths, 0)));
            else
                changed |= warning.Hide();
            if (table == null) return changed;
            table.Begin();
            if (r.Silent)
                table.Row(L("RocketSilent"), "");
            else
            {
                table.Row(L("RocketLeft"), F(r.Left), r.Left < 0 ? HsStyle.Ember : (Color?)null, hint: "Fin_Rockets_Left");
            }
            changed |= table.End();
            return changed;
        }
    }
}
