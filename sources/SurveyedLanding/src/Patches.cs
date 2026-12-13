using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.Localization;
using MuMech;
using UnityEngine;

namespace SurveyedLanding
{
    /// <summary>Loads settings and installs the patches once the game database is ready.</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class Loader : MonoBehaviour
    {
        private void Start()
        {
            Settings.Load();
            PlaceFeature();
            Patches.Apply();
        }

        /// <summary>
        /// The tech tree part about the window and the ban (Parts/Feature.cfg; KSP's name turns its "_" into "."): its node is
        /// FeatureTech of Settings.cfg — the first node listed —, set here at the main menu before any game is loaded; empty, or
        /// the ban off (Enabled = false), — the part is hidden. No part (MechJeb not installed) — nothing to place. Out of the
        /// VAB's list always (<see cref="FeatureEditorFilter"/>).
        /// </summary>
        private static void PlaceFeature()
        {
            try
            {
                AvailablePart ap = PartLoader.getPartInfoByName("SurveyedLanding.Feature");
                if (ap == null)
                {
                    Log.Info("tech tree: no part SurveyedLanding.Feature (MechJeb not installed?)");
                    return;
                }
                string[] ids = (Settings.FeatureTech ?? "").Split(new[] { ' ', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                // the part tells about the ban: with the ban off (Enabled = false) it would tell an untruth
                if (ids.Length == 0 || !Settings.Enabled)
                {
                    ap.TechHidden = true;
                    Log.Info($"tech tree: SurveyedLanding.Feature hidden ({(ids.Length == 0 ? "FeatureTech empty" : "the ban is off")})");
                    return;
                }
                ap.TechHidden = false;
                ap.TechRequired = ids[0];
                Log.Info($"tech tree: SurveyedLanding.Feature in node {ids[0]}");
            }
            catch (Exception e)
            {
                Log.Warning($"tech tree: SurveyedLanding.Feature not placed — the tech tree shows it where its config says: {e}");
            }
        }
    }

    /// <summary>
    /// The «features» part (Parts/Feature.cfg) is not a part to build with: category = none keeps it out of the stock tabs, but
    /// Filter Extensions lists every part by its attach profile and the search finds it. An exclude filter of the editor's part
    /// list — as KSPIE keeps its hidden parts out (HideHiddenPartsFilter) — keeps it out of every tab and the search.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public class FeatureEditorFilter : MonoBehaviour
    {
        private void Start()
        {
            try
            {
                KSP.UI.Screens.EditorPartList.Instance.ExcludeFilters.AddFilter(
                    new EditorPartListFilter<AvailablePart>("SurveyedLanding feature", p => p?.name != "SurveyedLanding.Feature"));
                KSP.UI.Screens.EditorPartList.Instance.Refresh();
            }
            catch (Exception e)
            {
                Log.Warning($"tech tree: the «features» part not kept out of the editor's part list: {e}");
            }
        }
    }

    /// <summary>
    /// In flight: the window's spot search a few milliseconds each frame, and twice a second the watch over running
    /// autolandings (<see cref="Patches.Watch"/>).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class Searcher : MonoBehaviour
    {
        private const double BudgetMs = 4.0;
        private float _nextWatch;

        private void Update()
        {
            Sites.Current?.Step(BudgetMs);
            if (Time.realtimeSinceStartup < _nextWatch)
                return;
            _nextWatch = Time.realtimeSinceStartup + 0.5f;
            try { Patches.Watch(); }
            catch (Exception e) { Log.ErrorOnce("watch", $"autolanding watch failed: {e}"); }
        }

        // The survey may change before the next flight: count anew then.
        private void OnDestroy()
        {
            Sites.Current = null;
            Patches.Forget();
        }
    }

    /// <summary>
    /// The ban (Harmony, MechJeb itself unchanged): MechJeb's «Land at target» and MechJebTweaks' «Landing (Geny)» do not start
    /// for a target outside surveyed ground, and a target moved out of it during the landing is put back; MechJeb's «Land
    /// somewhere» lands at a surveyed spot instead (<see cref="Untargeted"/>).
    /// </summary>
    internal static class Patches
    {
        private const string HarmonyId = "genyk1p.SurveyedLanding";

        /// <summary>Patches that did not go in (KSP.log says why); the window shows them: the ban does not hold there.</summary>
        public static readonly List<string> Missing = new List<string>();

        private static Type _tweaks;
        private static MethodInfo _tweaksStop;

        public static void Apply()
        {
            var harmony = new Harmony(HarmonyId);
            Prefix(harmony, typeof(MechJebModuleLandingAutopilot), "LandAtPositionTarget", nameof(LandAtTargetPrefix), "MechJeb «Land at target»");
            Prefix(harmony, typeof(MechJebModuleLandingAutopilot), "LandUntargeted", nameof(LandSomewherePrefix), "MechJeb «Land somewhere»");

            // MechJebTweaks is optional: found by name, as it is a separate published mod.
            _tweaks = AccessTools.TypeByName("MechJebTweaks.Landing.LandingAutopilot");
            if (_tweaks == null)
            {
                if (AssemblyLoader.loadedAssemblies.Any(a => a.name == "MechJebTweaks"))
                {
                    Log.Warning("MechJebTweaks is loaded but has no MechJebTweaks.Landing.LandingAutopilot: «Landing (Geny)» is not checked");
                    Missing.Add("«Landing (Geny)»");
                }
                else
                    Log.Info("no MechJebTweaks: «Landing (Geny)» is not there to check");
                return;
            }
            Prefix(harmony, _tweaks, "Start", nameof(TweaksStartPrefix), "«Landing (Geny)»");
            try
            {
                MethodInfo reason = AccessTools.Method(_tweaks, "CannotStartReason", new[] { typeof(Vessel) });
                if (reason != null && reason.ReturnType == typeof(string))
                {
                    harmony.Patch(reason, postfix: new HarmonyMethod(typeof(Patches), nameof(TweaksReasonPostfix)));
                    Log.Info("patched MechJebTweaks LandingAutopilot.CannotStartReason");
                }
                else
                    Log.Warning("MechJebTweaks has no string LandingAutopilot.CannotStartReason(Vessel): its window does not say why «Landing (Geny)» refuses");
            }
            catch (Exception e) { Log.Error($"patch of MechJebTweaks CannotStartReason failed: {e}"); }
            _tweaksStop = AccessTools.Method(_tweaks, "Stop", new[] { typeof(string), typeof(bool) });
        }

        private static void Prefix(Harmony harmony, Type type, string name, string prefix, string what)
        {
            try
            {
                MethodInfo method = AccessTools.Method(type, name, new[] { typeof(object) });
                if (method == null)
                {
                    Log.Warning($"no {type.FullName}.{name}(object): {what} lands without the survey check");
                    Missing.Add(what);
                    return;
                }
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(Patches), prefix));
                Log.Info($"patched {type.FullName}.{name}");
            }
            catch (Exception e)
            {
                Log.Error($"patch of {type.FullName}.{name} failed, {what} lands without the survey check: {e}");
                Missing.Add(what);
            }
        }

        /// <summary>
        /// The survey problem of where the autopilot flies (geny — «Landing (Geny)», else MechJeb's landing); a failure of the
        /// check itself refuses too (said so on screen).
        /// </summary>
        private static string Check(MechJebCore core, bool geny)
        {
            try { return Survey.TargetProblem(core, false, geny); }
            catch (Exception e)
            {
                Log.Error($"target survey check failed: {e}");
                return Localizer.Format("#LOC_SurveyedLanding_CheckFailed");
            }
        }

        private static void Refuse(Vessel vessel, string who, string problem)
        {
            ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_SurveyedLanding_Refused", problem), 8f, ScreenMessageStyle.UPPER_CENTER);
            Log.Info($"{who} refused for {vessel?.vesselName}: {problem}");
        }

        private static bool LandAtTargetPrefix(MechJebModuleLandingAutopilot __instance)
        {
            string problem = Check(__instance.Core, false);
            if (problem == null)
            {
                Remember(__instance.Core, false);
                return true;
            }
            Refuse(__instance.Vessel, "MechJeb «Land at target»", problem);
            return false;
        }

        private static bool LandSomewherePrefix(MechJebModuleLandingAutopilot __instance, object controller)
        {
            Vessel vessel = __instance.Vessel;
            if (!Settings.Enabled || vessel == null || Survey.IsHome(vessel.mainBody) || !Survey.Ready)
                return true;
            // The Translatron's ABORT has already cut the thrust over the ground: refusing it, or sending the vessel away to a
            // spot, would crash it. An emergency lands straight down, as MechJeb does (decided by the developer).
            if (controller is MechJebModuleTranslatron)
            {
                Log.Info($"«land somewhere» of {vessel.vesselName} from the Translatron's abort: straight down, no spot search");
                return true;
            }
            try
            {
                Untargeted.Pick pick = Untargeted.Choose(vessel, __instance.Core, out string reason);
                if (pick == null)
                {
                    Refuse(vessel, "MechJeb «Land somewhere»", reason);
                    return false;
                }
                CelestialBody body = vessel.mainBody;
                string biome = Terrain.BiomeTitle(body, Terrain.BiomeAt(body, pick.Lat, pick.Lon));
                __instance.Core.Target.SetPositionTarget(body, pick.Lat, pick.Lon);
                string text = Localizer.Format(pick.Suborbital ? "#LOC_SurveyedLanding_PickedFall" : "#LOC_SurveyedLanding_PickedTrack",
                    biome, Fmt.LatLon(pick.Lat, pick.Lon), Fmt.Num(pick.Km, 1));
                if (pick.Note != null)
                    text += "\n" + pick.Note;
                ScreenMessages.PostScreenMessage(text, 8f, ScreenMessageStyle.UPPER_CENTER);
                Log.Info($"«land somewhere» of {vessel.vesselName}: {body.bodyName} {biome} {pick.Lat:F4}, {pick.Lon:F4}, " +
                         $"{pick.Km:F1} km from the {(pick.Suborbital ? "impact point" : "ground track")}");
                __instance.LandAtPositionTarget(controller);
            }
            catch (Exception e)
            {
                Log.Error($"«land somewhere» failed: {e}");
                Refuse(vessel, "MechJeb «Land somewhere»", Localizer.Format("#LOC_SurveyedLanding_CheckFailed"));
            }
            return false;
        }

        private static void TweaksReasonPostfix(Vessel vessel, ref string __result)
        {
            if (__result != null || vessel == null)
                return;
            string problem = Check(vessel.GetMasterMechJeb(), true);
            if (problem != null)
                __result = Localizer.Format("#LOC_SurveyedLanding_Refused", problem);
        }

        private static bool TweaksStartPrefix(ComputerModule __instance)
        {
            string problem = Check(__instance.Core, true);
            if (problem == null)
            {
                Remember(__instance.Core, true);
                return true;
            }
            Refuse(__instance.Vessel, "MechJebTweaks «Landing (Geny)»", problem);
            return false;
        }

        // ---------------------------------------------------------------- the watch over running landings

        private struct Place
        {
            public double Lat, Lon;
        }

        /// <summary>The last surveyed target of each landing that runs, to put back.</summary>
        private static readonly Dictionary<MechJebCore, Place> LastGood = new Dictionary<MechJebCore, Place>();

        /// <summary>
        /// MechJeb's landing steps and «Landing (Geny)» read the target again and again: the player can move it during the
        /// landing (the coordinates in Landing Guidance, «Pick on map», SCANsat's map). A target moved outside surveyed ground
        /// is put back to the last surveyed one — not the autopilot stopped: stopped over the ground the vessel would fall.
        /// Nothing to put back — the autopilot stops (its start did not see this target). Also switches MechJeb's landing
        /// prediction off again a minute after «land somewhere» switched it on.
        /// </summary>
        public static void Watch()
        {
            var running = new HashSet<MechJebCore>();
            if (Settings.Enabled && Survey.Ready)
                foreach (Vessel vessel in FlightGlobals.VesselsLoaded)
                {
                    if (vessel == null || Survey.IsHome(vessel.mainBody))
                        continue;
                    MechJebCore core = vessel.GetMasterMechJeb();
                    if (core == null)
                        continue;
                    MechJebModuleLandingAutopilot landing = core.Landing;
                    bool mechJeb = landing != null && landing.Enabled && landing.LandAtTarget;
                    ComputerModule tweaks = _tweaks != null ? core.GetComputerModule(_tweaks.Name) : null;
                    bool geny = tweaks != null && tweaks.GetType() == _tweaks && tweaks.Enabled;
                    if (!mechJeb && !geny)
                        continue;
                    running.Add(core);
                    string problem = (mechJeb ? Check(core, false) : null) ?? (geny ? Check(core, true) : null);
                    if (problem == null)
                    {
                        Remember(core, !mechJeb);
                        continue;
                    }
                    if (LastGood.TryGetValue(core, out Place back) && Survey.Problem(vessel.mainBody, back.Lat, back.Lon) == null)
                    {
                        core.Target.SetPositionTarget(vessel.mainBody, back.Lat, back.Lon);
                        ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_SurveyedLanding_TargetBack", problem), 8f, ScreenMessageStyle.UPPER_CENTER);
                        Log.Info($"landing of {vessel.vesselName}: the target moved outside surveyed ground ({problem}), put back to {back.Lat:F4}, {back.Lon:F4}");
                        continue;
                    }
                    if (mechJeb)
                        landing.StopLanding();
                    if (geny && _tweaksStop != null)
                        _tweaksStop.Invoke(tweaks, new object[] { Localizer.Format("#LOC_SurveyedLanding_Stopped", problem), true });
                    ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_SurveyedLanding_Stopped", problem), 8f, ScreenMessageStyle.UPPER_CENTER);
                    Log.Info($"landing of {vessel.vesselName} stopped: its target is outside surveyed ground ({problem}) and there is no surveyed one to put back");
                }
            foreach (MechJebCore gone in LastGood.Keys.Where(k => !running.Contains(k)).ToList())
                LastGood.Remove(gone);

            foreach (var on in Untargeted.PredictionsOn.Where(p => Time.realtimeSinceStartup - p.Value > 60f).ToList())
            {
                on.Key?.Users.Remove(Untargeted.PredictionUser);
                Untargeted.PredictionsOn.Remove(on.Key);
            }
        }

        /// <summary>
        /// The checked target of a landing that starts or runs, to put back if it is moved out of surveyed ground: at the start
        /// too, the watch comes only twice a second and the target can be moved right after the start.
        /// </summary>
        private static void Remember(MechJebCore core, bool geny)
        {
            if (core?.vessel == null || core.Target == null)
                return;
            Survey.TargetPlace(core, geny, out double lat, out double lon);
            LastGood[core] = new Place { Lat = lat, Lon = lon };
        }

        /// <summary>Leaving the flight scene: the MechJeb modules of this scene are gone.</summary>
        public static void Forget()
        {
            LastGood.Clear();
            Untargeted.PredictionsOn.Clear();
        }
    }
}
