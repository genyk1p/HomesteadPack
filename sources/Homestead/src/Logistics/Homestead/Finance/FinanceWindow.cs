using System;
using System.Collections.Generic;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using KSP.UI.Screens;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.Finance
{
    /// <summary>
    /// The finance window (todo/finance-module-tz.md, Ф-9; rules_finance.txt ФН28 and section 11; layout —
    /// todo/homestead-ui-design.md, «Окно финансов»): own toolbar button, tabs «Сводка», «Отделы», «Наука», «Отчёт», «Журнал»,
    /// «История», «Настройки». Shown in the Space Center, flight, map, tracking station and the editors while the finance
    /// module is on; in the Space Center the Administration building opens it too (AdminBuilding). Only the open tab is
    /// refreshed, twice a second; texts are written only when they change.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class FinanceWindow : MonoBehaviour
    {
        const string IconPath = "Homestead/Icons/Finance";
        const string HouseIconPath = "Homestead/Icons/House";
        /// <summary>The tab «Отделы» (the start window opens the window on it, Ф-22).</summary>
        public const int DepartmentsTab = 1;
        /// <summary>The tab «Наука» (the departments tab's button opens it).</summary>
        public const int ScienceTab = 2;

        /// <summary>The window's keeper of this scene (the start window opens it, Ф-22).</summary>
        public static FinanceWindow Instance { get; private set; }

        ApplicationLauncherButton button;
        HsWindow window;
        readonly List<FinTab> tabs = new List<FinTab>();
        float refreshedAt = -100;
        bool failed;

        static bool SceneHasWindow =>
            HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.FLIGHT
            || HighLogic.LoadedScene == GameScenes.TRACKSTATION || HighLogic.LoadedScene == GameScenes.EDITOR;

        void Start()
        {
            if (!SceneHasWindow)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Add(RemoveButton);
            if (ApplicationLauncher.Ready) AddButton();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Remove(RemoveButton);
            // The window lives on the game's lasting UI canvas: destroy it first, whatever the toolbar does.
            window?.Destroy();
            window = null;
            RemoveButton(HighLogic.LoadedScene);
        }

        void AddButton()
        {
            if (button != null || !Finances.Enabled || ApplicationLauncher.Instance == null) return;
            var icon = GameDatabase.Instance.GetTexture(IconPath, false) ?? Texture2D.whiteTexture;
            button = ApplicationLauncher.Instance.AddModApplication(Open, Hide, null, null, null, null,
                ApplicationLauncher.AppScenes.SPACECENTER | ApplicationLauncher.AppScenes.FLIGHT
                | ApplicationLauncher.AppScenes.MAPVIEW | ApplicationLauncher.AppScenes.TRACKSTATION
                | ApplicationLauncher.AppScenes.VAB | ApplicationLauncher.AppScenes.SPH, icon);
        }

        /// <summary>The finance module was just turned on (the start window's «Fix»): the toolbar button now, not at the next scene.</summary>
        public void AddButtonNow()
        {
            if (ApplicationLauncher.Ready) AddButton();
        }

        /// <summary>Open the window on this tab, as its toolbar button does (the button shows it pressed).</summary>
        public void OpenAt(int tab)
        {
            if (button != null) button.SetTrue(true);
            else Open();
            if (window != null && window.Visible) window.SelectTab(tab);
        }

        /// <summary>The Administration building was entered (AdminBuilding): the window on the tab it was last left on, as its
        /// toolbar button opens it; already open — stays as it is. Null when shown, else why not (built with an error before,
        /// the game's UI not up, no finance scenario — the window would be empty): the building then opens as in the stock game.</summary>
        public string OpenFromBuilding()
        {
            if (failed) return "the window failed to build before (see the error above in KSP.log)";
            if (FinanceScenario.Instance?.Model == null) return "no finance scenario or model numbers in this game";
            if (window == null || !window.Visible)
            {
                if (button != null) button.SetTrue(true);
                else Open();
            }
            return window != null && window.Visible ? null : "the game's UI is not up yet";
        }

        void RemoveButton(GameScenes _)
        {
            if (button == null) return;
            ApplicationLauncher.Instance?.RemoveModApplication(button);
            button = null;
        }

        void Open()
        {
            if (failed)
            {
                button?.SetFalse(false);
                ScreenMessages.PostScreenMessage(FinTab.L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            if (window == null && HsCanvas.Get() == null)
            {
                // The game's UI is not up yet (a moment after a scene change): try again on the next click.
                button?.SetFalse(false);
                return;
            }
            try
            {
                if (window == null) Build();
                window.Visible = true;
                Refresh(true);
            }
            catch (Exception e)
            {
                failed = true;
                Debug.LogError($"[Homestead] finance window failed to open: {e}");
                ScreenMessages.PostScreenMessage(FinTab.L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                button?.SetFalse(false);
                window?.Destroy();
                window = null;
                tabs.Clear();
            }
        }

        void Hide()
        {
            if (window != null) window.Visible = false;
        }

        void Build()
        {
            if (HsCanvas.Get() == null) throw new InvalidOperationException("no UI canvas yet");
            var house = GameDatabase.Instance.GetTexture(HouseIconPath, false);
            window = new HsWindow("finance", FinTab.L("Title"), house, HsStyle.FinanceWidth);
            window.Closed = () => button?.SetFalse(false);
            tabs.Add(new SummaryTab());
            tabs.Add(new DepartmentsTab());
            tabs.Add(new ScienceTab());   // index ScienceTab
            tabs.Add(new ReportTab());
            tabs.Add(new JournalTab());
            tabs.Add(new HistoryTab());
            tabs.Add(new SettingsTab());
            foreach (var t in tabs)
            {
                window.AddTab(t.Name, t.Id);
                t.Window = window;
                t.Build(window.Body);
                HsUi.Show(t.Root, false);
            }
            window.TabChanged = i =>
            {
                for (int k = 0; k < tabs.Count; k++) HsUi.Show(tabs[k].Root, k == i);
                Refresh(true);
            };
            window.SelectTab(window.SavedTab);
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (!Finances.Enabled)
            {
                window.Close();
                return;
            }
            if (Time.realtimeSinceStartup - refreshedAt >= HsStyle.RefreshSeconds) Refresh(false);
        }

        void Refresh(bool fit)
        {
            refreshedAt = Time.realtimeSinceStartup;
            var s = FinanceScenario.Instance;
            int i = window.CurrentTab;
            if (s == null || s.Model == null || i < 0 || i >= tabs.Count) return;
            try
            {
                if (tabs[i].Refresh(s) || fit) window.FitHeight();
            }
            catch (Exception e)
            {
                // Logged and shown once per different error: the tab keeps its last numbers, the player is told.
                if (tabs[i].LastError != e.Message)
                {
                    Debug.LogError($"[Homestead] finance window, tab {tabs[i].Name}: {e}");
                    ScreenMessages.PostScreenMessage(FinTab.L("TabFailed", tabs[i].Name), 8f, ScreenMessageStyle.UPPER_CENTER);
                }
                tabs[i].LastError = e.Message;
            }
        }
    }

    /// <summary>A tab of the finance window: built once, refreshed while shown.</summary>
    public abstract class FinTab
    {
        public HsWindow Window;
        public RectTransform Root;
        /// <summary>The message of the tab's last refresh error (null: none yet).</summary>
        public string LastError;
        /// <summary>The tab's word in the table of the help pages (Help/Core/HelpPlaces).</summary>
        public abstract string Id { get; }
        public abstract string Name { get; }

        public abstract void Build(Transform body);

        /// <summary>Refresh the texts; true when the set of rows changed (the window then fits its height).</summary>
        public abstract bool Refresh(FinanceScenario s);

        protected RectTransform Section(Transform body)
        {
            var v = HsUi.Vertical(body, GetType().Name, 0);
            HsUi.Layout(v, -1, -1, 1);
            Root = (RectTransform)v.transform;
            return Root;
        }

        // Texts: keys #LOC_Homestead_FinWin_* (en-us and ru); numbers — NumberFormat (design file, «Числа»).
        public static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_FinWin_" + key, args);
        public static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        public static string None => L("None");
        public static string F(double v) => NumberFormat.Whole(v, Ru) ?? None;
        public static string N(double v, int decimals) => NumberFormat.Number(v, decimals, Ru) ?? None;
        public static string Months(double m) => double.IsInfinity(m) || double.IsNaN(m) ? L("Never") : N(m, m < 10 ? 1 : 0);

        public static string Date(double ut) => KSPUtil.PrintDate(ut, false);

        /// <summary>Days of the game's calendar from now to <paramref name="ut"/>, rounded up: «through 1 day» is within a day
        /// (word of the player 2026-11-14: «через сколько дней», not a date).</summary>
        public static string DaysFromNow(double ut)
        {
            double day = KSPUtil.dateTimeFormatter?.Day ?? 21600;
            double d = Math.Max(0, ut - Planetarium.GetUniversalTime()) / day;
            return N(Math.Ceiling(d - 1e-9), 0);
        }

        public static string Building(string id)
        {
            string name = FinanceScenario.FacilityTitle(id);
            string key = "#LOC_Homestead_FinWin_Building_" + name;
            string s = Localizer.Format(key);
            return s == key || string.IsNullOrEmpty(s) ? name : s;
        }

        public static string DeptName(Core.Dept d) => L("Dept_" + Core.Depts.Id(d));
    }

    /// <summary>A table of «label — number» rows under a header «title — unit», with an optional total under a Mist line.</summary>
    public class KeyValueTable
    {
        public readonly RectTransform Root;
        readonly TextMeshProUGUI title, unit;
        readonly List<(HsRow row, TextMeshProUGUI label, TextMeshProUGUI value)> rows =
            new List<(HsRow, TextMeshProUGUI, TextMeshProUGUI)>();
        readonly float valueWidth;
        Image totalLine;
        HsRow totalRow;
        TextMeshProUGUI totalLabel, totalValue;
        int shown;

        const float ValueWidth = 110;

        public KeyValueTable(Transform parent, string titleText, string unitText, float valueWidth = ValueWidth)
        {
            var v = HsUi.Vertical(parent, "table", 0);
            HsUi.Layout(v, -1, -1, 1);
            Root = (RectTransform)v.transform;
            this.valueWidth = valueWidth;
            var head = new HsRow(Root, false);
            title = head.Label(titleText, -1, HsStyle.SizeLabel, HsStyle.Lichen);
            unit = head.Number(valueWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            unit.text = unitText ?? "";
        }

        public void Begin() => shown = 0;

        /// <summary>Next row; <paramref name="value"/> as text (already formatted), shown in digits of one width; <paramref name="hint"/> —
        /// the Id of a «?» hint on the label (HsHint; rows are reused, so a row without one loses the hint it had).</summary>
        public void Row(string label, string value, Color? color = null, bool bold = false, string hint = null)
        {
            if (shown == rows.Count)
            {
                var r = new HsRow(Root, rows.Count % 2 == 1);
                var l = r.Label("", -1);
                var n = r.Number(valueWidth);
                rows.Add((r, l, n));
                if (totalLine != null)
                {
                    totalLine.transform.SetAsLastSibling();
                    totalRow.Group.transform.SetAsLastSibling();
                }
            }
            var (row, lt, vt) = rows[shown++];
            HsUi.Show(row.Group, true);
            HsHint.Set(lt, label, hint);
            HsUi.Set(vt, value, color ?? HsStyle.Birch);
            lt.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            vt.fontStyle = lt.fontStyle;
        }

        /// <summary>Hide the rows not filled since <see cref="Begin"/>; true when the number of rows shown changed.</summary>
        public bool End()
        {
            bool changed = false;
            for (int i = 0; i < rows.Count; i++)
            {
                bool on = i < shown;
                if (rows[i].row.Group.gameObject.activeSelf != on) changed = true;
                HsUi.Show(rows[i].row.Group, on);
            }
            return changed;
        }

        public void Total(string label, string value, Color color, string hint = null)
        {
            if (totalRow == null)
            {
                totalLine = HsUi.Box(Root, "totalLine", HsStyle.Mist, -1, HsStyle.TotalLine);
                totalRow = new HsRow(Root, false);
                totalLabel = totalRow.Label("", -1, HsStyle.SizeTable, HsStyle.Birch, true);
                totalValue = totalRow.Number(valueWidth, HsStyle.SizeTable, HsStyle.Birch, true);
            }
            HsHint.Set(totalLabel, label, hint);
            HsUi.Set(totalValue, value, color);
        }

    }

    /// <summary>A warning: an Ember bar of 3 on the left; what is wrong (13 Birch), what can be done, with a number (12 Lichen).</summary>
    public class WarningBlock
    {
        public readonly HorizontalLayoutGroup Group;
        readonly TextMeshProUGUI line1, line2;

        public WarningBlock(Transform parent)
        {
            Group = HsUi.Horizontal(parent, "warning", HsStyle.Step * 2, new RectOffset(0, 0, 0, HsStyle.Step * 2));
            Group.childForceExpandHeight = true;
            HsUi.Layout(Group, -1, -1, 1);
            var bar = HsUi.Box(Group.transform, "bar", HsStyle.Ember, HsStyle.WarningBar);
            bar.GetComponent<LayoutElement>().flexibleHeight = 1;
            var text = HsUi.Vertical(Group.transform, "text", 2);
            HsUi.Layout(text, -1, -1, 1);
            line1 = HsUi.Text(text.transform, "", HsStyle.SizeTable, HsStyle.Birch);
            line2 = HsUi.Text(text.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Show(Group, false);
        }

        /// <summary>Show with these lines; true when it was hidden before.</summary>
        public bool Set(string what, string action)
        {
            HsUi.Set(line1, what);
            HsUi.Set(line2, action);
            HsUi.Show(line2, !string.IsNullOrEmpty(action));
            bool was = Group.gameObject.activeSelf;
            HsUi.Show(Group, true);
            return !was;
        }

        public bool Hide()
        {
            bool was = Group.gameObject.activeSelf;
            HsUi.Show(Group, false);
            return was;
        }
    }
}
