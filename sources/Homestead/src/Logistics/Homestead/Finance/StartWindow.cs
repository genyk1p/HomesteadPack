using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance.Core;
using Homestead.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.Finance
{
    /// <summary>
    /// The start window (todo/finance-module-tz.md, Ф-22; decisions Ф33 А, Ф34; look — skill homestead-ui): opens by itself
    /// at the first Space Center of a new career, again from the finance window («Настройки»). Blocks top to bottom:
    /// 1) the settings the build needs — a wrong one with an Ember bar, «now X, needed Y» and «Fix» (sets it and saves the
    /// game) or where to change it by hand; 1а) recommended for realism — neutral lines with «Set» and «Set all»; 2) what
    /// changed against the stock game and the mods it replaces, numbers from the finance model; 3) «Open finances», the guide of the help, «Close».
    /// The finance module off — blocks 1 and 1а only. At every game load (Space Center or flight) a wrong setting of block 1
    /// is named in a short message, unless the window opens by itself then.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class StartWindow : MonoBehaviour
    {
        const string HouseIconPath = "Homestead/Icons/House";
        const float ActionWidth = 120;
        /// <summary>Real seconds after the scene starts before the check: the scenarios and the UI canvas are up by then.</summary>
        const float InitDelay = 1f, InitGiveUp = 30f;

        public static StartWindow Instance { get; private set; }

        HsWindow window;
        float startedAt, refreshedAt = -100;
        bool initDone, wantOpen, failed;
        string lastError;
        /// <summary>The save folder already checked since the last main menu (a scene change makes a new Game object, so the
        /// Game is no key: the message would come at every flight).</summary>
        static string checkedSave;

        internal static void ResetLoadCheck() => checkedSave = null;

        sealed class Line
        {
            public StartSetting Setting;
            public HorizontalLayoutGroup Group;
            public Image Bar;
            public TextMeshProUGUI Detail;
            public HsButton Button;
        }

        readonly List<Line> required = new List<Line>(), recommended = new List<Line>();
        readonly Dictionary<string, RectTransform> groups = new Dictionary<string, RectTransform>();
        TextMeshProUGUI mainFigure;
        RectTransform recBlock, changedBlock;
        readonly List<TextMeshProUGUI> changedLines = new List<TextMeshProUGUI>();
        HsButton setAll, openFinance;

        static string L(string key, params object[] args) => StartSettings.L(key, args);

        /// <summary>A multiline text of block 2: its items' indents made before the numbers go in (UI.HsText).</summary>
        static string LT(string key, params object[] args) => Homestead.UI.HsText.Format("#LOC_Homestead_Start_" + key, args);

        void Awake() => Instance = this;

        void Start() => startedAt = Time.realtimeSinceStartup;

        void OnDestroy()
        {
            window?.Destroy();
            window = null;
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            if (!initDone)
            {
                float t = Time.realtimeSinceStartup - startedAt;
                if (t < InitDelay) return;
                if (HighLogic.CurrentGame == null || HighLogic.CurrentGame.Mode != Game.Modes.CAREER) { initDone = true; return; }
                if ((StartScenario.Instance == null || HsCanvas.Get() == null) && t < InitGiveUp) return;
                initDone = true;
                if (StartScenario.Instance == null || HsCanvas.Get() == null)
                    Debug.LogWarning($"[Homestead] start window: after {InitGiveUp:0} s " +
                                     (StartScenario.Instance == null ? "its scenario" : "the UI canvas") + " is not up — checked without it");
                Init();
            }
            if (wantOpen)
            {
                wantOpen = false;
                Open();
            }
            if (window != null && window.Visible && Time.realtimeSinceStartup - refreshedAt >= HsStyle.RefreshSeconds) Refresh(false);
        }

        void Init()
        {
            var scene = HighLogic.LoadedScene;
            // Decided first in every scene: an old career loaded straight into flight must not count as «nothing spent».
            bool decided = StartScenario.Instance != null && StartScenario.Instance.Decide();
            bool auto = scene == GameScenes.SPACECENTER && decided && StartChecks.OpenOnEnter(StartScenario.Instance.Shown);
            if (scene == GameScenes.SPACECENTER || HighLogic.LoadedSceneIsFlight) LoadMessage(auto);
            wantOpen = auto;
        }

        /// <summary>Once a game load (from the main menu): the settings of block 1 that are wrong, in a short message (Ф-22;
        /// was Э6а's own message about repair kits).</summary>
        static void LoadMessage(bool windowOpens)
        {
            string save = HighLogic.SaveFolder;
            if (HighLogic.CurrentGame == null || save == checkedSave) return;
            checkedSave = save;
            List<StartCheckLine> wrong;
            try
            {
                wrong = StartChecks.Wrong(StartSettings.CheckAll().Select(c => c.line));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] start window: the settings not checked at the load: {e}");
                return;
            }
            if (wrong.Count == 0) return;
            string names = StartSettings.Names(wrong);
            Debug.LogWarning($"[Homestead] start window: settings not as the build needs: {string.Join(", ", wrong.Select(w => w.Id))}");
            if (windowOpens) return;
            var fin = HighLogic.CurrentGame.Parameters.CustomParams<FinanceParameters>();
            string where = Finances.Enabled ? L("LoadWhere")
                : fin != null && fin.ModuleEnabled && Finances.Model == null ? L("LoadWhereModel") : L("LoadWhereOff");
            ScreenMessages.PostScreenMessage(L("LoadMessage", names, where), 12f, ScreenMessageStyle.UPPER_CENTER);
        }

        public void Open()
        {
            if (failed)
            {
                ScreenMessages.PostScreenMessage(L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            if (window == null && HsCanvas.Get() == null)
            {
                Debug.LogWarning("[Homestead] start window: the UI canvas is not up — not opened (it opens by itself again next time)");
                return;
            }
            try
            {
                StartScenario.Instance?.Decide();
                if (window == null) Build();
                window.Visible = true;
                Refresh(true);
                StartScenario.Instance?.MarkShown();
            }
            catch (Exception e)
            {
                failed = true;
                Debug.LogError($"[Homestead] start window failed to open: {e}");
                ScreenMessages.PostScreenMessage(L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                window?.Destroy();
                window = null;
                required.Clear();
                recommended.Clear();
                groups.Clear();
                changedLines.Clear();
            }
        }

        void Build()
        {
            var house = GameDatabase.Instance.GetTexture(HouseIconPath, false);
            window = new HsWindow("start", L("Title"), house, HsStyle.FinanceWidth, false);
            // First time: right of where the finance window opens — «Open finances» shows both side by side.
            if (HsPrefs.Get("start") == null)
                window.Root.anchoredPosition = new Vector2(HsStyle.WindowStartX + HsStyle.FinanceWidth + HsStyle.SectionGap,
                    HsStyle.WindowStartY);
            var body = window.Body;
            var settings = StartSettings.All();

            // 1. What the build needs
            HsUi.Text(body, L("Block1"), HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Gap(body, HsStyle.Step);
            mainFigure = HsUi.Text(body, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            HsUi.Text(body, L("Block1Note"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(body, HsStyle.Step * 2);
            foreach (var s in settings.Where(s => s.Kind == StartCheckKind.Required))
                required.Add(MakeLine(body, s, L("Fix")));

            // 1а. Recommended for realism (Ф34)
            var rec = HsUi.Vertical(body, "recommended", 0);
            HsUi.Layout(rec, -1, -1, 1);
            recBlock = (RectTransform)rec.transform;
            HsUi.Gap(recBlock, HsStyle.SectionGap);
            HsUi.Text(recBlock, L("Block1a"), HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Gap(recBlock, HsStyle.Step);
            HsUi.Text(recBlock, L("Block1aNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            foreach (var g in settings.Where(s => s.Kind == StartCheckKind.Recommended).Select(s => s.Group).Distinct())
            {
                var gv = HsUi.Vertical(recBlock, "group_" + g, 0);
                HsUi.Layout(gv, -1, -1, 1);
                groups[g] = (RectTransform)gv.transform;
                HsUi.Gap(gv.transform, HsStyle.GroupGap);
                HsUi.Text(gv.transform, L("Group_" + g), HsStyle.SizeTable, HsStyle.Birch, true);
                HsUi.Text(gv.transform, L("Why_" + g), HsStyle.SizeLabel, HsStyle.Lichen);
                HsUi.Gap(gv.transform, HsStyle.Step);
                foreach (var s in settings.Where(s => s.Kind == StartCheckKind.Recommended && s.Group == g))
                    recommended.Add(MakeLine(gv.transform, s, L("Set")));
            }
            HsUi.Gap(recBlock, HsStyle.Step * 2);
            var allRow = HsUi.Horizontal(recBlock, "setAll", HsStyle.Step * 2);
            setAll = HsButton.Create(allRow.transform, L("SetAll"), SetAllRecommended);

            // 2. What changed
            var ch = HsUi.Vertical(body, "changed", 0);
            HsUi.Layout(ch, -1, -1, 1);
            changedBlock = (RectTransform)ch.transform;
            HsUi.Gap(changedBlock, HsStyle.SectionGap);
            HsUi.Text(changedBlock, L("Block2"), HsStyle.SizeHeader, HsStyle.Birch, true);
            for (int i = 0; i < ChangedCount; i++)
            {
                HsUi.Gap(changedBlock, HsStyle.Step * 2);
                changedLines.Add(HsUi.Text(changedBlock, "", HsStyle.SizeTable, HsStyle.Birch));
            }

            // 3. Buttons
            HsUi.Gap(body, HsStyle.SectionGap);
            var buttons = HsUi.Horizontal(body, "buttons", HsStyle.Step * 2);
            openFinance = HsButton.Create(buttons.transform, L("OpenFinance"), OpenFinance, true);
            HsButton.Create(buttons.transform, KSP.Localization.Localizer.Format("#LOC_Homestead_Help_Start"), () => Homestead.Help.HelpWindow.Show(Homestead.Help.Core.HelpPlaces.Start));
            HsButton.Create(buttons.transform, L("Close"), () => window.Close());
        }

        Line MakeLine(Transform parent, StartSetting s, string action)
        {
            var g = HsUi.Horizontal(parent, "line_" + s.Id, HsStyle.Step * 2, new RectOffset(0, 0, HsStyle.Step, HsStyle.Step));
            g.childForceExpandHeight = true;
            HsUi.Layout(g, -1, -1, 1);
            var bar = HsUi.Box(g.transform, "bar", Color.clear, HsStyle.WarningBar);
            bar.GetComponent<LayoutElement>().flexibleHeight = 1;
            var text = HsUi.Vertical(g.transform, "text", 2);
            HsUi.Layout(text, -1, -1, 1);
            var name = HsUi.Text(text.transform, s.Name, HsStyle.SizeTable, HsStyle.Birch);
            // Why the build needs it (todo/ui-hints-tz.md, П-3); a recommended group says why in its own line.
            if (s.Kind == StartCheckKind.Required) HsHint.On(name, "Start_" + s.Id);
            var detail = HsUi.Text(text.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            var act = HsUi.Vertical(g.transform, "action", 0);
            act.childAlignment = TextAnchor.MiddleRight;
            HsUi.Layout(act, ActionWidth);
            var line = new Line { Setting = s, Group = g, Bar = bar, Detail = detail };
            line.Button = HsButton.Create(act.transform, action, () => Fix(line), false, ActionWidth);
            return line;
        }

        void Fix(Line line)
        {
            StartSettings.Apply(line.Setting);
            Refresh(true);
        }

        void SetAllRecommended()
        {
            var todo = new List<StartSetting>();
            foreach (var l in recommended)
            {
                var c = l.Setting.Check();
                if (l.Group.gameObject.activeSelf && !c.Ok && c.CanFix) todo.Add(l.Setting);
            }
            StartSettings.Apply(todo);
            Refresh(true);
        }

        void OpenFinance()
        {
            var f = FinanceWindow.Instance;
            if (f == null || !Finances.Enabled) return;
            f.OpenAt(FinanceWindow.DepartmentsTab);
        }

        const int ChangedCount = 7;

        /// <summary>Block 2: short lines, numbers from the finance model (ФН3, ФН5, ФН10 duty shift, ФН24, balance.launch_fee; Г6).</summary>
        static string[] Changed(FinanceModel m)
        {
            string M(double v) => FinanceScenario.Money(v);
            return new[]
            {
                LT("Changed_Departments"),
                LT("Changed_ShipSum", FinTab.N(m[Dept.Ship].BasePoints, 1)),
                // ДНВ5 = А: the base and the grace of the start, numbers from Model.cfg; no «first 0 paydays»
                m.BaseIncomeStartPaydays > 0 && Math.Abs(m.BaseIncomeStart - m.BaseIncome) > 0.5
                    ? LT("Changed_Payday", FinTab.N(m.MonthDays, 0), M(m.BaseIncome), FinTab.N(m.BaseIncomeStartPaydays, 0), M(m.BaseIncomeStart))
                    : LT("Changed_PaydayNoGrace", FinTab.N(m.MonthDays, 0), M(m.BaseIncome)),
                LT("Changed_LaunchFee", M(m.LaunchVabBase), M(m.LaunchVabPerTonne), M(m.LaunchSphBase), M(m.LaunchSphPerTonne)),
                LT("Changed_Contracts"),
                LT("Changed_Buildings"),
                LT("Changed_Ships"),
            };
        }

        void Refresh(bool fit)
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            bool changed = false;
            try
            {
                var checks = StartSettings.CheckAll().ToDictionary(c => c.setting.Id, c => c.line);
                string notHere = StartSettings.WhyNotHere();
                int wrong = 0, shown = 0;
                foreach (var l in required)
                {
                    checks.TryGetValue(l.Setting.Id, out var c);
                    changed |= Show(l.Group, c != null);
                    if (c == null) continue;
                    shown++;
                    if (!c.Ok) wrong++;
                    l.Bar.color = c.Ok ? Color.clear : HsStyle.Ember;
                    string detail = c.Unread ? L("Unread")
                        : c.Ok ? L("Ok", l.Setting.Want()) : L("Wrong", l.Setting.Now(), l.Setting.Want());
                    if (!c.Ok && !c.CanFix && !c.Unread) detail += L("ByHand", l.Setting.Manual());
                    HsUi.Set(l.Detail, detail);
                    changed |= Show(l.Button, !c.Ok && c.CanFix);
                    l.Button.SetEnabled(notHere == null, notHere);
                }
                if (wrong == 0) HsUi.Set(mainFigure, L("AllOk"), HsStyle.Wheat);
                else HsUi.Set(mainFigure, L("WrongCount", wrong, shown), HsStyle.Ember);

                var recLines = new List<StartCheckLine>();
                foreach (var l in recommended)
                {
                    checks.TryGetValue(l.Setting.Id, out var c);
                    changed |= Show(l.Group, c != null);
                    if (c == null) continue;
                    recLines.Add(c);
                    HsUi.Set(l.Detail, c.Unread ? L("Unread")
                        : c.Ok ? L("RecOk", l.Setting.Want()) : L("RecNow", l.Setting.Now(), l.Setting.Want()));
                    changed |= Show(l.Button, !c.Ok && c.CanFix);
                    l.Button.SetEnabled(notHere == null, notHere);
                }
                foreach (var g in groups)
                    changed |= Show(g.Value, recommended.Any(l => l.Setting.Group == g.Key && l.Group.gameObject.activeSelf));
                changed |= Show(recBlock, recLines.Count > 0);
                bool any = StartChecks.AnyRecommendedToSet(recLines);
                setAll.SetEnabled(any && notHere == null, notHere ?? L("SetAllNone"));

                bool fin = Finances.Enabled;
                changed |= Show(changedBlock, fin);
                changed |= Show(openFinance, fin);
                if (fin)
                {
                    var texts = Changed(Finances.Model);
                    for (int i = 0; i < changedLines.Count && i < texts.Length; i++) HsUi.Set(changedLines[i], texts[i]);
                }
            }
            catch (Exception e)
            {
                // Once per different error: logged and said; no «Fix» is offered on texts that may be stale.
                if (lastError != e.Message)
                {
                    Debug.LogError($"[Homestead] start window not refreshed: {e}");
                    ScreenMessages.PostScreenMessage(L("RefreshFailed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                }
                lastError = e.Message;
                foreach (var l in required.Concat(recommended)) Show(l.Button, false);
            }
            if (changed || fit) window.FitHeight();
        }

        static bool Show(Component c, bool on)
        {
            if (c == null || c.gameObject.activeSelf == on) return false;
            c.gameObject.SetActive(on);
            return true;
        }
    }

    /// <summary>The main menu: the next game load gets its settings check again (<see cref="StartWindow"/>).</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, false)]
    public class StartCheckReset : MonoBehaviour
    {
        void Start() => StartWindow.ResetLoadCheck();
    }
}
