using System;
using HarmonyLib;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>Log lines of the finance module: "[Homestead] finance: …" (the launch fee code moved from BureaucracyFix logs
    /// through this, as it logged through its own Log).</summary>
    internal static class FinanceLog
    {
        const string Prefix = "[Homestead] finance: ";
        public static void Info(string message) => Debug.Log(Prefix + message);
        public static void Warning(string message) => Debug.LogWarning(Prefix + message);
        public static void Error(string message) => Debug.LogError(Prefix + message);
    }

    /// <summary>
    /// The launch fee (todo/finance-module-tz.md, Ф-8; rules_finance.txt ФН29, rules Г1–Г9 as they are): rates from the model
    /// (Model.cfg, balance.toml [launch_fee]), the events of LaunchFees, transfers between vessels (Г2, mod NearbyTransfer), and the rollout — the
    /// fee of the rolled-out mass (VAB rate, SPH rate for the SPH) is booked into the month's launch fees and becomes the
    /// deposit of the vessel's first takeoff (as BureaucracyFix's Harmony prefix on Bureaucracy's Costs.AddLaunch did; now
    /// our own OnVesselRollout handler). Every fee is paid on payday (ФН2 step 2). Off with the finance module.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class LaunchFeeSetup : MonoBehaviour
    {
        void Start()
        {
            DontDestroyOnLoad(this);
            var m = Finances.Model;
            if (m == null)
            {
                FinanceLog.Error("launch fee: no model numbers — launch fees off");
                return;
            }
            LaunchFees.Rates.VabBase = m.LaunchVabBase;
            LaunchFees.Rates.VabPerTonne = m.LaunchVabPerTonne;
            LaunchFees.Rates.SphBase = m.LaunchSphBase;
            LaunchFees.Rates.SphPerTonne = m.LaunchSphPerTonne;
            LaunchFees.Book = Book;
            LaunchFees.Subscribe();
            GameEvents.OnVesselRollout.Add(OnRollout);
            var harmony = new Harmony("Homestead.Finance");
            try
            {
                NearbyTransferLink.Apply();
            }
            catch (Exception e)
            {
                FinanceLog.Error($"launch fee: transfers between vessels not tracked (and they do not break route samples): {e}");
            }
            try
            {
                Ships.RecoveryRefund.Apply(harmony);
            }
            catch (Exception e)
            {
                FinanceLog.Error($"recovery by copies (ФН35) off — the game pays every part in full: {e}");
            }
            try
            {
                Ships.EditorLaunchGate.Apply(harmony);
            }
            catch (Exception e)
            {
                FinanceLog.Error($"the editor's launch buttons are taken over only after the editor starts (К-0 prefix not in place): {e}");
            }
            try
            {
                Ships.RefitSession.LinkBatteryAging();
            }
            catch (Exception e)
            {
                FinanceLog.Error($"BatteryAging not linked — an edit shows the old copies' batteries as new: {e}");
            }
            try
            {
                AdminBuilding.Apply(harmony);
            }
            catch (Exception e)
            {
                FinanceLog.Error($"Administration opens the stock window, not the finance window: {e}");
            }
            LaunchFees.Ready = true;
            FinanceLog.Info($"launch fee: VAB {m.LaunchVabBase:0} + {m.LaunchVabPerTonne:0}/t, SPH {m.LaunchSphBase:0} + {m.LaunchSphPerTonne:0}/t");
        }

        void OnDestroy() => GameEvents.OnVesselRollout.Remove(OnRollout);

        static bool Book(bool sph, int amount)
        {
            var s = FinanceScenario.Instance;
            if (s == null) return false;
            s.BookLaunchFee(sph, amount);
            return true;
        }

        void OnRollout(ShipConstruct ship)
        {
            if (!LaunchFees.Enabled || ship == null) return;
            int fee;
            bool sph = ship.shipFacility == EditorFacility.SPH;
            try
            {
                fee = (int)Math.Round(LaunchFees.Rates.Fee(ship.GetTotalMass(), sph));
            }
            catch (Exception e)
            {
                FinanceLog.Error($"launch fee: rollout of {ship.shipName} not priced: {e}");
                return;
            }
            if (!Book(sph, fee))
            {
                FinanceLog.Error($"launch fee: rollout of {ship.shipName}: {fee:N0} NOT booked (no finance scenario)");
                return;
            }
            // The payday that pays it (a recovery without a takeoff gives it back out of the month's fees until then).
            int payday = FinanceScenario.Instance?.NextPaydayNumber ?? 0;
            FinanceLog.Info($"launch fee: rollout of {ship.shipName}, {(sph ? "SPH" : "VAB")}, {ship.GetTotalMass():0.0} t -> deposit {fee:N0} (payday {payday})");
            try
            {
                LaunchFees.Rollout(ship, fee, payday);
            }
            catch (Exception e)
            {
                FinanceLog.Error($"launch fee: rollout of {ship.shipName} booked, but not recorded as the deposit (its first takeoff "
                                 + $"will be charged in full): {e}");
            }
        }
    }
}
