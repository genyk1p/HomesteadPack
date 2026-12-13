using System;

namespace Homestead.Finance.Core
{
    /// <summary>Contract money as reputation (rules_finance.txt ФН24; todo/scan-milestones-tz.md СВ-8, decision СКВ4).</summary>
    public static class ContractMoney
    {
        /// <summary>
        /// The reputation penalty a failed contract adds for its money: what the player would lose in money in stock. The
        /// failure money already holds the advance — stock: FundsFailure = max(FundsAdvance, …) (Contract.SetFunds,
        /// Assembly-CSharp.full.cs:912915-912938); Contract Configurator: failure = advanceFunds + failureFunds
        /// (ConfiguredContract.cs:301) — and the advance, paid when the contract was accepted, is given back out of it. So the
        /// loss is FundsFailure − advance, never below 0. <paramref name="advance"/> is 0 for a contract already accepted:
        /// its advance was paid in money and the whole failure money is the loss. <paramref name="fundsPerRep"/> —
        /// contract_funds_per_rep of the model.
        /// </summary>
        public static double FailureRep(double fundsFailure, double advance, double fundsPerRep) =>
            Math.Max(0, fundsFailure - advance) / fundsPerRep;
    }
}
