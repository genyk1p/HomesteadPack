using System;
using HarmonyLib;
using KSP.Localization;
using UnityEngine;

namespace CryoCooling
{
    /// <summary>
    /// Start-up at the main menu: settings, the CryoTanks module type, Harmony patches, game events.
    /// The MM patch (Patches/*.cfg) does the part changes; this assembly holds the cooling guard and the fixes that
    /// need code (todo/cooling-unification.md, step 3).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class Loader : MonoBehaviour
    {
        private const string HarmonyId = "CryoCooling";
        private static string _warnedFolder;

        private void Start()
        {
            try
            {
                Settings.Load();
                TankAccess.Init();
                Patches.Apply(new Harmony(HarmonyId));
                // KSP's EventData needs instance handlers (EvtDelegate reads the target's type: a static method
                // throws), and the handler object must outlive the main menu scene.
                DontDestroyOnLoad(this);
                GameEvents.onGameStateLoad.Add(OnGameStateLoad);
                GameEvents.onLevelWasLoadedGUIReady.Add(OnSceneReady);
            }
            catch (Exception e)
            {
                Log.Error($"start-up failed: {e}");
            }
        }

        /// <summary>A save was loaded: the measured batteries belong to another history.</summary>
        private void OnGameStateLoad(ConfigNode node) => VesselGuard.Clear();

        /// <summary>Test build in a save that is not a test save: tell the player that nothing will be saved.</summary>
        private void OnSceneReady(GameScenes scene)
        {
            if (!Settings.TestBuild || HighLogic.CurrentGame == null)
                return;
            if (scene != GameScenes.SPACECENTER && scene != GameScenes.FLIGHT && scene != GameScenes.TRACKSTATION && scene != GameScenes.EDITOR)
                return;
            string folder = HighLogic.SaveFolder;
            if (Settings.IsTestFolder(folder) || folder == _warnedFolder)
                return;
            _warnedFolder = folder;
            Log.Warning($"test build in save '{folder}': saving is refused");
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), "CryoCoolingTestBuild",
                Localizer.Format("#CryoCooling_TestBuildTitle"), Localizer.Format("#CryoCooling_TestBuildText", folder),
                Localizer.Format("#CryoCooling_Ok"), false, HighLogic.UISkin);
        }
    }
}
