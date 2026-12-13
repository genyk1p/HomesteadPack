using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KERBALISM;
using KSP.Localization;
using UnityEngine;

namespace MonitorFilterSave
{
    /// <summary>
    /// Section «КОРАБЛЬ» at the end of the «КОНФИГ» tab of Kerbalism's vessel panel (the monitor and the vessel window share it;
    /// todo/vessel-delete-tz.md): one row «delete vessel from the game». A click opens a stock confirmation window with the
    /// vessel, its situation and its crew; «Delete» removes the vessel the way the tracking station's «Terminate» does
    /// (SpaceTracking.OnVesselDeleteConfirm, Assembly-CSharp.full.cs:1241617): onVesselTerminated, every kerbal aboard
    /// StartRespawnPeriod (missing — for good unless the game's «missing crews respawn» is on), the vessel's GameObject destroyed
    /// (Vessel.OnDestroy: onVesselDestroy, then out of FlightGlobals), and outside flight the game saved to persistent. No money
    /// back. Kerbalism drops the vessel on onVesselTerminated (its kerbals, caches); onVesselWillDestroy is NOT sent, as by the
    /// stock «Terminate» (Kerbalism would reset its kerbal data on it, KerbinNuclearBan would count a crash). Our mods hold no
    /// event-kept reference: Homestead's trials and the others look the vessels up in FlightGlobals (todo/vessel-delete-tz.md,
    /// «Ход реализации»). The scenes' own pictures of the vessel are refreshed by hand: the tracking station's list
    /// (<see cref="RefreshTrackingStation"/>) and the Space Center's markers (<see cref="RefreshSpaceCenterMarkers"/>). Kerbalism is not changed: a Harmony postfix after
    /// <c>VesselConfig.Config(Panel, Vessel)</c>. Not found (Kerbalism changed) — one warning, no section.
    /// Refused: the vessel the player flies (it is the active one) and, in flight, any loaded vessel (decided by the developer:
    /// a loaded vessel lives in physics next to the active one; removing it from the stock code is the tracking station's case
    /// only, where nothing is loaded).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class VesselDelete : MonoBehaviour
    {
        private static bool _patched, _renderFailed;

        private static string L(string key, params object[] args) => Localizer.Format("#MonitorFilterSave_Delete_" + key, args);

        public void Start()
        {
            DontDestroyOnLoad(this);
            try
            {
                MethodInfo method = AccessTools.Method(typeof(VesselConfig), "Config", new[] { typeof(Panel), typeof(Vessel) });
                if (method == null)
                {
                    Log.Warning("vessel delete: Kerbalism's VesselConfig.Config(Panel, Vessel) not found (Kerbalism changed?) — no section «Vessel»");
                    return;
                }
                new Harmony("MonitorFilterSave.VesselDelete").Patch(method, postfix: new HarmonyMethod(typeof(VesselDelete), nameof(ConfigPostfix)));
                _patched = true;
                Log.Info("vessel delete: section «Vessel» at the end of the «Config» tab");
            }
            catch (Exception e)
            {
                Log.Error($"vessel delete: not patched, no section: {e}");
            }
        }

        private static void ConfigPostfix(Panel p, Vessel v)
        {
            if (!_patched || _renderFailed || p == null || v == null)
                return;
            try
            {
                Render(p, v);
            }
            catch (Exception e)
            {
                _renderFailed = true;   // drawn every frame: once in the log, the panel keeps working without the section
                Log.Error($"vessel delete: section not drawn (off until the game restarts): {e}");
            }
        }

        private static void Render(Panel p, Vessel v)
        {
            // Config looks the vessel up again and draws nothing for one Kerbalism does not simulate: the same here.
            v = FlightGlobals.FindVessel(v.id);
            if (v == null || !v.KerbalismData().IsSimulated)
                return;
            p.AddSection(L("Section"));
            string refusal = Refusal(v, out string tip);
            if (refusal == null)
            {
                Guid id = v.id;
                p.AddContent(L("Row"), Lib.Color(L("Button"), Lib.Kolor.Red), L("RowTip"), () => SafeAsk(id));
            }
            else
                p.AddContent(L("Row"), Lib.Color(refusal, Lib.Kolor.DarkGrey), tip);
        }

        /// <summary>Why this vessel cannot be deleted now (short, for the row), or null; <paramref name="tip"/> — in full.</summary>
        public static string Refusal(Vessel v, out string tip)
        {
            tip = null;
            if (!HighLogic.LoadedSceneIsFlight)
                return null;
            if (v == FlightGlobals.ActiveVessel)
            {
                tip = L("ActiveTip");
                return L("Active");
            }
            if (v.loaded)
            {
                tip = L("LoadedTip");
                return L("Loaded");
            }
            return null;
        }

        /// <summary>The row's click. Kerbalism runs the click callbacks inside its render and forgets them only when all succeed: an
        /// exception here would run the click again every frame and break the panel — caught, logged, said on the screen.</summary>
        private static void SafeAsk(Guid id)
        {
            try
            {
                Ask(id);
            }
            catch (Exception e)
            {
                Log.Warning($"vessel delete: the confirmation window not opened: {e}");
                ScreenMessages.PostScreenMessage(L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        /// <summary>The confirmation window of the row's click (public: the same call for tests through MCP). False when the
        /// vessel is gone or cannot be deleted now (then a screen message says why).</summary>
        public static bool Ask(Guid id)
        {
            Vessel v = FlightGlobals.FindVessel(id);
            if (v == null)
            {
                ScreenMessages.PostScreenMessage(L("Gone"), 5f, ScreenMessageStyle.UPPER_CENTER);
                return false;
            }
            string refusal = Refusal(v, out string tip);
            if (refusal != null)
            {
                ScreenMessages.PostScreenMessage(tip, 5f, ScreenMessageStyle.UPPER_CENTER);
                return false;
            }
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("MonitorFilterSaveDeleteVessel", Text(v), L("Title"), HighLogic.UISkin,
                    new DialogGUIButton(L("Confirm"), () => Delete(id)),
                    new DialogGUIButton(L("Cancel"), () => { })),
                false, HighLogic.UISkin);
            return true;
        }

        /// <summary>The window's text: the question, the situation and the crew indented, then what deleting does.</summary>
        private static string Text(Vessel v)
        {
            const string indent = "    ";
            var lines = new List<string> { L("Question", v.GetDisplayName()), "", indent + Vessel.GetSituationString(v) };
            List<ProtoCrewMember> crew = v.GetVesselCrew();
            if (crew.Count == 0)
                lines.Add(indent + L("NoCrew"));
            lines.Add("");
            if (crew.Count > 0)
            {
                lines.Add(v.isEVA ? L("CrewEva") : L("Crew", crew.Count));
                foreach (ProtoCrewMember c in crew)
                    lines.Add(indent + c.displayName);
                GameParameters.DifficultyParams d = HighLogic.CurrentGame?.Parameters?.Difficulty;
                lines.Add(d != null && d.MissingCrewsRespawn
                    ? L("CrewBack", Lib.HumanReadableDuration(d.RespawnTimer))
                    : L("CrewLost"));
                lines.Add("");
            }
            lines.Add(L("Gone1"));
            lines.Add(L("Gone2"));
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>
        /// Remove the vessel as the tracking station's «Terminate» does (see the class). Public: the same call for tests through
        /// MCP. Checks again (the window may stay open while the situation changes). An error leaves a warning in KSP.log and a
        /// screen message; whatever happened before it stays (the events may have been sent).
        /// </summary>
        public static bool Delete(Guid id)
        {
            Vessel v = FlightGlobals.FindVessel(id);
            if (v == null)
            {
                ScreenMessages.PostScreenMessage(L("Gone"), 5f, ScreenMessageStyle.UPPER_CENTER);
                return false;
            }
            if (Refusal(v, out string tip) != null)
            {
                ScreenMessages.PostScreenMessage(tip, 5f, ScreenMessageStyle.UPPER_CENTER);
                return false;
            }
            string name = v.GetDisplayName();
            try
            {
                GameEvents.onVesselTerminated.Fire(v.protoVessel);
                foreach (ProtoCrewMember c in v.GetVesselCrew())
                {
                    Log.Info($"vessel delete: crew member {c.name} is lost");
                    c.StartRespawnPeriod();
                }
                DestroyImmediate(v.gameObject);
                RefreshTrackingStation();
                RefreshSpaceCenterMarkers();
                if (!HighLogic.LoadedSceneIsFlight)
                    GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
                Log.Info($"vessel delete: «{name}» ({id}) deleted in {HighLogic.LoadedScene}");
                ScreenMessages.PostScreenMessage(L("Deleted", name), 5f, ScreenMessageStyle.UPPER_CENTER);
                return true;
            }
            catch (Exception e)
            {
                Log.Warning($"vessel delete: «{name}» ({id}) not deleted: {e}");
                ScreenMessages.PostScreenMessage(L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                return false;
            }
        }

        /// <summary>The tracking station's list on the left: SpaceTracking.onVesselDestroyed rebuilds it, but Vessel.OnDestroy sends
        /// onVesselDestroy before the vessel leaves FlightGlobals, so that rebuild still lists it; built again here, as the stock
        /// «Terminate» does after the destruction (buildVesselsList, by reflection).</summary>
        private static void RefreshTrackingStation()
        {
            if (HighLogic.LoadedScene != GameScenes.TRACKSTATION)
                return;
            var ts = FindObjectOfType<KSP.UI.Screens.SpaceTracking>();
            MethodInfo build = typeof(KSP.UI.Screens.SpaceTracking).GetMethod("buildVesselsList", BindingFlags.NonPublic | BindingFlags.Instance);
            if (ts == null || build == null)
            {
                Log.Warning("vessel delete: tracking station list not rebuilt (SpaceTracking.buildVesselsList not found) — it shows the vessel until the scene changes");
                return;
            }
            build.Invoke(ts, null);
        }

        private static readonly FieldInfo KscMarkers =
            typeof(KSP.UI.Screens.KSCVesselMarkers).GetField("markers", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>The Space Center's «Fly / Recover» markers over the vessels on Kerbin are rebuilt only on onVesselWillDestroy, which
        /// is not sent: a deleted vessel's marker would stay with buttons acting on the deleted vessel. Rebuilt here from the live
        /// vessels (KSCVesselMarkers.RefreshMarkers, as the stock recovery does) — but not while a building is open: its screen has
        /// cleared the markers, they come back from the live vessels when it closes, and a rebuild now would draw them over it.</summary>
        private static void RefreshSpaceCenterMarkers()
        {
            if (HighLogic.LoadedScene != GameScenes.SPACECENTER || KSP.UI.Screens.KSCVesselMarkers.fetch == null)
                return;
            var k = KSP.UI.Screens.KSCVesselMarkers.fetch;
            if (KscMarkers?.GetValue(k) is System.Collections.ICollection shown && shown.Count == 0)
                return;
            k.RefreshMarkers();
        }
    }
}
