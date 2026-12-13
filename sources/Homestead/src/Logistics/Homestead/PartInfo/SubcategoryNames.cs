using System;
using HarmonyLib;
using KSP.Localization;
using Homestead.PartInfo.Core;
using KSP.UI.Screens;
using UnityEngine;

namespace Homestead.PartInfo
{
    /// <summary>
    /// 13а (todo/dev-next-2026-11-15.md; player's screenshot 5PLrfdA8Xe.jpg, «нет переводов»): Filter Extensions names the part
    /// subcategories of the editor in English («Electrical», «KSPIE Storage»). A Harmony prefix on the game's
    /// PartCategorizer.AddCustomSubcategoryFilter (what FE and other mods call for each subcategory) replaces only the shown name
    /// (subFilterdisplayName) when Homestead's localization has a key for it (<see cref="SubcategoryKeys.Key"/>,
    /// Localization/*-fe-names.cfg, written by tools/gen_fe_names.py); the internal name (subFilterName), by which FE's categories
    /// find their subcategories, stays. FE's own FilterRename is not used: it renames a subcategory but not the lists of its
    /// categories, which then lose it (checked in the game: «Filter by Function: No subcategories valid»). A language without the
    /// keys keeps the names as they are. Filter Extensions is not changed.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class SubcategoryNames : MonoBehaviour
    {
        static bool failed;

        void Start()
        {
            try
            {
                var method = AccessTools.Method(typeof(PartCategorizer), nameof(PartCategorizer.AddCustomSubcategoryFilter));
                if (method == null)
                {
                    Debug.LogWarning("[Homestead] part subcategories: PartCategorizer.AddCustomSubcategoryFilter not found, names stay in English");
                    return;
                }
                new Harmony("Homestead.PartInfo").Patch(method, prefix: new HarmonyMethod(typeof(SubcategoryNames), nameof(Prefix)));
                Debug.Log("[Homestead] part subcategories: shown names from Homestead's localization");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] part subcategories: names not translated: {e}");
            }
        }

        static void Prefix(string subFilterName, ref string subFilterdisplayName)
        {
            if (failed) return;
            try
            {
                string shown = Translated(subFilterdisplayName) ?? Translated(subFilterName);
                if (shown != null) subFilterdisplayName = shown;
            }
            catch (Exception e)
            {
                failed = true;   // once is enough: the names stay as the mod gave them
                Debug.LogError($"[Homestead] part subcategories: name of «{subFilterName}» not translated (names stay as they are from now on): {e}");
            }
        }

        /// <summary>FE makes the first subcategory of a tab with «all = true» itself, «All parts in &lt;tab&gt;»
        /// (FilterExtensions.decompiled.cs ~491): not a config node, so it has one key with the tab's name as its argument.</summary>
        const string AllPartsIn = "All parts in ";

        static string Translated(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (name.StartsWith(AllPartsIn, StringComparison.Ordinal))
                return Localizer.TryGetStringByTag(SubcategoryKeys.AllPartsInKey, out string all) && !string.IsNullOrEmpty(all)
                    ? Localizer.Format(SubcategoryKeys.AllPartsInKey, name.Substring(AllPartsIn.Length))
                    : null;
            return Localizer.TryGetStringByTag(SubcategoryKeys.Key(name), out string text) && !string.IsNullOrEmpty(text) ? text : null;
        }
    }
}
