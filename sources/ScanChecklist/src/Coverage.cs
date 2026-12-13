using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ScanChecklist.Core;
using UnityEngine;

namespace ScanChecklist
{
    /// <summary>
    /// SCANsat's coverage and Research Bodies' discovered bodies, as they were when the player went into the editor.
    /// SCANsat's scenario (SCANcontroller) lives only in the space centre, flight and the tracking station (its KSPScenario:
    /// scenes 5, 7, 8): in the editor SCANUtil.GetCoverage finds no data and gives 0 for every body. So the numbers are read
    /// on the way in (<see cref="SceneWatch"/>: GameEvents.onGameSceneLoadRequested to the editor, the scenario still alive)
    /// and kept here; nothing scans in the editor, they stay true there. Research Bodies is read at the same moment.
    /// Both mods by name at run time (no hard reference): SCANsat missing — <see cref="Found"/> false, one line in KSP.log;
    /// Research Bodies missing or unreadable — every body is listed. The reflection is the one Homestead's survey milestones
    /// use (KSPMods/Homestead/src/Logistics/Homestead/Milestones/ScanSatBridge.cs, same author).
    /// </summary>
    public static class Coverage
    {
        static bool looked;
        static Func<int, CelestialBody, double> getCoverage;
        /// <summary>SCANsat's scenario object (SCANcontroller.controller) or null; null func — this SCANsat has no such
        /// property, coverage is read without the check.</summary>
        static Func<object> controller;

        /// <summary>Body name → coverage of each row of <see cref="ScanTypes.Rows"/>, %, in that order.</summary>
        static Dictionary<string, double[]> taken;
        static HashSet<string> discovered;

        /// <summary>SCANsat is there and its coverage can be read.</summary>
        public static bool Found
        {
            get
            {
                Look();
                return getCoverage != null;
            }
        }

        /// <summary>The numbers were read on the way into this editor visit.</summary>
        public static bool Taken => taken != null;

        static void Look()
        {
            if (looked) return;
            looked = true;
            try
            {
                var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "SCANsat")?.assembly;
                if (assembly == null)
                {
                    Log.Warning("SCANsat not found — the checklist window only says so");
                    return;
                }
                var method = assembly.GetType("SCANsat.SCANUtil")?.GetMethod("GetCoverage", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(int), typeof(CelestialBody) }, null);
                if (method == null || method.ReturnType != typeof(double))
                {
                    Log.Warning("SCANsat of another version (no SCANUtil.GetCoverage(int, CelestialBody)) — the checklist window only says so");
                    return;
                }
                getCoverage = (Func<int, CelestialBody, double>)Delegate.CreateDelegate(typeof(Func<int, CelestialBody, double>), method);
                var ctl = assembly.GetType("SCANsat.SCANcontroller")?.GetProperty("controller", BindingFlags.Public | BindingFlags.Static);
                if (ctl != null) controller = () => ctl.GetValue(null);
                else Log.Warning("SCANsat has no SCANcontroller.controller — coverage is read without checking its scenario is there");
                Log.Info("SCANsat found");
            }
            catch (Exception e)
            {
                getCoverage = null;
                Log.Warning($"SCANsat not readable — the checklist window only says so: {e}");
            }
        }

        /// <summary>
        /// Read every body's coverage and Research Bodies now: called when a scene asks for the editor. Only from a scene
        /// with SCANsat's scenario, and only while that scenario is there: without it SCANUtil.GetCoverage gives 0 for
        /// every body, which would read as «nothing scanned» (a body SCANsat simply has no data for is a true 0). A body
        /// that fails gets no numbers («нет данных» in its rows), the others still count. Research Bodies not ready at that
        /// moment — the list is asked live in the editor instead. Every way out without numbers says why in KSP.log;
        /// the old numbers are dropped first (they could belong to another save). «Revert to VAB / SPH» is the exception
        /// (<see cref="Reverting"/>): SCANsat's maps in memory still hold what the reverted flight scanned (they are read
        /// from the save again only in a scene with its scenario), so the numbers of the last visit to the editor are kept —
        /// the state before that launch, or older (a launch from the space centre): fewer done scans, never more.
        /// </summary>
        public static void Take()
        {
            if (reverting)
            {
                reverting = false;
                Log.Info(taken != null
                    ? "revert to the editor: SCANsat coverage kept from the last visit to the editor (the reverted flight's scans left out)"
                    : "revert to the editor: no earlier coverage to keep — the window shows no data");
                return;
            }
            taken = null;
            discovered = null;
            var scene = HighLogic.LoadedScene;
            if (scene != GameScenes.SPACECENTER && scene != GameScenes.FLIGHT && scene != GameScenes.TRACKSTATION)
            {
                Log.Warning($"editor entered from {scene}: SCANsat has no data there — coverage not read");
                return;
            }
            if (!Found || FlightGlobals.Bodies == null) return;
            try
            {
                if (controller != null && !(controller() is UnityEngine.Object ctl && ctl != null))
                {
                    Log.Warning($"SCANsat's scenario is not there in {scene} — coverage not read (the window shows no data)");
                    return;
                }
                var t = new Dictionary<string, double[]>();
                int failed = 0;
                foreach (var body in FlightGlobals.Bodies)
                {
                    if (body == null) continue;
                    var row = new double[ScanTypes.Rows.Length];
                    try
                    {
                        for (int i = 0; i < row.Length; i++)
                            row[i] = getCoverage(ScanTypes.Rows[i], body);
                    }
                    catch (Exception e)
                    {
                        for (int i = 0; i < row.Length; i++) row[i] = double.NaN;
                        if (failed++ == 0) Log.Warning($"SCANsat coverage of {body.bodyName} not read (its rows show no data): {e}");
                    }
                    t[body.bodyName] = row;
                }
                if (failed > 1) Log.Warning($"SCANsat coverage not read for {failed} bodies");
                taken = t;

                if (ResearchBodies.NotReady)
                    Log.Warning("Research Bodies not ready on the way into the editor — the window asks it there");
                else
                {
                    var d = new HashSet<string>();
                    foreach (var body in FlightGlobals.Bodies)
                        if (body != null && ResearchBodies.Discovered(body)) d.Add(body.bodyName);
                    discovered = d;
                }
            }
            catch (Exception e)
            {
                taken = null;
                discovered = null;
                Log.Warning($"SCANsat coverage not read on the way into the editor — the window shows no data: {e}");
            }
        }

        static bool reverting;

        /// <summary>The flight is being reverted to the editor (GameEvents.OnRevertToPrelaunchFlightState, fired by
        /// FlightDriver.RevertToPrelaunch before it asks for the editor scene): the next <see cref="Take"/> keeps the old
        /// numbers.</summary>
        public static void Reverting() => reverting = true;

        /// <summary>A scene other than the editor was asked for: a revert seen before it was not one to the editor.</summary>
        public static void NotReverting() => reverting = false;

        /// <summary>Forget the numbers (back in the main menu: another save may be loaded next).</summary>
        public static void Clear()
        {
            taken = null;
            discovered = null;
            reverting = false;
        }

        /// <summary>The coverage of one scan of a body, %; NaN when not read.</summary>
        public static double Of(CelestialBody body, int type)
        {
            if (taken == null || body == null || !taken.TryGetValue(body.bodyName, out var row)) return double.NaN;
            int i = Array.IndexOf(ScanTypes.Rows, type);
            return i < 0 ? double.NaN : row[i];
        }

        /// <summary>The body was discovered (<see cref="ResearchBodies"/>) when the numbers were read; without that reading — asked now
        /// (an undiscovered body is never listed just because the reading failed).</summary>
        public static bool Discovered(CelestialBody body) =>
            body != null && (discovered != null ? discovered.Contains(body.bodyName) : ResearchBodies.Discovered(body));
    }

    /// <summary>
    /// Is the body discovered. A mod that hides bodies by the stock's level of knowledge (Homestead's discovery) — the body whose
    /// name is not known is not shown. Research Bodies, when it is there, is asked itself: switched off — every body; a body it does
    /// not know — shown; Research Bodies not ready in this scene (its APIReady false) — not shown. Read by reflection:
    /// ResearchBodies.ResearchBodies .APIReady and .Enabled, ResearchBodies.Database.instance.CelestialBodies[body]
    /// (isResearched, ignore). A read that fails — every body shown, one warning a session. Copied from Homestead's
    /// ScanSatBridge.Discovered.
    /// </summary>
    static class ResearchBodies
    {
        static bool rbLooked, rbFailLogged;
        static Func<bool> rbEnabled, rbReady;
        static Func<CelestialBody, bool?> rbResearched;

        /// <summary>Research Bodies is there and switched on but not ready in this scene: <see cref="Discovered"/> would hide
        /// every body now.</summary>
        public static bool NotReady
        {
            get
            {
                Look();
                if (rbEnabled == null) return false;
                try
                {
                    return !rbReady() && rbEnabled();
                }
                catch (Exception)
                {
                    return false;   // Discovered logs the failure once and lists every body
                }
            }
        }

        public static bool Discovered(CelestialBody body)
        {
            Look();
            if (rbEnabled == null) return body.DiscoveryInfo == null || body.DiscoveryInfo.HaveKnowledgeAbout(DiscoveryLevels.Name);
            try
            {
                if (!rbReady()) return false;
                return !rbEnabled() || (rbResearched(body) ?? true);
            }
            catch (Exception e)
            {
                if (!rbFailLogged)
                {
                    rbFailLogged = true;
                    Log.Warning($"Research Bodies not readable for {body?.name} — the window lists every body: {e}");
                }
                return true;
            }
        }

        static void Look()
        {
            if (!rbLooked)
            {
                rbLooked = true;
                try
                {
                    var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "ResearchBodies")?.assembly;
                    var rbType = assembly?.GetType("ResearchBodies.ResearchBodies");
                    var enabled = rbType?.GetProperty("Enabled", BindingFlags.Public | BindingFlags.Static);
                    var ready = rbType?.GetField("APIReady", BindingFlags.Public | BindingFlags.Static);
                    var dbType = assembly?.GetType("ResearchBodies.Database");
                    var instance = dbType?.GetField("instance", BindingFlags.Public | BindingFlags.Static);
                    var bodies = dbType?.GetField("CelestialBodies", BindingFlags.Public | BindingFlags.Instance);
                    var infoType = assembly?.GetType("ResearchBodies.CelestialBodyInfo");
                    var researched = infoType?.GetField("isResearched");
                    var ignore = infoType?.GetField("ignore");
                    bool typesOk = enabled?.PropertyType == typeof(bool) && ready?.FieldType == typeof(bool)
                                   && researched?.FieldType == typeof(bool) && ignore?.FieldType == typeof(bool)
                                   && bodies != null && bodies.FieldType.IsGenericType
                                   && bodies.FieldType.GetGenericArguments()[0] == typeof(CelestialBody);
                    if (instance != null && typesOk)
                    {
                        rbReady = () => (bool)ready.GetValue(null);
                        rbEnabled = () => (bool)enabled.GetValue(null);
                        rbResearched = b =>
                        {
                            var db = instance.GetValue(null);
                            if (!(bodies.GetValue(db) is System.Collections.IDictionary map) || !map.Contains(b)) return null;
                            var info = map[b];
                            return (bool)researched.GetValue(info) || (bool)ignore.GetValue(info);
                        };
                        Log.Info("Research Bodies found — the window lists the bodies discovered");
                    }
                    else if (assembly != null)
                        Log.Warning("Research Bodies of another version — the window lists every body");
                }
                catch (Exception e)
                {
                    rbEnabled = null;
                    Log.Warning($"Research Bodies not readable — the window lists every body: {e}");
                }
            }
        }
    }

    /// <summary>Reads <see cref="Coverage"/> on the way into the editor; drops it in the main menu. One for the whole game
    /// (instance handlers: EventData.Add throws on a static one).</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class SceneWatch : MonoBehaviour
    {
        void Awake()
        {
            DontDestroyOnLoad(this);
            GameEvents.onGameSceneLoadRequested.Add(OnSceneRequested);
            GameEvents.OnRevertToPrelaunchFlightState.Add(OnRevert);
        }

        void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneRequested);
            GameEvents.OnRevertToPrelaunchFlightState.Remove(OnRevert);
        }

        void OnRevert(FlightState state) => Coverage.Reverting();

        void OnSceneRequested(GameScenes to)
        {
            if (to == GameScenes.EDITOR) Coverage.Take();
            else
            {
                // A revert to the launch pad (not the editor) fires the same event: no editor follows it.
                Coverage.NotReverting();
                if (to == GameScenes.MAINMENU) Coverage.Clear();
            }
        }
    }
}
