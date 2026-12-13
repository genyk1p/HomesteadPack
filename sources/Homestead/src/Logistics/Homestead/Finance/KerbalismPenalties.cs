using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Homestead.Finance
{
    /// <summary>
    /// Ф30 А (todo/finance-module-tz.md, Д-fin-4): Kerbalism takes reputation of its own — 100 for a kerbal its rules kill (life
    /// support, radiation), 30 for a breakdown from stress (Settings.KerbalDeathReputationPenalty,
    /// KerbalBreakdownReputationPenalty, read once from its config when the game loads). With the finance module on, a loss
    /// costs only ФН23 (−25 %, CrewBook) and a breakdown nothing: both are 0 while the module is on and Kerbalism's own values
    /// come back when it is switched off. Kerbalism is found by name; without it nothing is done.
    /// </summary>
    internal static class KerbalismPenalties
    {
        const string SettingsType = "KERBALISM.Settings";
        static bool tried;
        static FieldInfo death, breakdown;
        static float savedDeath, savedBreakdown;
        static bool zeroed;

        public static void Apply(bool financeOn)
        {
            try
            {
                if (!tried)
                {
                    tried = true;
                    var type = AssemblyLoader.loadedAssemblies
                        .Where(a => a.name == "Kerbalism" || a.assembly.GetName().Name.StartsWith("Kerbalism", StringComparison.Ordinal))
                        .Select(a => a.assembly.GetType(SettingsType, false))
                        .FirstOrDefault(t => t != null);
                    if (type == null) return;   // no Kerbalism: nothing to switch off
                    death = type.GetField("KerbalDeathReputationPenalty", BindingFlags.Public | BindingFlags.Static);
                    breakdown = type.GetField("KerbalBreakdownReputationPenalty", BindingFlags.Public | BindingFlags.Static);
                    if (death == null || breakdown == null || death.FieldType != typeof(float) || breakdown.FieldType != typeof(float))
                    {
                        death = breakdown = null;
                        Debug.LogWarning("[Homestead] finance: Kerbalism's reputation penalties not found (its Settings changed?) — a kerbal " +
                                         "it kills costs its own penalty on top of ФН23");
                    }
                }
                if (death == null) return;
                if (financeOn && !zeroed)
                {
                    savedDeath = (float)death.GetValue(null);
                    savedBreakdown = (float)breakdown.GetValue(null);
                    death.SetValue(null, 0f);
                    breakdown.SetValue(null, 0f);
                    zeroed = true;
                    Debug.Log($"[Homestead] finance: Kerbalism's reputation penalties off (death {savedDeath}, breakdown {savedBreakdown} -> 0; Ф30 А)");
                }
                else if (!financeOn && zeroed)
                {
                    death.SetValue(null, savedDeath);
                    breakdown.SetValue(null, savedBreakdown);
                    zeroed = false;
                    Debug.Log($"[Homestead] finance: Kerbalism's reputation penalties back (death {savedDeath}, breakdown {savedBreakdown})");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] finance: Kerbalism's reputation penalties not switched ({(financeOn ? "off" : "back")}): {e}");
            }
        }
    }
}
