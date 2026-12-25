using Homestead.Finance;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// The money of the cargo routes in the finance module (ECONOMY.md 8 «Деньги маршрута», В1, Б9; ТЗ этап 4, порция 4-3):
    /// every fleet costs its ships' virtual launch fees (the takeoffs of their samples from Kerbin's surface) and, with an end on Kerbin's
    /// surface, their maintenance (ГМ14) × flights a day at its intensity. The registry books them as two colony lines of the month (an integral over time: every change of a fleet
    /// and every payday books first; what is booked stays when a route is cancelled, a ship withdrawn or the intensity set to 0,
    /// Н1) and counts them among the colonies' obligations (ФН20 «занято», the threshold В4). Registered once, at the start.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class RouteMoney : MonoBehaviour
    {
        void Awake()
        {
            FinanceScenario.WolfRateSources.Add(() => Fleets.Registry?.FleetFeesPerMonth() ?? 0);
            FinanceScenario.WolfAccruals.Add((upTo, book) => Fleets.Registry?.BookFleetFees(upTo, book) ?? 0);
            // stage 4 of the serial launcher (СЕР21): the one-way routes' rockets take the ship department's reserve
            FinanceScenario.ShipReserveSources.Add(() => Fleets.Registry?.OneWayReserve() ?? 0);
            Destroy(this);
        }
    }
}
