using System;
using System.Globalization;
using System.Linq;
using Homestead.Aevumin;
using Homestead.Aevumin.Core;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// The Aevumin of the kerbals themselves (rules_radiation.txt РД20, И15; stage 8.3): while Aevumin works in this game
    /// (AevuminRules.Active) every kerbal the wages count costs a dose for each day of the month he held no booking of a node's
    /// life support. Charged on payday (step 2, the article «evumin») by the days he really held one (<see cref="Bookings"/>);
    /// the summary, the forecasts and the threshold of the colonies' obligations take the full month of everyone.
    /// </summary>
    public partial class FinanceScenario
    {
        const string BookingsNode = "AEVUMIN_BOOKED";

        /// <summary>Seconds of the month each kerbal has held a booking (a guest, a passenger). Counted
        /// whether or not Aevumin or the module works now: either may start within the month.</summary>
        public readonly BookingClock Bookings = new BookingClock();

        /// <summary>Funds a month of one kerbal without a booking; 0 while Aevumin does not work.</summary>
        public double AevuminPerKerbal() =>
            AevuminRules.Active ? AevuminMath.Surcharge(AevuminRules.DosePrice, Model.MonthDays, MonthSeconds, 0) : 0;

        /// <summary>Funds a month of the whole roster (the summary, the forecasts, the threshold).</summary>
        public double AevuminForecast()
        {
            double one = AevuminPerKerbal();
            return one > 0 ? one * (AevuminRules.Payers().Count() + WithoutLifeSupport()) : 0;
        }

        /// <summary>A resident left a node whose life support fed him: those days of this month are not the Space Center's.</summary>
        public void FedByNode(string name, double since, double now)
        {
            double month = NextPayday >= 0 ? NextPayday - MonthSeconds : since;
            Bookings.Set(name, Bookings.Of(name) + Math.Max(0, now - Math.Max(since, month)));
        }

        /// <summary>ФН49: the residents of Kerbin's nodes without life support there eat their dose at the Space Center's cost.</summary>
        static int WithoutLifeSupport() => AllResidents().Count(r => r.NoLifeSupport);

        /// <summary>What the month owes by the bookings held (the payday).</summary>
        double AevuminOfMonth()
        {
            if (!AevuminRules.Active) return 0;
            double price = AevuminRules.DosePrice;
            return Math.Round(AevuminRules.Payers().Sum(k => AevuminMath.Surcharge(price, Model.MonthDays, MonthSeconds, Bookings.Of(k.name)))
                + WithoutLifeSupport() * AevuminMath.Surcharge(price, Model.MonthDays, MonthSeconds, 0));
        }

        /// <summary>The bookings held until <paramref name="ut"/>: every frame (a guest may come and go between two looks; a frame
        /// of the fastest warp is well under a day).</summary>
        void LookAtBookings(double ut) =>
            Bookings.Look(ut, Passengers.Guests.All.Count == 0 && Passengers.Trips.All.Count == 0 ? null : AevuminRules.Booked());

        void SaveAevumin(ConfigNode node)
        {
            if (double.IsNaN(Bookings.At)) return;
            var n = node.AddNode(BookingsNode);
            n.AddValue("ut", Bookings.At.ToString("R", CultureInfo.InvariantCulture));
            foreach (var held in Bookings.Held)
            {
                var k = n.AddNode("KERBAL");
                k.AddValue("name", held.Key);
                k.AddValue("seconds", held.Value.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Without the node (a save from before 8.3) the clock starts at the first look: the month so far counts as
        /// without a booking.</summary>
        void LoadAevumin(ConfigNode node)
        {
            Bookings.Clear();
            var n = node.GetNode(BookingsNode);
            if (n == null) return;
            foreach (var k in n.GetNodes("KERBAL"))
                Bookings.Set(k.GetValue("name"), Saved(k, "seconds", 0));
            Bookings.At = Saved(n, "ut", double.NaN);
        }
    }
}
