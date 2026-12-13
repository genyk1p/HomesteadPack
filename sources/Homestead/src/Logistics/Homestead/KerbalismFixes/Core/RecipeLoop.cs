using System;
using System.Collections.Generic;

namespace Homestead.KerbalismFixes.Core
{
    /// <summary>The recipes of one Kerbalism resource step, as <see cref="RecipeLoop"/> drives them.</summary>
    public interface IRecipeSet
    {
        /// <summary>Recipes in the step (Kerbalism's activeRecipes; the list may hold more, unused).</summary>
        int Count { get; }

        /// <summary>The share of the step recipe <paramref name="i"/> has still to execute (Kerbalism's left, 1 → 0).</summary>
        double Left(int i);

        /// <summary>Sets <see cref="Left"/> (only lowered, by a jump over repeated rounds).</summary>
        void SetLeft(int i, double left);

        /// <summary>Kerbalism's ExecuteRecipeStep of recipe <paramref name="i"/>: true — it executed something.</summary>
        bool Step(int i);

        /// <summary>
        /// The level (amount + deferred) of every resource the recipes take or make, and its scale — the larger of |amount|
        /// and |deferred|, the size whose last bits round the level — in the same order on every call of one loop (the KSP
        /// side fixes the list on the first call). No levels (none added) — nothing is ever jumped over.
        /// </summary>
        void Levels(List<double> levels, List<double> scales);

        /// <summary>
        /// Recipe <paramref name="i"/> does nothing but move its resources (no cures, no limiter, no callbacks): rounds of it
        /// jumped over lose nothing else.
        /// </summary>
        bool Plain(int i);

        /// <summary>The loop has run <see cref="RecipeLoop.AlarmRound"/> rounds (called once per loop; told, not stopped).</summary>
        void Alarm(int rounds, double jumped);
    }

    /// <summary>
    /// Kerbalism's ResourceRecipe.ExecuteRecipes (3.44): every recipe with time left executes as far as its inputs and the
    /// room for its outputs allow, round after round, while any of them still moves something — and one shortcut more.
    ///
    /// Recipes that exactly undo each other run the same round again and again: KSPIE's «Kwh to Ec» and «Ec to Kwh»
    /// processes (the iHAL scanner probe, the computer core, the CDT core) with the battery full and the KilowattHour store
    /// short by a hair (8.99999999993 of 9) move that hair to and fro, and each round takes only about hair / (rate × step)
    /// off their time left: 2·10^10 rounds for a 100 s step, so the game's main thread never came back (the hang of
    /// mcp_test, 2026-12-06; todo/kerbalism-recipe-cycle.md).
    ///
    /// After round <see cref="WatchFromRound"/> the loop watches. A round is quiet when no level of the recipes'
    /// resources changed beyond rounding (<see cref="MovedNothing"/>); <see cref="Window"/> quiet rounds in a row are a
    /// repeat (<see cref="Watch.Repeating"/>) when the levels did not creep over the window, every recipe either ran in
    /// every round or in none, each runner is <see cref="IRecipeSet.Plain"/>, and the time each took per round has no
    /// trend — in an exact cycle it only jitters with rounding, in one that loses or gains on the way (a lossy converter
    /// pair) it grows or shrinks round by round, and Kerbalism's loop ends such a cycle by itself (a gainy one shrinks its
    /// hair down to the last bit of a level, and from there it does repeat exactly: a jump then ends at the same levels;
    /// only the recipes' lefts, which nothing reads after the loop, differ from where a rounding let Kerbalism out). On a
    /// repeat the loop
    /// jumps to the moment the first runner would run out: its left goes to 0, the others' lower by as many of their mean
    /// rounds; the levels stay (every round brings them back), and the rounds after it run for real, so the runner that is
    /// left has the last word as in Kerbalism (the store pays for the battery). Ends where Kerbalism's loop would, give or
    /// take one hair. Anything else — rounds before the watch, rounds that move something, a creep, a trend — is
    /// Kerbalism's loop unchanged; a loop that still runs <see cref="AlarmRound"/> rounds is told
    /// (<see cref="IRecipeSet.Alarm"/>), not stopped. Blind to a flow under the rounding of a window (some 4·10^-17 of a
    /// level per round) and to a trend under about 10^-8 per round: those would be jumped over, but Kerbalism's own loop
    /// needs 10^8 rounds or more for them — it would stand there anyway.
    /// </summary>
    public static class RecipeLoop
    {
        /// <summary>
        /// Rounds run as Kerbalism runs them before the watch. An ordinary step ends in a few rounds: each round every
        /// recipe runs until an input or a room stops it, and the next round goes on only from what another recipe freed.
        /// </summary>
        public const int WatchFromRound = 32;

        /// <summary>Quiet rounds in a row looked at before a jump (an even number: its halves are compared).</summary>
        public const int Window = 256;

        /// <summary>
        /// A level unchanged within this share of its scale (and of itself) is unchanged: some 50 units in the last place
        /// of a double, the rounding of a few additions — a real flow moves more, a cycle of exact inverses brings the
        /// level back within it.
        /// </summary>
        public const double Tolerance = 1e-14;

        /// <summary>Rounds after which a loop is told to the log (Kerbalism's own loop would still be running).</summary>
        public const int AlarmRound = 100000;

        /// <summary>
        /// Runs the recipes of a step. Returns the rounds run; <paramref name="jumped"/> — the repeated rounds jumped over
        /// (0 — the loop was Kerbalism's own throughout).
        /// </summary>
        public static int Run(IRecipeSet set, out double jumped)
        {
            jumped = 0;
            Watch watch = null;
            int rounds = 0;
            bool executing = true;
            while (executing)
            {
                executing = false;
                rounds++;
                int count = set.Count;
                bool watching = rounds > WatchFromRound;
                if (watching)
                {
                    if (watch == null)
                        watch = new Watch();
                    watch.Before(set, count);
                }

                for (int i = 0; i < count; i++)
                {
                    if (set.Left(i) > double.Epsilon)
                        executing |= set.Step(i);
                }

                if (rounds == AlarmRound)
                    set.Alarm(rounds, jumped);

                if (!executing || !watching)
                    continue;
                watch.After(set, count);
                if (!watch.Quiet())
                {
                    watch.Reset();
                    continue;
                }
                watch.Add(count);
                if (watch.Full)
                {
                    if (watch.Repeating(set, count))
                        jumped += watch.Jump(set, count);
                    watch.Reset();
                }
            }
            return rounds;
        }

        /// <summary>
        /// No level changed beyond rounding between <paramref name="before"/> and <paramref name="after"/>: by no more than
        /// <see cref="Tolerance"/> of the largest of its scale, its level before and after. False when the lists differ in
        /// length, are empty, or hold a number that is not finite (then nothing is jumped over).
        /// </summary>
        public static bool MovedNothing(IList<double> before, IList<double> after, IList<double> scales)
        {
            if (before == null || after == null || before.Count == 0 || before.Count != after.Count)
                return false;
            for (int i = 0; i < before.Count; i++)
            {
                double b = before[i], a = after[i];
                double s = scales != null && i < scales.Count ? scales[i] : 0;
                if (!Finite(a) || !Finite(b))
                    return false;
                double scale = Math.Max(Math.Abs(b), Math.Abs(a));
                if (Finite(s))
                    scale = Math.Max(scale, Math.Abs(s));
                if (Math.Abs(a - b) > Tolerance * scale)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// No trend in the time a recipe took per round over a window: the means of the window's two halves differ by no
        /// more than a quarter of the spread of the single rounds (an exact cycle: rounding jitter, the halves alike; a
        /// lossy or gainy one: a steady growth, the halves apart by half the spread or more) and a hair of the mean (an
        /// exact cycle without jitter: every round the same number).
        /// </summary>
        public static bool NoTrend(double meanFirst, double meanSecond, double min, double max)
        {
            if (!Finite(meanFirst) || !Finite(meanSecond) || !Finite(min) || !Finite(max) || !(min > 0))
                return false;
            return Math.Abs(meanSecond - meanFirst) <= 0.25 * (max - min) + 1e-12 * Math.Max(meanFirst, meanSecond);
        }

        private static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

        /// <summary>What the loop sees of the rounds it watches (one per Run; made at the first watched round).</summary>
        internal sealed class Watch
        {
            readonly List<double> before = new List<double>(), after = new List<double>(), scales = new List<double>(),
                unused = new List<double>(), startLevels = new List<double>(), startScales = new List<double>();
            double[] leftBefore = new double[0], leftAfter = new double[0], sumFirst = new double[0],
                sumSecond = new double[0], min = new double[0], max = new double[0];
            int[] ran = new int[0];
            int quiet;

            internal bool Full => quiet >= Window;

            /// <summary>Levels and lefts before a watched round.</summary>
            internal void Before(IRecipeSet set, int count)
            {
                if (leftBefore.Length != count)
                {
                    leftBefore = new double[count];
                    leftAfter = new double[count];
                    sumFirst = new double[count];
                    sumSecond = new double[count];
                    min = new double[count];
                    max = new double[count];
                    ran = new int[count];
                    quiet = 0;
                }
                before.Clear();
                scales.Clear();
                set.Levels(before, scales);
                for (int i = 0; i < count; i++)
                    leftBefore[i] = set.Left(i);
            }

            /// <summary>Levels and lefts after it.</summary>
            internal void After(IRecipeSet set, int count)
            {
                after.Clear();
                unused.Clear();
                set.Levels(after, unused);
                for (int i = 0; i < count; i++)
                    leftAfter[i] = set.Left(i);
            }

            internal bool Quiet() => MovedNothing(before, after, scales);

            internal void Reset() => quiet = 0;

            /// <summary>Counts a quiet round into the window: the time each recipe took in it.</summary>
            internal void Add(int count)
            {
                if (quiet == 0)
                {
                    startLevels.Clear();
                    startLevels.AddRange(before);
                    startScales.Clear();
                    startScales.AddRange(scales);
                    for (int i = 0; i < count; i++)
                    {
                        sumFirst[i] = sumSecond[i] = 0;
                        min[i] = double.PositiveInfinity;
                        max[i] = double.NegativeInfinity;
                        ran[i] = 0;
                    }
                }
                bool first = quiet < Window / 2;
                for (int i = 0; i < count; i++)
                {
                    double took = leftBefore[i] - leftAfter[i];
                    if (!(took > 0))
                        continue;
                    ran[i]++;
                    if (first) sumFirst[i] += took;
                    else sumSecond[i] += took;
                    if (took < min[i]) min[i] = took;
                    if (took > max[i]) max[i] = took;
                }
                quiet++;
            }

            /// <summary>The full window of quiet rounds is a repeat (see <see cref="RecipeLoop"/>).</summary>
            internal bool Repeating(IRecipeSet set, int count)
            {
                if (!MovedNothing(startLevels, after, startScales))
                    return false; // the levels crept: a slow flow under the rounding of one round
                bool any = false;
                int half = Window / 2;
                for (int i = 0; i < count; i++)
                {
                    if (ran[i] == 0)
                        continue;
                    if (ran[i] != quiet || !set.Plain(i))
                        return false;
                    if (!NoTrend(sumFirst[i] / half, sumSecond[i] / half, min[i], max[i]))
                        return false;
                    any = true;
                }
                return any;
            }

            /// <summary>
            /// Jumps to the moment the first recipe of the repeat runs out: its left to 0, every other runner's lowered by
            /// as many of its mean rounds (never below 0). Returns the rounds jumped over. The mean of a round is measured
            /// where left is large and rounds coarser than further down, so the others' lefts may be off by a few thousand
            /// of their rounds — by a part in 10^6 or so of the step; in an exact cycle that ends with the first runner, and
            /// the others stop on their resources, not on their time.
            /// </summary>
            internal double Jump(IRecipeSet set, int count)
            {
                double rounds = double.PositiveInfinity;
                int first = -1;
                for (int i = 0; i < count; i++)
                {
                    if (ran[i] == 0)
                        continue;
                    double r = set.Left(i) / ((sumFirst[i] + sumSecond[i]) / quiet);
                    if (r < rounds)
                    {
                        rounds = r;
                        first = i;
                    }
                }
                if (first < 0 || !(rounds > 0) || double.IsInfinity(rounds) || double.IsNaN(rounds))
                    return 0;
                for (int i = 0; i < count; i++)
                {
                    if (ran[i] == 0)
                        continue;
                    double mean = (sumFirst[i] + sumSecond[i]) / quiet;
                    set.SetLeft(i, i == first ? 0 : Math.Max(0, set.Left(i) - rounds * mean));
                }
                return rounds;
            }
        }
    }
}
