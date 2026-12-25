using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Autopause;
using Homestead.Autopause.Core;
using Homestead.Finance.Core;
using Homestead.Ships.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The finance module's side of the autopauses (todo/autopause-tz.md): when its next events come (the time warp comes
    /// down ahead of them), and the events only it sees — science enough for a tech node, a department without work, the
    /// money warning before payday. The queues' own events (a ship built, a rollout, a building, a retirement, payday) call
    /// <see cref="Autopauses.Event"/> where they happen.
    /// </summary>
    public partial class FinanceScenario
    {
        /// <summary>The payday the money warning (event 7) was checked for: once a month.</summary>
        public double MoneyCheckedFor = -1;
        /// <summary>The next retirement of a kerbal at the Space Center (event 8), UT; +infinity when none.</summary>
        double nextRetire = double.PositiveInfinity;

        static double HomeDay
        {
            get
            {
                var home = FlightGlobals.GetHomeBody();
                return home != null && home.solarDayLength > 0 ? home.solarDayLength : 21600;
            }
        }

        /// <summary>
        /// UT of the next event whose switch is on (+infinity when none): payday, the first ship line that stops (built,
        /// serviced, rolled out), the first unfinished building, the end of a paid department's queue, science enough for
        /// the next node, the money check before payday when it would warn now, the next retirement, the end of a course. The department forecasts
        /// are <see cref="DeptMath.MonthsForWork"/> of the queue up to the line at the sum of now — exact while nothing changes
        /// (a payday's cut, a sum the player sets, a line put or moved ahead, a building's level); the driver asks again four
        /// times a second, and at once after every event and every such change (<see cref="Autopauses.Changed"/>).
        /// </summary>
        public double NextAutopause(double now)
        {
            if (!Finances.Enabled || GrownUntil < 0) return double.PositiveInfinity;
            double best = double.PositiveInfinity;
            void Take(double ut)
            {
                if (ut > now && ut < best) best = ut;
            }
            bool idle = Autopauses.Stops(AutopauseKind.DeptIdle);

            if (Autopauses.Stops(AutopauseKind.Payday) && NextPayday > 0) Take(NextPayday);

            // Each source on its own: a broken one (logged once) must not take the others' early warp-down with it.
            Foresee("ships", () =>
            {
                // Build, Service and Refit — «built»; Rollout — «rolled out»; reconditioning takes work and stops nothing.
                bool built = Autopauses.Stops(AutopauseKind.ShipBuilt), rolled = Autopauses.Stops(AutopauseKind.RolledOut);
                var shipLefts = Yard.Jobs.Select(j => j.Left).ToList();
                double w = QueueForecast.WorkToFirst(shipLefts, i =>
                {
                    var k = Yard.Jobs[i].Kind;
                    return built && (k == ShipJobKind.Build || k == ShipJobKind.Service || k == ShipJobKind.Refit)   // refit-C11-r2
                           || rolled && k == ShipJobKind.Rollout;
                });
                if (w >= 0) Take(WorkUT(Dept.Ship, w));
                if (idle && State(Dept.Ship).Sum > 0 && shipLefts.Count > 0)
                    Take(WorkUT(Dept.Ship, QueueForecast.Total(shipLefts)));
            });

            Foresee("buildings", () =>
            {
                // The jobs whose work is not done, in order. With a slab on Kerbin to cast or setting (ФН43) the queue does not end by
                // its work alone: the first job that does is foreseen, the end of the queue only when it comes.
                var buildLefts = Buildings.Jobs.Where(j => !j.Done).Select(j => j.Left).ToList();
                double first = Buildings.WorkToFirst(now);
                if (Autopauses.Stops(AutopauseKind.BuildingBuilt) && first >= 0)
                    Take(WorkUT(Dept.Construction, first));
                if (idle && State(Dept.Construction).Sum > 0 && buildLefts.Count > 0 && !Buildings.SlabsAhead(now))
                    Take(WorkUT(Dept.Construction, QueueForecast.Total(buildLefts)));
            });

            Foresee("science", () =>
            {
                // Units of the queue; R&D gets what the department studies (and nothing when the queue is empty).
                double queued = Science.Left;
                if (idle && !scienceIdleQuiet && State(Dept.Science).Sum > 0 && queued > 0) Take(WorkUT(Dept.Science, queued));
                if (Autopauses.Stops(AutopauseKind.ScienceNode) && queued > 0)
                {
                    double have = RndScience + ScienceUncredited;
                    double need = ScienceTargets.NextCost(have, TechTargets.Available()) - have;
                    if (need > 0 && need <= queued + 1e-9) Take(WorkUT(Dept.Science, need));
                }
            });

            Foresee("money", () =>
            {
                if (!Autopauses.Stops(AutopauseKind.MoneyShort) || MoneyCheckedFor == NextPayday || NextPayday <= 0) return;
                double at = NextPayday - Autopauses.MoneyDays * HomeDay;
                if (at > now && MoneyWarning(NextPayday - at) != null) Take(at);
            });

            if (Autopauses.Stops(AutopauseKind.Retired)) Take(nextRetire);

            Foresee("training", () =>
            {
                if (Autopauses.Stops(AutopauseKind.CourseDone)) Take(Training.TrainingScenario.Instance?.NextEvent(now) ?? double.PositiveInfinity);
            });
            return best;
        }

        static readonly HashSet<string> foreseeFailed = new HashSet<string>();

        /// <summary>One source of <see cref="NextAutopause"/>; an exception is logged once per source (that event then stops the
        /// warp only when it comes, a frame late on a high warp).</summary>
        static void Foresee(string source, Action a)
        {
            try
            {
                a();
            }
            catch (Exception e)
            {
                if (foreseeFailed.Add(source))
                    Debug.LogError($"[Homestead] autopause: the {source} forecast failed (logged once) — the warp is not brought down " +
                                   $"ahead of these events, they stop it when they come: {e}");
            }
        }

        static double RndScience => ResearchAndDevelopment.Instance != null ? ResearchAndDevelopment.Instance.Science : 0;

        /// <summary>UT when the department's work from now reaches <paramref name="amount"/>: tonnes (ships, construction) or
        /// units of science (<see cref="DeptMath.MonthsForAmount"/>).</summary>
        double WorkUT(Dept d, double amount)
        {
            var s = State(d);
            double max = DeptMath.MaxOut(Model, d, s.Sum, Level(d));
            double months = DeptMath.MonthsForAmount(Model, d, s.Paid, max, s.Sum, amount,
                d == Dept.Ship ? ShipReserve() : 0);   // Н-16: the queue's work after the routes' reserve
            return double.IsInfinity(months) ? double.PositiveInfinity : GrownUntil + months * MonthSeconds;
        }

        /// <summary>
        /// Event 7: the next payday as it would go with the account of now (<see cref="PaydayPreview"/>) — its text when the
        /// departments' sums would be cut (ФН17) or the account would go below zero, else null.
        /// </summary>
        string MoneyWarning(double secondsLeft)
        {
            if (Funding.Instance == null || Reputation.Instance == null) return null;
            var r = PaydayPreview(Funding.Instance.Funds);
            var what = new List<string>();
            if (r.Cut) what.Add(Localizer.Format("#LOC_Homestead_Auto_Msg_MoneyCut", Money(r.CutsTotal), Money(r.Severance)));
            if (r.FundsAfter < 0) what.Add(Localizer.Format("#LOC_Homestead_Auto_Msg_MoneyMinus", Money(r.FundsAfter)));
            if (what.Count == 0) return null;
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            string days = UI.Core.NumberFormat.Number(secondsLeft / HomeDay, 1, ru);
            return Localizer.Format("#LOC_Homestead_Auto_Msg_MoneyShort", days, string.Join("; ", what.ToArray()));
        }

        /// <summary>Event 7, from the clock: once a month, when the payday is <see cref="Autopauses.MoneyDays"/> days away.</summary>
        void CheckMoney(double now)
        {
            if (NextPayday <= 0 || MoneyCheckedFor == NextPayday) return;
            double at = NextPayday - Autopauses.MoneyDays * HomeDay;
            if (now < at || now >= NextPayday) return;
            MoneyCheckedFor = NextPayday;   // first: a preview that throws is reported once, not every frame
            try
            {
                string text = MoneyWarning(NextPayday - now);
                if (text != null) Autopauses.Event(AutopauseKind.MoneyShort, text);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] autopause: the money check before the payday at UT {NextPayday:F0} failed, no warning this month: {e}");
            }
        }

        /// <summary>Event 8: retire the kerbals due as soon as the time comes (the crew tick is once a second of real time,
        /// days of game time on a high warp), and keep the next date for the forecast. Every frame (<paramref name="tick"/>
        /// false) only the date is compared; the crew tick (true) also reads the date again — a kerbal back at the Space
        /// Center, a new hire, a term extended by a flight.</summary>
        void CheckRetire(double now, bool tick)
        {
            if (!tick && now < nextRetire) return;
            try
            {
                if (tick) nextRetire = Crew.NextRetireAt();
                if (now >= nextRetire)
                {
                    Crew.RetireDue(now);
                    nextRetire = Crew.NextRetireAt();
                }
            }
            catch (Exception e)
            {
                // Not every frame (the clock after it — paydays, departments — must run): tried again at the next crew tick.
                nextRetire = double.PositiveInfinity;
                if (!retireFailed)
                {
                    retireFailed = true;
                    Debug.LogError($"[Homestead] finance: retirement failed (logged once; tried again every second): {e}");
                }
            }
        }

        bool retireFailed;

        /// <summary>
        /// Science: «without work» was said, and is not said again until the queue has at least a day of the department's work.
        /// Kerbalism sends transmitted science in pieces (every minute of real time, or 30 hours of game time — about once a
        /// second at ×100 000); a paid department studies a small piece at once, so the queue would run empty, and stop the
        /// warp, at every piece. Ships and buildings come by the player's own action: there every emptied queue is said.
        /// Not saved: after a load the first emptying is said once more.
        /// </summary>
        bool scienceIdleQuiet;

        /// <summary>Event 6: a queue that had work has none now while the department's sum is paid (science: see
        /// <see cref="scienceIdleQuiet"/>).</summary>
        void CheckIdle(Dept d, bool hadWork, bool hasWork)
        {
            if (d == Dept.Science && scienceIdleQuiet && hasWork && Science.Left >= DayOfWork(Dept.Science))
                scienceIdleQuiet = false;
            if (!hadWork || hasWork || State(d).Sum <= 0) return;
            if (d == Dept.Science)
            {
                if (scienceIdleQuiet) return;
                scienceIdleQuiet = true;
            }
            double reserve = d == Dept.Ship ? ShipReserve() : 0;
            if (reserve > 0)   // Н-16: the department works on — for the routes
                Autopauses.Event(AutopauseKind.DeptIdle, Localizer.Format("#LOC_Homestead_Auto_Msg_Idle_shipReserve", Money(State(d).Sum),
                    UI.Core.NumberFormat.Number(reserve, 2, Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru"))));
            else
                Autopauses.Event(AutopauseKind.DeptIdle, Localizer.Format("#LOC_Homestead_Auto_Msg_Idle_" + Core.Depts.Id(d), Money(State(d).Sum)));
        }

        /// <summary>What the department makes in a day of the home body from now (science: units; ships, construction: point-months).</summary>
        double DayOfWork(Dept d)
        {
            var s = State(d);
            return DeptMath.Work(Model, d, s.Paid, DeptMath.MaxOut(Model, d, s.Sum, Level(d)), s.Sum, HomeDay / MonthSeconds);
        }

        /// <summary>Event 5: science studied this step made R&amp;D enough for nodes it was not enough for before — then all of
        /// the studied science goes to R&amp;D now (it is otherwise credited in pieces of 0.1), so the node can be opened.</summary>
        void CheckScienceNode(double before)
        {
            double after = RndScience + ScienceUncredited;
            if (!(after > before)) return;
            var crossed = ScienceTargets.Crossed(before, after, TechTargets.Available());
            if (crossed.Count == 0) return;
            CreditScience(true);
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            string nodes = string.Join(", ", crossed.Take(3).Select(t => $"«{t.Title}» ({UI.Core.NumberFormat.Whole(t.Cost, ru)})").ToArray());
            if (crossed.Count > 3) nodes += Localizer.Format("#LOC_Homestead_Auto_Msg_More", crossed.Count - 3);
            Autopauses.Event(AutopauseKind.ScienceNode, Localizer.Format("#LOC_Homestead_Auto_Msg_ScienceNode", nodes));
        }
    }
}
