using System;
using System.Collections.Generic;

// The autopauses' rules without KSP or Unity types (todo/autopause-tz.md): compiled into the tests too.
namespace Homestead.Autopause.Core
{
    /// <summary>The events that may stop the time warp (todo/autopause-tz.md, table «Что нужно», rows 1–9, and row 10 of todo/training-tz.md).</summary>
    public enum AutopauseKind
    {
        /// <summary>1: a ship of the queue is built (or its maintenance done) and waits in the store.</summary>
        ShipBuilt,
        /// <summary>2: the work of a building's upgrade is done.</summary>
        BuildingBuilt,
        /// <summary>3: a rollout is done, the ship waits on its launch site.</summary>
        RolledOut,
        /// <summary>4: payday.</summary>
        Payday,
        /// <summary>5: the science department brought R&amp;D enough science for a tech node it could not open before.</summary>
        ScienceNode,
        /// <summary>6: a department's queue ran out of work while its sum is paid.</summary>
        DeptIdle,
        /// <summary>7: some days before payday, the payday would cut the departments' sums or take the account below zero.</summary>
        MoneyShort,
        /// <summary>8: a kerbal retires.</summary>
        Retired,
        /// <summary>9: a field trial is passed.</summary>
        TrialPassed,
        /// <summary>10: a course is over (at a base also each star of a resident; rules_training.txt ТУ21).</summary>
        CourseDone,
    }

    /// <summary>
    /// How far ahead of an event the time warp comes down — the stock alarm clock's rule (WarpTransitionCalculator.UTTo1Times,
    /// AlarmClockScenario.HandleWarpActions): from rate index i to ×1 the game needs Σ (rate[k] + rate[k−1]) ÷ 2 seconds of
    /// game time over k = 1..i; while the event is nearer than that, the warp goes one index down. The autopauses drop
    /// straight to the highest index that still fits, and divide the lead by the setting «faster by N» (player's word
    /// 2026-11-15: the stock pace, ~0.5–0.75 s of real time per step and 5–6 s on each of the three ×10 steps at the top, made
    /// the warp-down last about 10 s). N = 3 is ~3 times shorter: at each index the event is still Lead ÷ N game seconds ahead —
    /// at ×100 000 about a fifth of a second of real time, several frames; an event the warp overshoots by a frame stops it
    /// itself one frame late, as a failed forecast does now. Measured 2026-11-27 (AlarmWarpGuard on this rule,
    /// todo/alarm-warp-guard-pace-tz.md), from ×100 000 to ×1: N = 5 — 4.4 s of real time, N = 1 — 23.6 s; the stock alarm clock
    /// itself, which lowers a step only 1.2 s of real time ahead, ~35 s on that save. The «about 10 s» above was the player's
    /// impression, not a measurement.
    /// </summary>
    public static class WarpLimit
    {
        /// <summary>Game seconds the warp at <paramref name="index"/> needs to come down to ×1.</summary>
        public static double Lead(IList<float> rates, int index)
        {
            double lead = 0;
            if (rates == null) return 0;
            for (int k = 1; k <= index && k < rates.Count; k++)
                lead += (rates[k] + (double)rates[k - 1]) / 2;
            return lead;
        }

        /// <summary>The highest rate index not above <paramref name="current"/> whose <see cref="Lead"/> fits into
        /// <paramref name="secondsLeft"/> (0 when the event is due); <paramref name="current"/> when nothing is ahead.
        /// AlarmWarpGuard calls it by reflection before the game's alarms (todo/alarm-warp-guard-pace-tz.md): keep the full
        /// name and the signature, or it falls back to its own pace.</summary>
        public static int MaxIndex(IList<float> rates, int current, double secondsLeft, double faster = 1)
        {
            if (rates == null || rates.Count == 0 || current <= 0) return Math.Max(0, current);
            if (double.IsNaN(secondsLeft) || double.IsPositiveInfinity(secondsLeft)) return current;
            double f = faster >= 1 ? faster : 1;
            int i = Math.Min(current, rates.Count - 1);
            while (i > 0 && Lead(rates, i) / f > secondsLeft) i--;
            return i;
        }
    }

    /// <summary>The events of one frame: one stop and one message with all of them (todo/autopause-tz.md, «Как должно работать»).</summary>
    public sealed class AutopauseBatch
    {
        readonly List<KeyValuePair<AutopauseKind, string>> items = new List<KeyValuePair<AutopauseKind, string>>();

        public bool Any => items.Count > 0;

        /// <summary>An event; the same kind with the same text twice in a frame is one line.</summary>
        public void Add(AutopauseKind kind, string text)
        {
            text = text ?? "";
            foreach (var i in items)
                if (i.Key == kind && i.Value == text) return;
            items.Add(new KeyValuePair<AutopauseKind, string>(kind, text));
        }

        /// <summary>
        /// Take the events: <paramref name="stop"/> — some event's switch is on (<paramref name="stops"/>); the message — their
        /// texts, one a line, in the order they came; the kinds — for the log. The batch is empty after.
        /// </summary>
        public void Take(Func<AutopauseKind, bool> stops, out bool stop, out string message, out List<AutopauseKind> kinds)
        {
            stop = false;
            kinds = new List<AutopauseKind>();
            var lines = new List<string>();
            var taken = items.ToArray();
            items.Clear();   // first: a switch that throws must not leave the events to come back every frame
            foreach (var i in taken)
            {
                if (stops == null || stops(i.Key)) stop = true;
                if (!kinds.Contains(i.Key)) kinds.Add(i.Key);
                if (i.Value.Length > 0) lines.Add(i.Value);
            }
            message = string.Join("\n", lines.ToArray());
        }

        /// <summary>Seconds a message stays on the screen: 8, and 3 more for every line after the first, at most 20.</summary>
        public static float Duration(string message)
        {
            int lines = string.IsNullOrEmpty(message) ? 1 : message.Split('\n').Length;
            return Math.Min(20f, 8f + 3f * (lines - 1));
        }
    }

    /// <summary>The queues work in order (ships, construction, science): an event's time is the time of the work up to its line.</summary>
    public static class QueueForecast
    {
        /// <summary>Work until the first line for which <paramref name="stops"/> is true is done (the lines before it first);
        /// -1 when no line stops.</summary>
        public static double WorkToFirst(IList<double> lefts, Func<int, bool> stops)
        {
            if (lefts == null || stops == null) return -1;
            double sum = 0;
            for (int i = 0; i < lefts.Count; i++)
            {
                sum += Math.Max(0, lefts[i]);
                if (stops(i)) return sum;
            }
            return -1;
        }

        /// <summary>Work of the whole queue: when it runs out.</summary>
        public static double Total(IList<double> lefts)
        {
            double sum = 0;
            if (lefts != null)
                foreach (var l in lefts) sum += Math.Max(0, l);
            return sum;
        }
    }

    /// <summary>A tech node the player may open next (parents researched, not researched itself).</summary>
    public sealed class TechTarget
    {
        public string Id, Title;
        public double Cost;
    }

    /// <summary>Event 5: science in R&amp;D reaching a node's cost.</summary>
    public static class ScienceTargets
    {
        const double Eps = 1e-6;

        /// <summary>The cheapest cost above <paramref name="science"/>: the next node it will be enough for; +infinity when none.</summary>
        public static double NextCost(double science, IEnumerable<TechTarget> targets)
        {
            double best = double.PositiveInfinity;
            if (targets == null) return best;
            foreach (var t in targets)
                if (t.Cost > science + Eps && t.Cost < best) best = t.Cost;
            return best;
        }

        /// <summary>The nodes science became enough for between <paramref name="before"/> and <paramref name="after"/>,
        /// cheapest first (a node already affordable before does not count again).</summary>
        public static List<TechTarget> Crossed(double before, double after, IEnumerable<TechTarget> targets)
        {
            var list = new List<TechTarget>();
            if (targets == null || !(after > before)) return list;
            foreach (var t in targets)
                if (t.Cost > before + Eps && t.Cost <= after + Eps) list.Add(t);
            list.Sort((a, b) => a.Cost.CompareTo(b.Cost));
            return list;
        }
    }
}
