using System;
using System.Collections.Generic;
using Homestead.UI.Core;

namespace Homestead.PartInfo.Core
{
    /// <summary>
    /// Круг «engmono» (todo/engmono-tz.md Э2в-em; rules_engmono.txt ВР9): what the engine's burn time passport means now, under
    /// the numbers Kerbalism's engine failures (KEF) write in the part's «Reliability» info. rated_operation_duration R is per
    /// flight (until the maintenance); KEF draws the failure moment once, at the first burn, as R ÷ chance × (0,4 + (1 − u^8))
    /// with u uniform (KEF.cs:453-467), so it never comes before 0,4 R ÷ chance («no risk») and always by 1,4 R ÷ chance
    /// («certain»); the share failing by R is 1 − (1,4 − chance)^(1/8). The wear of the maintenance counts from the bench life
    /// life_operation_duration. A group of lines under a bold title, the lines indented (ProcessRates.Indent; the rule
    /// «многострочный текст» of the homestead-ui skill), then the bench life after an empty line. Pure: compiled into
    /// Homestead.Tests too.
    /// </summary>
    public static class DurationHintText
    {
        /// <summary>KEF's earliest failure moment, a share of R ÷ chance (KEF.cs: num3 = 0,4).</summary>
        public const double SafeShare = 0.4;
        /// <summary>KEF's latest failure moment, a share of R ÷ chance (0,4 + 1).</summary>
        public const double CertainShare = 1.4;
        /// <summary>KEF's power of the uniform draw (KEF.cs: num2 = 8).</summary>
        public const double DrawPower = 8;

        /// <summary>The window without risk, s: 0,4 × <paramref name="rated"/> ÷ <paramref name="chance"/> (0 when chance ≤ 0 —
        /// no failure by time then, the caller shows no group).</summary>
        public static double Safe(double rated, double chance) => chance > 0 ? SafeShare * rated / chance : 0;

        /// <summary>The moment of a certain failure, s: 1,4 × <paramref name="rated"/> ÷ <paramref name="chance"/>.</summary>
        public static double Certain(double rated, double chance) => chance > 0 ? CertainShare * rated / chance : 0;

        /// <summary>The share of engines failing by the passport R: 1 − max(0; 1,4 − chance)^(1/8), between 0 and 1.</summary>
        public static double FailedByRated(double chance)
        {
            if (!(chance > 0)) return 0;
            double p = 1 - Math.Pow(Math.Max(0, CertainShare - chance), 1 / DrawPower);
            return Math.Max(0, Math.Min(1, p));
        }

        /// <summary>
        /// The hint for a passport <paramref name="rated"/> s and KEF's burn failure chance <paramref name="chance"/> (both above 0;
        /// else null — no failure by time, no group). <paramref name="ratedQuality"/> — the passport with «quality» (Kerbalism's
        /// EffectiveDuration; equal to rated or 0 — no line); <paramref name="life"/> — the bench life from the part's config (0 or
        /// less, or the same as the passport — no line); <paramref name="ratedIgnitions"/> — KEF's ignitions passport (1 — the line
        /// about engine clusters). <paramref name="comma"/> — a decimal comma (Russian). <paramref name="text"/> gives the line of
        /// a key with its arguments (Localizer.Format in the game).
        /// </summary>
        public static string Build(double rated, double chance, double ratedQuality, double life, int ratedIgnitions, bool comma,
                                   Func<string, object[], string> text)
        {
            if (!(rated > 0) || !(chance > 0) || double.IsInfinity(rated) || double.IsInfinity(chance) || text == null) return null;
            string T(string key, params object[] args) => text(key, args);
            string Sub(string key, params object[] args) => ProcessRates.Indent(ProcessRates.GroupIndent, T(key, args));
            string S(double seconds) => NumberFormat.Whole(seconds, comma);

            double safe = Safe(rated, chance), certain = Certain(rated, chance);
            var lines = new List<string> { T("Head"), Sub("Safe", S(safe)) };
            if (certain <= rated)
                lines.Add(Sub("Certain", S(rated)));   // chance from 1,4: by the passport every engine has failed
            else
            {
                if (safe < rated)
                    lines.Add(Sub("AtRated", S(rated), NumberFormat.Whole(100 * FailedByRated(chance), comma)));
                lines.Add(Sub("Certain", S(certain)));
            }
            // KEF's «left» in the part window counts down from R; the risk starts when it shows less than R − safe. With «quality»
            // (Д-em-4 В) its counter starts at R × QualityScale and the drawn moment is scaled the same (KEF.cs:453-466), so the
            // risk starts below Rq − 0,4 Rq ÷ chance: two lines, without and with «quality», each with its own numbers
            bool quality = ratedQuality > rated + 0.5;
            if (rated - safe >= 0.5)
                lines.Add(Sub(quality ? "LeftPlain" : "Left", S(rated), S(rated - safe)));
            double safeQuality = Safe(ratedQuality, chance);
            if (quality && ratedQuality - safeQuality >= 0.5)
                lines.Add(Sub("LeftQuality", S(ratedQuality), S(ratedQuality - safeQuality)));
            lines.Add(Sub("Idle"));
            if (quality)
                lines.Add(Sub("Quality", S(safeQuality)));
            if (ratedIgnitions == IgnitionHintText.OneBurn)
                lines.Add(Sub("Cluster"));

            string group = string.Join("\n", lines);
            if (life > 0 && Math.Abs(life - rated) >= 0.5)
                group += "\n\n" + T("Life", S(life));
            return group;
        }
    }
}
