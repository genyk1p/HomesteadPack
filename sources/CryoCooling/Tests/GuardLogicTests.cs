using CryoCooling.Core;
using NUnit.Framework;

namespace CryoCooling.Tests
{
    public class GuardLogicTests
    {
        private static VesselEnergy Energy(double amount, double capacity = 1000, double elapsed = 0.02, double coolingRate = 1,
            double measured = double.NaN, double coolingWhile = 0, double restore = 0, bool clippedFull = false,
            double knownRest = double.NaN) =>
            new VesselEnergy
            {
                Amount = amount, Capacity = capacity, Elapsed = elapsed, CoolingRate = coolingRate, RestoreRate = restore,
                MeasuredRate = measured, CoolingRateWhileMeasured = coolingWhile, MeasuredClippedFull = clippedFull,
                KnownRest = knownRest,
            };

        /// <summary>
        /// A vessel whose rest makes <paramref name="rest"/> EC/s net, with <paramref name="cooling"/> EC/s of cryo
        /// cooling it wants on, run through BatteryTrend + Decide the way VesselGuard does, for steps of
        /// <paramref name="step"/> s. The battery is clamped to 0..capacity as Kerbalism does.
        /// </summary>
        private static (double min, int offs, int ons, bool onAtEnd, double minAfterFirst) Simulate(
            double step, double rest, double cooling, double start = 900, double capacity = 1000, int steps = 400,
            bool startOn = true)
        {
            double amount = start, min = double.MaxValue, minAfterFirst = double.MaxValue;
            bool on = startOn, offByShortage = !startOn;
            var trend = new BatteryTrend();
            int offs = 0, ons = 0;
            for (int i = 0; i < steps; i++)
            {
                trend.Advance(amount, capacity, step >= 1 ? 0 : 1);
                var e = new VesselEnergy
                {
                    Amount = amount, Capacity = capacity, Elapsed = step, CoolingRate = on ? cooling : 0,
                    RestoreRate = offByShortage ? cooling : 0, MeasuredRate = trend.Rate,
                    CoolingRateWhileMeasured = trend.CoolingRateWhileMeasured, MeasuredClippedFull = trend.ClippedFull,
                    KnownRest = trend.KnownRest,
                };
                GuardAction a = GuardLogic.Decide(e, on, offByShortage);
                if (a == GuardAction.Disable) { on = false; offByShortage = true; offs++; }
                if (a == GuardAction.Enable) { on = true; offByShortage = false; ons++; }
                trend.AddStep(step, on ? cooling : 0);
                amount = System.Math.Min(capacity, System.Math.Max(0, amount + (rest - (on ? cooling : 0)) * step));
                min = System.Math.Min(min, amount);
                if (i > 0)
                    minAfterFirst = System.Math.Min(minAfterFirst, amount);
            }
            return (min, offs, ons, on, minAfterFirst);
        }

        [Test]
        public void NoBatteryDoesNothing()
        {
            Assert.AreEqual(GuardAction.None, GuardLogic.Decide(Energy(0, capacity: 0), true, true));
            Assert.AreEqual(GuardAction.None, GuardLogic.Decide(Energy(double.NaN), true, true));
        }

        [TestCase(1000, GuardAction.None)]
        [TestCase(300, GuardAction.None)]
        [TestCase(250, GuardAction.Disable)]
        [TestCase(100, GuardAction.Disable)]
        [TestCase(0, GuardAction.Disable)]
        public void CoolingSwitchesOffAtTheReserve(double amount, GuardAction expected)
        {
            // elapsed 0: the threshold itself, not the end-of-step forecast
            Assert.AreEqual(expected, GuardLogic.Decide(Energy(amount, elapsed: 0), true, false));
        }

        [Test]
        public void SmallCoolingIsSwitchedOffWhenTheRestOfTheVesselDrains()
        {
            // relay at night: core + antenna 0.1 EC/s, cooling 0.1 EC/s, one hour: 700 − 0.2 × 3600 < 250
            Assert.AreEqual(GuardAction.Disable, GuardLogic.Decide(
                Energy(700, elapsed: 3600, coolingRate: 0.1, measured: -0.2, coolingWhile: 0.1), true, false));
        }

        [Test]
        public void FullBatteryWithNothingKnownIsNotSwitchedOffByForecast()
        {
            // a vessel just unloaded with a full battery: no "low EC" at 100 %; the next step measures it
            Assert.AreEqual(GuardAction.None, GuardLogic.Decide(Energy(1000, elapsed: 3600, coolingRate: 2), true, false));
        }

        [Test]
        public void ComingBackWaitsWhenTheStepWouldEmptyTheBattery()
        {
            // full, rest of the vessel known to make 1 EC/s, cooling to restore 2 EC/s, one hour: 1000 − 3600 < 250
            Assert.AreEqual(GuardAction.None, GuardLogic.Decide(
                Energy(1000, elapsed: 3600, coolingRate: 0, measured: 0.03, restore: 2, clippedFull: true, knownRest: 1), false, true));
            // the same with 3 EC/s known: it pays for cooling
            Assert.AreEqual(GuardAction.Enable, GuardLogic.Decide(
                Energy(1000, elapsed: 3600, coolingRate: 0, measured: 0.03, restore: 2, clippedFull: true, knownRest: 3), false, true));
            // below full the measurement is exact: +0.5 cannot carry 2 EC/s for an hour from 800
            Assert.AreEqual(GuardAction.None, GuardLogic.Decide(
                Energy(800, elapsed: 3600, coolingRate: 0, measured: 0.5, restore: 2), false, true));
            // the same over one physics frame comes back (the 25/60 % hysteresis does the rest)
            Assert.AreEqual(GuardAction.Enable, GuardLogic.Decide(
                Energy(800, elapsed: 0.02, coolingRate: 0, measured: 0.5, restore: 2), false, true));
        }

        [Test]
        public void FullBatteryWithNothingKnownLetsCoolingComeBackToMeasure()
        {
            Assert.AreEqual(GuardAction.Enable, GuardLogic.Decide(
                Energy(1000, elapsed: 3600, coolingRate: 0, measured: 0, restore: 2, clippedFull: true), false, true));
        }

        [TestCase(1)]
        [TestCase(600)]
        [TestCase(3600)]
        [TestCase(20000)]
        public void WeakVesselEmptiesItsBatteryAtMostOnce(double step)
        {
            // the rest of the vessel makes 1 EC/s, cooling costs 2: it cannot keep cooling on
            double amount = 900, rest = 1, cooling = 2, capacity = 1000;
            bool on = true, off = false;
            var trend = new BatteryTrend();
            int empties = 0;
            double minLater = double.MaxValue;
            for (int i = 0; i < 300; i++)
            {
                trend.Advance(amount, capacity, step >= 1 ? 0 : 1);
                var e = new VesselEnergy
                {
                    Amount = amount, Capacity = capacity, Elapsed = step, CoolingRate = on ? cooling : 0,
                    RestoreRate = off ? cooling : 0, MeasuredRate = trend.Rate,
                    CoolingRateWhileMeasured = trend.CoolingRateWhileMeasured, MeasuredClippedFull = trend.ClippedFull,
                    KnownRest = trend.KnownRest,
                };
                GuardAction a = GuardLogic.Decide(e, on, off);
                if (a == GuardAction.Disable) { on = false; off = true; }
                if (a == GuardAction.Enable) { on = true; off = false; }
                trend.AddStep(step, on ? cooling : 0);
                amount = System.Math.Min(capacity, System.Math.Max(0, amount + (rest - (on ? cooling : 0)) * step));
                if (amount <= 0) empties++;
                if (i >= 5) minLater = System.Math.Min(minLater, amount);
            }
            Assert.LessOrEqual(empties, 1, "battery emptied more than once (cooling flipping on long steps)");
            Assert.GreaterOrEqual(minLater, 240, "after the first steps the battery must stay above the reserve");
        }

        [TestCase(1)]
        [TestCase(600)]
        [TestCase(3600)]
        public void VesselThatPaysForCoolingKeepsItOn(double step)
        {
            var r = Simulate(step, rest: 3, cooling: 2);
            Assert.IsTrue(r.onAtEnd);
            Assert.LessOrEqual(r.offs, 1, "at most one early switch-off while nothing is measured");
            Assert.LessOrEqual(r.ons, 1);
        }

        [TestCase(600)]
        [TestCase(3600)]
        public void FullVesselJustUnloadedKeepsCoolingWithoutAFalseAlarm(double step)
        {
            var r = Simulate(step, rest: 3, cooling: 2, start: 1000);
            Assert.AreEqual(0, r.offs);
            Assert.IsTrue(r.onAtEnd);
        }

        [Test]
        public void SwitchedOffCoolingComesBackOnLongStepsWhenTheVesselCanPay()
        {
            var r = Simulate(3600, rest: 3, cooling: 2, start: 300, startOn: false);
            Assert.IsTrue(r.onAtEnd);
            Assert.AreEqual(0, r.offs);
        }

        [Test]
        public void LongStepThatWouldEndBelowTheReserveSwitchesOff()
        {
            // 40 % now, 1 EC/s of cooling for an hour, nothing measured yet: would end at −3200 → off now
            Assert.AreEqual(GuardAction.Disable, GuardLogic.Decide(Energy(400, elapsed: 3600), true, false));
        }

        [Test]
        public void LongStepIsKeptWhenTheRestOfTheVesselPaysForCooling()
        {
            // measured +0.1 EC/s with 1 EC/s of cooling on: the rest makes 1.1, the step ends at 400 + 0.1 × 3600
            Assert.AreEqual(GuardAction.None, GuardLogic.Decide(Energy(400, elapsed: 3600, measured: 0.1, coolingWhile: 1), true, false));
        }

        [Test]
        public void LongStepIsKeptWhenTheMeasurementWasWithoutCooling()
        {
            // measured +2 EC/s with cooling off; 1 EC/s of cooling now → net +1
            Assert.AreEqual(GuardAction.None, GuardLogic.Decide(Energy(400, elapsed: 3600, measured: 2, coolingWhile: 0), true, false));
        }

        [Test]
        public void LongStepWithTheRestDrainingSwitchesOff()
        {
            // the rest of the vessel takes 0.2 EC/s on its own: 400 − 1.2 × 3600 < 250
            Assert.AreEqual(GuardAction.Disable, GuardLogic.Decide(Energy(400, elapsed: 3600, measured: -1.2, coolingWhile: 1), true, false));
        }

        [TestCase(600, 0.5, GuardAction.Enable)]
        [TestCase(800, 0.5, GuardAction.Enable)]
        [TestCase(590, 0.5, GuardAction.None)]   // below 60 %
        [TestCase(800, -0.5, GuardAction.None)]  // discharging
        [TestCase(800, 0, GuardAction.None)]     // not charging
        [TestCase(800, double.NaN, GuardAction.None)] // not measured yet
        [TestCase(1000, 0, GuardAction.Enable)]  // full: the excess is thrown away, the rate reads 0
        public void OffByShortageComesBackAtSixtyPercentWhileCharging(double amount, double measured, GuardAction expected)
        {
            Assert.AreEqual(expected, GuardLogic.Decide(Energy(amount, coolingRate: 0, measured: measured), false, true));
        }

        [Test]
        public void SwitchedOffByThePlayerStaysOff()
        {
            Assert.AreEqual(GuardAction.None, GuardLogic.Decide(Energy(1000, coolingRate: 0, measured: 5), false, false));
        }

        [Test]
        public void OffByShortageComesBackWhileAnotherTankCools()
        {
            // the player switched one tank on by hand; the others the guard switched off must still come back
            Assert.AreEqual(GuardAction.Enable, GuardLogic.Decide(Energy(900, measured: 1, coolingWhile: 1), true, true));
        }

        [Test]
        public void SwitchingOffWinsOverComingBack()
        {
            Assert.AreEqual(GuardAction.Disable, GuardLogic.Decide(Energy(200, measured: 1, coolingWhile: 1), true, true));
        }

        [Test]
        public void ThresholdsComeFromTheCaller()
        {
            Assert.AreEqual(GuardAction.Disable, GuardLogic.Decide(Energy(300), true, false, offFraction: 0.3, onFraction: 0.7));
            Assert.AreEqual(GuardAction.None, GuardLogic.Decide(Energy(650, coolingRate: 0, measured: 1), false, true, 0.3, 0.7));
            Assert.AreEqual(GuardAction.Enable, GuardLogic.Decide(Energy(700, coolingRate: 0, measured: 1), false, true, 0.3, 0.7));
        }

        [Test]
        public void HysteresisCycleOnAWeakVessel()
        {
            // cooling 2 EC/s, rest of the vessel +1 EC/s, 1000 EC battery, 1 s steps: off at 25 %, on again at 60 %
            var r = Simulate(1, rest: 1, cooling: 2, steps: 5000);
            Assert.GreaterOrEqual(r.min, 240);
            Assert.Greater(r.offs, 3);
            Assert.Greater(r.ons, 3);
        }
    }

    public class BatteryTrendTests
    {
        [Test]
        public void UnknownUntilOneIntervalIsMeasured()
        {
            var t = new BatteryTrend();
            Assert.IsNaN(t.Rate);
            t.Advance(100, 1000, 1);
            Assert.IsNaN(t.Rate);
        }

        [Test]
        public void LoadedFramesArePooledToTheInterval()
        {
            var t = new BatteryTrend();
            double amount = 100;
            for (int i = 0; i < 49; i++)
            {
                t.Advance(amount, 1000, 1);
                t.AddStep(0.02, 0.5);
                amount += 0.02 * 3; // +3 EC/s
            }
            Assert.IsNaN(t.Rate, "0.98 s is not an interval yet");
            t.Advance(amount, 1000, 1);
            t.AddStep(0.02, 0.5);
            amount += 0.02 * 3;
            t.Advance(amount, 1000, 1);
            Assert.AreEqual(3, t.Rate, 1e-9);
            Assert.AreEqual(0.5, t.CoolingRateWhileMeasured, 1e-9);
        }

        [Test]
        public void BackgroundStepUsesItsOwnElapsedNotTheNextOne()
        {
            // Kerbalism applies a step after the modules ran: the change seen at the start of step 2 is step 1's
            var t = new BatteryTrend();
            t.Advance(100, 1000, 0);
            t.AddStep(100, 2);           // step 1: 100 s, +0.5 EC/s net, 2 EC/s of cooling on
            t.Advance(150, 1000, 0);           // start of step 2 (that one will last 1000 s)
            Assert.AreEqual(0.5, t.Rate, 1e-9);
            Assert.AreEqual(2, t.CoolingRateWhileMeasured, 1e-9);
            t.AddStep(1000, 0);
            t.Advance(50, 1000, 0);
            Assert.AreEqual(-0.1, t.Rate, 1e-9);
            Assert.AreEqual(0, t.CoolingRateWhileMeasured, 1e-9);
        }

        [Test]
        public void FullBatteryGivesOnlyALowerBoundAndKeepsTheLastKnownRest()
        {
            var t = new BatteryTrend();
            t.Advance(500, 1000, 0);
            t.AddStep(100, 2);
            t.Advance(600, 1000, 0);         // +1 EC/s with 2 EC/s of cooling: the rest makes 3
            Assert.IsFalse(t.ClippedFull);
            Assert.AreEqual(3, t.KnownRest, 1e-9);
            t.AddStep(1000, 0);
            t.Advance(1000, 1000, 0);        // ended full: the excess was thrown away
            Assert.IsTrue(t.ClippedFull);
            Assert.AreEqual(3, t.KnownRest, 1e-9, "a clipped interval does not overwrite what was learnt");
            t.AddStep(1000, 2);
            t.Advance(0, 1000, 0);           // ended empty: an upper bound of the rest, still kept
            Assert.IsFalse(t.ClippedFull);
            Assert.AreEqual(1, t.KnownRest, 1e-9);
            t.AddStep(100, 0);
            t.Advance(50, 1000, 0);          // started empty: consumers went short, the rate says nothing
            Assert.AreEqual(1, t.KnownRest, 1e-9);
        }

        [Test]
        public void ResetAndBadInputForget()
        {
            var t = new BatteryTrend();
            t.Advance(100, 1000, 0);
            t.AddStep(10, 0);
            t.Advance(110, 1000, 0);
            Assert.AreEqual(1, t.Rate, 1e-9);
            t.Reset();
            Assert.IsNaN(t.Rate);
            t.Advance(100, 1000, 0);
            t.AddStep(10, 0);
            t.Advance(double.NaN, 1000, 0);
            Assert.IsNaN(t.Rate);
            t.AddStep(double.PositiveInfinity, 1);
            t.Advance(5, 1000, 0);
            Assert.IsNaN(t.Rate);
        }
    }
}
