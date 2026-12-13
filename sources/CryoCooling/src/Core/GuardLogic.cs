using System;

namespace CryoCooling.Core
{
    /// <summary>What the guard does to the vessel's cryo tanks this step.</summary>
    public enum GuardAction
    {
        None,
        /// <summary>Switch every cooling tank off and mark it "off by EC shortage".</summary>
        Disable,
        /// <summary>Switch every tank marked "off by EC shortage" back on.</summary>
        Enable,
    }

    /// <summary>The vessel's electricity at the start of one Kerbalism step, as the guard sees it.</summary>
    public struct VesselEnergy
    {
        /// <summary>ElectricCharge stored now (Kerbalism's amount at the start of the step).</summary>
        public double Amount;
        /// <summary>Flow-enabled ElectricCharge capacity of the vessel.</summary>
        public double Capacity;
        /// <summary>Seconds this step covers (fixed delta × warp when loaded, the accumulated time in the background).</summary>
        public double Elapsed;
        /// <summary>EC/s the tanks that are cooling now will take (0 when none is cooling).</summary>
        public double CoolingRate;
        /// <summary>EC/s the tanks marked "off by EC shortage" would take if switched back on.</summary>
        public double RestoreRate;
        /// <summary>Net battery rate over the last measured interval, EC/s; NaN when not known yet.</summary>
        public double MeasuredRate;
        /// <summary>EC/s of cooling that was on during that interval (to get the rest of the vessel's net rate).</summary>
        public double CoolingRateWhileMeasured;
        /// <summary>
        /// The interval ended with a full battery: Kerbalism threw the excess away, so <see cref="MeasuredRate"/> is
        /// only a lower bound of what the vessel makes.
        /// </summary>
        public bool MeasuredClippedFull;
        /// <summary>
        /// Net EC/s of the rest of the vessel (everything but cryo cooling) from the last interval that ended neither
        /// full nor empty; NaN when there was none since the trend was reset.
        /// </summary>
        public double KnownRest;
    }

    /// <summary>
    /// Player's rule for cryo tank cooling when electricity is short (todo/cooling-unification.md, decision 3):
    /// cooling switches itself off when the whole vessel's charge is at or below <see cref="OffFraction"/> (25 %),
    /// and back on when the charge is at or above <see cref="OnFraction"/> (60 %) and the battery is charging.
    /// Only tanks the guard (or Kerbalism, for lack of EC) switched off come back; a tank the player switched off
    /// stays off. Without the reserve, cooling would run the battery flat and Kerbalism would then cut the probe
    /// core, antennas and life support (a relay drops out of the network).
    /// A step can be long (one physics frame × warp when loaded, hours in Kerbalism's background), and Kerbalism
    /// bills cooling for the whole step, so both directions also look at the end of the step, using the net EC/s of
    /// the rest of the vessel (everything but cryo cooling):
    /// - cooling is switched off when the step would end below the reserve;
    /// - cooling comes back only if the step, with it on, still ends at or above the reserve — otherwise a step
    ///   longer than the battery can carry would empty it and cooling would flip on and off every step.
    /// The rest of the vessel's rate comes from the last measurement. A full battery hides what the vessel makes
    /// (Kerbalism throws the excess away): the measurement is then only a lower bound, and the last unclipped one
    /// (<see cref="VesselEnergy.KnownRest"/>, learnt whenever the battery moves between empty and full) is used if
    /// higher. With nothing known (a vessel just loaded or unloaded):
    /// - battery full: cooling is not switched off by forecast, and switched-off cooling may come back — a full
    ///   battery is the usual state of a vessel that keeps up, and the next step measures whether it does. If it
    ///   does not, that one step can run the battery down (once: then the rate is known);
    /// - battery not full: the rest is taken as 0 — one step early when the rest of the vessel charges, one step
    ///   late when it drains.
    /// No KSP or Unity reference: tested by CryoCooling.Tests.
    /// </summary>
    public static class GuardLogic
    {
        public const double OffFraction = 0.25;
        public const double OnFraction = 0.60;

        /// <summary>At or above this the battery counts as full: Kerbalism throws the excess away and the rate reads 0.</summary>
        public const double FullFraction = 0.999;

        public static GuardAction Decide(VesselEnergy e, bool anyCooling, bool anyOffByShortage,
            double offFraction = OffFraction, double onFraction = OnFraction)
        {
            if (!IsFinite(e.Amount) || !IsFinite(e.Capacity) || e.Capacity <= 0)
                return GuardAction.None; // no battery: only Kerbalism's own cut-off (EC below one second of cooling) applies
            double fraction = Math.Max(0, e.Amount) / e.Capacity;
            double reserve = offFraction * e.Capacity;
            bool longStep = IsFinite(e.Elapsed) && e.Elapsed > 0;
            double cooling = anyCooling && IsFinite(e.CoolingRate) ? Math.Max(0, e.CoolingRate) : 0;

            bool full = fraction >= FullFraction;

            if (anyCooling)
            {
                if (fraction <= offFraction)
                    return GuardAction.Disable;
                if (longStep && cooling > 0 && Rest(e, full, out double rest) && e.Amount + (rest - cooling) * e.Elapsed < reserve)
                    return GuardAction.Disable;
            }

            // Also while other tanks are cooling (the player switched one back on by hand): the rest still come back.
            if (!anyOffByShortage || fraction < onFraction || !IsCharging(e, fraction))
                return GuardAction.None;
            if (longStep && Rest(e, full, out double restNow))
            {
                double restore = IsFinite(e.RestoreRate) ? Math.Max(0, e.RestoreRate) : 0;
                if (e.Amount + (restNow - cooling - restore) * e.Elapsed < reserve)
                    return GuardAction.None;
            }
            return GuardAction.Enable;
        }

        public static bool IsCharging(VesselEnergy e, double fraction)
        {
            if (fraction >= FullFraction)
                return true;
            return IsFinite(e.MeasuredRate) && e.MeasuredRate > 0;
        }

        /// <summary>
        /// Net EC/s of the rest of the vessel for the end-of-step forecast (rules in the class summary).
        /// False: no forecast — nothing is known and the battery is full.
        /// </summary>
        private static bool Rest(VesselEnergy e, bool full, out double rest)
        {
            bool known = IsFinite(e.KnownRest);
            if (IsFinite(e.MeasuredRate))
            {
                rest = e.MeasuredRate + Math.Max(0, e.CoolingRateWhileMeasured);
                if (!e.MeasuredClippedFull)
                    return true; // exact
                if (known)
                {
                    rest = Math.Max(rest, e.KnownRest);
                    return true;
                }
                // a lower bound only: at a full battery it shows no shortfall, below full it is all there is
                return !full;
            }
            if (known)
            {
                rest = e.KnownRest;
                return true;
            }
            rest = 0;
            return !full;
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }

    /// <summary>
    /// Net battery rate of one vessel. Kerbalism hands each step the amount at its start and applies the step's
    /// changes after the modules ran, so the amount at the start of step k minus the one at the start of step k−1 is
    /// what step k−1 did over its own elapsed time. Steps are pooled until they cover at least <c>minInterval</c>
    /// seconds of game time (a single loaded physics frame is too short to tell charging from noise; one background
    /// step is long enough). Per step: <see cref="Advance"/> with the amount, decide, then <see cref="AddStep"/> with
    /// the step's elapsed time and the cooling left on after the decision. Reset when the vessel is loaded or
    /// unloaded, or when its part count changes: a measurement across that compares two different batteries.
    /// </summary>
    public sealed class BatteryTrend
    {
        private bool _has;
        private double _amountAtStart;
        private double _elapsed;
        private double _coolingSum;

        /// <summary>EC/s over the last finished interval; NaN until one interval is measured.</summary>
        public double Rate { get; private set; } = double.NaN;

        /// <summary>Average EC/s of cooling that was on during that interval.</summary>
        public double CoolingRateWhileMeasured { get; private set; }

        /// <summary>The last finished interval ended with a full battery (<see cref="Rate"/> is a lower bound).</summary>
        public bool ClippedFull { get; private set; }

        /// <summary>
        /// Net EC/s of the rest of the vessel (Rate + the cooling that was on) from the last interval that started
        /// and ended neither empty nor full — where no excess was thrown away and no consumer went short. NaN if none.
        /// </summary>
        public double KnownRest { get; private set; } = double.NaN;

        /// <summary>Takes the amount at the start of a step; finishes the interval if it is long enough.</summary>
        public void Advance(double amount, double capacity, double minInterval)
        {
            if (double.IsNaN(amount) || double.IsInfinity(amount))
            {
                Reset();
                return;
            }
            if (!_has)
            {
                Start(amount);
                return;
            }
            if (_elapsed > 0 && _elapsed >= minInterval)
            {
                Rate = (amount - _amountAtStart) / _elapsed;
                CoolingRateWhileMeasured = _coolingSum / _elapsed;
                bool knownCapacity = capacity > 0 && !double.IsInfinity(capacity);
                ClippedFull = knownCapacity && amount >= GuardLogic.FullFraction * capacity;
                // started empty: consumers went short, the rate says nothing; ended empty: an upper bound, still useful
                bool startedEmpty = _amountAtStart <= 1e-9 * Math.Max(1, capacity);
                if (knownCapacity && !ClippedFull && !startedEmpty)
                    KnownRest = Rate + CoolingRateWhileMeasured;
                Start(amount);
            }
        }

        /// <summary>The step that starts now lasts <paramref name="elapsed"/> s with <paramref name="coolingRate"/> EC/s of cooling on.</summary>
        public void AddStep(double elapsed, double coolingRate)
        {
            if (!_has || double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed <= 0)
                return;
            _elapsed += elapsed;
            if (!double.IsNaN(coolingRate) && !double.IsInfinity(coolingRate) && coolingRate > 0)
                _coolingSum += coolingRate * elapsed;
        }

        public void Reset()
        {
            _has = false;
            Rate = double.NaN;
            CoolingRateWhileMeasured = 0;
            ClippedFull = false;
            KnownRest = double.NaN;
        }

        private void Start(double amount)
        {
            _has = true;
            _amountAtStart = amount;
            _elapsed = 0;
            _coolingSum = 0;
        }
    }
}
