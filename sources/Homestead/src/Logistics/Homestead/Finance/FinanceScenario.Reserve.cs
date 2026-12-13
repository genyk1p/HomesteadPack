using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Finance.Core;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The routes' reserve of the ship department (todo/serial-tz.md, stage 3, Н-14…Н-20; rules_serial.txt СЕР25–СЕР30): the
    /// rockets of the disposable routes are built by the ship department — a lasting reserve of R points taken from the paid
    /// output before the queue (<see cref="Grow"/>), the duty shift always the queue's; the ship sum not below the floor F =
    /// sum × R ÷ paid output (the button, the lack of money, the transfer of a brigade). The routes add their R through
    /// <see cref="ShipReserveSources"/>; without them R is 0 and nothing changes.
    /// </summary>
    public partial class FinanceScenario
    {
        /// <summary>
        /// The reserve of every disposable route, points (t of work a day): a WOLF part adds its function here once, at its
        /// start (Routes: Σ over the fleets of share ÷ cycle × trip work, СЕР21). A failing source counts 0 (the queue gets
        /// its work; logged once per message) — and makes the sum unknown for the checks that take a new reserve.
        /// </summary>
        public static readonly List<Func<double>> ShipReserveSources = new List<Func<double>>();
        string lastReserveError;

        /// <summary>For the tests through MCP (T-СЕР5 before the routes exist): a reserve on top of the sources, not saved.</summary>
        public static double McpTestReserve;

        /// <summary>The ship department's work taken by the reserve since the last ShipWork, t (Grow -> ShipWork).</summary>
        double reserveTaken;
        /// <summary>«Выработки меньше брони» was logged this month (СЕР25: once until the next payday, not every frame).</summary>
        bool reserveShortLogged;

        /// <summary>The routes' reserve now, points; <paramref name="complete"/> false when a source failed.</summary>
        public double ShipReserve(out bool complete)
        {
            double sum = Math.Max(0, McpTestReserve);
            complete = true;
            foreach (var f in ShipReserveSources)
            {
                try
                {
                    double v = f();
                    if (double.IsNaN(v) || double.IsInfinity(v)) throw new ArithmeticException("not a number: " + v);
                    if (v > 0) sum += v;
                }
                catch (Exception e)
                {
                    complete = false;
                    if (lastReserveError != e.Message)
                        Debug.LogError($"[Homestead] finance: a routes' reserve source ({f.Method.DeclaringType?.FullName}) failed, " +
                                       $"counted 0: {e}");
                    lastReserveError = e.Message;
                }
            }
            return sum;
        }

        public double ShipReserve() => ShipReserve(out _);

        /// <summary>The ship queue's points now: duty shift + the paid output above the reserve (Н-16, СЕР25).</summary>
        public double QueuePointsNow()
        {
            var d = Depts[(int)Core.Dept.Ship];
            return Core.Reserve.QueuePoints(d.Paid, Model[Core.Dept.Ship].BasePoints, ShipReserve());
        }

        /// <summary>The lowest ship sum now (СЕР27): F = sum × R ÷ paid output; 0 without a reserve.</summary>
        public double ShipSumFloor()
        {
            var d = Depts[(int)Core.Dept.Ship];
            return Core.Reserve.Floor(d.Sum, d.Paid, ShipReserve());
        }

        /// <summary>The floor the department <paramref name="d"/> has now (only the ship department has one).</summary>
        public double SumFloor(Core.Dept d) => d == Core.Dept.Ship ? ShipSumFloor() : 0;

        /// <summary>
        /// The ship department over <paramref name="months"/> of Grow: the reserve takes its share of the work first, the
        /// queue the rest (<see cref="Core.Reserve.QueueWork"/>, exact for any interval). Returns the queue's work, point-months;
        /// the reserve's goes to <see cref="reserveTaken"/> (t). A reserve above the paid output (an old save, a failure; the
        /// checks of СЕР27–СЕР29 keep it from happening) takes what there is, the rest is lost (no debt of work carries over,
        /// СЕР25) — one line in KSP.log until the next payday.
        /// </summary>
        double ShipQueueWork(DeptState d, double max, double months, double work)
        {
            double r = ShipReserve();
            if (!(r > 0)) return work;
            double queue = Core.Reserve.QueueWork(Model, d.Kind, d.Paid, max, d.Sum, months, r);
            double taken = Math.Max(0, work - queue);
            reserveTaken += taken * Model.MonthDays;
            if (taken < r * months * (1 - 1e-6) && !reserveShortLogged)
            {
                reserveShortLogged = true;
                Debug.LogWarning($"[Homestead] finance: the ship department's paid output {d.Paid.ToString("0.###", CultureInfo.InvariantCulture)} " +
                                 $"is below the routes' reserve {r.ToString("0.###", CultureInfo.InvariantCulture)} points — the routes' rockets " +
                                 "fly on, the queue has the duty shift only (logged once until the next payday)");
            }
            return queue;
        }

        /// <summary>For the tests through MCP: set the test reserve (≥ 0; −1 leaves it) and answer R, the floor, the queue's
        /// points and the reserve's work so far (the department's WorkDone).</summary>
        public string McpReserve(double setTest = -1)
        {
            if (setTest >= 0)
            {
                Grow(Now());   // the work so far under the old reserve
                McpTestReserve = setTest;
                Autopause.Autopauses.Changed = true;
            }
            var d = Depts[(int)Core.Dept.Ship];
            return string.Format(CultureInfo.InvariantCulture,
                "reserve {0:0.####} (test {1:0.####}), floor {2:0.##}, sum {3:0.##}, paid {4:0.####}, queue points {5:0.####}, " +
                "work done {6:0.###}, lost {7:0.###}", ShipReserve(), McpTestReserve, ShipSumFloor(), d.Sum, d.Paid, QueuePointsNow(),
                d.WorkDone, d.WorkLost);
        }
    }
}
