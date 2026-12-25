using System;
using System.Linq;

namespace Homestead.Finance.Core
{
    /// <summary>What the forecast of the colonies' money starts from: the account and the month as they are now.</summary>
    public sealed class ColonyForecastInput
    {
        public double Funds, WolfDebt, Reputation;
        /// <summary>Upkeep, wages and Aevumin of the roster, funds a month. No launch fees and bonuses: the forecast, as the
        /// threshold (В4), counts the months without rockets.</summary>
        public double Costs;
        public double[] Sums = new double[3], Floors = new double[3];
        /// <summary>The colonies' lines, funds a month.</summary>
        public double Lines;
        /// <summary>What Kerbin's contracts pay, funds a month (ЗК3).</summary>
        public double Contracts;
        /// <summary>The number of the next payday (Payday.NumberAt: the grace of the start, ДН14); 0 — after the grace.</summary>
        public int NextPaydayNumber;
    }

    /// <summary>
    /// What the planner tells about the colonies' lasting lines (ECONOMY.md, раздел 18, В5; the numbers of the model — econ.py
    /// need_inflow and simulate_full, money_obligations_out.csv): the inflow of reputation that pays for them and the month in
    /// which the account goes below zero — the colonies' debt — if the inflow stays as it is or stops. Pure.
    /// </summary>
    public static class ColonyForecast
    {
        /// <summary>Months looked ahead (the model's 600): nothing within them — never.</summary>
        public const int Horizon = 600;

        /// <summary>Reputation points a month that keep the income at the month's costs, as the model counts them: R = (costs + sums +
        /// lines − base) ÷ income per point is the reputation after a payday's decay, inflow = R × d ÷ (1 − d). In the game the points
        /// of the month come before the payday (<see cref="MinusMonth"/>), so it is 2 % more than strictly needed. The base after the
        /// grace. <paramref name="contracts"/> — what Kerbin's contracts pay, taken off the costs. 0 — the base alone pays; +infinity — even the stock maximum of reputation would not.</summary>
        public static double NeedInflow(FinanceModel m, double costs, double sums, double lines, double contracts = 0)
        {
            if (!(m.RepIncomePerPoint > 0)) return double.PositiveInfinity;
            double rep = (Math.Max(0, costs) + Math.Max(0, sums) + Math.Max(0, lines) - Math.Max(0, contracts) - m.BaseIncome) / m.RepIncomePerPoint;
            if (rep <= 0) return 0;
            if (rep > m.RepMax) return double.PositiveInfinity;
            return m.RepDecay < 1 ? rep * m.RepDecay / (1 - m.RepDecay) : double.PositiveInfinity;
        }

        /// <summary>The payday (1 — the next one) after which the account is below zero, at <paramref name="inflow"/> points a
        /// month; 0 — it is below zero now; −1 — not within <see cref="Horizon"/>. The paydays go as they will
        /// (<see cref="Payday.Run"/>: the departments cut for lack of money stay cut), the points come before the payday.</summary>
        public static int MinusMonth(FinanceModel m, ColonyForecastInput i, double inflow)
        {
            if (i.Funds < 0) return 0;
            double funds = i.Funds, debt = i.WolfDebt, rep = i.Reputation;
            var sums = i.Sums.ToArray();
            int first = i.NextPaydayNumber > 0 ? i.NextPaydayNumber : m.BaseIncomeStartPaydays + 1;
            for (int k = 1; k <= Horizon; k++)
            {
                var r = Payday.Run(m, new PaydayInput
                {
                    Funds = funds, WolfDebt = debt, Reputation = Math.Min(m.RepMax, rep + Math.Max(0, inflow)),
                    Upkeep = i.Costs, Sums = sums, Floors = i.Floors, WolfLines = i.Lines, Contracts = i.Contracts,
                }, first + k - 1);
                if (r.FundsAfter < 0) return k;
                funds = r.FundsAfter;
                debt = r.WolfDebtAfter;
                rep = r.ReputationAfter;
                sums = r.Sums;
            }
            return -1;
        }
    }
}
