using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// Э5 (todo/eng-tz.md; rule ДП9): Kerbalism's engine failures (KerbalismEngineFailures, EngineFailures) count ignitions and
    /// burn time only while the FIRST engine module of the part burns — its IsRunning (KEF.cs:763-775) looks at the first entry
    /// of its private list «modules» (every ModuleEngines of the part, :182-186). A multi-mode engine (RAPIER in closed cycle)
    /// or a part with several engine modules burning in another module wore nothing. A Harmony postfix makes «running» any
    /// engine module of the part burning by KEF's own test: throttle above 0, ignited, thrust above 0 (:771).
    /// After a load KEF counts no ignition for 3 s (:225), so a vessel of an older save that loads with a second mode already
    /// burning gets no false ignition. KSP does not save with the throttle up, so such saves hardly exist. KEF is found by name: without it, or without the method or the field, nothing is patched and one line goes to
    /// KSP.log.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class EngineModesWear : MonoBehaviour
    {
        const string KefTypeName = "KERBALISM.EngineFailures.EngineFailures";
        static FieldInfo modulesField;
        static bool warned;

        void Start()
        {
            DontDestroyOnLoad(this);
            try
            {
                var kef = AccessTools.TypeByName(KefTypeName);
                if (kef == null)
                {
                    Debug.Log("[Homestead] engine modes: no Kerbalism engine failures (" + KefTypeName + ") — not patched");
                    return;
                }
                var isRunning = AccessTools.Method(kef, "IsRunning", Type.EmptyTypes);
                modulesField = AccessTools.Field(kef, "modules");
                if (isRunning == null || isRunning.ReturnType != typeof(bool) || modulesField == null
                    || !typeof(IEnumerable<PartModule>).IsAssignableFrom(modulesField.FieldType))
                {
                    Debug.LogWarning("[Homestead] engine modes: " + KefTypeName + " without IsRunning() or its «modules» list — " +
                                     "multi-mode engines wear only in their first mode");
                    return;
                }
                new Harmony("Homestead.EngineModes").Patch(isRunning,
                    postfix: new HarmonyMethod(typeof(EngineModesWear), nameof(IsRunningPostfix)));
                Debug.Log("[Homestead] engine modes: Kerbalism engine failures count every engine module of a part (Э5)");
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] engine modes: patch failed — multi-mode engines wear only in their first mode: " + e);
            }
        }

        static void IsRunningPostfix(PartModule __instance, ref bool __result)
        {
            if (__result) return;
            try
            {
                if (!(modulesField.GetValue(__instance) is IEnumerable<PartModule> modules)) return;
                foreach (var m in modules)
                {
                    if (m is ModuleEngines e && e.currentThrottle > 0f && e.EngineIgnited && e.resultingThrust > 0f)
                    {
                        __result = true;
                        return;
                    }
                }
            }
            catch (Exception e)
            {
                if (warned) return;
                warned = true;
                Debug.LogError("[Homestead] engine modes: " + __instance?.part?.partInfo?.name + ": " + e);
            }
        }
    }
}
