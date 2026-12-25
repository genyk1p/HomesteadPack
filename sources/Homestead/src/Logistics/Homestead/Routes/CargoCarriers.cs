using System;
using System.Collections.Generic;
using Homestead.Bases;
using Homestead.Finance;
using Homestead.Routes.Core;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// The carriers of a cargo route now and when an order given to it comes (ГМ1–ГМ4, ГМ11; todo/freight-tz.md Ф2-2): the capacity from before the fleets — at
    /// once (no way in its record), every ship of the pair's cargo fleet — once its window opens and its way is flown, the rockets of a one-way route of the
    /// same direction — so too. A number of the moment: the date is written into the order and does not change after.
    /// </summary>
    internal static class CargoCarriers
    {
        static readonly HashSet<string> _said = new HashSet<string>();

        /// <summary>Days a ship waits for its launch window before a flight from this end leaves: 0 — none needed or open now; not found (ShipWindow said it) — half
        /// a period.</summary>
        internal static double WaitDays(FleetShip s, string fromBody, string fromBiome, double now) =>
            Carrier(s, fromBody, fromBiome, now, 0) is CargoCarrier c && !double.IsNaN(c.OpensUT) ? (c.OpensUT - now) / Fleets.DaySeconds : 0;

        static CargoCarrier Carrier(FleetShip s, string fromBody, string fromBiome, double now, double kgPerDay)
        {
            double day = Fleets.DaySeconds;
            var c = new CargoCarrier { KgPerDay = kgPerDay, LegDays = s.LegDays(ShipWindow.Outbound(s, fromBody, fromBiome), day) };
            double leaves = now;
            if (ShipWindow.Of(s, fromBody, fromBiome, now, out double opens, out double closes))
            {
                if (double.IsNaN(opens))
                {
                    c.WindowLost = true;
                    leaves = c.OpensUT = now + s.SynodicDays / 2 * day;
                }
                else if (opens > now)
                {
                    leaves = c.OpensUT = opens;
                    c.ClosesUT = closes;
                }
            }
            c.ArrivesUT = leaves + c.LegDays * day;
            return c;
        }

        internal static List<CargoCarrier> Of(Route r, double now)
        {
            var list = new List<CargoCarrier>();
            if (r.LegacyPayload > 0)
                list.Add(new CargoCarrier { KgPerDay = r.LegacyPayload, ArrivesUT = now });
            var reg = Fleets.Registry;
            void Add(RouteFleet fleet)
            {
                if (fleet == null)
                    return;
                foreach (var s in fleet.Ships)
                    if (s != null && !s.HasSeats)
                    {
                        double kg = FleetMath.FlightsPerDay(s, fleet.Share) * s.ContainersKg;
                        if (kg > 0)
                            list.Add(Carrier(s, r.OriginBody, r.OriginBiome, now, kg));
                    }
            }
            Add(reg?.FleetRoute(r.OriginBody, r.OriginBiome, r.DestinationBody, r.DestinationBiome)?.Fleet);
            Add(reg?.OneWayRoute(r.OriginBody, r.OriginBiome, r.DestinationBody, r.DestinationBiome)?.Fleet);
            return list;
        }

        /// <summary>The carrier an order reaches with which the route carries <paramref name="kgAfter"/> a day; null — it comes at once: «Груз маршрутов в пути» is
        /// off, or nothing says how long the way is.</summary>
        internal static CargoCarrier Plan(Route r, double kgAfter, double now)
        {
            if (!BasesOptions.CargoOnWayOn)
                return null;
            var c = CargoDelay.Reaches(Of(r, now), kgAfter);
            return c != null && c.ArrivesUT > now ? c : null;
        }

        /// <summary>For Route.AddResource (<see cref="Route.CargoArrives"/>): when the order comes, UT; NaN — at once. Never throws: a failure gives the cargo at once,
        /// said once a route.</summary>
        internal static double Arrives(Route r, double kgAfter)
        {
            try
            {
                return Plan(r, kgAfter, FinanceScenario.Now())?.ArrivesUT ?? double.NaN;
            }
            catch (Exception e)
            {
                if (_said.Add($"{r.OriginBody}:{r.OriginBiome}>{r.DestinationBody}:{r.DestinationBiome}"))
                    Debug.LogError($"[Homestead] routes: when the cargo of {r.OriginBody}:{r.OriginBiome} -> {r.DestinationBody}:{r.DestinationBiome} comes was not worked " +
                                   $"out — it is given at once: {e}");
                return double.NaN;
            }
        }
    }
}
