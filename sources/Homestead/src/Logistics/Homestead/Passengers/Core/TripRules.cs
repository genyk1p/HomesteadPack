using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// Pure logic of the flights of passenger routes (ECONOMY.md Б12; passenger_proposals_r4.txt П31, П34, П35, П40, 2.2–2.5, 2.9;
// порция 5-4). No KSP or Unity types here: compiled into Homestead.Tests too.
namespace Homestead.Passengers.Core
{
    /// <summary>Why a flight («Пуск») of one leg cannot go now (П34); <see cref="None"/> — it can.</summary>
    public enum TripRefusal
    {
        None,
        /// <summary>Nobody to fly.</summary>
        NoKerbals,
        /// <summary>The fleet's intensity is 0: no flight accrues (П50 «маршрут не летает»).</summary>
        NoIntensity,
        /// <summary>No paid flight accrued yet (П31).</summary>
        NotPaid,
        /// <summary>More kerbals than min(S, F of A, F of B) (П34).</summary>
        TooMany,
        /// <summary>Q of the departure node's terminals would be exceeded (П16, П34).</summary>
        QFull,
        // the refusals Trips.Prepare adds to these (порция 5-6: a ticket's departure acts on the kind)
        /// <summary>No passenger route with ships between the nodes (or the scenario not loaded).</summary>
        NoRoute,
        /// <summary>A kerbal named is not waiting there.</summary>
        NotWaiting,
        /// <summary>The leg's launch window is closed (П35).</summary>
        WindowClosed,
        /// <summary>A kerbal's inventory may not go this way (П37).</summary>
        Inventory,
        /// <summary>The paid flight is the tickets' (П47): a later one is free.</summary>
        Tickets,
    }

    /// <summary>A virtual flight of a passenger route under way (П35): who, from where to where, when it left and arrives. The
    /// kerbals are «on assignment» (П41); the Q they take is the departure node's (П16), the bed and life support the arrival
    /// node's (П40) — or, to the Space Center, the departure node's until the arrival (2.2).</summary>
    public sealed class Trip
    {
        public string Id;
        public string FromBody, FromBiome, ToBody, ToBiome;
        public double DepartUT, ArriveUT;
        /// <summary>The node whose booking (bed and life support) the kerbals hold until they arrive.</summary>
        public string HeldBody, HeldBiome;
        public readonly List<string> Kerbals = new List<string>();
        /// <summary>Each kerbal's Kerbalism data kept when he came under Homestead's care (a KSP ConfigNode as an object; absent —
        /// none).</summary>
        public readonly Dictionary<string, object> Health = new Dictionary<string, object>();

        public bool From(string body, string biome) => FromBody == body && FromBiome == biome;
    }

    public static class TripRules
    {
        /// <summary>П35: a flight takes the leg of the ship's sample, not less than a day.</summary>
        public const double MinTripDays = 1;

        /// <summary>
        /// П31: the paid flights accrued: they grow at the fleet's flights a day (its intensity), from 0 at the registration, at
        /// most the number of its ships; a flight spends one. <paramref name="days"/> since the last accrual (not forward — nothing).
        /// </summary>
        public static double Accrue(double paid, double flightsPerDay, double days, int ships)
        {
            if (double.IsNaN(paid) || paid < 0)
                paid = 0;
            double cap = Math.Max(0, ships);
            if (days > 0 && flightsPerDay > 0 && !double.IsInfinity(days) && !double.IsInfinity(flightsPerDay))
                paid += flightsPerDay * days;
            return Math.Min(cap, paid);
        }

        /// <summary>Days until a paid flight is there (0 — it is; +∞ — never at this intensity).</summary>
        public static double DaysToNext(double paid, double flightsPerDay)
        {
            if (paid >= 1 - 1e-9)
                return 0;
            return flightsPerDay > 0 ? (1 - paid) / flightsPerDay : double.PositiveInfinity;
        }

        /// <summary>П34: at most min(S, F of the departure terminal, F of the arrival one) kerbals a flight.</summary>
        public static int MaxAFlight(int seats, int fFrom, int fTo) => Math.Max(0, Math.Min(seats, Math.Min(fFrom, fTo)));

        /// <summary>П34: can <paramref name="kerbals"/> fly now? <paramref name="inFlightFrom"/> — kerbals in flight that left the
        /// departure node (its Q).</summary>
        public static TripRefusal Check(int kerbals, int seats, int fFrom, int fTo, int qFrom, int inFlightFrom, double paid, double flightsPerDay)
        {
            if (kerbals <= 0)
                return TripRefusal.NoKerbals;
            if (!(flightsPerDay > 0))
                return TripRefusal.NoIntensity;
            if (paid < 1 - 1e-9)
                return TripRefusal.NotPaid;
            if (kerbals > MaxAFlight(seats, fFrom, fTo))
                return TripRefusal.TooMany;
            if (inFlightFrom + kerbals > qFrom)
                return TripRefusal.QFull;
            return TripRefusal.None;
        }

        /// <summary>П35: the flight's days — the leg of the sample (<paramref name="legDays"/>), at least <see cref="MinTripDays"/>.</summary>
        public static double TripDays(double legDays) =>
            double.IsNaN(legDays) || legDays < MinTripDays ? MinTripDays : legDays;

        /// <summary>Kerbals in flight that left the node (its Q is theirs until they arrive).</summary>
        public static int InFlightFrom(IEnumerable<Trip> trips, string body, string biome) =>
            (trips ?? Enumerable.Empty<Trip>()).Where(t => t.From(body, biome)).Sum(t => t.Kerbals.Count);

        /// <summary>When the first of the node's flights arrives (its Q frees), or null — none in flight.</summary>
        public static double? FirstArrivalFrom(IEnumerable<Trip> trips, string body, string biome)
        {
            var from = (trips ?? Enumerable.Empty<Trip>()).Where(t => t.From(body, biome) && t.Kerbals.Count > 0).ToList();
            return from.Count == 0 ? (double?)null : from.Min(t => t.ArriveUT);
        }
    }
}
