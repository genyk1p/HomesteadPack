using System;
using Homestead.Routes;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// П41 in the Astronaut Complex (passenger_proposals_r4.txt 1.9, 1.13; порция 5-5б): a crew kerbal on assignment outside a
    /// vessel — a guest of a node, a passenger in flight, of a route's crew (its ship virtual in the fleet) — is grey there with
    /// what he does: «гость: Mun:Orbit», «в пути: Kerbin:Orbit -> Mun:Orbit», «экипаж маршрута A <-> B», «ждёт рейса -> X через
    /// N сут» (a ticket from the Space Center, П49, порция 5-6); the crew of a stored ship (Б7) are not on assignment yet.
    /// </summary>
    public static class KerbalStatus
    {
        static string failedLogged;

        /// <summary>What the kerbal does away from the Complex, for its list; null — nothing of passengers or routes (or not
        /// known: the stock label stays).</summary>
        public static string Of(ProtoCrewMember k)
        {
            if (k == null || k.rosterStatus != ProtoCrewMember.RosterStatus.Available)
                return null;
            try
            {
                var guest = Guests.Of(k.name);
                if (guest != null)
                    return Loc.T("#LOC_Homestead_PAX_AC_GUEST", $"{guest.Body}:{guest.Biome}");
                var trip = Trips.Of(k.name);
                if (trip != null)
                    return Loc.T("#LOC_Homestead_PAX_AC_FLIGHT", $"{trip.FromBody}:{trip.FromBiome}", $"{trip.ToBody}:{trip.ToBiome}");
                if (Tickets.WaitsAtSpaceCenter(k.name))
                {
                    var leg = Tickets.Of(k.name).NextLeg;
                    double days = (leg.SlotUT - Finance.FinanceScenario.Now()) / Fleets.DaySeconds;
                    return Loc.T("#LOC_Homestead_PAX_AC_WAITING", leg.To, Trips.Days(days));
                }
                var reg = Fleets.Registry;
                if (reg != null && reg.IsLoaded)
                {
                    var route = reg.RouteOfCrew(k.name, out _);
                    if (route != null)
                        return Loc.T("#LOC_Homestead_PAX_AC_CREW", $"{route.OriginBody}:{route.OriginBiome}",
                            $"{route.DestinationBody}:{route.DestinationBiome}");
                }
            }
            catch (Exception e)
            {
                // the Complex relabels twice a second: once a kind is enough in the log
                if (failedLogged != e.Message)
                {
                    failedLogged = e.Message;
                    Debug.LogError($"[Homestead] passengers: what {k.name} does not known, the Astronaut Complex shows him as free (logged once a kind): {e}");
                }
            }
            return null;
        }
    }
}
