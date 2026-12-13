using System;
using System.Reflection;
using Homestead.PartInfo.Core;
using UnityEngine;

namespace Homestead.PartInfo
{
    /// <summary>
    /// Takes the gender marks the game leaves in sight off the part tooltips and KSP Community Fixes' part menu group
    /// (<see cref="GenderTags"/>; todo/ru-sickbay-gender-tz.md). Once a session, at the moment of ConfigureRates (after Kerbalism
    /// rebuilt the infos — an earlier pass would be wiped): every part's infos (the module ones, the summary, the resources), and
    /// the static title KSP Community Fixes took for the group «Деталь» when it loaded (PAWStockGroups.partGroupTitle; read by
    /// name — without the mod or the field, nothing to do). Each part menu built after this has the title without the mark.
    /// </summary>
    internal static class StrayGenderTags
    {
        const string KspcfGroups = "KSPCommunityFixes.PAWStockGroups";

        public static void Run()
        {
            try
            {
                int texts = 0;
                foreach (var ap in PartLoader.LoadedPartsList)
                {
                    if (ap == null) continue;
                    texts += Fix(ref ap.moduleInfo) + Fix(ref ap.resourceInfo);
                    if (ap.moduleInfos != null)
                        foreach (var info in ap.moduleInfos)
                            if (info != null)
                                texts += Fix(ref info.info) + Fix(ref info.primaryInfo);
                    if (ap.resourceInfos != null)
                        foreach (var info in ap.resourceInfos)
                            if (info != null)
                                texts += Fix(ref info.info) + Fix(ref info.primaryInfo);
                }
                Debug.Log($"[Homestead] part info: gender marks taken off {texts} tooltip texts");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] part info: gender marks not taken off the tooltips: {e}");
            }
            try
            {
                var groups = HarmonyLib.AccessTools.TypeByName(KspcfGroups);
                var field = groups == null ? null : groups.GetField("partGroupTitle", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (field?.FieldType == typeof(string) && field.GetValue(null) is string title)
                {
                    string fixedTitle = GenderTags.StripAll(title);
                    if (fixedTitle != title)
                    {
                        field.SetValue(null, fixedTitle);
                        Debug.Log($"[Homestead] part info: KSP Community Fixes' part menu group «{title}» → «{fixedTitle}»");
                    }
                }
                else if (groups != null)
                    Debug.LogWarning($"[Homestead] part info: {KspcfGroups}.partGroupTitle not found — its group title kept as it is");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] part info: KSP Community Fixes' part menu group title not fixed: {e}");
            }
        }

        static int Fix(ref string s)
        {
            string fixedText = GenderTags.StripAll(s);
            if (ReferenceEquals(fixedText, s) || fixedText == s) return 0;
            s = fixedText;
            return 1;
        }
    }
}
