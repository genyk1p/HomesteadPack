using System;
using System.Collections.Generic;

namespace Homestead.Trials.Core
{
    /// <summary>What a reactor of a license does in a step, as Homestead reads it (Т6): loaded — the reactor module's own fields;
    /// unloaded — what the fork's background step wrote into its snapshot.</summary>
    public struct ReactorReading
    {
        /// <summary>The reactor is on (loaded — its IsEnabled; unloaded — on, and the background model ran it this step).</summary>
        public bool Running;
        /// <summary>The fuel mode it runs on (cfg name, fuel_mode_variant).</summary>
        public string Mode;
        /// <summary>Its power this step, MW (thermal + charged particles: the station's power is the reactor's whole power).</summary>
        public double PowerMW;
        /// <summary>Electric MW given this step; NaN — not read (asked only of ИС-К8 licenses). Loaded — the KSPIE generators
        /// attached to this reactor; unloaded — the whole vessel's generators less the plasma upkeep (the fork's bgElectricMW:
        /// it keeps no figure per reactor), so another power plant on board counts there.</summary>
        public double ElectricMW;
        /// <summary>The place counts (ПИ6: not Kerbin's surface or air).</summary>
        public bool PlaceCounts;
        /// <summary>The part carries the license's experiment (an unloaded vessel saved before Т6 gets it when loaded once).</summary>
        public bool HasExperiment;
    }

    /// <summary>Why a license's time goes or stands on a vessel (the window's reason, ПИ21).</summary>
    public enum ReactorOutcome
    {
        /// <summary>ПИ12 holds: the time goes, the experiment runs.</summary>
        Going,
        /// <summary>Below the trial's power (ПИ12: 95 %; the load takes less, or the radiators hold it down).</summary>
        LowPower,
        /// <summary>ИС-К8: the generators give less than the trial's electric power.</summary>
        LowElectric,
        /// <summary>Kerbin's surface or air (ПИ6).</summary>
        WrongPlace,
        /// <summary>A fuel mode the license does not count (ПИ11).</summary>
        WrongMode,
        /// <summary>The reactor is off, or (unloaded) the background did not run it: out of fuel, overheated, on its catch-up.</summary>
        Off,
        /// <summary>The part has no experiment of the license (an unloaded vessel saved before it — load it once).</summary>
        NoExperiment,
        /// <summary>The player released this part from the trial (ПИ13): it does not take the license again until its reactor
        /// stops holding the power.</summary>
        Released,
        /// <summary>Another vessel tests this license (ПИ13).</summary>
        OtherTester,
    }

    /// <summary>ПИ11–ПИ15 (todo/trials-tz.md, Т6): does a reactor run its license's trial this step; the license's progress,
    /// science and pass.</summary>
    public static class ReactorCheck
    {
        /// <summary>Share of the trial home that passes it. Kerbalism stops a Running experiment once its subject's float total
        /// is full, while the share home is its own double sum: they may part by rounding, a hair under 1.</summary>
        public const double PassAt = 1 - 1e-6;

        /// <summary>The outcome for one reactor part of <paramref name="license"/>; <paramref name="otherTester"/> — the license
        /// has a testing vessel and it is not this part.</summary>
        public static ReactorOutcome Evaluate(TrialLicense license, ReactorReading r, bool otherTester)
        {
            if (license == null)
                throw new ArgumentNullException(nameof(license));
            if (otherTester)
                return ReactorOutcome.OtherTester;
            if (!r.HasExperiment)
                return ReactorOutcome.NoExperiment;
            if (!r.Running)
                return ReactorOutcome.Off;
            if (!license.HasMode(r.Mode))
                return ReactorOutcome.WrongMode;
            if (!r.PlaceCounts)
                return ReactorOutcome.WrongPlace;
            if (!(r.PowerMW >= license.CountMinMW))
                return ReactorOutcome.LowPower;
            if (license.MinimumThrottle && !(r.ElectricMW >= license.ElectricMinMW))
                return ReactorOutcome.LowElectric;
            return ReactorOutcome.Going;
        }

        /// <summary>Of several outcomes of a license's parts on one vessel, the one the window shows: going first, else the one
        /// nearest to going (a part on the right fuel short of power says more than a part that is off) — the enum's order.</summary>
        public static bool Better(ReactorOutcome a, ReactorOutcome b) => a < b;

        /// <summary>
        /// ПИ14, ПИ15: one reading of a license's progress — the shares home of its experiment's subjects (non-finite and
        /// negative ones ignored: a broken experiment size must not pass a license). The science to give now is for what came
        /// home since <paramref name="credited"/>, once that is at least <paramref name="step"/> of the trial (no queue line for
        /// every megabyte); at <see cref="PassAt"/> the license passes and the rest of its science is given at once.
        /// </summary>
        public static double Advance(double science, double credited, IEnumerable<double> shares, double step, out double progress,
                                     out double newCredited, out bool passed)
        {
            progress = 0;
            foreach (var s in shares ?? new double[0])
                if (s > 0 && !double.IsInfinity(s))
                    progress += s;
            passed = progress >= PassAt;
            newCredited = credited;
            var done = passed ? 1 : Math.Min(1, progress);
            if (done <= credited || (done - credited < step && !passed))
                return 0;
            newCredited = done;
            return (done - credited) * science;
        }
    }

    /// <summary>ПИ13: testers whose reactor part is in no vessel are dropped — when missing at two looks in a row (a scene being
    /// built lists no vessels for a moment).</summary>
    public sealed class LostTesters
    {
        readonly Dictionary<uint, int> missing = new Dictionary<uint, int>();

        /// <summary>The licenses whose tester to drop now; <paramref name="present"/> — every part persistentId of every vessel. A
        /// part testing two licenses (one reactor, two fuel modes) is counted once a look and drops both.</summary>
        public List<string> Look(IDictionary<string, ReactorTester> testers, ICollection<uint> present)
        {
            var drop = new List<string>();
            var seen = new HashSet<uint>();
            var gonePart = new HashSet<uint>();
            foreach (var kv in testers)
            {
                var part = kv.Value.Part;
                if (!seen.Add(part))
                    continue;
                if (present.Contains(part))
                {
                    missing.Remove(part);
                    continue;
                }
                missing.TryGetValue(part, out var times);
                if (++times < 2)
                {
                    missing[part] = times;
                    continue;
                }
                missing.Remove(part);
                gonePart.Add(part);
            }
            foreach (var kv in testers)
                if (gonePart.Contains(kv.Value.Part))
                    drop.Add(kv.Key);
            // a part no tester has any more (released, passed, remapped) forgets its count
            var gone = new List<uint>();
            foreach (var p in missing.Keys)
                if (!seen.Contains(p))
                    gone.Add(p);
            foreach (var p in gone)
                missing.Remove(p);
            return drop;
        }

        public void Clear() => missing.Clear();
    }
}
