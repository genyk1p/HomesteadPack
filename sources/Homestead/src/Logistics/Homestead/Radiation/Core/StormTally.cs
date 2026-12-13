using System;
using System.Collections.Generic;
using System.Globalization;

// Pure logic: the storms of a passenger sample (этап 8.4, И7; rules_radiation.txt РД10, правка Б11). No KSP or Unity types:
// compiled into Homestead.Tests too.
namespace Homestead.Radiation.Core
{
    /// <summary>
    /// The storms a passenger sample met on its way to B, and the storms it would meet on the mean of the solar cycle (РД10): the
    /// dose «in order» = Kerbalism's dose − the storm got + the storm expected, so a sample flown in a quiet phase of the Sun is not
    /// luckier than one flown in a stormy phase. Counted at Kerbalism's own step (Profile.Execute), loaded or not:
    /// <list type="bullet">
    /// <item>the storm got — T_s × the storm × dt, only on steps in a storm and outside every magnetosphere (Kerbalism gives no
    /// storm dose inside one); T_s — what the habitat lets through: AverageHabitatRadiation(1) × (1 − Shielding);</item>
    /// <item>the storm expected — the mean storm at this distance from the star × sunlight × dt on the steps outside every
    /// magnetosphere, × T_s* at the end: T_s averaged over the steps of real storms if there were any (a crew that turns the tanks
    /// to the Sun at a storm alarm, as Kerbalism teaches, is not punished), else over the steps outside magnetospheres.</item>
    /// </list>
    /// Both are per unit of the kerbal's own variance (Kerbalism's Rule.Variance): the correction of a passenger is × his own.
    /// Rates are rad/s, doses rad.
    /// </summary>
    public sealed class StormTally
    {
        /// <summary>Σ T_s × storm × dt on the steps in a storm outside magnetospheres, rad.</summary>
        public double Got;
        /// <summary>Σ mean storm × sunlight × dt on the steps outside magnetospheres, rad (before × T_s*).</summary>
        public double ExpectedRaw;
        /// <summary>Σ T_s × dt and Σ dt on the steps in a storm outside magnetospheres.</summary>
        public double StormTs, StormTime;
        /// <summary>Σ T_s × dt and Σ dt on every step outside magnetospheres.</summary>
        public double OpenTs, OpenTime;
        /// <summary>A step could not be counted (Kerbalism's data unreadable, no mean storm): the tally is not complete and is not
        /// applied at B — the dose is checked as Kerbalism has it. It counts no more.</summary>
        public bool Failed;

        /// <summary>One step of Kerbalism (dt s): in a storm, inside a magnetosphere, the storm now and the mean storm at this distance
        /// (rad/s), the sunlight (0…1), T_s.</summary>
        public void Step(double dt, bool storm, bool magnetosphere, double stormRate, double meanStormRate, double sunlight, double ts)
        {
            if (!(dt > 0) || double.IsInfinity(dt) || magnetosphere)
                return;
            ts = Clean(ts);
            OpenTs += ts * dt;
            OpenTime += dt;
            ExpectedRaw += Clean(meanStormRate) * Math.Max(0, Math.Min(1, Clean(sunlight))) * dt;
            if (storm)
            {
                Got += ts * Clean(stormRate) * dt;
                StormTs += ts * dt;
                StormTime += dt;
            }
        }

        static double Clean(double v) => double.IsNaN(v) || double.IsInfinity(v) || v < 0 ? 0 : v;

        /// <summary>T_s*: the habitat's pass of the real storms, or of the whole open way without storms.</summary>
        public double TsStar => StormTime > 0 ? StormTs / StormTime : OpenTime > 0 ? OpenTs / OpenTime : 0;

        /// <summary>The storm expected on the mean of the cycle, rad (per unit of variance).</summary>
        public double Expected => ExpectedRaw * TsStar;

        /// <summary>A passenger's dose «in order»: his dose − variance × got + variance × expected (not below 0).</summary>
        public double Corrected(double dose, double variance) => Math.Max(0, dose - variance * Got + variance * Expected);

        public bool Empty => OpenTime <= 0;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The keys of the save: storm_actual, storm_expected (raw), storm_ts_sum, storm_time, open_ts_sum, open_time.</summary>
        public void Save(Action<string, string> set)
        {
            set("storm_actual", Got.ToString("R", Inv));
            set("storm_expected", ExpectedRaw.ToString("R", Inv));
            set("storm_ts_sum", StormTs.ToString("R", Inv));
            set("storm_time", StormTime.ToString("R", Inv));
            set("open_ts_sum", OpenTs.ToString("R", Inv));
            set("open_time", OpenTime.ToString("R", Inv));
            if (Failed)
                set("storm_failed", "True");
        }

        /// <summary>Reads the keys; a missing or bad one is listed in <paramref name="bad"/> and read as 0.</summary>
        public static StormTally Load(Func<string, string> get, List<string> bad)
        {
            var t = new StormTally();
            t.Got = Number(get, "storm_actual", bad);
            t.ExpectedRaw = Number(get, "storm_expected", bad);
            t.StormTs = Number(get, "storm_ts_sum", bad);
            t.StormTime = Number(get, "storm_time", bad);
            t.OpenTs = Number(get, "open_ts_sum", bad);
            t.OpenTime = Number(get, "open_time", bad);
            t.Failed = get("storm_failed") == "True";
            return t;
        }

        static double Number(Func<string, string> get, string key, List<string> bad)
        {
            string s = get(key);
            if (s != null && double.TryParse(s, NumberStyles.Float, Inv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v) && v >= 0)
                return v;
            bad.Add(key + " " + (s ?? "(none)"));
            return 0;
        }

        public override string ToString() =>
            string.Format(Inv, "storms got {0:F3} rad, expected {1:F3} rad (T_s* {2:F3}; in storms {3:F0} s, open {4:F0} s){5}",
                Got, Expected, TsStar, StormTime, OpenTime, Failed ? " — FAILED, not applied" : "");
    }
}
