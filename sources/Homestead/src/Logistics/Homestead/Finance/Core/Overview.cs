using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Finance.Core
{
    /// <summary>One launch for the line «на ракеты» (ФН67): when, the vessel's price at the rollout and its launch fee.</summary>
    public sealed class LaunchRecord
    {
        public double Time, Price, Fee;
    }

    /// <summary>What the window section «Сводка» is computed from (rules_finance.txt, section 11).</summary>
    public sealed class OverviewInput
    {
        /// <summary>The game's time now; the game starts at UT 0 (a career's first day), so it is also the game's age.</summary>
        public double Now, MonthSeconds;
        public double Funds, WolfDebt, Reputation;
        /// <summary>The number of the next payday (Payday.NumberAt; ДН14): its income and the end of the grace. 0 — after the
        /// grace (the default of a test that does not care).</summary>
        public int NextPaydayNumber;
        public double Upkeep, Wages;
        /// <summary>The Aevumin of the whole roster, funds a month (РД20; 0 — it does not work in this game).</summary>
        public double Evumin;
        public readonly double[] Sums = new double[3];
        /// <summary>WOLF lines taken now, funds per month (ФН19, ФН20 «занято»; Ф-10).</summary>
        public double WolfRate;
        /// <summary>What Kerbin's signed contracts pay now, funds per month (ЗК3, ЗК5); 0 — none, or they are switched off.</summary>
        public double ContractRate;
        /// <summary>Reputation inflow of the finished months, oldest first (ФН20).</summary>
        public IList<double> RepInflow = new List<double>();
        /// <summary>Launch fees paid by the last paydays, oldest first (ФН67 average).</summary>
        public IList<double> FeesPaid = new List<double>();
        /// <summary>Long-flight bonuses paid by the last paydays, oldest first (the rest of step 2, ФН2).</summary>
        public IList<double> OtherPaid = new List<double>();
        /// <summary>Launches, oldest first (ФН67).</summary>
        public IList<LaunchRecord> Launches = new List<LaunchRecord>();
    }

    /// <summary>
    /// The numbers of the window section «Сводка» (section 11): the month (income, expenses, what is left), how long the money
    /// lasts, the line «на ракеты» (ФН67), reputation with its inflow and equilibrium (ФН22), the threshold of WOLF obligations
    /// (ФН20) and the WOLF debt (ФН19). Pure: the scenario gives the state, the window shows the result.
    /// </summary>
    public sealed class Overview
    {
        /// <summary><see cref="Income"/> is the reputation's; <see cref="Contracts"/> — what Kerbin's contracts pay (ЗК3).</summary>
        public double Income, Upkeep, Wages, Evumin, FeeAvg, OtherAvg, Sums, WolfLines, Contracts;
        /// <summary>Income and contracts minus everything per month: step 2 (upkeep, wages, Aevumin, the averages of launch fees and of
        /// bonuses over the last FeeAvgMonths paydays), the department sums and the WOLF lines. Below zero the account shrinks.</summary>
        public double Balance;
        /// <summary>The account now.</summary>
        public double Funds;
        /// <summary>The WOLF debt in force: not more than the minus of the account (Payday.Debt; the stored value may be
        /// stale after money came in between paydays).</summary>
        public double Debt;
        /// <summary>Funds + the WOLF debt that may be spent (ФН5, ФН17: the payday counts the same).</summary>
        public double Room;
        /// <summary>Months the money (<see cref="Room"/>) lasts at this balance, the end of the grace seen
        /// (<see cref="MonthsLeftAt"/>); +infinity when it lasts for good.</summary>
        public double MonthsLeft;
        public RocketLine Rockets;
        /// <summary>Reputation inflow over the finished months kept (up to 12), its average per month and the equilibrium of
        /// that average (Obligations.EquilibriumRep: inflow × (1 − decay) ÷ decay, not above the stock maximum; an upper
        /// estimate, contracts go through the stock curve, ФН22).</summary>
        public double RepInflowSum, RepInflowAvg, Equilibrium;
        public int RepInflowMonths;
        /// <summary>ФН20: WOLF lines allowed per month now, taken now, allowed with all department sums at zero and the
        /// severance that would cost. No averages here: the payout of ФН20 is income − upkeep − wages with Aevumin − sums at this moment.</summary>
        public double Allowed, Taken, AllowedAtZeroSums, SeveranceAtZeroSums;
        /// <summary>ЗК5: how much of <see cref="Allowed"/> is there only by the contracts (allowed with them minus allowed without).</summary>
        public double AllowedByContracts;
        /// <summary>ФН19: the WOLF debt shrinks when the sum of the departments is below this (negative: never).</summary>
        public double DebtShrinksBelowSums;

        public static Overview Compute(FinanceModel m, OverviewInput i)
        {
            var o = new Overview
            {
                Income = Payday.Income(m, i.Reputation, i.NextPaydayNumber),   // the next payday's: the lines of one month
                Upkeep = i.Upkeep,
                Wages = i.Wages,
                Evumin = Math.Max(0, i.Evumin),
                Sums = i.Sums.Sum(),
                WolfLines = Math.Max(0, i.WolfRate),
                Contracts = Math.Max(0, i.ContractRate),
                Funds = i.Funds,
                Debt = Payday.Debt(i.Funds, i.WolfDebt),
            };
            o.Room = o.Funds + o.Debt;
            o.FeeAvg = LastAverage(m, i.FeesPaid);
            o.OtherAvg = LastAverage(m, i.OtherPaid);
            o.Balance = o.Income - o.Upkeep - o.Wages - o.Evumin - o.FeeAvg - o.OtherAvg - o.Sums - o.WolfLines + o.Contracts;
            o.MonthsLeft = MonthsLeftAt(m, o.Room, o.Balance, i.Reputation, i.NextPaydayNumber);

            Launches(m, i, out double next, out double need);
            // ЗК3: the contracts pay the colonies' lines first, only the rest is money of the month
            o.Rockets = RocketLine.Compute(m, o.Income + Math.Max(0, o.Contracts - o.WolfLines), o.Upkeep, o.Wages + o.Evumin, o.FeeAvg, o.Sums, i.Funds,
                                           next, need, i.Launches.Count > 0);

            o.RepInflowMonths = i.RepInflow.Count;
            o.RepInflowSum = i.RepInflow.Sum();
            // В4 (ECONOMY.md, раздел 18 В): in the first 12 months of the record the sum is divided by 12, not by the months kept.
            o.RepInflowAvg = i.RepInflow.Count > 0 ? o.RepInflowSum / Math.Max(i.RepInflow.Count, Obligations.InflowMonths) : 0;
            o.Equilibrium = Obligations.EquilibriumRep(m, o.RepInflowAvg);

            double upkeepAndWages = o.Upkeep + o.Wages + o.Evumin;   // РД20: the threshold takes the wages with Aevumin
            o.Allowed = Obligations.Allowed(m, i.Reputation, o.RepInflowAvg, upkeepAndWages, o.Sums, contracts: o.Contracts);
            o.AllowedByContracts = o.Allowed - Obligations.Allowed(m, i.Reputation, o.RepInflowAvg, upkeepAndWages, o.Sums);
            o.AllowedAtZeroSums = Obligations.Allowed(m, i.Reputation, o.RepInflowAvg, upkeepAndWages, o.Sums, o.Sums, o.Contracts);
            o.SeveranceAtZeroSums = DeptMath.Severance(m, o.Sums, 0);
            o.Taken = o.WolfLines;
            o.DebtShrinksBelowSums = Obligations.DebtShrinksBelowSums(o.Income, upkeepAndWages + o.FeeAvg + o.OtherAvg,
                                                                      o.WolfLines - o.Contracts);
            return o;
        }

        /// <summary>
        /// Months the money lasts (ДН16, ДНВ4; money-Ar2-5, Cr2-7), the end of the grace seen: <paramref name="balance"/> is
        /// the month's balance with the next payday's income; g = grace paydays ahead, the next one included; after them the
        /// balance falls by the drop of the income (Income − IncomeAfterGrace at this reputation, not the difference of the
        /// bases: below a reputation of −11.2 the income after the grace is already 0). +infinity — the money lasts. One
        /// function for the summary and the forecast of a new sum (a second copy of the formula would part from it).
        /// </summary>
        public static double MonthsLeftAt(FinanceModel m, double room, double balance, double reputation, int nextNumber)
        {
            double r = Math.Max(0, room);
            int g = Math.Max(0, m.BaseIncomeStartPaydays - (Math.Max(1, nextNumber) - 1));
            if (nextNumber < 1) g = 0;   // «after the grace» (a caller without the number)
            double b1 = balance;
            double b2 = g > 0 ? b1 - (Payday.Income(m, reputation, nextNumber) - Payday.IncomeAfterGrace(m, reputation)) : b1;
            if (g > 0 && b1 < 0 && r + g * b1 <= 0) return r / -b1;   // runs out inside the grace
            double rg = g > 0 ? r + g * b1 : r;
            return b2 >= 0 ? double.PositiveInfinity : g + rg / -b2;
        }

        /// <summary>В3, В4 with the numbers of this summary: a new WOLF obligation of <paramref name="add"/> funds a month.</summary>
        public Obligations.Refusal CanTake(double add) => Obligations.CanTake(Allowed, Taken, add, Funds);

        /// <summary>The average of the last FeeAvgMonths paydays (fewer at the start of a game), as fee_avg of finance_r4.py.</summary>
        static double LastAverage(FinanceModel m, IList<double> paid)
        {
            int n = (int)Math.Max(1, m.FeeAvgMonths);
            var last = paid.Skip(Math.Max(0, paid.Count - n)).ToList();
            return last.Count > 0 ? last.Average() : 0;
        }

        /// <summary>
        /// ФН67: the next rocket — the average price with its fee of the last launches (FeeAvgMonths of them: the rule says
        /// «трёх последних», the same three as the months of the fee average); needed per month — «средняя трата на ракеты и
        /// плату за 3 месяца»: the price and fees of the launches of the last FeeAvgMonths months ÷ FeeAvgMonths, or ÷ the
        /// game's age when the game is younger (at least one month). Not «the first in the queue» (Д-fin-19): a ship of the
        /// list is paid when it is queued (ФН16), so its price would be counted twice.
        /// </summary>
        static void Launches(FinanceModel m, OverviewInput i, out double next, out double need)
        {
            next = need = 0;
            if (i.Launches.Count == 0) return;
            int n = (int)Math.Max(1, m.FeeAvgMonths);
            next = i.Launches.Skip(Math.Max(0, i.Launches.Count - n)).Average(l => l.Price + l.Fee);
            double month = i.MonthSeconds > 0 ? i.MonthSeconds : 1;
            double from = i.Now - m.FeeAvgMonths * month;
            double spent = i.Launches.Where(l => l.Time > from).Sum(l => l.Price + l.Fee);
            double span = Math.Min(m.FeeAvgMonths, Math.Max(1, i.Now / month));
            need = spent / span;
        }
    }
}
