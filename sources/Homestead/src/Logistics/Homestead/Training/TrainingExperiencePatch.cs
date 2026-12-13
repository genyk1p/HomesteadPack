using System;
using HarmonyLib;
using UnityEngine;

namespace Homestead.Training
{
    /// <summary>
    /// Stock experience counts, per celestial body, only the best entry of a kerbal's logs, and stock training
    /// entries (Training1..5) are booked to Kerbin. A trained kerbal would then earn nothing for flying around
    /// Kerbin, and stock SetExperienceLevel even wipes the career log. The player wants training stars as a base
    /// with all flight experience on top, as if from zero. Homestead's training entries target "Homestead",
    /// which is not a body (stock skips them), and this postfix adds the XP of the trained level on top.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class TrainingExperiencePatch : MonoBehaviour
    {
        private void Awake()
        {
            try
            {
                var harmony = new Harmony("Homestead.Training");
                var target = AccessTools.Method(typeof(ProtoCrewMember), nameof(ProtoCrewMember.CalculateExperiencePoints),
                    new[] { typeof(GameParameters), typeof(Game.Modes) });
                if (target == null)
                {
                    Debug.LogError("[Homestead] training: ProtoCrewMember.CalculateExperiencePoints not found, training stars will not count");
                    return;
                }
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(TrainingExperiencePatch), nameof(Postfix)));
                Debug.Log("[Homestead] training: patched ProtoCrewMember.CalculateExperiencePoints, training stars add to flight experience");
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] training: patch failed, training stars will not count: " + e);
            }
            finally
            {
                Destroy(this);
            }
        }

        public static void Postfix(ProtoCrewMember __instance, ref float __result)
        {
            // 99999 = experience turned off in the difficulty settings: everyone is level 5 already.
            if (__result >= 99999f)
                return;
            var level = TrainingRules.TrainedLevel(__instance);
            if (level > 0)
                __result += TrainingRules.Threshold(level);
        }
    }
}
