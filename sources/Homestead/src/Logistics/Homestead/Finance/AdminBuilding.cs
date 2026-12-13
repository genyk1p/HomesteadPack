using System;
using HarmonyLib;

namespace Homestead.Finance
{
    /// <summary>
    /// Entering the Administration building opens the finance window (todo/admin-building-finance-tz.md, the player's word
    /// 2026-11-13): the stock window there is empty — strategies are off (ФН27, activeStrategyLimit = 0) and the program's money
    /// is the finance module's. A Harmony prefix on AdministrationFacility.OnClicked, the one place both a click on the building
    /// and its menu's «Enter» come to (SpaceCenterBuilding.EnterBuilding). The building's menu (tooltip, upgrade into the
    /// construction queue) is not touched. Finance module off, or the window cannot be shown — the stock window, as before.
    /// </summary>
    internal static class AdminBuilding
    {
        public static void Apply(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(AdministrationFacility), "OnClicked")
                ?? throw new MissingMethodException("AdministrationFacility.OnClicked not found");
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(AdminBuilding), nameof(Prefix)));
            FinanceLog.Info("Administration opens the finance window");
        }

        static bool Prefix()
        {
            if (!Finances.Enabled) return true;
            try
            {
                string why = FinanceWindow.Instance == null ? "no finance window in this scene" : FinanceWindow.Instance.OpenFromBuilding();
                if (why == null) return false;
                FinanceLog.Warning($"Administration: the stock window instead of the finance window — {why}");
                return true;
            }
            catch (Exception e)
            {
                FinanceLog.Error($"Administration: the finance window did not open, the stock one instead: {e}");
                return true;
            }
        }
    }
}
