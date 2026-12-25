using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Homestead.UI;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The colonies window on the new interface (roadmap item 36, step 7; skill homestead-ui): depots, veins, routes and the tabs
    /// of each scene, opened by the Homestead toolbar button. It took the place of the old IMGUI window (the original mod's
    /// Homestead_ScenarioMonitor, deleted in Homestead 0.9.18), tab by tab.
    /// One keeper per scene that has the window (space center, flight, tracking station, editor), with its toolbar button; the tabs
    /// are those of the old window in that scene. Position and tab are kept per scene (the editor's screen is laid out differently). The shown tab is
    /// refreshed twice a second; a tab rebuilds its rows only when what they list changed.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class ColonyWindow : MonoBehaviour
    {
        public const float Width = 720;
        /// <summary>The window's first place in the editor (before the player moves it): right of the parts list, which the
        /// common first place of the windows would cover.</summary>
        const float EditorStartX = 320;
        const string HouseIconPath = "Homestead/Icons/House";
        /// <summary>The toolbar button's picture (the old window's; read from the file, as the game's stock buttons want 36 px).</summary>
        const string ButtonIconFile = "GameData/Homestead/Icons/Homestead.png";

        static ColonyWindow instance;

        HsWindow window;
        ApplicationLauncherButton button;
        readonly List<ColonyTab> tabs = new List<ColonyTab>();
        float refreshedAt = -100;
        /// <summary>The game asked for another scene (a vessel switch in flight that reloads it too): the scene's scenarios are going,
        /// the tabs would read them half unloaded — no timed refresh until this keeper goes with its scene (a press or MCP still
        /// refreshes; its failure is said as any other).</summary>
        bool leaving;

        /// <summary>The filters of the depots, veins and routes tabs: one set for the window, as the old window had.</summary>
        internal readonly ColonyFilters Filters = new ColonyFilters();

        internal static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_ColW_" + key, args);
        internal static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static bool SceneHasWindow =>
            HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.FLIGHT
            || HighLogic.LoadedScene == GameScenes.TRACKSTATION || HighLogic.LoadedScene == GameScenes.EDITOR;

        /// <summary>The window's id for HsPrefs: its place and tab are kept apart for each scene.</summary>
        static string PrefsId
        {
            get
            {
                switch (HighLogic.LoadedScene)
                {
                    case GameScenes.FLIGHT: return "colonies-flight";
                    case GameScenes.TRACKSTATION: return "colonies-ts";
                    case GameScenes.EDITOR: return "colonies-editor";
                    default: return "colonies-ksc";
                }
            }
        }

        void Start()
        {
            if (!SceneHasWindow)
            {
                Destroy(this);
                return;
            }
            instance = this;
            GameEvents.onGameSceneLoadRequested.Add(OnSceneLeaving);
            if (ApplicationLauncher.Ready) AddButton();
            else GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
        }

        void AddButton()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            if (button != null || ApplicationLauncher.Instance == null) return;
            var texture = new Texture2D(36, 36, TextureFormat.RGBA32, false);
            var file = Path.Combine(KSPUtil.ApplicationRootPath, ButtonIconFile);
            try
            {
                if (!texture.LoadImage(File.ReadAllBytes(file)))
                    Debug.LogError($"[Homestead] colonies window: the toolbar picture {file} does not read — the button shows none");
            }
            catch (Exception e)
            {
                // the button is still made: the window must open without its picture
                Debug.LogError($"[Homestead] colonies window: no toolbar picture {file} — the button shows none: {e.Message}");
            }
            button = ApplicationLauncher.Instance.AddModApplication(OnButtonOn, OnButtonOff, null, null, null, null,
                ApplicationLauncher.AppScenes.ALWAYS, texture);
        }

        /// <summary>The toolbar button pressed in: the window opens (it pops out again when the window cannot).</summary>
        void OnButtonOn()
        {
            if (ShowHere(null) != null) button?.SetFalse(false);
        }

        void OnButtonOff()
        {
            if (window != null) window.Visible = false;
            Closed();
        }

        void OnSceneLeaving(GameScenes to) => leaving = true;

        void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLeaving);
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
            button = null;
            if (instance == this) instance = null;
            // the window lives on the game's lasting UI canvas: destroy it with its keeper
            Closed();
            window?.Destroy();
            window = null;
        }

        void Update()
        {
            if (window == null || !window.Visible || leaving) return;
            int cur = window.CurrentTab;
            if (cur >= 0 && cur < tabs.Count)
            {
                var tab = tabs[cur];
                try
                {
                    tab.Tick();
                    tab.LastTickError = null;
                }
                catch (Exception e)
                {
                    // logged once per different error, not every frame; the tab's Ember line «not up to date» stays while it fails
                    // (Refresh does not hide it then)
                    string error = e.GetType().FullName + ": " + e.Message;
                    if (tab.LastTickError != error)
                    {
                        Debug.LogError($"[Homestead] colonies window, tab {tab.Id}, a frame's work: {e}");
                        if (tab.ErrorLine != null && !tab.ErrorLine.gameObject.activeSelf)
                        {
                            HsUi.Show(tab.ErrorLine, true);
                            window.FitHeight();
                        }
                    }
                    tab.LastTickError = error;
                }
            }
            if (Time.realtimeSinceStartup - refreshedAt >= HsStyle.RefreshSeconds) Refresh(false);
        }

        // ------------------------------------------------------------------ opening

        /// <summary>Open the window on the tab <paramref name="tabId"/> (null or unknown — the tab it was left on). Null when
        /// shown, else why not (for MCP; the player is told on the screen, KSP.log has the reason).</summary>
        internal static string Show(string tabId)
        {
            if (instance == null)
            {
                Debug.LogError("[Homestead] colonies window: no keeper in this scene");
                ScreenMessages.PostScreenMessage(L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                return "the colonies window has no keeper in this scene";
            }
            return instance.ShowHere(tabId);
        }

        string ShowHere(string tabId)
        {
            if (window == null && HsCanvas.Get() == null)
            {
                // a moment after a scene change: the next click tries again
                ScreenMessages.PostScreenMessage(L("NotReady"), 5f, ScreenMessageStyle.UPPER_CENTER);
                return "the game's UI is not up yet";
            }
            try
            {
                if (window == null)
                {
                    tabs.Clear();
                    Build();
                }
                window.Visible = true;
                button?.SetTrue(false);   // opened by MCP too: the button shows it
                int i = tabs.FindIndex(t => t.Id == tabId);
                if (i >= 0 && i != window.CurrentTab) window.SelectTab(i);
                else Refresh(true);
                return null;
            }
            catch (Exception e)
            {
                // half built: made anew at the next open; the button (lit when MCP opened it) pops out
                Debug.LogError($"[Homestead] colonies window failed to open: {e}");
                button?.SetFalse(false);
                ScreenMessages.PostScreenMessage(L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                window?.Destroy();
                window = null;
                tabs.Clear();
                return "failed: " + e.Message;
            }
        }

        internal static void Hide()
        {
            if (instance == null) return;
            instance.button?.SetFalse(false);
            instance.OnButtonOff();
        }

        void Closed()
        {
            HsDropdown.Close();
            foreach (var t in tabs) t.Closed();
        }

        void Build()
        {
            if (HsCanvas.Get() == null) throw new InvalidOperationException("no UI canvas yet");
            var house = GameDatabase.Instance.GetTexture(HouseIconPath, false);
            bool placed = HsPrefs.Get(PrefsId).HasValue;
            window = new HsWindow(PrefsId, L("Title"), house, Width);
            window.Closed += Closed;
            window.Closed += () => button?.SetFalse(false);   // its «×»: the button pops out
            if (!placed && HighLogic.LoadedScene == GameScenes.EDITOR)
                window.Root.anchoredPosition = new Vector2(EditorStartX, HsStyle.WindowStartY);
            // The tabs of the old window in this scene, in its order, as they move here (item 36, step 7).
            var scene = HighLogic.LoadedScene;
            tabs.Add(new DepotsTab(this, false));
            tabs.Add(new DepotsTab(this, true));
            tabs.Add(new RoutesTab(this));
            if (scene == GameScenes.EDITOR) tabs.Add(new PlannerTab(this));
            if (scene != GameScenes.EDITOR) tabs.Add(new TrainingTab());   // kerbal training (roadmap item 18): the space center's in its scene, the bases' (todo/training-tz.md) in all three
            if (scene == GameScenes.FLIGHT) tabs.Add(new SitesTab());   // flat sites for a new base (roadmap item 3)
            // the veins of a body's biomes by the SCANsat scan (todo/homestead-scan-deposits.md); the setting «Разведка жил»
            if ((scene == GameScenes.FLIGHT || scene == GameScenes.TRACKSTATION) && Bases.BasesOptions.ProspectingOn) tabs.Add(new ProspectTab());
            // the roads between the bases of a body (todo/roads-tz.md, ДО-6); the setting «Дороги» is looked at by the tab itself
            if (scene == GameScenes.FLIGHT || scene == GameScenes.TRACKSTATION) tabs.Add(new RoadsTab());
            // a real ship joins a node by a day's measurement (todo/accept-tz.md, Д8); the setting «Приёмка кораблей»
            if (scene == GameScenes.FLIGHT && Bases.BasesOptions.AcceptanceOn) tabs.Add(new Acceptance.AcceptanceTab());
            // SCANsat's survey milestones: a career with SCANsat, outside the editor (the milestones' scenario is a career one)
            if (scene != GameScenes.EDITOR && MilestonesTab.Wanted) tabs.Add(new MilestonesTab());
            // the milestones of the relay networks (todo/comm-milestones-tz.md); their switch is looked at by the tab itself
            if (scene != GameScenes.EDITOR && CommTab.Wanted) tabs.Add(new CommTab());
            if (scene != GameScenes.EDITOR) tabs.Add(new PassengersTab());   // the passengers of the nodes (Б20)
            if (scene != GameScenes.EDITOR) tabs.Add(new StoreTab(this));   // the warehouses of the nodes (stage 7)
            if (scene != GameScenes.EDITOR) tabs.Add(new YardTab());
            foreach (var t in tabs)
            {
                window.AddTab(t.Name, t.Id);
                t.Window = window;
                t.Build(window.Body);
                // the tab's refresh failed: an Ember line over what it shows (it is not up to date)
                t.ErrorLine = HsUi.Text(t.Root, L("TabStale", t.Name), HsStyle.SizeLabel, HsStyle.Ember);
                t.ErrorLine.transform.SetAsFirstSibling();
                HsUi.Show(t.ErrorLine, false);
                HsUi.Show(t.Root, false);
            }
            window.TabChanged = i =>
            {
                HsDropdown.Close();
                for (int k = 0; k < tabs.Count; k++) HsUi.Show(tabs[k].Root, k == i);
                Refresh(true);
            };
            window.SelectTab(window.SavedTab);
        }

        /// <summary>A tab's pick changed what it lists: refresh at once, not at the next half second.</summary>
        internal void RefreshNow() => Refresh(true);

        /// <summary>The same for a tab that does not know its window.</summary>
        internal static void Poke()
        {
            if (instance != null && instance.window != null && instance.window.Visible) instance.Refresh(true);
        }

        void Refresh(bool fit)
        {
            refreshedAt = Time.realtimeSinceStartup;
            int i = window == null ? -1 : window.CurrentTab;
            if (i < 0 || i >= tabs.Count) return;
            var tab = tabs[i];
            try
            {
                bool changed = tab.Refresh();
                if (tab.LastError != null)
                {
                    tab.LastError = null;
                    changed = true;
                }
                // the Ember line goes when neither the refresh nor the frame's work (Tick) fails
                bool stale = tab.LastTickError != null;
                if (tab.ErrorLine != null && tab.ErrorLine.gameObject.activeSelf != stale)
                {
                    HsUi.Show(tab.ErrorLine, stale);
                    changed = true;
                }
                if (changed || fit) window.FitHeight();
            }
            catch (Exception e)
            {
                // logged and said once per different error (its place too: two NullReference differ by the stack); the tab
                // keeps what it showed, under an Ember line that says it is not up to date
                string error = e.ToString();
                if (tab.LastErrorFull != error)
                {
                    Debug.LogError($"[Homestead] colonies window, tab {tab.Id}: {e}");
                    ScreenMessages.PostScreenMessage(L("TabFailed", tab.Name), 8f, ScreenMessageStyle.UPPER_CENTER);
                }
                tab.LastErrorFull = error;
                tab.LastError = e.Message;
                if (tab.ErrorLine != null && !tab.ErrorLine.gameObject.activeSelf)
                {
                    HsUi.Show(tab.ErrorLine, true);
                    window.FitHeight();
                }
            }
        }

        // ------------------------------------------------------------------ MCP

        /// <summary>Test (MCP): open the window on a tab (its Id: «depots», «veins», «routes», «planner», «training», «sites»,
        /// «prospect», «roads», «accept», «milestones», «comm», «passengers», «store», «yard»;
        /// «» — the last one) and say what it shows.</summary>
        public static string McpShow(string tab) => Show(string.IsNullOrEmpty(tab) ? null : tab) ?? McpState();

        /// <summary>Test (MCP): what the window shows now — its tabs, the current one and its rows.</summary>
        public static string McpState()
        {
            var w = instance;
            if (w == null) return "no colonies window in this scene";
            if (w.window == null || !w.window.Visible) return "closed";
            w.Refresh(false);
            var sb = new StringBuilder();
            int cur = w.window.CurrentTab;
            sb.Append("tabs: ").Append(string.Join(", ", w.tabs.Select((t, k) => (k == cur ? "*" : "") + t.Id).ToArray())).Append('\n');
            if (cur >= 0 && cur < w.tabs.Count)
            {
                var t = w.tabs[cur];
                if (t.LastError != null) sb.Append("ERROR: ").Append(t.LastError).Append('\n');
                sb.Append(t.McpState());
            }
            return sb.ToString();
        }

        /// <summary>Test (MCP): press something on the current tab, as the player would (what — the tab's words, see its
        /// McpPress), or «tab» with a tab id, «close». The window's state after it.</summary>
        public static string McpPress(string what, string arg)
        {
            var w = instance;
            if (w == null) return "no colonies window in this scene";
            if (what == "close")
            {
                w.window?.Close();
                return "closed";
            }
            if (what == "tab") return McpShow(arg);
            if (w.window == null || !w.window.Visible) return "closed";
            int cur = w.window.CurrentTab;
            if (cur < 0 || cur >= w.tabs.Count) return "no tab";
            string no = w.tabs[cur].McpPress(what, arg ?? "");
            w.Refresh(true);
            return (no != null ? "NO: " + no + "\n" : "") + McpState();
        }
    }

    /// <summary>A tab of the colonies window: built once, refreshed while shown.</summary>
    public abstract class ColonyTab
    {
        public HsWindow Window;
        public RectTransform Root;
        /// <summary>The message of the tab's last refresh error (null: the last one went through); the whole error with its
        /// stack (logged once per different one); the Ember line shown while the last refresh failed.</summary>
        public string LastError, LastErrorFull;
        public TMPro.TextMeshProUGUI ErrorLine;

        /// <summary>The tab's word for MCP and the log.</summary>
        public abstract string Id { get; }
        public abstract string Name { get; }

        public abstract void Build(Transform body);

        /// <summary>Refresh the texts; true when the set of rows changed (the window then fits its height).</summary>
        public abstract bool Refresh();

        /// <summary>Every frame while the tab is shown: work spread over frames (the prospecting tab's count of a body).</summary>
        public virtual void Tick() { }

        /// <summary>The last error of <see cref="Tick"/> logged (each different one once).</summary>
        public string LastTickError;

        /// <summary>The window was closed (lists and questions of the tab go).</summary>
        public virtual void Closed() { }

        public abstract string McpState();

        /// <summary>Press something on the tab: null — done, else why not.</summary>
        public abstract string McpPress(string what, string arg);

        protected RectTransform Section(Transform body)
        {
            var v = HsUi.Vertical(body, GetType().Name + "_" + Id, 0);
            HsUi.Layout(v, -1, -1, 1);
            Root = (RectTransform)v.transform;
            return Root;
        }
    }
}
