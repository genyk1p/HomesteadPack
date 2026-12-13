using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Trials.Core
{
    /// <summary>The state of a closed group in the window (Т9), in the order the window lists them: its trial goes on; a vessel
    /// makes its resource but nothing counts, or its tank is full (the reason is the window's line); its only processes work on
    /// a loaded vessel and count when it loads; nobody makes it; its sample part is not researched yet; nothing in this game
    /// passes it (no process, or none the game can count — it opens by seeding or the switch only).</summary>
    public enum TrialShown
    {
        Going,
        Stands,
        WaitsLoading,
        NoOutput,
        NoPart,
        SeedOnly,
    }

    /// <summary>
    /// What the window «Полевые испытания» (Т9) works out of a group, without KSP: its state, the testers still stepped, the time
    /// to M_min and to a full tank, the unit its masses are shown in (from kg down to micrograms: M_min of the groups spans 1e-10
    /// to 100 kg).
    /// </summary>
    public static class TrialView
    {
        /// <summary>A tester not stepped for this long (real seconds) is no longer shown: recovered, destroyed, not run by
        /// Kerbalism (a debris). Kerbalism steps every unloaded vessel in turn, a vessel at least every few seconds.</summary>
        public const double StaleSeconds = 60;

        /// <summary>The testers stepped within <see cref="StaleSeconds"/> before <paramref name="nowReal"/>.</summary>
        public static List<TrialTester> Fresh(IEnumerable<TrialTester> all, double nowReal) =>
            (all ?? Enumerable.Empty<TrialTester>()).Where(t => t != null && nowReal - t.LastReal <= StaleSeconds).ToList();

        /// <summary>Stands: made, or would make, but nothing counts — the window says why.</summary>
        public static bool Stands(TrialOutcome o) =>
            o == TrialOutcome.WrongPlace || o == TrialOutcome.Thrown || o == TrialOutcome.NotAll || o == TrialOutcome.Full;

        /// <param name="countable">Some process of the group can be counted in this game (its mod and patch are there).</param>
        /// <param name="onLoadOnly">Every process of the group works on a loaded vessel only (KSPIE's atmosphere processor): an
        /// unloaded tester makes nothing until its vessel loads.</param>
        public static TrialShown Shown(TrialGroup g, IReadOnlyCollection<TrialTester> fresh, bool partResearched,
                                       bool countable = true, bool onLoadOnly = false)
        {
            if (g?.Processes == null || g.Processes.Count == 0 || !countable)
                return TrialShown.SeedOnly;
            var any = fresh != null && fresh.Count > 0;
            if (any && fresh.Any(t => t.Outcome == TrialOutcome.Counted))
                return TrialShown.Going;
            if (any && fresh.Any(t => Stands(t.Outcome)))
                return TrialShown.Stands;
            if (any && onLoadOnly)
                return TrialShown.WaitsLoading;
            // a tester listed made the resource: its part is there, whatever the tech tree says
            return partResearched || any ? TrialShown.NoOutput : TrialShown.NoPart;
        }

        /// <summary>Kg a second of the group's trial: the rates of every tester counting now add up.</summary>
        public static double GroupRate(IEnumerable<TrialTester> fresh) =>
            (fresh ?? Enumerable.Empty<TrialTester>()).Where(t => t != null).Sum(t => t.KgPerSecond);

        /// <summary>Seconds of game time until the trial is passed at this rate; NaN — no rate.</summary>
        public static double EtaSeconds(double remainingKg, double kgPerSecond) =>
            kgPerSecond > 0 && remainingKg >= 0 && !double.IsInfinity(remainingKg) ? remainingKg / kgPerSecond : double.NaN;

        /// <summary>Seconds until the tester's tanks are full at its rate, when that comes before the trial is passed in
        /// <paramref name="etaSeconds"/> (the window warns); NaN — the tank holds out, or nothing is known.</summary>
        public static double TankFullFirst(TrialTester t, double etaSeconds)
        {
            if (t == null || !(t.KgPerSecond > 0) || double.IsNaN(t.RoomKg))
                return double.NaN;
            var fullIn = t.RoomKg / t.KgPerSecond;
            return double.IsNaN(etaSeconds) || fullIn < etaSeconds ? fullIn : double.NaN;
        }

        /// <summary>The unit a mass of about <paramref name="refKg"/> reads best in: kg from 0,1 kg, then g, mg, mcg; with its
        /// factor (units per kg).</summary>
        public static (double perKg, string unit) MassUnit(double refKg)
        {
            var a = Math.Abs(refKg);
            if (double.IsNaN(a) || a >= 0.1)
                return (1, "kg");
            if (a >= 1e-4)
                return (1e3, "g");
            if (a >= 1e-7)
                return (1e6, "mg");
            return (1e9, "mcg");
        }

        /// <summary>Decimals that show three significant digits of <paramref name="value"/> (0 to 6).</summary>
        public static int Decimals(double value)
        {
            var a = Math.Abs(value);
            if (!(a > 0) || double.IsInfinity(a))
                return 0;
            return Math.Max(0, Math.Min(6, 2 - (int)Math.Floor(Math.Log10(a))));
        }
    }
}
