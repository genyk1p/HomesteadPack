using Homestead.Finance;
using UnityEngine;

namespace Homestead.Supply
{
    /// <summary>
    /// The money of the supplies by Kerbin in the finance module (В1, В7): the colony line «kerbin_supply» of the month (an
    /// integral over time, booked at every change and payday; what is booked stays when a supply is removed, Н1) and its funds
    /// a month among the colonies' obligations (ФН20 «занято», the threshold В4). Registered once, at the start.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class SupplyMoney : MonoBehaviour
    {
        void Awake()
        {
            FinanceScenario.WolfRateSources.Add(() => Routes.Fleets.Registry?.SupplyFeesPerMonth() ?? 0);
            FinanceScenario.WolfAccruals.Add((upTo, book) => Routes.Fleets.Registry?.BookSupplyFees(upTo, book) ?? 0);
            Destroy(this);
        }
    }
}
