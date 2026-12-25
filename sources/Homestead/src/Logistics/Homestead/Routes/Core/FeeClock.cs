using System;
using System.Collections.Generic;
using System.Globalization;

namespace Homestead.Routes.Core
{
    /// <summary>
    /// The clock of the fleets' money — virtual launch fees and maintenance on Kerbin (В1: an integral of the intensity over time; ТЗ этап 4, порция 4-3): the
    /// moment up to which they are booked. Between two bookings the fleets' numbers stand (every change of a fleet books first),
    /// so what is owed is <see cref="FleetMath.FeesBetween"/> from the clock to now. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public sealed class FeeClock
    {
        /// <summary>UT booked up to; NaN — not started (no fleet when the game loaded).</summary>
        public double UT = double.NaN;

        public bool Started => !double.IsNaN(UT);

        /// <summary>What the fleets owe — <paramref name="perDay"/> of each, all their money by default — from the clock to <paramref name="upTo"/>, a day <paramref name="daySeconds"/>; 0 when
        /// not started, when <paramref name="upTo"/> is before the clock or not a finite number. Nothing changes.</summary>
        public double Owed(IEnumerable<RouteFleet> fleets, double upTo, double daySeconds, Func<RouteFleet, double> perDay = null) =>
            !Started || !IsTime(upTo) || upTo <= UT ? 0 : FleetMath.FeesBetween(fleets, UT, upTo, daySeconds, perDay);

        /// <summary>The clock moves to <paramref name="upTo"/> (after what is owed is charged, or to start it); a time that is not a
        /// finite number or is before the clock leaves it where it is.</summary>
        public void MoveTo(double upTo)
        {
            if (IsTime(upTo) && (!Started || upTo > UT))
                UT = upTo;
        }

        /// <summary>How far the clock is ahead of <paramref name="now"/>, s (0 when it is not).</summary>
        public double AheadOf(double now) => Started && IsTime(now) && UT > now ? UT - now : 0;

        public string Save() => Started ? UT.ToString("R", CultureInfo.InvariantCulture) : null;

        /// <summary>The saved clock: null — not started (none saved); false — saved but not a finite number (not started then).</summary>
        public bool Load(string saved)
        {
            UT = double.NaN;
            if (saved == null)
                return true;
            if (double.TryParse(saved, NumberStyles.Float, CultureInfo.InvariantCulture, out double ut) && IsTime(ut))
            {
                UT = ut;
                return true;
            }
            return false;
        }

        private static bool IsTime(double t) => !double.IsNaN(t) && !double.IsInfinity(t);
    }
}
