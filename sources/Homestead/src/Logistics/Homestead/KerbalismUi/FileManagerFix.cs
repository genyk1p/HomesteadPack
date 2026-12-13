using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.KerbalismUi.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.KerbalismUi
{
    /// <summary>
    /// 13 (todo/dev-next-2026-11-15.md; player's screenshot jXGnIO8Ifk.jpg): Kerbalism's «Менеджер файлов» is 465 wide
    /// (FileManager.Fileman, Kerbalism.decompiled.cs ~57986), made for the English texts: the Russian names of data and
    /// situations wrap and run into the next rows. And the sample line said «нетслот» (Lib.HumanReadableSampleSize(int):
    /// Generic_NO + Generic_SLOT without a space, ~23942; «noslot» in English too) and «4 слотов» (one plural form for every
    /// count above 1). Two Harmony postfixes, Kerbalism found by name and not changed: the panel gets <see cref="Width"/>
    /// (Panel.Width only raises its least width, so a wider panel of Kerbalism's own stays as it is), and the slot count is
    /// written with the plural of the language («0 слотов», «1 слот», «2 слота», «5 слотов») — everywhere Kerbalism writes a slot
    /// count (the method has many callers: the hard drive's capacity in the part window, experiment info, the boarding message), only
    /// in a language with our texts (ru, en; another keeps Kerbalism's own text). Without Kerbalism, or with
    /// its members changed, one line in KSP.log and its window stays as it is.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class FileManagerFix : MonoBehaviour
    {
        /// <summary>Least width of the file manager panel, Kerbalism's own units (it scales them by its UI scale); was 465.</summary>
        const float Width = 620;

        static MethodInfo panelWidth, scaleWidth;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_KerbUi_" + key, args);

        void Start()
        {
            try
            {
                var asm = AssemblyLoader.loadedAssemblies
                    .FirstOrDefault(a => a.assembly.GetType("KERBALISM.FileManager", false) != null)?.assembly;
                if (asm == null)
                {
                    Debug.LogWarning("[Homestead] Kerbalism file manager: no Kerbalism, nothing to fix");
                    return;
                }
                var harmony = new Harmony("Homestead.KerbalismUi");
                PatchWidth(asm, harmony);
                PatchSlots(asm, harmony);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] Kerbalism file manager not fixed: {e}");
            }
        }

        static void PatchWidth(Assembly asm, Harmony harmony)
        {
            try
            {
                var panel = asm.GetType("KERBALISM.Panel", false);
                var fileman = panel == null ? null : asm.GetType("KERBALISM.FileManager", false)
                    ?.GetMethod("Fileman", BindingFlags.Public | BindingFlags.Static, null, new[] { panel, typeof(Vessel), typeof(bool) }, null);
                panelWidth = panel?.GetMethod("Width", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(float) }, null);
                scaleWidth = asm.GetType("KERBALISM.Styles", false)
                    ?.GetMethod("ScaleWidthFloat", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(float) }, null);
                if (fileman == null || panelWidth == null || scaleWidth == null || scaleWidth.ReturnType != typeof(float))
                    Debug.LogWarning("[Homestead] Kerbalism file manager: FileManager.Fileman, Panel.Width or Styles.ScaleWidthFloat not " +
                                     "found (Kerbalism changed?) — the panel keeps its width");
                else
                {
                    harmony.Patch(fileman, postfix: new HarmonyMethod(typeof(FileManagerFix), nameof(FilemanPostfix)));
                    Debug.Log($"[Homestead] Kerbalism file manager: panel at least {Width} wide (was 465)");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] Kerbalism file manager: panel width not patched: {e}");
            }
        }

        /// <summary>The slot counts are written by our keys: a language without them (Kerbalism has 9, Homestead ru and en)
        /// keeps Kerbalism's own text rather than showing the raw keys.</summary>
        static void PatchSlots(Assembly asm, Harmony harmony)
        {
            try
            {
                if (!Localizer.TryGetStringByTag("#LOC_Homestead_KerbUi_Slots1", out _) ||
                    !Localizer.TryGetStringByTag("#LOC_Homestead_KerbUi_Slots2", out _) ||
                    !Localizer.TryGetStringByTag("#LOC_Homestead_KerbUi_Slots5", out _))
                {
                    Debug.LogWarning($"[Homestead] Kerbalism file manager: no texts for the language {Localizer.CurrentLanguage} — slot counts as Kerbalism writes them");
                    return;
                }
                var slots = asm.GetType("KERBALISM.Lib", false)
                    ?.GetMethod("HumanReadableSampleSize", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(int) }, null);
                if (slots == null || slots.ReturnType != typeof(string))
                {
                    Debug.LogWarning("[Homestead] Kerbalism file manager: Lib.HumanReadableSampleSize(int) not found — slot counts as Kerbalism writes them");
                    return;
                }
                harmony.Patch(slots, postfix: new HarmonyMethod(typeof(FileManagerFix), nameof(SlotsPostfix)));
                Debug.Log("[Homestead] Kerbalism file manager: slot counts in the plural of the language");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] Kerbalism file manager: slot counts not patched: {e}");
            }
        }

        static bool widthFailed;

        static void FilemanPostfix(object p)
        {
            if (widthFailed || p == null) return;
            try
            {
                panelWidth.Invoke(p, new[] { scaleWidth.Invoke(null, new object[] { Width }) });
            }
            catch (Exception e)
            {
                widthFailed = true;   // drawn every frame: once is enough
                Debug.LogError($"[Homestead] Kerbalism file manager: panel width not set (it keeps its own from now on): {e}");
            }
        }

        static bool slotsFailed;

        static void SlotsPostfix(int slots, ref string __result)
        {
            if (slotsFailed) return;
            try
            {
                int n = Math.Max(0, slots);
                bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
                __result = L("Slots" + (ru ? Plural.Ru(n) : Plural.En(n)), n);
            }
            catch (Exception e)
            {
                slotsFailed = true;   // called every frame: once is enough, Kerbalism's text stays from now on
                Debug.LogError($"[Homestead] Kerbalism file manager: slot count not rewritten: {e}");
            }
        }
    }
}
