using System;
using KERBALISM;

namespace BatteryAging
{
    /// <summary>
    /// Wear arithmetic shared by loaded parts (ModuleBatteryAging) and unloaded vessels (BackgroundAging).
    /// A battery wears from three things:
    /// - age: damage grows by 1 per calendar life;
    /// - cycles: a vessel on solar power discharges in every shadow (one cycle per orbit, or per solar day when landed);
    ///   the depth is the battery drain in shadow times the shadow length over the vessel's storage, and a cycle of
    ///   depth d does d^k / cycleLife100 damage. Deep cycles hurt much more than shallow ones.
    /// - sudden cell failures (random, mean time chemistry.FailureMtbfYears), each taking chemistry.CellLoss.
    /// Cycles are worked out from the orbit, not from watching the charge, so they count the same at any time warp
    /// and while the vessel is not loaded.
    /// </summary>
    public static class Aging
    {
        private static readonly Random Rng = new Random();

        /// <summary>Depth of discharge assumed until the drain in shadow has been measured.</summary>
        public static double DefaultDepth = 0.25;

        /// <summary>Cycle damage per second for a vessel: 0 if it does not live on solar power or never sees shadow.</summary>
        public static double CycleDamageRate(Vessel v, Chemistry chem, double storage, double drainRate, bool solarPowered, bool otherPower, out double depth)
        {
            depth = 0;
            if (!solarPowered || v == null || v.mainBody == null || storage <= 0)
                return 0;
            if (!ShadowCycle(v, out double period, out double shadow) || period <= 0 || shadow <= 0)
                return 0;
            depth = drainRate >= 0 ? drainRate * shadow / storage : UnmeasuredDepth(otherPower);
            if (depth > 1)
                depth = 1;
            return chem.CycleDamage(depth) / period;
        }

        /// <summary>Length of one light/shadow cycle and of its shadow part.</summary>
        public static bool ShadowCycle(Vessel v, out double period, out double shadow)
        {
            period = shadow = 0;
            CelestialBody body = v.mainBody;
            if (body.isStar)
                return false;
            if (v.LandedOrSplashed || v.situation == Vessel.Situations.PRELAUNCH)
            {
                if (!body.rotates || body.solarDayLength <= 0 || body.solarDayLength > 1e12)
                    return false;
                period = body.solarDayLength;
                shadow = period / 2;
                return true;
            }
            Orbit o = v.orbit;
            if (o == null || o.eccentricity >= 1 || double.IsNaN(o.semiMajorAxis))
                return false;
            double r = o.semiMajorAxis;
            if (r <= body.Radius)
                return false;
            period = o.period;
            // Same as Kerbalism's Sim.ShadowPeriod: the arc of a circular orbit of radius r behind the body.
            shadow = 2 * r * r / Math.Sqrt(r * body.gravParameter) * Math.Asin(body.Radius / r);
            return true;
        }

        /// <summary>Adds dt seconds of wear. Returns the number of cells that failed.</summary>
        public static int Advance(Chemistry chem, double dt, double cycleDamageRate, ref double damage)
        {
            if (dt <= 0)
                return 0;
            double year = Chemistry.YearSeconds;
            if (chem.CalendarLifeYears > 0)
                damage += dt / (chem.CalendarLifeYears * year);
            damage += dt * cycleDamageRate;
            if (chem.FailureMtbfYears <= 0)
                return 0;
            // Failures are memoryless: draw exponential gaps until they run past dt.
            double mtbf = chem.FailureMtbfYears * year;
            int failed = 0;
            double t = -Math.Log(1 - Rng.NextDouble()) * mtbf;
            while (t <= dt && failed < 100)
            {
                failed++;
                t += -Math.Log(1 - Rng.NextDouble()) * mtbf;
            }
            return failed;
        }

        /// <summary>Remaining fraction of the capacity.</summary>
        public static double CapacityFactor(Chemistry chem, double damage, int failures)
        {
            double f = (1 - chem.Loss(damage)) * Math.Pow(1 - chem.CellLoss, failures);
            return f < 0.01 ? 0.01 : f;
        }

        /// <summary>
        /// Battery drain while in shadow, measured from Kerbalism's net rate of the resource (EC/s, -1 if unknown).
        /// The net rate already counts every other source (reactor, RTG, fuel cell): if they cover the load in shadow,
        /// the drain is 0 and the battery does not cycle.
        /// </summary>
        public static double MeasureDrain(Vessel v, string resource, double oldDrain)
        {
            VesselData vd = v.KerbalismData();
            if (vd == null || vd.EnvSunlightFactor > 0.01)
                return oldDrain;
            ResourceInfo res = KERBALISM.ResourceCache.GetResource(v, resource);
            if (res == null)
                return oldDrain;
            double drain = Math.Max(0, -res.Rate);
            return oldDrain < 0 ? drain : oldDrain + 0.05 * (drain - oldDrain);
        }

        /// <summary>Modules that make electricity without the sun (RTG, fuel cells, KSPIE generators).</summary>
        private static readonly string[] OtherPowerModules =
        {
            "ModuleGenerator", "ModuleResourceConverter", "FNGenerator", "ThermalElectricPowerGenerator",
            "IntegratedThermalElectricPowerGenerator", "ChargedParticlesPowerGenerator", "FNBatteryGenerator"
        };

        /// <summary>Whether the part makes electricity without the sun: a generator module, or a Kerbalism process
        /// that does (RTG, fuel cells). A module switched off (a B9PartSwitch subtype: an Interstellar store used as a plain battery)
        /// makes none.</summary>
        public static bool HasOtherPower(Part part)
        {
            if (part == null)
                return false;
            foreach (PartModule m in part.Modules)
            {
                if (!m.isEnabled)
                    continue;
                if (Array.IndexOf(OtherPowerModules, m.moduleName) >= 0)
                    return true;
                if (m.moduleName == "ProcessController" && m.Fields["resource"]?.GetValue(m) is string process &&
                    (process.StartsWith("_RTG") || process.Contains("FuelCell")))
                    return true;
            }
            return false;
        }

        /// <summary>Depth assumed until measured: none if something besides the sun may carry the load in shadow.</summary>
        public static double UnmeasuredDepth(bool otherPower) => otherPower ? 0 : DefaultDepth;
    }
}
