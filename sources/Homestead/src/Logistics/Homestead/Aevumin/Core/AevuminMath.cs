using System;
using System.Collections.Generic;

namespace Homestead.Aevumin.Core
{
    /// <summary>
    /// The numbers of Aevumin (rules_radiation.txt РД18–РД23; stage 8.3): the surcharge of a month and the term of service × 10.
    /// Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class AevuminMath
    {
        /// <summary>РД23 (X9 A): the rest of a term is this many times longer.</summary>
        public const double TermFactor = 10;

        /// <summary>
        /// РД20: what one kerbal costs a month — a dose of <paramref name="dosePrice"/> funds for every day of the month
        /// (<paramref name="monthDays"/>) but those he held a booking of a node's life support (<paramref name="bookedSeconds"/>
        /// of <paramref name="monthSeconds"/>: that module eats his dose). A part of a day counts as a part.
        /// </summary>
        public static double Surcharge(double dosePrice, double monthDays, double monthSeconds, double bookedSeconds)
        {
            if (!(dosePrice > 0) || !(monthDays > 0) || !(monthSeconds > 0)) return 0;
            double held = double.IsNaN(bookedSeconds) ? 0 : Math.Max(0, Math.Min(monthSeconds, bookedSeconds));
            return dosePrice * monthDays * (1 - held / monthSeconds);
        }

        /// <summary>РД23: the date of retirement with the rest of the term × 10; a date already past stays.</summary>
        public static double Tenfold(double now, double retireAt) =>
            retireAt > now ? now + (retireAt - now) * TermFactor : retireAt;
    }

    /// <summary>
    /// How long each kerbal of the roster has held a booking of a node's life support since the last payday (РД20: a guest of a
    /// node, a passenger on a flight): seconds by name, added up from one look to the next. Pure: compiled into Homestead.Tests.
    /// </summary>
    public sealed class BookingClock
    {
        readonly Dictionary<string, double> seconds = new Dictionary<string, double>();

        /// <summary>UT of the last look; NaN — none yet.</summary>
        public double At = double.NaN;

        public IEnumerable<KeyValuePair<string, double>> Held => seconds;

        /// <summary>The kerbals in <paramref name="holders"/> held their bookings from the last look to <paramref name="now"/>. The
        /// first look, or a time before the last one (a save loaded back), adds nothing and starts from there.</summary>
        public void Look(double now, IEnumerable<string> holders)
        {
            double dt = now - At;
            At = now;
            if (!(dt > 0) || holders == null) return;
            foreach (var name in holders)
            {
                if (string.IsNullOrEmpty(name)) continue;
                seconds.TryGetValue(name, out double had);
                seconds[name] = had + dt;
            }
        }

        public double Of(string name) => name != null && seconds.TryGetValue(name, out double s) ? s : 0;

        /// <summary>A new month: the payday has read the old one.</summary>
        public void NewMonth() => seconds.Clear();

        public void Set(string name, double held)
        {
            if (!string.IsNullOrEmpty(name) && held > 0 && !double.IsInfinity(held)) seconds[name] = held;
        }

        public void Clear()
        {
            seconds.Clear();
            At = double.NaN;
        }
    }
}
