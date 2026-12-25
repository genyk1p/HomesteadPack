using Homestead.Finance;
using UnityEngine;

namespace Homestead.Exports
{
    /// <summary>Joins Kerbin's contracts to the finance module (КТР-4), once, at the start of the game: what they pay a month and what they have earned.</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class ExportMoney : MonoBehaviour
    {
        void Awake()
        {
            FinanceScenario.ContractSource = () => Routes.Fleets.Registry?.ContractPay() ?? 0;
            FinanceScenario.ContractAccrual = (upTo, book) => Routes.Fleets.Registry?.BookContracts(upTo, book) ?? 0;
            Destroy(this);
        }
    }
}
