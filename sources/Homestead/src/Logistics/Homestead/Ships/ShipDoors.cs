using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Finance;
using Homestead.Finance.Core;
using Homestead.UI.Core;
using KSP.Localization;
using KSP.UI;
using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.Ships
{
    /// <summary>
    /// The one door all launches of the editor pass (todo/careerlog-tz.md К-0): a Harmony prefix on
    /// EditorLogic.launchVessel(string) — the launch button calls launchVessel() -> launchVessel(launchSiteName), the
    /// launch-site buttons of Making History launchVessel(siteName). It is in place from the first frame of the editor, so a
    /// click in the first seconds no longer slips past the list (the player's report 2026-11-15: the button was taken over
    /// only ~2 s after the editor loaded). Finance module off — the game's launch, as before; on — EditorLaunchDoors.Ask and
    /// never the game's launch, also when Ask fails: for a launch a failure would be a launch past the list.
    /// The MCP tool launch_craft (kRPC) does not come through here.
    /// </summary>
    internal static class EditorLaunchGate
    {
        /// <summary>The prefix is in place: the buttons are left to the game (they all end in launchVessel).</summary>
        public static bool Patched { get; private set; }

        public static void Apply(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(EditorLogic), "launchVessel", new[] { typeof(string) })
                ?? throw new MissingMethodException("EditorLogic.launchVessel(string) not found");
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(EditorLaunchGate), nameof(Prefix)));
            Patched = true;
            Debug.Log("[Homestead] ships: every launch of the editor queues the ship (Ф-11, К-0: prefix on EditorLogic.launchVessel)");
        }

        static bool Prefix(string siteName)
        {
            if (!Finances.Enabled) return FramesFit();
            try
            {
                if (FinanceScenario.Instance == null)
                {
                    Debug.LogError("[Homestead] ships: launch button pressed before the finance scenario loaded — not launched");
                    ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
                }
                else
                    EditorLaunchDoors.Ask(siteName);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the launch button failed, not launched: {e}");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
            }
            return false;
        }

        /// <summary>Without the finance module the launch is the game's own — but an overloaded module frame does not go there
        /// either (D-9): its refusal as one of the game's tests, the launch stopped. A failure to check lets it go (logged).</summary>
        static bool FramesFit()
        {
            try
            {
                string over = Construction.FrameCargo.OfParts(EditorLogic.fetch?.ship?.parts);
                if (over == null) return true;
                FinanceScenario.Check(new[] { Construction.FrameCargo.Test(over) }, () => { }, () => { }).RunTests();
                return false;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] frames: the launch without the finance module could not check the frames — launched: {e}");
                return true;
            }
        }
    }

    /// <summary>
    /// The launch doors of the editor (todo/finance-module-tz.md, Ф-11; rules_finance.txt ФН37: launch only from the list).
    /// A launch of the VAB or the SPH (its button or a launch-site button) puts the ship into the ship department's queue
    /// instead (<see cref="Ask"/>, reached through <see cref="EditorLaunchGate"/>): the stock tests that stay with the list
    /// (parts of the building, size and mass of the site, experimental parts, no control) and KerbinNuclearBan's cargo
    /// (Д-fin-14) run first with their own dialogs, then a confirmation with the price, the work and the payday forecast
    /// (ФН16). Without the finance module the launch stays the game's. Only when the prefix is not in place does this addon
    /// take over the buttons themselves (the fallback below).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public class EditorLaunchDoors : MonoBehaviour
    {
        // Only the fallback when the prefix EditorLaunchGate is not in place (an error line in KSP.log at the main menu):
        // the buttons are taken over here. The game ADDS its listener in EditorLogic.Start (it does not replace them), so a
        // take-over before it would leave both listeners — hence onEditorStarted (subscribed in Awake, before any Start of
        // the scene) and, if that is missed, the delay.
        const float BindAfterSeconds = 2;
        bool mainBound;
        UILaunchsiteController sites;
        object boundItems;
        int boundCount = -1;
        static FieldInfo itemsField;
        static bool warned;

        void Awake()
        {
            if (!EditorLaunchGate.Patched) GameEvents.onEditorStarted.Add(BindMain);
        }

        void OnDestroy()
        {
            GameEvents.onEditorStarted.Remove(BindMain);
        }

        static bool On => !EditorLaunchGate.Patched && Finances.Enabled && FinanceScenario.Instance != null;

        /// <summary>EditorLogic.Start adds the game's listener, then fires onEditorStarted: replace it from here on.</summary>
        void BindMain()
        {
            if (!On || EditorLogic.fetch?.launchBtn == null) return;
            var b = EditorLogic.fetch.launchBtn;
            b.onClick.RemoveAllListeners();
            b.onClick.AddListener(() => Ask(EditorDriver.SelectedLaunchSiteName));
            mainBound = true;
            Debug.Log("[Homestead] ships: the editor's launch button queues the ship (Ф-11)");
        }

        void Update()
        {
            if (!On || EditorLogic.fetch == null) return;
            if (!mainBound && Time.timeSinceLevelLoad > BindAfterSeconds) BindMain();
            BindSites();
        }

        /// <summary>The launch-site panel rebuilds its items (each adds the game's listener in Awake): rebind when the list
        /// changes. Read by reflection: the list is private, its items an internal class.</summary>
        void BindSites()
        {
            try
            {
                if (sites == null)
                {
                    if (Time.frameCount % 30 != 0) return;
                    sites = FindObjectOfType<UILaunchsiteController>();
                    if (sites == null) return;
                }
                itemsField = itemsField ?? typeof(UILaunchsiteController).GetField("launchPadItems", BindingFlags.Instance | BindingFlags.NonPublic);
                if (!(itemsField?.GetValue(sites) is IList items))
                {
                    Warn("UILaunchsiteController.launchPadItems not found");
                    return;
                }
                object first = items.Count > 0 ? items[0] : null;
                if (ReferenceEquals(items, boundItems) && items.Count == boundCount && ReferenceEquals(first, boundFirst)) return;
                foreach (var item in items)
                {
                    if (item == null) continue;
                    var t = item.GetType();
                    var button = t.GetField("buttonLaunch")?.GetValue(item) as Button;
                    string site = t.GetField("siteName")?.GetValue(item) as string;
                    if (button == null)
                    {
                        Warn("a launch-site item without buttonLaunch");
                        continue;
                    }
                    button.onClick.RemoveAllListeners();
                    button.onClick.AddListener(() => Ask(site));
                }
                boundItems = items;
                boundCount = items.Count;
                boundFirst = first;
            }
            catch (Exception e)
            {
                Warn(e.ToString());
            }
        }

        object boundFirst;

        static void Warn(string what)
        {
            if (warned) return;
            warned = true;
            Debug.LogWarning($"[Homestead] ships: the launch-site buttons of the editor are not taken over ({what}) — they launch past the list");
        }

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Ships_" + key, args);

        /// <summary>A launch button was pressed: the stock tests, then the confirmation — in an edit of a ship of the store, the
        /// window of the edit (todo/refit-tz.md Р7: the same tests, РЕД20).</summary>
        internal static void Ask(string site)
        {
            var s = FinanceScenario.Instance;
            var ship = EditorLogic.fetch?.ship;
            if (s == null) return;
            if (RefitSession.Active && !RefitSession.Taken)
            {
                // the old copies are not taken yet: the ordinary window would buy the ship of the store as a new one
                ScreenMessages.PostScreenMessage(L("RefitOpening"), 4f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            if (ship == null || ship.parts.Count == 0)
            {
                if (RefitSession.Active) ScreenMessages.PostScreenMessage(L("RefitEmpty"), 4f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            try
            {
                string typed = EditorLogic.fetch.shipNameField?.text;
                if (!string.IsNullOrEmpty(typed)) ship.shipName = typed;
                bool sph = EditorDriver.editorFacility == EditorFacility.SPH;
                if (string.IsNullOrEmpty(site)) site = sph ? "Runway" : "LaunchPad";
                var tests = FinanceScenario.LimitTests(ship, null, sph, site);
                tests.Add(new PreFlightTests.ExperimentalPartsAvailable(ship));
                tests.Add(new PreFlightTests.NoControlSources(EditorCrew.Now(ship)));   // not ShipConstruction.ShipManifest: it may be old
                tests.Add(NuclearCargo.Test(NuclearCargo.OfParts(ship.parts)));   // Д-fin-14: no money for a ship that will not fly
                tests.Add(Construction.FrameCargo.Test(Construction.FrameCargo.OfParts(ship.parts)));   // D-9: no overloaded frame
                if (RefitSession.Active && RefitSession.Taken)
                    FinanceScenario.Check(tests, () => RefitWindow.Open(ship), () => { }).RunTests();
                else
                    FinanceScenario.Check(tests, () => Confirm(ship, sph), () => { }).RunTests();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the launch button failed: {e}");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        static void Confirm(ShipConstruct ship, bool sph)
        {
            var s = FinanceScenario.Instance;
            if (s == null) return;
            string F(double v) => FinTab.F(v);
            string N(double v, int d) => FinTab.N(v, d);
            var series = Series.SeriesRegistry.Refresh(ship);   // круг «serial»: the price below counts the launchers' series
            FinanceScenario.ShipNumbers(ship, out double price, out double dry, out double full, out int parts);
            string name = string.IsNullOrEmpty(ship.shipName) ? L("NoName") : ship.shipName;
            double funds = Funding.Instance?.Funds ?? 0;
            var lines = new List<string> { L("AskPrice", name, F(price)) };
            double points = s.QueuePointsNow();
            double queue = s.Yard.Jobs.Sum(j => j.Left);
            // КЛ13: the work the queue will get (dry mass and a tonne a part), shown in its parts
            var rules = s.ShipRules;
            double work = rules.BuildWork(dry, parts, series.WorkAndSeries());
            string perPart = N(rules.ShipWorkPerPart, 1);
            lines.Add(points > 0 ? L("AskWork", N(work, 1), N(dry, 1), parts, N((queue + work) / points, 1), N(points, 1), N(queue, 1), perPart)
                                 : L("AskWorkNever", N(work, 1), N(dry, 1), parts, perPart));
            // СЕР13: a line per copy of a launcher — its series, what it takes off the launcher's work and off the ship's time
            double full0 = rules.BuildWork(dry, parts);
            foreach (var i in series.Instances)
                lines.Add(Localizer.Format("#LOC_Homestead_Serial_BuildLine", i.Launcher.Name, N(i.Launcher.K, 2), N((1 - i.S) * 100, 1),
                    N(full0 > 0 ? i.Work * (1 - i.S) / full0 * 100 : 0, 1)));
            foreach (var pc in series.Changed)
            {
                var l = s.SeriesLauncher(pc.Key);
                lines.Add(Localizer.Format("#LOC_Homestead_Serial_BuildChanged", l?.Name ?? pc.Key));
            }
            // СР18: a rocket without a launcher of the folder (no marked copy, whole or changed) — no series; the line is inserted at
            // this index (before the one-way line) once the one-way analysis below tells whether the rocket's launcher is in the
            // series already or will be registered by itself
            int noLauncherAt = !sph && Series.SeriesRegistry.Ready && series.Instances.Count == 0 && series.Changed.Count == 0 ? lines.Count : -1;
            string refusal = series.WholeLauncher ? Localizer.Format("#LOC_Homestead_Serial_WholeLauncher") : s.QueueRefusal(price);
            // Н-21 (СЕР16): a cargo rocket — what it is as a one-way route's rocket; no rating yet (the stock Δv counts after every
            // change) — not queued now: paid without a rating it could not start a one-way route (Cr2-16)
            if (!sph)
            {
                Series.RouteDraft route = null;
                bool counting = false;
                try
                {
                    route = Series.RouteRockets.Analyze(ship, series, out counting);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] one-way: «{ship.shipName}»: the one-way line of the window failed: {e}");
                }
                if (counting)
                    refusal = refusal ?? Localizer.Format("#LOC_Homestead_OneWay_Counting");
                else if (route != null)
                    lines.Add(Series.RouteRockets.Line(route, s));
                if (noLauncherAt >= 0)
                {
                    // a cargo rocket whose launcher matches one of the folder by its parts, but was not merged (no marks): the build
                    // has no series, the one-way route will count the series of that launcher (СЕР11); else — no launcher at all,
                    // for a one-way route registered by itself at the scoring (СЕР17)
                    string matched = route != null && !string.IsNullOrEmpty(route.MatchKey) ? s.SeriesLauncher(route.MatchKey)?.Name ?? route.MatchKey : null;
                    lines.Insert(noLauncherAt, matched != null ? Localizer.Format("#LOC_Homestead_Serial_BuildUnmarked", matched)
                        : Localizer.Format("#LOC_Homestead_Serial_BuildNone") + (route != null && route.Good
                            ? " " + Localizer.Format("#LOC_Homestead_Serial_BuildNoneOneWay") : ""));
                }
            }
            if (refusal == null)
            {
                lines.Add(L("AskFunds", F(funds), F(funds - price)));
                var p = s.PaydayPreview(funds - price);
                var cuts = new List<string>();
                for (int i = 0; i < 3; i++)
                    if (p.Cuts[i] > 0) cuts.Add(L("AskCutDept", FinTab.DeptName((Dept)i), F(p.Cuts[i])));
                if (cuts.Count > 0)
                    lines.Add(L("AskCut", FinTab.Date(s.NextPayday), string.Join(", ", cuts), F(p.Severance)));
                if (p.CloseFacilities)
                    lines.Add(L("AskClosure"));
            }
            else
                lines.Add(refusal);
            var options = new List<DialogGUIBase>();
            if (refusal == null)
                options.Add(new DialogGUIButton(L("AskGo"), () =>
                {
                    var e = s.QueueShip(ship, sph, out string why);
                    ScreenMessages.PostScreenMessage(e != null ? L("Queued", e.Name) : why, 6f, ScreenMessageStyle.UPPER_CENTER);
                }, true));
            options.Add(new DialogGUIButton(L(refusal == null ? "AskCancel" : "AskClose"), () => { }, true));
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadQueueShip", string.Join("\n\n", lines), L("AskTitle"), HighLogic.UISkin, 420,
                    options.ToArray()), false, HighLogic.UISkin);
        }
    }

    /// <summary>
    /// The launch door of the Space Center (Ф-11): a click on the launch pad or the runway opens the game's launch window
    /// (VesselSpawnDialog) — it is closed, and the list of ships opens instead.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public class SpaceCenterLaunchDoor : MonoBehaviour
    {
        bool closeNext;

        void Start() => GameEvents.onGUILaunchScreenSpawn.Add(OnLaunchScreen);

        void OnDestroy() => GameEvents.onGUILaunchScreenSpawn.Remove(OnLaunchScreen);

        void OnLaunchScreen(GameEvents.VesselSpawnInfo info)
        {
            if (!Finances.Enabled || FinanceScenario.Instance == null) return;
            closeNext = true;
            ShipsWindow.Show();
        }

        void Update()
        {
            if (!closeNext) return;
            var d = VesselSpawnDialog.Instance;
            if (d == null || !d.Visible) return;
            closeNext = false;
            d.ButtonClose();
        }
    }
}
