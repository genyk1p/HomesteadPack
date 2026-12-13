using System;
using System.Collections.Generic;

namespace Homestead.Finance.Core
{
    /// <summary>
    /// A department's money and work: the sum the player set (funds per month, paid in full on payday for the next month,
    /// ФН5) and the paid output it has grown to (points; the duty shift ФН10 comes on top and is not part of it).
    /// </summary>
    public sealed class DeptState
    {
        public Dept Kind;
        public double Sum;
        /// <summary>Paid output, points (ships and construction: tonnes of work per day; science: units per month).</summary>
        public double Paid;
        /// <summary>For the career log only (item 14 of todo/dev-next-2026-11-15.md): the department's work its queue took
        /// and the work lost with nothing to do (ФН16), running totals since Homestead 0.8.39 (a career begun before counts
        /// from the update; ships and construction tonnes, science units). Saved, so a load or a revert takes them back with
        /// the queues. Nothing of the game reads them.</summary>
        public double WorkDone, WorkLost;

        public DeptState Clone() => new DeptState { Kind = Kind, Sum = Sum, Paid = Paid, WorkDone = WorkDone, WorkLost = WorkLost };

        /// <summary>The queue took <paramref name="used"/> of the <paramref name="produced"/> work: the rest is lost.</summary>
        public void Account(double produced, double used)
        {
            if (!(produced > 0)) return;
            used = Math.Min(Math.Max(0, used), produced);
            WorkDone += used;
            WorkLost += produced - used;
        }
    }

    /// <summary>
    /// Output of a department (ФН6–ФН11). Growth runs in continuous time: Advance over any interval gives the same as over
    /// its parts (one call per frame, per day or per month gives one result), so the real output and the forecast are one
    /// function (ФН13) and the output grows by days between paydays (ФН8). Without the lower bound (Ф36, economy round
    /// «ramp»: min_growth 0 in the model) the growth is one exponent; the model since round «ramp» r2 counts the output at
    /// the end of a month as Advance does and the month's work as Work does (finance_r4.py adv, step_x).
    /// The lower-bound branches below work only for a model with MinGrowth above 0 (kept with the key; the tests run them on a
    /// model of their own). There the model and the code switch to the bound at slightly different gaps (MinGrowth ÷ ln2 ×
    /// half-time here, MinGrowth ÷ monthly share in the old model): up to ~0.015 × MinGrowth points apart.
    /// </summary>
    public static class DeptMath
    {
        /// <summary>Paid maximum at sum S (ФН6): not above the normal sum — S ÷ point price, strictly; above it —
        /// norm × (S ÷ normal sum)^power. Without the duty shift.</summary>
        public static double MaxOut(FinanceModel m, Dept d, double sum, int level)
        {
            var dm = m[d];
            if (sum <= 0) return 0;
            double pn = dm.NormAt(level), sn = pn * dm.PointPrice;
            if (sum <= sn) return sum / dm.PointPrice;
            return pn * Math.Pow(sum / sn, m.OverNormPower);
        }

        /// <summary>The sum whose paid maximum is <paramref name="points"/>: the inverse of MaxOut.</summary>
        public static double SumForPoints(FinanceModel m, Dept d, double points, int level)
        {
            var dm = m[d];
            if (points <= 0) return 0;
            double pn = dm.NormAt(level);
            if (points <= pn) return points * dm.PointPrice;
            return pn * dm.PointPrice * Math.Pow(points / pn, 1 / m.OverNormPower);
        }

        /// <summary>Share of the remaining way to the maximum covered in a month (ФН8: half in RampHalfMonths).</summary>
        public static double MonthlyShare(FinanceModel m) => 1 - Math.Pow(0.5, 1 / m.RampHalfMonths);

        /// <summary>Time constant of the growth, months.</summary>
        public static double TimeConstant(FinanceModel m) => m.RampHalfMonths / Math.Log(2);

        /// <summary>
        /// Paid output after <paramref name="months"/> of growth towards <paramref name="max"/> (ФН8): the remaining way
        /// shrinks by half every RampHalfMonths and never ends (no lower bound since Ф36). A model with MinGrowth above 0
        /// takes the branch of the bound: the output grows at least MinGrowth points a month while the sum is not zero and
        /// reaches the maximum. Output above the maximum (a building that lost a level) stays as it is, as in the model.
        /// Exact for any interval and composable.
        /// </summary>
        public static double Advance(FinanceModel m, Dept d, double paid, double max, double sum, double months)
        {
            if (months <= 0 || paid >= max) return paid;
            double k = Math.Log(2) / m.RampHalfMonths;   // per month
            double floor = sum > 0 ? m[d].MinGrowth : 0;
            double gap = max - paid;
            if (floor <= 0)
                return max - gap * Math.Exp(-k * months);
            double gapAtFloor = floor / k;   // below this gap the lower bound is the faster growth
            if (gap > gapAtFloor)
            {
                double tExp = Math.Log(gap / gapAtFloor) / k;
                if (months <= tExp)
                    return max - gap * Math.Exp(-k * months);
                months -= tExp;
                gap = gapAtFloor;
            }
            gap -= floor * months;
            return gap <= 0 ? max : max - gap;
        }

        /// <summary>
        /// Work of a department over <paramref name="months"/>: the integral of (paid output + duty shift) along the same
        /// path as Advance, in point-months — exact and composable like Advance. The duty shift (ФН10) works at any sum,
        /// zero too, and no cut touches it. Ships and construction: × month days = tonnes of work (1 point = 1 t a day);
        /// science: units of science.
        /// </summary>
        public static double Work(FinanceModel m, Dept d, double paid, double max, double sum, double months)
        {
            if (months <= 0) return 0;
            double duty = m[d].BasePoints * months;
            if (paid >= max) return paid * months + duty;
            double k = Math.Log(2) / m.RampHalfMonths;
            double floor = sum > 0 ? m[d].MinGrowth : 0;
            double gap = max - paid, area = 0, t = months;
            // proportional phase: gap(τ) = gap·e^{−kτ}, ∫(max − gap(τ)) dτ = max·τ − gap·(1 − e^{−kτ})/k
            double tExp = floor <= 0 ? double.PositiveInfinity : (gap > floor / k ? Math.Log(gap / (floor / k)) / k : 0);
            if (tExp > 0)
            {
                double tau = Math.Min(t, tExp);
                area += max * tau - gap * (1 - Math.Exp(-k * tau)) / k;
                gap *= Math.Exp(-k * tau);
                t -= tau;
            }
            if (t > 0 && floor > 0)
            {
                // lower bound: gap(τ) = gap − floor·τ until zero, then the maximum
                double tLin = Math.Min(t, gap / floor);
                area += max * tLin - (gap * tLin - floor * tLin * tLin / 2);
                t -= tLin;
                area += max * t;
            }
            return area + duty;
        }

        /// <summary>
        /// Months until the department's <see cref="Work"/> (point-months, duty shift included) reaches <paramref name="work"/>
        /// at the sum it has now: the inverse of Work, so the forecast and the real queue (Grow, frame by frame) agree — the
        /// autopauses bring the time warp down by it. (The windows' «days» still count at the output of now.) +infinity when it
        /// never does (no output and no duty shift) or later than <see cref="ForecastMonthsCap"/>. Ships and construction:
        /// tonnes ÷ month days; science: units. With <paramref name="reserve"/> (the ship department's routes, СЕР25) — the
        /// queue's work, <see cref="Reserve.QueueWork"/>.
        /// </summary>
        public static double MonthsForWork(FinanceModel m, Dept d, double paid, double max, double sum, double work, double reserve = 0)
        {
            if (!(work > 0)) return 0;
            Func<double, double> w = t => Reserve.QueueWork(m, d, paid, max, sum, t, reserve);
            double lo = 0, hi = 1;
            while (w(hi) < work)
            {
                if (hi >= ForecastMonthsCap) return double.PositiveInfinity;
                lo = hi;
                hi = Math.Min(hi * 2, ForecastMonthsCap);
            }
            // Work grows with time (output and duty shift are never below zero): bisection to well under a second of a month.
            for (int i = 0; i < 100 && hi - lo > 1e-12 * hi; i++)
            {
                double mid = (lo + hi) / 2;
                if (w(mid) < work) lo = mid;
                else hi = mid;
            }
            return hi;
        }

        /// <summary>
        /// Months until the department makes <paramref name="amount"/> of its queue's work: tonnes for ships and construction
        /// (1 point = 1 t a day: tonnes ÷ month days point-months, as FinanceScenario.Grow counts them), units of science for
        /// science (1 point = 1 unit a month). <see cref="MonthsForWork"/> of it; <paramref name="reserve"/> — the ship
        /// department's routes (СЕР25), taken before the queue.
        /// </summary>
        public static double MonthsForAmount(FinanceModel m, Dept d, double paid, double max, double sum, double amount,
                                             double reserve = 0) =>
            MonthsForWork(m, d, paid, max, sum, d == Dept.Science ? amount : amount / m.MonthDays, reserve);

        /// <summary>A forecast further than this (months, a thousand years) is «never».</summary>
        public const double ForecastMonthsCap = 12000;

        /// <summary>Months of growth from <paramref name="paid"/> until the output reaches <paramref name="target"/>
        /// (not above the maximum); +infinity when it never does (target above the maximum, no growth).</summary>
        public static double MonthsTo(FinanceModel m, Dept d, double paid, double target, double max, double sum)
        {
            if (paid >= target) return 0;
            if (target > max + 1e-9) return double.PositiveInfinity;
            double k = Math.Log(2) / m.RampHalfMonths;
            double floor = sum > 0 ? m[d].MinGrowth : 0;
            double gap = max - paid, gapTarget = Math.Max(0, max - target);
            if (floor <= 0)
                return gapTarget <= 0 ? double.PositiveInfinity : Math.Log(gap / gapTarget) / k;
            double gapAtFloor = floor / k, t = 0;
            if (gap > gapAtFloor)
            {
                if (gapTarget >= gapAtFloor) return Math.Log(gap / gapTarget) / k;
                t = Math.Log(gap / gapAtFloor) / k;
                gap = gapAtFloor;
            }
            return t + (gap - gapTarget) / floor;
        }

        /// <summary>A cut (ФН9): the output is multiplied by new sum ÷ old sum at once, then grows to the new maximum
        /// again. A raise does not change it.</summary>
        public static double PaidAfterSum(double paid, double oldSum, double newSum)
        {
            if (newSum >= oldSum) return paid;
            if (oldSum <= 0) return 0;
            return paid * (Math.Max(0, newSum) / oldSum);
        }

        /// <summary>Severance for a cut (ФН11): the cut sum × SeveranceMonths, paid at once.</summary>
        public static double Severance(FinanceModel m, double oldSum, double newSum) =>
            Math.Max(0, oldSum - newSum) * m.SeveranceMonths;

        /// <summary>Forecast of a new sum (ФН13): output now (after a cut), in a month, in a year, the maximum and the
        /// price of a point at the maximum (funds per month ÷ points). Paid output, without the duty shift.</summary>
        public static Forecast Forecast(FinanceModel m, Dept d, double paid, double oldSum, double newSum, int level)
        {
            double now = PaidAfterSum(paid, oldSum, newSum);
            double max = MaxOut(m, d, newSum, level);
            return new Forecast
            {
                Now = now,
                AfterMonth = Advance(m, d, now, max, newSum, 1),
                AfterYear = Advance(m, d, now, max, newSum, 12),
                Max = max,
                PriceAtMax = max > 0 ? newSum / max : 0,
                Severance = Severance(m, oldSum, newSum),
            };
        }

        /// <summary>Paid output month by month: element 0 is the output now (after a cut), element i — after i months.</summary>
        public static List<double> Path(FinanceModel m, Dept d, double paid, double oldSum, double newSum, int level, int months)
        {
            double x = PaidAfterSum(paid, oldSum, newSum), max = MaxOut(m, d, newSum, level);
            var r = new List<double> { x };
            for (int i = 0; i < months; i++)
                r.Add(x = Advance(m, d, x, max, newSum, 1));
            return r;
        }

        /// <summary>
        /// Idle threshold (ФН11), months: firing the whole sum S and hiring it back later costs the severance plus the sum
        /// paid while the output grows back from zero (the whole sum is paid at once, Ф2 A); keeping an idle department is
        /// cheaper while the idle time is shorter. Without the lower bound (MinGrowth 0, Ф36) it is continuous and depends on
        /// the output now, as a share r of the maximum: a kept department grows on without work too, so the threshold T solves
        /// T = SeveranceMonths + τ × (1 − (1 − r) × e^(−T ÷ τ)), τ = <see cref="TimeConstant"/> — the same for any department,
        /// sum and level (4.52 months at r 0, 9.66 at r 1). The model counts it the same way (finance_r4.py idle_threshold).
        /// <paramref name="idlePaid"/> = S × (T − SeveranceMonths), funds; <paramref name="regrowMonths"/> — months from zero
        /// to RampDoneOfMax of the maximum (19.93).
        /// A model with MinGrowth above 0 takes the old way: the output grows back from zero to the very maximum month by
        /// month (Advance), the missing output counted at the start of each month at the price of a point of S; then
        /// <paramref name="paid"/> is not used and <paramref name="regrowMonths"/> is the whole months to the maximum.
        /// 0 when the sum or its maximum is 0.
        /// </summary>
        public static double IdleThresholdMonths(FinanceModel m, Dept d, double sum, int level, double paid,
                                                 out double regrowMonths, out double idlePaid)
        {
            double max = MaxOut(m, d, sum, level);
            idlePaid = 0;
            regrowMonths = 0;
            if (max <= 0 || sum <= 0) return 0;
            if (m[d].MinGrowth > 0)
            {
                double x = 0, price = sum / max;
                int months = 0;
                while (max - x > 1e-9 && months < 500)
                {
                    idlePaid += (max - x) * price;
                    x = Advance(m, d, x, max, sum, 1);
                    months++;
                }
                regrowMonths = months;
                return (sum * m.SeveranceMonths + idlePaid) / sum;
            }
            double r = Math.Max(0, Math.Min(1, paid / max)), tau = TimeConstant(m), s0 = m.SeveranceMonths;
            // f(T) = s0 + τ(1 − (1 − r)e^(−T/τ)) − T: f(s0) ≥ 0, f(s0 + τ) ≤ 0, f' = (1 − r)e^(−T/τ) − 1 ≤ 0 — one root.
            double lo = s0, hi = s0 + tau;
            for (int i = 0; i < 60; i++)
            {
                double mid = (lo + hi) / 2;
                if (s0 + tau * (1 - (1 - r) * Math.Exp(-mid / tau)) > mid) lo = mid;
                else hi = mid;
            }
            double t = (lo + hi) / 2;
            idlePaid = sum * tau * (1 - (1 - r) * Math.Exp(-t / tau));
            regrowMonths = MonthsTo(m, d, 0, m.RampDoneOfMax * max, max, sum);
            return t;
        }
    }

    public sealed class Forecast
    {
        public double Now, AfterMonth, AfterYear, Max, PriceAtMax, Severance;
    }
}
