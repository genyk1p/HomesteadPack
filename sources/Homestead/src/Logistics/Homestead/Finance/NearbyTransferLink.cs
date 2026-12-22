using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Homestead.Finance
{
    /// <summary>
    /// Г2: the transfer of resources between separate vessels near each other (mod NearbyTransfer; before 2026-11-13
    /// Konstruction's window) — the hover-over-a-tanker loophole. Subscribes to NearbyTransfer.TransferApi.Transferred by
    /// reflection, without a reference: every move reports both vessels to <see cref="LaunchFees.Transfer"/> and to the
    /// sample round trips of cargo routes (<see cref="Routes.Samples.Transferred"/>, 8.1; the transporter subscribes too, with
    /// the finance module off). Without the mod, or if its event changed, a line in KSP.log and the rest works.
    /// </summary>
    internal static class NearbyTransferLink
    {
        private static readonly HashSet<string> Failures = new HashSet<string>();
        private static bool subscribed, tried;

        /// <summary>Subscribes once a game; a failure is logged once, and later calls (every transporter's start) do nothing.</summary>
        public static void Apply()
        {
            if (subscribed || tried)
                return;
            tried = true;
            Type api = AccessTools.TypeByName("NearbyTransfer.TransferApi");
            if (api == null)
            {
                FinanceLog.Warning("NearbyTransfer not installed (or failed to load): transfers between vessels are NOT tracked by the "
                                   + "launch fee (hovering over a tanker below 1 km stays free) and do not break route samples");
                return;
            }
            EventInfo ev = api.GetEvent("Transferred", BindingFlags.Public | BindingFlags.Static);
            if (ev == null || ev.EventHandlerType != typeof(Action<Vessel, Vessel, string, double>))
            {
                FinanceLog.Warning("NearbyTransfer's TransferApi.Transferred changed: transfers between vessels are NOT tracked by the "
                                   + "launch fee (hovering over a tanker below 1 km stays free) and do not break route samples");
                return;
            }
            ev.AddEventHandler(null, new Action<Vessel, Vessel, string, double>(OnTransferred));
            subscribed = true;
            FinanceLog.Info("subscribed to NearbyTransfer: transfers between vessels below 1 km count as landings");
        }

        private static void OnTransferred(Vessel giver, Vessel receiver, string resource, double amount)
        {
            Report(giver, "giver");
            Report(receiver, "receiver");
            // a sample round trip of a cargo route breaks (8.1)
            Routes.Samples.Transferred(giver);
            Routes.Samples.Transferred(receiver);
            // and a ship's measurement for a node (Д8, Cr2-10): what was pumped is not given back
            Acceptance.AcceptanceRun.Transferred(giver, receiver);
        }

        /// <summary>One side of the transfer; a failure is logged once per side and error, and the other side still counts.</summary>
        private static void Report(Vessel vessel, string side)
        {
            try
            {
                LaunchFees.Transfer(vessel, "resource transfer between vessels");
            }
            catch (Exception e)
            {
                if (Failures.Add(side + e.GetType().Name))
                    FinanceLog.Error($"launch fee: a transfer between vessels ({side}) not counted as a landing: {e}");
            }
        }
    }
}
