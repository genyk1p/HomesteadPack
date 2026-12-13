using System;
using System.Reflection;
using HarmonyLib;
using KSP.Localization;

namespace CryoCooling
{
    /// <summary>
    /// Harmony patches. Every target is looked up by name, each group in its own try: when a mod is missing or has
    /// renamed (or overloaded) its method, that patch is skipped with one line in KSP.log and the rest of the mod
    /// keeps working (README rule for our mods). The test-build save guard goes first, so nothing before it can stop it.
    /// Exceptions inside the patches (they run every physics frame) are logged once per kind (Log.ErrorOnce).
    /// </summary>
    internal static class Patches
    {
        public static void Apply(Harmony harmony)
        {
            Group("save guard", () => PatchSaveGuard(harmony));
            Group("Kerbalism cut", () => PatchKerbalismCut(harmony));
            Group("DoCatchup", () => PatchCatchup(harmony));
            Group("background boiloff", () => PatchBackgroundBoiloff(harmony));
            Group("SystemHeat button", () => PatchSystemHeatButton(harmony));
            Group("tank window", () => PatchTankWindow(harmony));
        }

        private static void Group(string name, Action patch)
        {
            try
            {
                patch();
            }
            catch (Exception e)
            {
                Log.Error($"patching '{name}' failed, that part of the mod is off: {e}");
            }
        }

        // ------------------------------------------------------------------ double boiloff in Kerbalism's background

        /// <summary>
        /// Kerbalism 3.43, unloaded vessel: CryoTankResourceSim.BackgroundUpdate boils a tank through
        /// CryoUtils.ConsumePartResource, which takes the amount off the tank's snapshot AND consumes it again from
        /// the vessel's resource cache; ResourceInfo.Sync re-reads the (already lowered) snapshot amounts and then
        /// applies the cache's deferred consumption on top, spread over every part holding the fuel. The vessel lost
        /// twice the boiloff: this tank its own share plus part of the second one, its other tanks (cooled ones too)
        /// the rest (seen 2026-11-03: S-IVB at 0.03 %/h, 24 h: −259 units; with the fix −131.7, exactly the rate).
        /// Loaded vessels (UpdateLoaded) consume once, through the cache only. The fix keeps the direct take from
        /// this tank and skips the second one. It replaces the method for every caller, SystemHeatCryoResourceSim
        /// (Kerbalism's SystemHeat bridge, not installed here) included.
        /// </summary>
        private static void PatchBackgroundBoiloff(Harmony harmony)
        {
            Type utils = AccessTools.TypeByName("KERBALISM.CryoUtils");
            if (utils == null)
            {
                Log.Warning("KERBALISM.CryoUtils not found: Kerbalism's double background boiloff is not fixed");
                return;
            }
            Patch(harmony, AccessTools.Method(utils, "ConsumePartResource"), nameof(ConsumePartResourcePrefix), null);
        }

        private static bool ConsumePartResourcePrefix(ProtoPartSnapshot part, string resourceName, double amount)
        {
            try
            {
                if (part == null || amount <= 0 || double.IsNaN(amount))
                    return false;
                for (int i = 0; i < part.resources.Count; i++)
                {
                    ProtoPartResourceSnapshot r = part.resources[i];
                    if (r.resourceName != resourceName)
                        continue;
                    r.amount -= Math.Min(Math.Max(0, r.amount), amount);
                    break;
                }
                return false;
            }
            catch (Exception e)
            {
                Log.ErrorOnce("ConsumePartResource", $"ConsumePartResource prefix failed, Kerbalism's own code runs: {e}");
                return true;
            }
        }

        // ------------------------------------------------------------------ Kerbalism switched cooling off

        /// <summary>Kerbalism's CryoTankResourceSim is there: Kerbalism runs CryoTanks tanks (see KerbalismRuns).</summary>
        public static bool KerbalismCryo { get; private set; }

        /// <summary>
        /// Kerbalism runs this vessel's CryoTanks tanks: it is installed and the vessel is one it runs
        /// (KERBALISM.Lib.IsVessel — not debris, flags or space objects; without that method, every vessel).
        /// </summary>
        public static bool KerbalismRuns(Vessel v) => KerbalismCryo && v != null && (_kerbalismRuns == null || _kerbalismRuns(v));

        /// <summary>
        /// Kerbalism runs this part's CryoTanks tank: it runs the vessel and the part has its CryoTankKerbalismUpdater
        /// (Kerbalism's own patch adds it only with its default profile; without it native SimpleBoiloff runs the tank).
        /// </summary>
        public static bool KerbalismRunsTank(Part part) => part != null && KerbalismRuns(part.vessel) && part.Modules.Contains(TankAccess.UpdaterName);

        /// <summary>
        /// Kerbalism switches a tank's cooling off itself when the vessel's EC is below one second of cooling
        /// (CryoTankResourceSim.UpdateLoaded / BackgroundUpdate) and never back on. The guard normally switches off
        /// earlier, at 25 %; this catches the rest (a big consumer emptied the battery within one step) and marks the
        /// tank "off by EC shortage", so the guard brings it back. Any other "off" (button, action group, Kerbalism
        /// automation, scripts, other mods) is the player's. A vessel without battery capacity is not marked: with no
        /// storage Kerbalism cuts cooling on every step, there is nothing to come back to.
        /// </summary>
        private static void PatchKerbalismCut(Harmony harmony)
        {
            Type sim = AccessTools.TypeByName("KERBALISM.CryoTankResourceSim");
            if (sim == null)
            {
                Log.Warning("Kerbalism's CryoTankResourceSim not found (no Kerbalism?): cooling the guard did not switch off is not brought back");
                return;
            }
            KerbalismCryo = true;
            Patch(harmony, AccessTools.Method(sim, "UpdateLoaded"), nameof(UpdateLoadedPrefix), nameof(UpdateLoadedPostfix));
            Patch(harmony, AccessTools.Method(sim, "BackgroundUpdate"), nameof(BackgroundPrefix), nameof(BackgroundPostfix));
        }

        private static void UpdateLoadedPrefix(PartModule cryoModule, out bool __state)
        {
            __state = false;
            try
            {
                __state = cryoModule != null && TankAccess.ModuleType != null && TankAccess.ModuleType.IsInstanceOfType(cryoModule) && TankAccess.GetCooling(cryoModule);
            }
            catch (Exception e)
            {
                Log.ErrorOnce("UpdateLoaded prefix", $"UpdateLoaded prefix failed: {e}");
            }
        }

        private static void UpdateLoadedPostfix(PartModule cryoModule, Vessel v, bool __state)
        {
            if (!__state)
                return;
            try
            {
                if (TankAccess.GetCooling(cryoModule) || VesselGuard.For(v).Capacity <= 0)
                    return;
                CryoPowerGuard guard = cryoModule.part.FindModuleImplementing<CryoPowerGuard>();
                if (guard == null)
                    return;
                guard.offByShortage = true;
                VesselGuard.For(v).ReportKerbalismCut(v);
            }
            catch (Exception e)
            {
                Log.ErrorOnce("UpdateLoaded postfix", $"UpdateLoaded postfix failed, a tank Kerbalism switched off may stay off: {e}");
            }
        }

        private static void BackgroundPrefix(ProtoPartModuleSnapshot cryoSnapshot, out bool __state)
        {
            __state = cryoSnapshot != null && bool.TryParse(cryoSnapshot.moduleValues.GetValue("CoolingEnabled"), out bool on) && on;
        }

        private static void BackgroundPostfix(Vessel v, ProtoPartSnapshot part, ProtoPartModuleSnapshot cryoSnapshot, bool __state)
        {
            if (!__state)
                return;
            try
            {
                if (bool.TryParse(cryoSnapshot.moduleValues.GetValue("CoolingEnabled"), out bool on) && on)
                    return;
                if (VesselGuard.For(v).Capacity <= 0)
                    return;
                ProtoPartModuleSnapshot guard = part.modules.Find(m => m.moduleName == CryoPowerGuard.ModuleName);
                if (guard == null)
                    return;
                guard.moduleValues.SetValue("offByShortage", "True", true);
                VesselGuard.For(v).ReportKerbalismCut(v);
            }
            catch (Exception e)
            {
                Log.ErrorOnce("BackgroundUpdate postfix", $"BackgroundUpdate postfix failed, a tank Kerbalism switched off may stay off: {e}");
            }
        }

        // ------------------------------------------------------------------ double boiloff on load

        /// <summary>
        /// ModuleCryoTank.Start → DoCatchup boils a tank saved "boiling" for all the time since its last save
        /// (CLAUDE.md, known problem 7). With Kerbalism that time was already boiled off by Kerbalism's background
        /// (CryoTankKerbalismUpdater), so a tank left uncooled lost it twice — and uncooled is now the default
        /// (decision 4). Skip it on parts with the updater (fix B-С2-6) — but only on vessels Kerbalism runs
        /// (KERBALISM.Lib.IsVessel): it leaves debris, flags and space objects alone, and a dropped stage that is debris
        /// must still be caught up on load.
        /// </summary>
        private static void PatchCatchup(Harmony harmony)
        {
            if (TankAccess.ModuleType == null)
            {
                Log.Warning("SimpleBoiloff.ModuleCryoTank not found: double boiloff on load is not fixed");
                return;
            }
            var isVessel = AccessTools.Method("KERBALISM.Lib:IsVessel", new[] { typeof(Vessel) });
            if (isVessel != null)
                _kerbalismRuns = (Func<Vessel, bool>)Delegate.CreateDelegate(typeof(Func<Vessel, bool>), isVessel);
            else
                Log.Warning("KERBALISM.Lib.IsVessel not found: the catch-up on load is skipped for every vessel with Kerbalism's updater, debris included");
            Patch(harmony, AccessTools.Method(TankAccess.ModuleType, "DoCatchup"), nameof(CatchupPrefix), null);
        }

        private static Func<Vessel, bool> _kerbalismRuns;

        private static bool CatchupPrefix(PartModule __instance)
        {
            try
            {
                if (__instance.part != null && __instance.part.Modules.Contains(TankAccess.UpdaterName)
                    && (_kerbalismRuns == null || _kerbalismRuns(__instance.part.vessel)))
                    return false;
            }
            catch (Exception e)
            {
                Log.ErrorOnce("DoCatchup prefix", $"DoCatchup prefix failed, CryoTanks' own catch-up runs: {e}");
            }
            return true;
        }

        // ------------------------------------------------------------------ SystemHeat button in the editor

        /// <summary>SystemHeat shows its toolbar button in the VAB/SPH always; with its modules removed it is an empty window.</summary>
        private static void PatchSystemHeatButton(Harmony harmony)
        {
            Type ui = AccessTools.TypeByName("SystemHeat.UI.SystemHeatUI");
            if (ui == null)
            {
                Log.Info("SystemHeat.UI.SystemHeatUI not found (no SystemHeat?): its editor button is left alone");
                return;
            }
            Patch(harmony, AccessTools.Method(ui, "OnGUIAppLauncherReady"), nameof(SystemHeatButtonPrefix), null);
        }

        private static bool SystemHeatButtonPrefix() => !HighLogic.LoadedSceneIsEditor;

        // ------------------------------------------------------------------ test build: no saves outside mcp_*

        /// <summary>
        /// Test build only (Settings.TestBuild): every GamePersistence.SaveGame overload (persistent, quicksave,
        /// McpBridge's autoload, KCT backups) is refused for a save folder not named mcp_*. A career loaded with the
        /// patch before its save migration would otherwise be written without its SystemHeat tanks' state.
        /// </summary>
        private static void PatchSaveGuard(Harmony harmony)
        {
            if (!Settings.TestBuild)
                return;
            int n = 0;
            foreach (MethodInfo m in typeof(GamePersistence).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != nameof(GamePersistence.SaveGame))
                    continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length < 3 || p[p.Length - 2].ParameterType != typeof(string) || p[p.Length - 1].ParameterType != typeof(SaveMode))
                    continue;
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(Patches), nameof(SavePrefix)));
                n++;
            }
            if (n == 0)
                Log.Error("test build: no GamePersistence.SaveGame overload found — saving is NOT guarded; do not load a career with this build");
            else
                Log.Info($"test build: saving refused outside mcp_* save folders ({n} SaveGame overloads patched)");
        }

        private static bool SavePrefix(object[] __args, ref string __result)
        {
            string folder = __args.Length >= 2 ? __args[__args.Length - 2] as string : null;
            if (Settings.IsTestFolder(folder))
                return true;
            string file = __args.Length >= 3 ? __args[__args.Length - 3] as string : "?";
            Log.Warning($"test build: save '{folder}/{file}' refused (only mcp_* saves can be written with this build)");
            ScreenMessages.PostScreenMessage(Localizer.Format("#CryoCooling_SaveRefused", folder), 8f, ScreenMessageStyle.UPPER_CENTER);
            __result = string.Empty;
            return false;
        }

        // ------------------------------------------------------------------ the tank's window (cooling step 5)

        /// <summary>
        /// ModuleCryoTank.Update shows its BoiloffStatus and CoolingStatus lines every frame, and Kerbalism fills them
        /// every step in its own words ("Insulated", "-0.123/s"). Where the guard shows its own lines (Kerbalism runs the
        /// tank: KerbalismRunsTank; its boiloff known), the guard's own "Spend" and "Boiloff" lines replace them (CryoPowerGuard.UpdateTankLines), worded like
        /// the KSPIE cryostat's: hidden after each Update. The Enable/Disable buttons stay.
        /// </summary>
        private static void PatchTankWindow(Harmony harmony)
        {
            if (TankAccess.ModuleType == null)
            {
                Log.Warning("SimpleBoiloff.ModuleCryoTank not found: the CryoTanks tank window is left as it is");
                return;
            }
            if (AccessTools.Field(TankAccess.ModuleType, "BoiloffStatus") == null || AccessTools.Field(TankAccess.ModuleType, "CoolingStatus") == null)
            {
                Log.Warning("ModuleCryoTank has no BoiloffStatus / CoolingStatus field (CryoTanks changed?): the tank window is left as it is");
                return;
            }
            Patch(harmony, AccessTools.Method(TankAccess.ModuleType, "Update"), null, nameof(TankUpdatePostfix));
        }

        private static void TankUpdatePostfix(PartModule __instance)
        {
            try
            {
                if (!HighLogic.LoadedSceneIsFlight || __instance.part == null)
                    return;
                // only where the guard shows its own lines instead (Kerbalism runs this tank, its spec is known)
                CryoPowerGuard guard = __instance.part.FindModuleImplementing<CryoPowerGuard>();
                if (guard == null || !guard.ShowsTankLines)
                    return;
                BaseField boiloffStatus = __instance.Fields["BoiloffStatus"];
                BaseField coolingStatus = __instance.Fields["CoolingStatus"];
                if (boiloffStatus != null) boiloffStatus.guiActive = false;
                if (coolingStatus != null) coolingStatus.guiActive = false;
            }
            catch (Exception e)
            {
                Log.ErrorOnce("tank window " + e.GetType().Name, $"hiding the CryoTanks tank lines failed: {e}");
            }
        }

        // ------------------------------------------------------------------

        private static void Patch(Harmony harmony, MethodInfo target, string prefix, string postfix)
        {
            if (target == null)
            {
                Log.Warning($"patch target for {prefix ?? postfix} not found: that part of the mod is off");
                return;
            }
            harmony.Patch(target,
                prefix: prefix == null ? null : new HarmonyMethod(typeof(Patches), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(Patches), postfix));
            Log.Info($"patched {target.DeclaringType?.FullName}.{target.Name}");
        }
    }
}
