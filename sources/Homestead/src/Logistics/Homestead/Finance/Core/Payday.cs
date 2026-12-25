using System;

namespace Homestead.Finance.Core
{
    /// <summary>What the payday needs to know, all at the moment it fires (ФН2).</summary>
    public sealed class PaydayInput
    {
        /// <summary>Funds at the start of the day.</summary>
        public double Funds;
        /// <summary>WOLF debt at the start of the day (ФН19): how much of the negative account WOLF lines made.</summary>
        public double WolfDebt;
        /// <summary>Reputation now, before the decay of this day.</summary>
        public double Reputation;
        /// <summary>Step 2: upkeep of the buildings, wages, the Aevumin surcharge, long-flight bonuses, launch fees of the
        /// month (funds, all not negative).</summary>
        public double Upkeep, Wages, Evumin, Bonuses, LaunchFees;
        /// <summary>Department sums for the coming month, by Dept.</summary>
        public double[] Sums = new double[3];
        /// <summary>The lowest sum the lack of money may cut each department to, by Dept (СЕР28: the ship department not below
        /// the routes' reserve floor, Reserve.Floor; the others 0).</summary>
        public double[] Floors = new double[3];
        /// <summary>Step 5: WOLF lines of the month (virtual launch fees, supplies, depot wages), charged after everything.</summary>
        public double WolfLines;
        /// <summary>What Kerbin's contracts pay for the month (ЗК3): they cover the WOLF lines, the rest is income of the day.</summary>
        public double Contracts;
    }

    public sealed class PaydayResult
    {
        /// <summary>Income of the reputation (step 1).</summary>
        public double Income;
        /// <summary>ЗК3: what the contracts paid over the WOLF lines of the month — income of the day too, seen by the lack of money (step 4).</summary>
        public double Spare;
        /// <summary>The payday's number and the base of its income (ДН14), for the report and the career log.</summary>
        public int Number;
        public double Base;
        /// <summary>Step 2 total: upkeep + wages + Aevumin + bonuses + launch fees.</summary>
        public double Expenses;
        /// <summary>Cuts for lack of money (ФН17), by Dept; 0 where nothing was cut.</summary>
        public double[] Cuts = new double[3];
        /// <summary>Department sums after the cuts: charged now, for the coming month.</summary>
        public double[] Sums = new double[3];
        /// <summary>Severance of the cuts (ФН11): charged now, the cut saves nothing this month.</summary>
        public double Severance;
        public double FundsAfter, WolfDebtAfter;
        /// <summary>Reputation after the decay (ФН22) — set with SetReputation, without the stock curve (T30).</summary>
        public double ReputationAfter;
        /// <summary>ФН17: sums at zero and the account (with the WOLF debt) below zero — the Astronaut Complex, SPH and VAB
        /// close until the next payday.</summary>
        public bool CloseFacilities;

        public double SumsTotal => Sums[0] + Sums[1] + Sums[2];
        public double CutsTotal => Cuts[0] + Cuts[1] + Cuts[2];
        public bool Cut => CutsTotal > 0;
    }

    /// <summary>
    /// Payday (ФН2), one order:
    /// 1) income = max(0, reputation × income per point + the base of this payday), by the reputation now; the base is
    ///    BaseIncomeStart for the first BaseIncomeStartPaydays paydays of a game, BaseIncome after them (ДН14, a grace of
    ///    the start), the payday's number taken from its time (<see cref="NumberAt"/>); the contracts of Kerbin (ЗК3) pay the
    ///    WOLF lines of the month first, what is over is income of this step too;
    /// 2) upkeep, wages, Aevumin, bonuses, launch fees of the month;
    /// 3) department sums for the next month;
    /// 4) lack of money (ФН17): looks at funds + WOLF debt at the start of the day + income − step 2 − step 3; below zero —
    ///    sums are cut construction, science, ships, each by the lack rounded up to RoundSum but not below its floor
    ///    (СЕР28: the ship department keeps the routes' reserve), with severance (ФН11);
    ///    then WOLF debt = min(debt, max(0, −funds));
    /// 5) WOLF lines the contracts did not cover, after everything, below zero too: what goes below zero adds to the WOLF debt (ФН19);
    /// 6) reputation decay (ФН22).
    /// The report and the alarm (step 7) are the caller's.
    /// </summary>
    public static class Payday
    {
        /// <summary>The number of the payday at <paramref name="when"/> in a career (1 — the first, a month after the start at
        /// UT 0, ФН3): from the time, not a counter (a load, a revert or the switch of the module do not move it; nothing in
        /// the save). The 1e-9 of a month takes in the clock's rounding: the paydays of kerbalizm2 fall 0.02–0.03 s after
        /// k × MonthSeconds.</summary>
        public static int NumberAt(double when, double monthSeconds)
        {
            if (!(monthSeconds > 0) || double.IsNaN(when)) return 1;
            double k = Math.Floor(when / monthSeconds + 1e-9);
            return k < 1 ? 1 : k > int.MaxValue ? int.MaxValue : (int)k;
        }

        /// <summary>The base of payday <paramref name="number"/> (ДН14): BaseIncomeStart for the paydays 1…BaseIncomeStartPaydays,
        /// BaseIncome after them.</summary>
        public static double BaseAt(FinanceModel m, int number) =>
            number >= 1 && number <= m.BaseIncomeStartPaydays ? m.BaseIncomeStart : m.BaseIncome;

        /// <summary>Income of payday <paramref name="number"/> at this reputation (step 1).</summary>
        public static double Income(FinanceModel m, double reputation, int number) =>
            Math.Max(0, reputation * m.RepIncomePerPoint + BaseAt(m, number));

        /// <summary>Income at this reputation with the base after the grace (BaseIncome): the threshold of the colonies (ФН20,
        /// ДН14 — lasting obligations on a temporary income would be a sure WOLF debt) and the balance after the grace.</summary>
        public static double IncomeAfterGrace(FinanceModel m, double reputation) =>
            Math.Max(0, reputation * m.RepIncomePerPoint + m.BaseIncome);

        /// <summary>
        /// The WOLF debt is the part of a negative account that WOLF lines made (ФН19), so it is never more than the negative
        /// part of the account now. Payday keeps it so (step 4), but money that comes between paydays (a contract, a refund)
        /// lifts the account without touching the stored debt: a stale debt would count the same money twice in
        /// «funds + WOLF debt». Every reader takes the debt through this.
        /// </summary>
        public static double Debt(double funds, double wolfDebt) => Math.Max(0, Math.Min(wolfDebt, Math.Max(0, -funds)));

        /// <summary>Payday <paramref name="number"/> (<see cref="NumberAt"/> of its time; the base of step 1 depends on it).</summary>
        public static PaydayResult Run(FinanceModel m, PaydayInput i, int number)
        {
            var r = new PaydayResult { Income = Income(m, i.Reputation, number), Number = number, Base = BaseAt(m, number) };
            r.Expenses = i.Upkeep + i.Wages + i.Evumin + i.Bonuses + i.LaunchFees;
            for (int d = 0; d < 3; d++) r.Sums[d] = Math.Max(0, i.Sums[d]);
            double debt0 = Debt(i.Funds, i.WolfDebt);

            // ЗК3: were the contracts paid last, the lack of money would cut the departments on the very day their money comes
            double contracts = Math.Max(0, i.Contracts), lines = Math.Max(0, i.WolfLines), spare = Math.Max(0, contracts - lines);
            r.Spare = spare;
            double lack = -(i.Funds + debt0 + r.Income + spare - r.Expenses - r.SumsTotal);
            if (lack > 0)
                foreach (var d in Depts.CutOrder)
                {
                    int k = (int)d;
                    double floor = Math.Max(0, i.Floors?[k] ?? 0);
                    if (lack <= 0 || r.Sums[k] <= floor + 1e-6) continue;
                    double cut = Math.Min(r.Sums[k] - floor, RoundUp(lack, m.RoundSum));
                    r.Sums[k] -= cut;
                    r.Cuts[k] = cut;
                    r.Severance += cut * m.SeveranceMonths;
                    lack -= cut;
                }

            double funds = i.Funds + r.Income + spare - r.Expenses - r.SumsTotal - r.Severance;
            double debt = Math.Min(debt0, Math.Max(0, -funds));
            // СЕР30: closed when every sum is at its floor (no reserve — 0, as before) and the account is below zero.
            bool atFloors = true;
            for (int d = 0; d < 3; d++)
                if (r.Sums[d] > Math.Max(0, i.Floors?[d] ?? 0) + 1e-6) atFloors = false;
            r.CloseFacilities = atFloors && funds + debt < 0;

            double wolf = Math.Max(0, lines - contracts);
            debt += Math.Max(0, wolf - Math.Max(0, funds));
            funds -= wolf;

            r.FundsAfter = funds;
            r.WolfDebtAfter = debt;
            r.ReputationAfter = i.Reputation - i.Reputation * m.RepDecay;
            return r;
        }

        public static double RoundUp(double v, double step) => Math.Ceiling(v / step - 1e-9) * step;
    }
}
