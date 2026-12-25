using System;
using System.Collections.Generic;

namespace Homestead.Finance.Core
{
    /// <summary>Upkeep of buildings and wages (ФН4).</summary>
    public static class Costs
    {
        /// <summary>Upkeep of one building, funds per month: base × (level − 1) + base × num ÷ den, integer arithmetic as in
        /// Bureaucracy (MaintenanceCost, Bureaucracy.decompiled.cs:1953). A building without a base (pad, runway) costs 0.</summary>
        public static int Upkeep(FinanceModel m, string building, int level)
        {
            if (!m.UpkeepBase.TryGetValue(building, out int b)) return 0;
            return b * (Math.Max(1, level) - 1) + b * m.UpkeepFirstLevelNum / m.UpkeepFirstLevelDen;
        }

        /// <summary>Upkeep of all buildings with a base; a building missing from <paramref name="levels"/> counts as level 1.</summary>
        public static double UpkeepTotal(FinanceModel m, IDictionary<string, int> levels)
        {
            double sum = 0;
            foreach (var b in m.UpkeepBase.Keys)
                sum += Upkeep(m, b, levels != null && levels.TryGetValue(b, out int l) ? l : 1);
            return sum;
        }

        /// <summary>Monthly wage of a kerbal (ФН4): base × stars, 0 stars count as WageZeroStarFactor; rounded to whole
        /// funds as Bureaucracy (CrewMember.Wage, stage 1367-1378).</summary>
        public static double Wage(FinanceModel m, int stars) =>
            Math.Round((stars <= 0 ? m.WageZeroStarFactor : stars) * m.CrewBaseWage);
    }

    /// <summary>The answer to a new department sum set by the player (ФН5, ФН9, ФН11, ФН12).</summary>
    public sealed class SetResult
    {
        public bool Allowed;
        /// <summary>Why not allowed (empty when allowed).</summary>
        public string Refusal = "";
        /// <summary>A raise: the difference for the rest of the month, charged at once (ФН5).</summary>
        public double Charge;
        /// <summary>A cut: severance, charged at once (ФН11).</summary>
        public double Severance;
        /// <summary>Paid output before and right after (ФН12 «выработка с A до B сразу»).</summary>
        public double PaidBefore, PaidAfter;
        /// <summary>A cut: months the output right after the cut needs to grow back to the old output, but not beyond
        /// RampDoneOfMax of the old sum's maximum, if the old sum came back (ФН12; РМ2 = В, Р2 = Б); 0 — at once.</summary>
        public double MonthsBack;
        /// <summary>The largest sum a raise may reach now: the charge must not take funds + WOLF debt below zero (ФН5).</summary>
        public double MaxSum;
        /// <summary>The lowest sum now (СЕР27: the routes' reserve of the ship department, Reserve.Floor; 0 — none).</summary>
        public double Floor;
        /// <summary>Refused because the new sum is below <see cref="Floor"/>.</summary>
        public bool BelowFloor;
    }

    public static class Sums
    {
        /// <summary>
        /// The player sets a new sum for a department in the middle of a month (ФН5, ФН9, ФН11). A raise works at once; the
        /// difference × the share of the month left until payday is charged at once, and must not take funds + WOLF debt below
        /// zero (the field does not accept more, ФН5 and section 11). A cut lowers the output at once by new ÷ old (ФН9) and
        /// charges severance = cut × SeveranceMonths (ФН11); nothing of the already paid month comes back. Pure: the caller
        /// applies the money and the new state when Allowed. <paramref name="floor"/> — the lowest sum (СЕР27, the routes'
        /// reserve of the ship department): a cut below it is refused.
        /// </summary>
        public static SetResult Set(FinanceModel m, DeptState s, int level, double newSum, double monthShareLeft,
                                    double funds, double wolfDebt, double floor = 0)
        {
            newSum = Math.Max(0, newSum);
            monthShareLeft = Math.Max(0, Math.Min(1, monthShareLeft));
            double room = funds + Payday.Debt(funds, wolfDebt);
            var r = new SetResult
            {
                PaidBefore = s.Paid,
                PaidAfter = DeptMath.PaidAfterSum(s.Paid, s.Sum, newSum),
                MaxSum = monthShareLeft > 0 ? s.Sum + Math.Max(0, room) / monthShareLeft : double.PositiveInfinity,
                Floor = Math.Max(0, floor),
                Allowed = true,
            };
            if (newSum > s.Sum)
            {
                r.Charge = (newSum - s.Sum) * monthShareLeft;
                if (r.Charge > 0 && r.Charge > room + 1e-6)
                {
                    r.Allowed = false;
                    r.Refusal = "raise above funds + WOLF debt";
                }
            }
            else if (newSum < s.Sum)
            {
                // СЕР27: the field takes whole funds, the floor is a fraction — half a fund below it is the floor itself
                if (newSum < r.Floor - 0.5)
                {
                    r.Allowed = false;
                    r.BelowFloor = true;
                    r.Refusal = "below the routes' reserve floor " + Math.Ceiling(r.Floor).ToString("F0");
                    return r;
                }
                r.Severance = DeptMath.Severance(m, s.Sum, newSum);
                // The old sum's maximum at today's building level (> 0: a cut needs s.Sum > 0). The target is below it, so the
                // months are finite («never» does not happen). Not Math.Max(oldMax, s.Paid): output above the maximum (a building
                // that lost a level) does not grow back to itself after the sum returns, Advance takes it to the old maximum.
                double oldMax = DeptMath.MaxOut(m, s.Kind, s.Sum, level);
                double target = Math.Min(m.RampDoneOfMax * oldMax, s.Paid);   // Р2 = Б: to the old output, not beyond 90 %
                r.MonthsBack = r.PaidAfter >= target ? 0 : DeptMath.MonthsTo(m, s.Kind, r.PaidAfter, target, oldMax, s.Sum);
            }
            return r;
        }
    }

    /// <summary>The window line «на ракеты» (ФН67).</summary>
    public sealed class RocketLine
    {
        /// <summary>Left for rockets per month: income − upkeep − wages − average launch fee − department sums.</summary>
        public double Left;
        /// <summary>The next rocket with its fee: the average of the last launches (not the first in the queue: a queued ship is
        /// paid already, Д-fin-19; Overview.Launches).</summary>
        public double Next;
        /// <summary>Needed for rockets per month: average spending on rockets and fees.</summary>
        public double Need;
        /// <summary>Months the department sums put off the next rocket (0 when it is affordable now).</summary>
        public double MonthsDelay;
        /// <summary>The line becomes a warning (ФН67).</summary>
        public bool Warning;
        /// <summary>No launches yet: the line is silent.</summary>
        public bool Silent;

        /// <summary>
        /// ФН67: warning when the sums are not zero, what is left is less than the need, and funds + what is left over
        /// WindowMonths do not cover the next rocket (finance_r4.py: warn). Nothing is cut: the player decides.
        /// </summary>
        public static RocketLine Compute(FinanceModel m, double income, double upkeep, double wages, double avgFee,
                                         double sums, double funds, double next, double need, bool anyLaunches)
        {
            var r = new RocketLine { Silent = !anyLaunches, Next = next, Need = need };
            r.Left = income - upkeep - wages - avgFee - sums;
            if (r.Silent) return r;
            r.Warning = sums > 0 && r.Left < need && funds + r.Left * m.WindowMonths < next;
            double with = MonthsToAfford(next, funds, r.Left), without = MonthsToAfford(next, funds, r.Left + sums);
            r.MonthsDelay = double.IsPositiveInfinity(with) ? double.PositiveInfinity : Math.Max(0, with - without);
            return r;
        }

        static double MonthsToAfford(double price, double funds, double perMonth)
        {
            if (funds >= price) return 0;
            return perMonth > 0 ? (price - funds) / perMonth : double.PositiveInfinity;
        }
    }

    /// <summary>Threshold of new WOLF obligations (ФН20, В4) and the WOLF debt line (ФН19).</summary>
    public static class Obligations
    {
        /// <summary>Months of the reputation inflow the equilibrium is averaged over (В4: «за 12 месяцев»).</summary>
        public const int InflowMonths = 12;

        /// <summary>Equilibrium reputation of an average inflow (points per month, before the decay): inflow × (1 − d) ÷ d,
        /// not above the stock maximum.</summary>
        public static double EquilibriumRep(FinanceModel m, double inflowPerMonth)
        {
            if (m.RepDecay <= 0) return m.RepMax;
            return Math.Min(m.RepMax, Math.Max(0, inflowPerMonth) * (1 - m.RepDecay) / m.RepDecay);
        }

        /// <summary>
        /// Allowed WOLF lines, funds per month (ФН20): PayoutShare × the smaller payout — at the equilibrium of the average
        /// inflow and at the reputation now; payout = income − upkeep − wages − department sums at this moment (no
        /// average). Not below zero. <paramref name="cutBy"/> — the same after cutting the sums by this much (the window
        /// shows it with the severance price). ЗК5: <paramref name="contracts"/> — what Kerbin's signed contracts pay a month, in the
        /// same share: a payout below zero is covered by them first, and only the rest may be promised.
        /// </summary>
        public static double Allowed(FinanceModel m, double reputationNow, double inflowPerMonth, double upkeepAndWages,
                                     double sums, double cutBy = 0, double contracts = 0)
        {
            double s = Math.Max(0, sums - Math.Max(0, cutBy));
            double pe = Payday.IncomeAfterGrace(m, EquilibriumRep(m, inflowPerMonth)) - upkeepAndWages - s;   // ДН14: no grace
            double pn = Payday.IncomeAfterGrace(m, reputationNow) - upkeepAndWages - s;
            return Math.Max(0, m.PayoutShare * (Math.Min(pe, pn) + Math.Max(0, contracts)));
        }

        /// <summary>
        /// ЗК5: what would make room for obligations of <paramref name="need"/> funds a month in all. <paramref name="cut"/> — how much to take off the department sums, in
        /// steps of the window (RoundSum), when that alone is enough; <paramref name="points"/> — how many points of reputation the last <see cref="InflowMonths"/> months are
        /// short, when only the average inflow holds it (the payout at the reputation now would do). NaN — that way does not lead there.
        /// </summary>
        public static void WaysOut(FinanceModel m, double reputationNow, double inflowPerMonth, double upkeepAndWages, double sums, double contracts, double need,
                                   out double cut, out double points)
        {
            cut = points = double.NaN;
            if (!(m.PayoutShare > 0) || double.IsNaN(need) || double.IsInfinity(need)) return;
            sums = Math.Max(0, sums);
            double income = Math.Max(0, need) / m.PayoutShare - Math.Max(0, contracts) + upkeepAndWages + sums;   // what the income must be, the sums as they are
            double pe = Payday.IncomeAfterGrace(m, EquilibriumRep(m, inflowPerMonth)), pn = Payday.IncomeAfterGrace(m, reputationNow);
            double lack = income - Math.Min(pe, pn);
            if (lack <= 0) return;
            if (lack <= sums) cut = Math.Min(sums, Payday.RoundUp(lack, m.RoundSum));
            if (pn < income || !(m.RepIncomePerPoint > 0) || !(m.RepDecay > 0 && m.RepDecay < 1)) return;
            double rep = (income - m.BaseIncome) / m.RepIncomePerPoint;
            if (rep <= m.RepMax) points = InflowMonths * (rep * m.RepDecay / (1 - m.RepDecay) - Math.Max(0, inflowPerMonth));
        }

        /// <summary>ФН19: the WOLF debt shrinks only from what is left after the department sums; it starts shrinking when
        /// the sums are below income − step-2 expenses − WOLF lines. Below zero: it cannot shrink even at zero sums.</summary>
        public static double DebtShrinksBelowSums(double income, double expenses, double wolfLines) =>
            income - expenses - wolfLines;

        /// <summary>Why a new WOLF obligation cannot be taken.</summary>
        public enum Refusal
        {
            None,
            /// <summary>В3: the account is below zero.</summary>
            Minus,
            /// <summary>В4: the obligations would go above the threshold (ФН20).</summary>
            AboveThreshold,
            /// <summary>The obligations taken could not be counted (a source failed): nothing new until they can.</summary>
            Unknown,
        }

        /// <summary>
        /// В3, В4 (ФН19, ФН20): a new WOLF obligation of <paramref name="add"/> funds per month is taken only when the account
        /// is not below zero and the obligations taken plus the new one fit under the allowed amount. The minus is the
        /// plain account: «новые обязательства при минусе запрещены, как было» (ФН19), the WOLF debt does not lift it.
        /// </summary>
        public static Refusal CanTake(double allowed, double taken, double add, double funds)
        {
            if (funds < 0) return Refusal.Minus;
            if (Math.Max(0, taken) + Math.Max(0, add) > allowed + 1e-6) return Refusal.AboveThreshold;
            return Refusal.None;
        }
    }
}
