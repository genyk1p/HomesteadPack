using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>The chosen subtype of a B9PartSwitch switch of a part, by name (the mod may be missing). A switch is told by its moduleID,
    /// which B9 saves too: in a node or a snapshot it is «moduleID» and «currentSubtype» of the module.</summary>
    internal static class B9Switch
    {
        public const string ModuleName = "ModuleB9PartSwitch";
        /// <summary>The cells of the two batteries of our KSPIE build (todo/battery-tz.md, Т-Б6).</summary>
        public const string BatteryFill = "batteryFill";

        static bool warned;

        /// <summary>The live part's subtype of the switch <paramref name="id"/>, or null (no such switch).</summary>
        public static string Subtype(Part p, string id)
        {
            var pm = Find(p, id);
            return pm == null ? null : AccessTools.Property(pm.GetType(), "CurrentSubtypeName")?.GetValue(pm, null) as string;
        }

        /// <summary>The title of a subtype as the editor shows it, or its name.</summary>
        public static string Title(AvailablePart info, string id, string subtype)
        {
            try
            {
                var pm = Find(info?.partPrefab, id);
                if (pm != null && AccessTools.Field(pm.GetType(), "subtypes")?.GetValue(pm) is IEnumerable list)
                    foreach (object s in list)
                        if (AccessTools.Property(s.GetType(), "Name")?.GetValue(s, null) as string == subtype
                            && AccessTools.Field(s.GetType(), "title")?.GetValue(s) is string title && title.Length > 0)
                            return Localizer.Format(title);
            }
            catch (Exception e)
            {
                WarnOnce($"the title of the subtype {subtype} not read ({e.Message})");
            }
            return subtype;
        }

        static PartModule Find(Part p, string id)
        {
            if (p == null) return null;
            foreach (PartModule pm in p.Modules)
            {
                if (pm == null || pm.moduleName != ModuleName) continue;
                FieldInfo f = AccessTools.Field(pm.GetType(), "moduleID");
                if (f == null || AccessTools.Property(pm.GetType(), "CurrentSubtypeName") == null)
                {
                    WarnOnce("the module has no moduleID or CurrentSubtypeName — the choice of a switch is not read (tanks of maintenance materials in the " +
                             "editor, the cells of a battery in an edit)");
                    return null;
                }
                if (f.GetValue(pm) as string == id) return pm;
            }
            return null;
        }

        static void WarnOnce(string text)
        {
            if (warned) return;
            warned = true;
            Debug.LogWarning("[Homestead] B9PartSwitch: " + text);
        }
    }
}
