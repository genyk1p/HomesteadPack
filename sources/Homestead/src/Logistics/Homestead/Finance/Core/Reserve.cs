using System;

namespace Homestead.Finance.Core
{
    /// <summary>
    /// The routes' reserve of the ship department (todo/serial-tz.md, stage 3; rules_serial.txt СЕР25–СЕР30, решение СР13 and
    /// СР-К1): the disposable routes' rockets are built by the ship department, a lasting reserve of R points (t of work a day)
    /// taken first from the paid output; the duty shift (ФН10) is never in it and always goes to the queue. Pure.
    /// </summary>
    public static class Reserve
    {
        /// <summary>
        /// The lowest sum of the ship department while the reserve is <paramref name="reserve"/> points (СЕР27): F = sum × R ÷
        /// paid output now. A cut to F (ФН9: output × new ÷ old) leaves the paid output exactly R. No reserve — 0; no paid output
        /// — the whole sum (any cut would leave less than the reserve).
        /// </summary>
        public static double Floor(double sum, double paid, double reserve)
        {
            if (!(reserve > 0) || !(sum > 0)) return 0;
            if (!(paid > 0)) return sum;
            return Math.Min(sum, sum * reserve / paid);
        }

        /// <summary>СЕР29: the transfer of a brigade (ФН26) would leave the paid output below the reserve.</summary>
        public static bool TransferBlocked(double paid, double lost, double reserve) =>
            reserve > 0 && paid - lost < reserve - 1e-9;

        /// <summary>Paid output left for the queue (СЕР21: a new reserve is taken only from it; the duty shift is apart).</summary>
        public static double Free(double paid, double reserved) => paid - Math.Max(0, reserved);

        /// <summary>
        /// The queue's work over <paramref name="months"/> (point-months, as <see cref="DeptMath.Work"/>): at every moment the
        /// queue gets the duty shift plus the paid output above the reserve, duty + max(0, paid(τ) − R) (СЕР25). The paid output
        /// only grows towards its maximum (or stays above it), so it crosses R at most once: before that the queue has only the
        /// duty shift. Exact and composable like Work: the real queue (FinanceScenario.Grow, frame by frame) and the forecasts
        /// (the autopauses, the windows) are one function.
        /// </summary>
        public static double QueueWork(FinanceModel m, Dept d, double paid, double max, double sum, double months, double reserve)
        {
            if (months <= 0) return 0;
            if (!(reserve > 0)) return DeptMath.Work(m, d, paid, max, sum, months);
            double duty = m[d].BasePoints;
            if (paid >= reserve - 1e-12) return Math.Max(duty * months, DeptMath.Work(m, d, paid, max, sum, months) - reserve * months);
            double t0 = DeptMath.MonthsTo(m, d, paid, reserve, max, sum);
            if (!(t0 < months)) return duty * months;
            double rest = months - t0;
            // From t0 on the output starts at R: its paid work above R over the rest of the time.
            double above = DeptMath.Work(m, d, reserve, max, sum, rest) - duty * rest - reserve * rest;
            return duty * months + Math.Max(0, above);
        }

        /// <summary>The reserve's own work over the same time: the department's work less the queue's.</summary>
        public static double ReserveWork(FinanceModel m, Dept d, double paid, double max, double sum, double months, double reserve) =>
            !(reserve > 0) || months <= 0 ? 0
                : Math.Max(0, DeptMath.Work(m, d, paid, max, sum, months) - QueueWork(m, d, paid, max, sum, months, reserve));

        /// <summary>The queue's points now: the duty shift plus the paid output above the reserve (СЕР25; Н-16 — the window
        /// «Строить», the ships window and the departments window count the queue by it).</summary>
        public static double QueuePoints(double paid, double duty, double reserve) =>
            duty + Math.Max(0, paid - Math.Max(0, reserve));
    }
}
