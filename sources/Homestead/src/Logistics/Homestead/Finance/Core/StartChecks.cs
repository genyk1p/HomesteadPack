using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Finance.Core
{
    /// <summary>Is a line of the start window something the build needs (block 1) or a recommendation (block 1а).</summary>
    public enum StartCheckKind
    {
        Required,
        Recommended,
    }

    /// <summary>One setting of the start window, as checked now (todo/finance-module-tz.md, Ф-22; decisions Ф33 А, Ф34).</summary>
    public sealed class StartCheckLine
    {
        /// <summary>Stable name of the setting: finance, inventories, kits, usiSwap, scan, funds; signal, range, dsn, plasma, heat.</summary>
        public string Id;
        public StartCheckKind Kind;
        /// <summary>The setting is as the build needs (as recommended).</summary>
        public bool Ok;
        /// <summary>The game can set it from the window; false — the line says where to change it by hand.</summary>
        public bool CanFix;
        /// <summary>It could not be read (the reason is in KSP.log): not as needed and not fixable, the window says «not read»
        /// rather than state a value it has not seen.</summary>
        public bool Unread;
    }

    /// <summary>
    /// The rules of the start window that need no game: when it opens by itself, when the start funds can still be set,
    /// which lines the message at a load names, how numbers compare. The window and the settings themselves —
    /// Finance/StartWindow.cs, Finance/StartSettings.cs.
    /// </summary>
    public static class StartChecks
    {
        /// <summary>The recommended values (Ф34: those of the career kerbalizm, saves/kerbalizm/persistent.sfs): range of the
        /// antennas, power of the tracking stations, heating in the atmosphere.</summary>
        public const double RangeModifier = 0.39, DsnModifier = 1.55, ReentryHeat = 1.2;
        /// <summary>The share of a biome both SCANsat scans must cover before a base (Homestead bases default).</summary>
        public const int ScanCoverage = 95;

        /// <summary>Relative: the difficulty sliders keep their numbers as float (0.39 comes back as 0.38999998…, an error of
        /// ~4e-8), while the start funds must match to the funds (50 000 against 49 999 is wrong).</summary>
        public const double Tolerance = 1e-6;

        public static bool Same(double now, double want) =>
            !double.IsNaN(now) && !double.IsNaN(want) && Math.Abs(now - want) <= Tolerance * Math.Max(1, Math.Abs(want));

        /// <summary>
        /// The first look at a career with no record of the window yet: a career that has launched a vessel already is not
        /// new (an old save that got this version) — the window is taken as shown and the start funds as spent; a career
        /// without a launch gets the window at its first Space Center. A career whose account is no more what it started with
        /// (parts bought, kerbals hired, no launch yet) has spent: no start funds line.
        /// </summary>
        public static void FirstLook(bool launchedBefore, bool fundsMoved, out bool shown, out bool spent)
        {
            shown = launchedBefore;
            spent = launchedBefore || fundsMoved;
        }

        /// <summary>A change of the account smaller than this is no spending (another mod's AddFunds(0)).</summary>
        public const double LeastSpending = 0.5;

        public static bool Moved(double before, double after) =>
            double.IsNaN(before) || double.IsNaN(after) || Math.Abs(after - before) >= LeastSpending;

        /// <summary>Open the window by itself on entering the Space Center: once per career.</summary>
        public static bool OpenOnEnter(bool shown) => !shown;

        /// <summary>The start funds line: only until anything was bought or launched (any change of the account but the
        /// window's own setting of it, any rollout).</summary>
        public static bool FundsLineShown(bool spent) => !spent;

        /// <summary>The settings the build needs that are not so — the message at a load names them (recommendations never).</summary>
        public static List<StartCheckLine> Wrong(IEnumerable<StartCheckLine> lines) =>
            (lines ?? Enumerable.Empty<StartCheckLine>()).Where(l => l != null && l.Kind == StartCheckKind.Required && !l.Ok).ToList();

        /// <summary>
        /// The departments' sums of a new game (Ф36, ФН3; todo/ramp-tz.md Р-2): each gets <see cref="FinanceModel.DeptStartSum"/>
        /// and its paid output at once at the maximum of that sum at its building level (the duty shift comes on top). Only
        /// when the career has not launched yet and all three departments have no sum and no output — else nothing changes
        /// (a running career, or a save whose clock was not read while the sums were). No money moves: the first month is part
        /// of the start (Р1 = Б), the sums are paid from the first payday on. Returns whether the sums were given.
        /// </summary>
        public static bool StartSums(FinanceModel m, bool launchedBefore, IList<DeptState> depts, Func<Dept, int> level)
        {
            if (launchedBefore || m == null || depts == null || !(m.DeptStartSum > 0)) return false;
            if (depts.Any(d => d == null || d.Sum != 0 || d.Paid != 0)) return false;
            foreach (var d in depts)
            {
                d.Sum = m.DeptStartSum;
                d.Paid = DeptMath.MaxOut(m, d.Kind, m.DeptStartSum, level(d.Kind));
            }
            return true;
        }

        /// <summary>«Set all recommended» has something to do.</summary>
        public static bool AnyRecommendedToSet(IEnumerable<StartCheckLine> lines) =>
            (lines ?? Enumerable.Empty<StartCheckLine>()).Any(l => l != null && l.Kind == StartCheckKind.Recommended && !l.Ok && l.CanFix);
    }
}
