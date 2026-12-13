using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Finance;
using Homestead.Ships.Core;
using KSP.Localization;
using KSP.UI.Screens;
using KSP.UI.Screens.SpaceCenter.MissionSummaryDialog;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// Recovery money by copies (todo/finance-module-tz.md Ф-12, Ф-16а г; rules ФН35, Ф26 = А). The game pays every part its
    /// full dry price × the distance factor (Funding.onVesselRecoveryProcessing; KSPCF's RefundingOnRecovery adds module
    /// costs there). With the finance module on, a Harmony prefix pays instead what <see cref="ShipMoney.RecoveryValue"/>
    /// says: a copy that has not flown — what was paid for it when its ship was queued; a flown copy — 25 % of today's dry
    /// price × the factor, not above what was paid; resources of copies that have not flown — not above what they cost at
    /// the rollout. The recovery window lists the same numbers by part and resource. Off (or no career, or a failure
    /// counting the copies, with a message on screen) — the game's own refund runs as before. (Kerbal Construction Time,
    /// whose «recover to storage» took back the game's refund, left the modpack in 0.6.6, Ф-14: no check for it here.)
    /// </summary>
    internal static class RecoveryRefund
    {
        /// <summary>The prefix is in place: without it a ship «put into the list» would be sold at the game's prices
        /// (StorageRecovery refuses then).</summary>
        public static bool Patched { get; private set; }

        public static void Apply(Harmony harmony)
        {
            var original = AccessTools.Method(typeof(Funding), "onVesselRecoveryProcessing");
            if (original == null) throw new MissingMethodException("Funding.onVesselRecoveryProcessing");
            harmony.Patch(original, prefix: new HarmonyMethod(typeof(RecoveryRefund), nameof(Prefix)));
            Patched = true;
        }

        /// <summary>Returns false when it paid (the game's handler is skipped).</summary>
        static bool Prefix(Funding __instance, ProtoVessel pv, MissionRecoveryDialog mrDialog, float recoveryScore)
        {
            if (pv == null || __instance == null || !Finances.Enabled || HighLogic.CurrentGame?.Mode != Game.Modes.CAREER)
                return true;
            var model = Finances.Model;
            if (model == null) return true;
            var stored = StorageRecovery.Take(pv);
            if (stored != null)
            {
                // Into the list without money (ФН37); the crew and science are recovered by the game as usual.
                // Scrapping it later counts its flown copies at the factor of the place it came back to, as a recovery here.
                stored.Craft.SetValue(ShipCopies.RecoveryFactorKey, recoveryScore.ToString("R", System.Globalization.CultureInfo.InvariantCulture), true);
                try
                {
                    // Ф29 А: the ceiling of what is left in the tanks goes with the ship (not above what it would bring here).
                    double carried = ShipCopies.CarryResourceCeiling(stored.Craft, recoveryScore);
                    Debug.Log($"[Homestead] ships: {pv.vesselName}: ceiling of its resources carried into the list {carried:F0}");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] ships: {pv.vesselName}: the ceiling of its resources not carried (its copies keep the old one): {e}");
                }
                var finance = FinanceScenario.Instance;
                string why = finance == null ? Localizer.Format("#LOC_Homestead_Ships_Off")
                    : finance.StoreFlown(stored.Name, stored.Sph, stored.Craft, stored.Dry, stored.Full);   // null — stored
                if (why == null)
                {
                    // The ship brings nothing, and nor do the crew's pockets: the kerbals keep them (Ф32 Г).
                    if (mrDialog != null) mrDialog.fundsEarned = 0;
                    Debug.Log($"[Homestead] ships: {pv.vesselName} put into the list, no money for it; the crew keep their pockets");
                    return false;
                }
                Debug.LogError($"[Homestead] ships: {pv.vesselName} not put into the list ({why}) — recovered for money instead");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Ships_StoreFailed", pv.vesselName, why), 10f,
                    ScreenMessageStyle.UPPER_CENTER);
            }
            List<ShipCopies.RecoveredCopy> copies;
            double total, dry, res;
            try
            {
                copies = ShipCopies.Recovered(pv);
                total = ShipMoney.RecoveryValue(ShipRules.From(model), copies.Select(c => c.Copy).ToList(), recoveryScore,
                    out dry, out res);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: recovery of {pv.vesselName} not counted by copies — the game's own refund instead: {e}");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Ships_RecoveryStock", pv.vesselName), 10f,
                    ScreenMessageStyle.UPPER_CENTER);
                return true;
            }
            if (mrDialog != null)
            {
                try
                {
                    foreach (var c in copies)
                    {
                        if (c.Info == null) continue;   // a part the game does not have (only in a craft of the list)
                        mrDialog.AddPartWidget(PartWidget.Create(c.Info, (float)c.Copy.DryBack, (float)c.Copy.ResourcesBack, mrDialog));
                        double perUnit = c.Copy.Resources > 0 ? c.Copy.ResourcesBack / c.Copy.Resources : 0;
                        foreach (var a in c.Amounts)
                            mrDialog.AddResourceWidget(ResourceWidget.Create(a.Key, (float)a.Value, (float)(a.Key.unitCost * perUnit), mrDialog));
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Homestead] ships: the recovery window of {pv.vesselName} may miss lines (the money is right): {e.Message}");
                }
                mrDialog.fundsEarned = total;
            }
            __instance.AddFunds(total, TransactionReasons.VesselRecovery);
            int flown = copies.Count(c => c.Copy.Flown), noPaid = copies.Count(c => double.IsNaN(c.Copy.Paid));
            Debug.Log($"[Homestead] ships: recovered {pv.vesselName} at factor {recoveryScore:0.000}: {copies.Count} copies " +
                      $"({flown} flown, {noPaid} without a paid price) -> dry {dry:F0} + resources {res:F0} = {total:F0}");
            Diagnostics.CareerEvents.Fire("recover", () => Diagnostics.CareerEvents.F("vessel", pv.vesselName, "id", ShipCopies.ShipIdOf(pv),
                "lifted_off", Diagnostics.CareerEvents.Liftoff(ShipCopies.LiftoffOf(pv)), "factor", (double)recoveryScore,
                "copies", copies.Count, "flown", flown, "no_paid", noPaid, "dry_back", dry, "res_back", res, "total", total,
                "parts", copies.Select(c => (object)Diagnostics.CareerEvents.F("part", c.Info?.name, "flown", c.Copy.Flown,
                    "paid", c.Copy.Paid, "dry_back", c.Copy.DryBack, "res_back", c.Copy.ResourcesBack)).ToList()));
            return false;
        }
    }
}
