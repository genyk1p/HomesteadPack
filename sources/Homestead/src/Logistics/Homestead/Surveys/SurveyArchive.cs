using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Homestead.Surveys
{
    /// <summary>
    /// todo/survey-timed-tz.md п. 8.12 (слово игрока 2026-11-28 — «зарегистрировать в этой штуке», a row in the list like BEEP and
    /// DING): Kerbalism's «Архив науки» lists an experiment only for the modules it knows (its Experiment, ModuleScienceExperiment…),
    /// so the biome survey — a Homestead module — would be hidden by the default filters and have no text on the right. Harmony
    /// postfixes on ScienceArchiveWindow.UpdateResearchedFilter / UpdateVesselFilter (private static; Kerbalism found by name, not
    /// changed): the survey counts as researched when a part with the survey module is purchased, as on the vessel when the
    /// vessel has one; its ExperimentInfo.ModuleInfo (a private setter) gets the scanner's own info (time, power, the file).
    /// Without Kerbalism or with its members changed — one line in KSP.log, the archive as it is.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class SurveyArchive : MonoBehaviour
    {
        const string Log = "[Homestead] survey archive: ";

        static FieldInfo _researched, _onVessel, _vesselParts;
        static PropertyInfo _moduleInfo;
        static MethodInfo _expInfo;
        static readonly HashSet<string> Said = new HashSet<string>();

        void Start()
        {
            try
            {
                var window = AccessTools.TypeByName("KERBALISM.ScienceArchiveWindow");
                if (window == null)
                {
                    Debug.Log(Log + "no Kerbalism — nothing to add");
                    return;
                }
                var researchedFilter = AccessTools.Method(window, "UpdateResearchedFilter");
                var vesselFilter = AccessTools.Method(window, "UpdateVesselFilter");
                _researched = AccessTools.Field(window, "researchedExpInfos");
                _onVessel = AccessTools.Field(window, "vesselExpInfos");
                _vesselParts = AccessTools.Field(window, "vesselParts");
                _moduleInfo = AccessTools.Property(AccessTools.TypeByName("KERBALISM.ExperimentInfo"), "ModuleInfo");
                _expInfo = AccessTools.Method(AccessTools.TypeByName("KERBALISM.ScienceDB"), "GetExperimentInfo", new[] { typeof(string) });
                if (researchedFilter == null || vesselFilter == null || _researched == null || _onVessel == null || _vesselParts == null ||
                    _moduleInfo?.GetSetMethod(true) == null || _expInfo == null)
                {
                    Debug.LogWarning(Log + "ScienceArchiveWindow's filters, ExperimentInfo.ModuleInfo or ScienceDB.GetExperimentInfo not " +
                                     "found (Kerbalism changed?) — the biome survey is not listed in the archive");
                    return;
                }
                var harmony = new Harmony("Homestead.SurveyArchive");
                harmony.Patch(researchedFilter, postfix: new HarmonyMethod(typeof(SurveyArchive), nameof(ResearchedPostfix)));
                harmony.Patch(vesselFilter, postfix: new HarmonyMethod(typeof(SurveyArchive), nameof(VesselPostfix)));
                Debug.Log(Log + "the biome survey is listed in Kerbalism's science archive");
            }
            catch (Exception e)
            {
                Debug.LogError(Log + "not patched — the biome survey is not listed in the archive: " + e);
            }
        }

        static void Once(string key, Exception e)
        {
            if (Said.Count < 20 && Said.Add(key + e.GetType().Name))
                Debug.LogError(Log + key + " failed (logged once): " + e);
        }

        static object Info() => _expInfo.Invoke(null, new object[] { SurveyScience.ExperimentId });

        static void Add(FieldInfo set, object info)
        {
            var collection = set.GetValue(null);
            var add = collection?.GetType().GetMethod("Add");
            if (add == null)
            {
                if (Said.Count < 20 && Said.Add("add " + set.Name))
                    Debug.LogError(Log + $"ScienceArchiveWindow.{set.Name} is null or has no Add (Kerbalism changed?) — the survey not listed");
                return;
            }
            add.Invoke(collection, new[] { info });
        }

        static bool IsSurveyor(AvailablePart ap) => ap?.partPrefab != null && ap.partPrefab.FindModuleImplementing<Homestead_SurveyModule>() != null;

        /// <summary>«только изученные»: a purchased part with the survey module (or one without a tech node); and the text on the right.</summary>
        static void ResearchedPostfix()
        {
            try
            {
                var info = Info();
                if (info == null) return;
                var parts = PartLoader.LoadedPartsList?.Where(IsSurveyor).ToList() ?? new List<AvailablePart>();
                if (parts.Count > 0 && string.IsNullOrEmpty(_moduleInfo.GetValue(info, null) as string))
                    _moduleInfo.SetValue(info, parts[0].partPrefab.FindModuleImplementing<Homestead_SurveyModule>().GetInfo(), null);
                if (parts.Any(ap => string.IsNullOrEmpty(ap.TechRequired) || ResearchAndDevelopment.PartModelPurchased(ap)))
                    Add(_researched, info);
            }
            catch (Exception e)
            {
                Once("the researched filter", e);
            }
        }

        /// <summary>«на этом корабле»: the vessel (in flight, or the editor's) has a part with the survey module.</summary>
        static void VesselPostfix()
        {
            try
            {
                if (!(_vesselParts.GetValue(null) is IEnumerable parts)) return;
                bool has = false;
                foreach (var p in parts)
                    if (p is Part part && part.FindModuleImplementing<Homestead_SurveyModule>() != null) { has = true; break; }
                if (!has) return;
                var info = Info();
                if (info != null) Add(_onVessel, info);
            }
            catch (Exception e)
            {
                Once("the vessel filter", e);
            }
        }
    }
}
