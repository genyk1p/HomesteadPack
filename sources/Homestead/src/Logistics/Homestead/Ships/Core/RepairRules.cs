using System;

namespace Homestead.Ships.Core
{
    /// <summary>
    /// Repair in flight (todo/eng-tz.md Э6б; rules ДВ1, ДП16, ДП20): the numbers of Kerbalism's failure nodes, pure. Kerbalism
    /// (Reliability) and its engine failures (KEF, EngineFailures) let any repair reset the node as new; here a repair only
    /// takes the breakdown off: the wear stays, a node whose resource is used up is for maintenance only (Э9), and the
    /// next failure is drawn again from what is left (a conditional redraw). The constants are the mods' own: KEF draws a
    /// wear failure at R′ × (0,4 + (1 − V⁸)) of running (KEF.cs:453-467), so it is certain at 1,4 R′; an ignition past the
    /// rated count fails for sure when Q ÷ chance ÷ over &lt; 0,3 (KEF.cs:246-257); Kerbalism draws the next failure at
    /// last + mtbf × (0,5 + Q × (1 − V³)) (Reliability, Kerbalism.decompiled.cs:38383-38385).
    /// </summary>
    public static class RepairRules
    {
        /// <summary>KEF's wear window: a failure is drawn between WearFloor and WearFloor + 1 of R′.</summary>
        public const double WearFloor = 0.4, WearCeiling = 1.4;
        const int WearPower = 8;
        /// <summary>KEF: an ignition past the rated count fails when Q × V ÷ chance ÷ over &lt; this.</summary>
        public const double IgnitionMargin = 0.3;
        const double MtbfFloor = 0.5;
        const int MtbfPower = 3;

        /// <summary>
        /// Who repairs (ДП20 r3): the node's «repair» field in Kerbalism's CrewSpecs syntax. «true» (in the mod — any kerbal,
        /// a tourist too) reads as <paramref name="trueMeans"/> of any level (balance.toml ship_service.repair.true_means =
        /// «Engineer»); empty or «false» — not repaired at all (null).
        /// </summary>
        public static string CrewSpec(string repair, string trueMeans)
        {
            string r = (repair ?? "").Trim();
            if (r.Length == 0 || string.Equals(r, "false", StringComparison.OrdinalIgnoreCase)) return null;
            if (string.Equals(r, "true", StringComparison.OrdinalIgnoreCase)) return trueMeans;
            return r;
        }

        /// <summary>KEF's R′: the rated running time with «quality» (Reliability.EffectiveDuration) ÷ the difficulty's
        /// engineOperationFailureChance.</summary>
        public static double KefWearScale(double effectiveDuration, double operationFailureChance) =>
            operationFailureChance > 0 ? effectiveDuration / operationFailureChance : double.PositiveInfinity;

        /// <summary>KEF, running time (only where rated_operation_duration &gt; 0): the node has run to the end of the window, a
        /// new failure is certain — maintenance only (ДП16 r4).</summary>
        public static bool KefDurationSpent(double operationDuration, double wearScale) =>
            !double.IsInfinity(wearScale) && operationDuration >= WearCeiling * wearScale;

        /// <summary>
        /// KEF, ignitions (only where rated_ignitions &gt; 0): the next ignition fails for sure — ignitions + 1 − effective ≥
        /// Q ÷ (0,3 × chance), Q = QualityScale with «quality», else 1. With chance 0,75 and no quality: rated + 3 still
        /// repairs, rated + 4 does not.
        /// </summary>
        public static bool KefIgnitionsSpent(int ignitions, int effectiveIgnitions, double q, double ignitionFailureChance)
        {
            if (ignitionFailureChance <= 0) return false;
            return ignitions + 1 - effectiveIgnitions >= q / (IgnitionMargin * ignitionFailureChance);
        }

        /// <summary>Kerbalism, time (only where mtbf &gt; 0): x = ((now − last) ÷ mtbf − 0,5) ÷ Q; x ≥ 1 — the latest failure
        /// the draw allows is past (checked before any power: a negative base would make NaN and a node that never fails).</summary>
        public static double MtbfAge(double now, double last, double mtbf, double q) =>
            mtbf > 0 && q > 0 ? ((now - last) / mtbf - MtbfFloor) / q : double.NegativeInfinity;

        public static bool MtbfSpent(double now, double last, double mtbf, double q) => MtbfAge(now, last, mtbf, q) >= 1;

        /// <summary>
        /// KEF, the next wear failure after a repair (ДП16): if the failure was by wear (0 &lt; failDuration ≤ operationDuration)
        /// a new running time of failure is drawn from what is left — y = min(1, 1,4 − run ÷ R′), U = V × y^(1/8), fail =
        /// R′ × (1,4 − U⁸), never before the time already run; a failure at ignition keeps failDuration.
        /// <paramref name="v"/> — a random number 0…1.
        /// </summary>
        public static double KefNextWear(double failDuration, double operationDuration, double wearScale, double v)
        {
            if (!(failDuration > 0) || failDuration > operationDuration || double.IsInfinity(wearScale)) return failDuration;
            double y = Math.Min(1, WearCeiling - operationDuration / wearScale);
            if (y <= 0) return failDuration;   // spent: not repaired (KefDurationSpent)
            double u = Clamp01(v) * Math.Pow(y, 1.0 / WearPower);
            return wearScale * (WearCeiling - Math.Pow(u, WearPower));
        }

        /// <summary>
        /// Kerbalism, the next failure after a repair (ДП16): x ≤ 0 — U = V, else U = V × (1 − x)^(1/3); next = last + mtbf ×
        /// (0,5 + Q × (1 − U³)) — never before now. The radiation wear of the node is forgotten (a simplification, ДП16).
        /// </summary>
        public static double MtbfNext(double now, double last, double mtbf, double q, double v)
        {
            double x = MtbfAge(now, last, mtbf, q);
            double u = Clamp01(v) * (x <= 0 ? 1 : Math.Pow(Math.Max(0, 1 - x), 1.0 / MtbfPower));
            return last + mtbf * (MtbfFloor + q * (1 - Math.Pow(u, MtbfPower)));
        }

        /// <summary>Repair kits a repair takes (the stock rule, settings.cfg PART_REPAIR_MASS_PER_KIT and _MAX_KIT_AMOUNT):
        /// one per massPerKit of the part, at least 1, at most maxKits.</summary>
        public static int KitsNeeded(double partMass, double massPerKit, int maxKits)
        {
            int n = massPerKit > 0 ? (int)(partMass / massPerKit) : 1;
            return Math.Max(1, Math.Min(Math.Max(1, maxKits), n));
        }

        static double Clamp01(double v) => double.IsNaN(v) ? 0 : Math.Max(0, Math.Min(1, v));

        /// <summary>ДВ10 A (Э9б): wear of a KSPIE ignitor (FNSimpleEngineIgnatorFX) — the share of its ignitions used:
        /// 1 − remaining ÷ initial; an engine without ignitors (initial ≤ 0) has none.</summary>
        public static double IgnitorWear(double remaining, double initial) =>
            initial > 0 ? Math.Max(0, Math.Min(1, 1 - Math.Max(0, remaining) / initial)) : 0;

        /// <summary>ДВ10 A (Э9б): wear of a KSPIE telescope — the share of its performance lost since its last maintenance:
        /// 1 − exp(−elapsed × timescale) (InterstellarTelescope: perform_factor = exp(−(now − lastMaintained) × timescale)).
        /// Never maintained yet (lastMaintained 0, the telescope sets it when it starts) — none.</summary>
        public static double TelescopeWear(double now, double lastMaintained, double timescale) =>
            lastMaintained > 0 && timescale > 0 ? 1 - Math.Exp(-Math.Max(0, now - lastMaintained) * timescale) : 0;

        /// <summary>
        /// Круг «ign» (ДВ11, ИП5; todo/eng-tz.md Э9б ign): rated_ignitions of KEF is the passport of ONE flight now, the wear of
        /// the maintenance counts from the bench life — the field «life_ignitions» the generator writes beside it into the part's
        /// EngineFailures (zzz_EngineReliability; KEF does not read it). No field, empty, not a number — <paramref name="rated"/>
        /// (a part outside the patch, an older patch: the wear as before); 0 or less — 0 (no wear by ignitions).
        /// </summary>
        public static int IgnitionLife(string lifeText, int rated)
        {
            if (string.IsNullOrWhiteSpace(lifeText)
                || !double.TryParse(lifeText.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
                || double.IsNaN(v) || double.IsInfinity(v))
                return rated;
            return v <= 0 ? 0 : (int)Math.Min(int.MaxValue, Math.Round(v));
        }

        /// <summary>Wear by ignitions (ИП5): ignitions ÷ the effective bench life (with «quality», Kerbalism's
        /// EffectiveIgnitions of <see cref="IgnitionLife"/>), not above 1; 0 when the life is 0 or less.</summary>
        public static double IgnitionWear(int ignitions, int effectiveLife) =>
            effectiveLife <= 0 ? 0 : Math.Min(1, Math.Max(0, ignitions) / (double)effectiveLife);

        /// <summary>
        /// Круг «engmono» (ЕМ1, ВР6; todo/engmono-tz.md Э9б-em): rated_operation_duration of KEF is the burn time of ONE flight now,
        /// the wear of the maintenance counts from the bench life — the field «life_operation_duration» (s) the generator writes
        /// beside it into the part's EngineFailures (zzz_EngineReliability; KEF does not read it). No field, empty, not a number,
        /// NaN or infinity — <paramref name="rated"/> (a part outside the patch, an older patch: the wear as before); 0 or less —
        /// 0 (no wear by burn time).
        /// </summary>
        public static double DurationLife(string lifeText, double rated)
        {
            if (string.IsNullOrWhiteSpace(lifeText)
                || !double.TryParse(lifeText.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
                || double.IsNaN(v) || double.IsInfinity(v))
                return rated;
            return v <= 0 ? 0 : v;
        }

        /// <summary>Wear by burn time (ВР6): the burn time run ÷ the effective bench life (with «quality», Kerbalism's
        /// EffectiveDuration of <see cref="DurationLife"/>), not above 1, a negative run counts as 0; 0 when the life is 0 or
        /// less (no wear by time, as <see cref="IgnitionWear"/>).</summary>
        public static double DurationWear(double run, double effectiveLife) =>
            effectiveLife <= 0 || double.IsNaN(effectiveLife) ? 0 : Math.Min(1, Math.Max(0, run) / effectiveLife);
    }
}
