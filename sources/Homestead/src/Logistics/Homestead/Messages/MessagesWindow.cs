using System;
using System.Collections.Generic;
using Homestead.Messages.Core;
using Homestead.UI;
using KSP.Localization;
using KSP.UI.Screens;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Homestead.Messages
{
    /// <summary>
    /// The window «Сообщения» (todo/message-log-filter.md; skill homestead-ui): own toolbar button in the Space Center,
    /// the editors, flight and the tracking station. Tab «Журнал» — the messages of the screen's centre of this session,
    /// newest first: the text, Kerbalism's explanation, its severity, vessel, how long ago and how many times; «Скрыть» on a
    /// row hides that kind of message of that vessel (of every vessel when the message came without one, MessageFilter),
    /// «Вернуть» shows it again. A line in Ember on top of both tabs names what does not work (a patch not in, messages
    /// that failed, the file).
    /// A row hidden while the window is open stays in the list until it is closed (to take the click back); the switch
    /// «Показывать скрытые» shows all. Tab «Скрытые» — the hidden kinds of this game, each with «Вернуть». Tab «Космическая
    /// погода» — the star's cycle and its storms for planning (WeatherTab). Only the open tab is refreshed, twice a second.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class MessagesWindow : MonoBehaviour
    {
        const string IconPath = "Homestead/Icons/Messages";
        const string HouseIconPath = "Homestead/Icons/House";

        ApplicationLauncherButton button;
        HsWindow window;
        LogTab logTab;
        HiddenTab hiddenTab;
        WeatherTab weatherTab;
        float refreshedAt = -100;
        bool failed;
        string lastError;

        static bool SceneHasWindow =>
            HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.EDITOR
            || HighLogic.LoadedScene == GameScenes.FLIGHT || HighLogic.LoadedScene == GameScenes.TRACKSTATION;

        void Start()
        {
            if (!SceneHasWindow)
            {
                Destroy(this);
                return;
            }
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Add(RemoveButton);
            if (ApplicationLauncher.Ready) AddButton();
        }

        void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Remove(RemoveButton);
            window?.Destroy();
            window = null;
            RemoveButton(HighLogic.LoadedScene);
        }

        void AddButton()
        {
            if (button != null || ApplicationLauncher.Instance == null) return;
            var icon = GameDatabase.Instance.GetTexture(IconPath, false) ?? Texture2D.whiteTexture;
            button = ApplicationLauncher.Instance.AddModApplication(Open, Hide, null, null, null, null,
                ApplicationLauncher.AppScenes.SPACECENTER | ApplicationLauncher.AppScenes.VAB | ApplicationLauncher.AppScenes.SPH
                | ApplicationLauncher.AppScenes.FLIGHT | ApplicationLauncher.AppScenes.MAPVIEW
                | ApplicationLauncher.AppScenes.TRACKSTATION, icon);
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
                ScreenMessages.PostScreenMessage(MsgText.L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            if (window == null && HsCanvas.Get() == null)
            {
                button?.SetFalse(false);   // the game's UI is not up yet: the next click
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
                Debug.LogError($"[Homestead] messages window failed to open: {e}");
                ScreenMessages.PostScreenMessage(MsgText.L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                button?.SetFalse(false);
                window?.Destroy();
                window = null;
            }
        }

        void Hide()
        {
            if (window == null) return;
            window.Visible = false;
            logTab?.Closed();
        }

        void Build()
        {
            if (HsCanvas.Get() == null) throw new InvalidOperationException("no UI canvas yet");
            var house = GameDatabase.Instance.GetTexture(HouseIconPath, false);
            window = new HsWindow("messages", MsgText.L("Title"), house, HsStyle.MessagesWidth);
            window.Closed = () =>
            {
                button?.SetFalse(false);
                logTab?.Closed();
            };
            logTab = new LogTab();
            hiddenTab = new HiddenTab();
            weatherTab = new WeatherTab();
            window.AddTab(MsgText.L("Tab_Log"), "log");
            window.AddTab(MsgText.L("Tab_Hidden"), "hidden");
            window.AddTab(MsgText.L("Tab_Weather"), "weather");
            logTab.Build(window.Body, () => Refresh(true));
            hiddenTab.Build(window.Body, () => Refresh(true));
            weatherTab.Build(window.Body);
            window.TabChanged = i =>
            {
                HsUi.Show(logTab.Root, i == 0);
                HsUi.Show(hiddenTab.Root, i == 1);
                HsUi.Show(weatherTab.Root, i == 2);
                Refresh(true);
            };
            window.SelectTab(window.SavedTab);
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (Time.realtimeSinceStartup - refreshedAt >= HsStyle.RefreshSeconds) Refresh(false);
        }

        void Refresh(bool fit)
        {
            refreshedAt = Time.realtimeSinceStartup;
            try
            {
                MessageStore.Follow();
                var changed = window.CurrentTab == 2 ? weatherTab.Refresh()
                    : window.CurrentTab == 1 ? hiddenTab.Refresh() : logTab.Refresh(Time.realtimeSinceStartup);
                if (changed || fit) window.FitHeight();
            }
            catch (Exception e)
            {
                // logged and shown when it differs from the last error; the tab keeps its last texts
                var text = e.ToString();
                if (lastError != text)
                {
                    Debug.LogError($"[Homestead] messages window: {e}");
                    ScreenMessages.PostScreenMessage(MsgText.L("Failed"), 8f, ScreenMessageStyle.UPPER_CENTER);
                }
                lastError = text;
            }
        }
    }

    /// <summary>Texts of the messages window: keys #LOC_Homestead_MsgWin_* (en-us and ru).</summary>
    static class MsgText
    {
        internal static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_MsgWin_" + key, args);

        static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);
        internal static string Warn(string s) => $"<color={Hex(HsStyle.Ember)}>{s}</color>";

        /// <summary>A name or text as it is: rich text tags in it are not read.</summary>
        internal static string Raw(string s) => "<noparse>" + (s ?? "").Replace("</noparse>", "") + "</noparse>";

        internal static bool Serious(MessageSeverity s) =>
            s == MessageSeverity.Danger || s == MessageSeverity.Fatality || s == MessageSeverity.Breakdown;

        internal static string Ago(double seconds)
        {
            if (seconds < 60) return L("Ago_Now");
            if (seconds < 3600) return L("Ago_Min", (int)(seconds / 60));
            return L("Ago_Hour", (int)(seconds / 3600));
        }

        /// <summary>Who sent it: the vessel's name, or «Kerbalism» / «игра» for a message without a vessel.</summary>
        internal static string From(uint vessel, string name, MessageSource source) =>
            vessel != 0 ? Raw(string.IsNullOrEmpty(name) ? L("NoName") : name)
            : source == MessageSource.Kerbalism ? L("From_Kerbalism") : L("From_Game");

        internal static string HideTip(LogRow r) =>
            r.Vessel != 0 ? L("HideTip", Raw(string.IsNullOrEmpty(r.VesselName) ? L("NoName") : r.VesselName)) : L("HideTipAll");

        /// <summary>What does not work, one Ember line for the top of both tabs; null when all works.</summary>
        internal static string Problems()
        {
            var parts = new List<string>();
            if (!MessageHub.GamePatched) parts.Add(L("Problem_Game"));
            if (MessageHub.KerbalismFound && MessageHub.KerbalismPosts < 3) parts.Add(L("Problem_Kerbalism", MessageHub.KerbalismPosts));
            if (MessageHub.KerbalismFound && MessageHub.KerbalismPosts > 0 && MessageHub.ContextPatched < MessageHub.ContextMethods)
                parts.Add(L("Problem_Context"));
            if (MessageHub.FailedMessages > 0) parts.Add(L("Problem_Failed", MessageHub.FailedMessages));
            if (MessageStore.Failed) parts.Add(L("Problem_File"));
            if (parts.Count == 0) return null;
            parts.Add(L("Problem_Log"));
            return string.Join(" ", parts.ToArray());
        }

        /// <summary>Show the problems line (made by HsUi.Text in Ember); true when it came or went.</summary>
        internal static bool ShowProblems(TextMeshProUGUI line)
        {
            var p = Problems();
            HsUi.Set(line, p ?? "");
            bool on = p != null;
            if (line.gameObject.activeSelf == on) return false;
            HsUi.Show(line, on);
            return true;
        }
    }

    /// <summary>The tab «Журнал»: the switch, a line of what the button does, the rows (pooled: a view a shown row).</summary>
    class LogTab
    {
        public RectTransform Root;
        HsToggle showHidden;
        TextMeshProUGUI toggleLabel, empty, problem;
        RectTransform list;
        Action resized;
        bool all;
        readonly List<RowView> views = new List<RowView>();
        /// <summary>Rows hidden while the window is open: kept in the list until it is closed.</summary>
        readonly HashSet<LogRow> justHidden = new HashSet<LogRow>();
        readonly List<LogRow> shown = new List<LogRow>();
        int logVersion = -1, filterVersion = -1;
        bool lastAll;

        public void Build(Transform body, Action onResize)
        {
            resized = onResize;
            var v = HsUi.Vertical(body, "log", 0);
            HsUi.Layout(v, -1, -1, 1);
            Root = (RectTransform)v.transform;
            problem = HsUi.Text(Root, "", HsStyle.SizeLabel, HsStyle.Ember);
            HsUi.Show(problem, false);
            showHidden = HsToggle.Create(Root, MsgText.L("ShowHidden", 0), () => all, on =>
            {
                all = on;
                resized?.Invoke();
            });
            toggleLabel = showHidden.GetComponentInChildren<TextMeshProUGUI>();
            // One «?» for every row's grey line (severity, whose, when, ×N) instead of a mark on each message.
            HsHint.On(HsUi.Text(Root, MsgText.L("LogNote"), HsStyle.SizeLabel, HsStyle.Lichen), "Msg_Row");
            HsUi.Gap(Root, HsStyle.GroupGap);
            empty = HsUi.Text(Root, MsgText.L("LogEmpty"), HsStyle.SizeTable, HsStyle.Lichen);
            var l = HsUi.Vertical(Root, "rows", 0);
            HsUi.Layout(l, -1, -1, 1);
            list = (RectTransform)l.transform;
        }

        public void Closed() => justHidden.Clear();

        /// <summary>True when rows came, went or changed height (the window fits its height).</summary>
        public bool Refresh(double now)
        {
            var log = MessageHub.Log;
            var filter = MessageHub.Filter;
            bool changed = MsgText.ShowProblems(problem);
            if (log.Version != logVersion || filter.Version != filterVersion || all != lastAll)
            {
                logVersion = log.Version;
                filterVersion = filter.Version;
                lastAll = all;
                shown.Clear();
                int hiddenRows = 0;
                justHidden.RemoveWhere(r => !Contains(log.Rows, r));
                foreach (var r in log.Rows)
                {
                    bool hidden = filter.IsHidden(r.Kind, r.Vessel);
                    if (hidden) hiddenRows++;
                    if (!hidden || all || justHidden.Contains(r)) shown.Add(r);
                }
                HsUi.Set(toggleLabel, MsgText.L("ShowHidden", hiddenRows));
                while (views.Count < shown.Count) views.Add(new RowView(list, Toggle));
                for (int i = 0; i < views.Count; i++)
                {
                    bool on = i < shown.Count;
                    if (views[i].Root.gameObject.activeSelf != on)
                    {
                        HsUi.Show(views[i].Root, on);
                        changed = true;
                    }
                }
                bool none = shown.Count == 0;
                if (empty.gameObject.activeSelf != none)
                {
                    HsUi.Show(empty, none);
                    changed = true;
                }
                HsUi.Set(empty, MsgText.L(log.Rows.Count > 0 ? "LogAllHidden" : "LogEmpty"));
            }
            for (int i = 0; i < shown.Count; i++)
                changed |= views[i].Set(shown[i], filter.IsHidden(shown[i].Kind, shown[i].Vessel), now, i % 2 == 1);
            return changed;
        }

        static bool Contains(IReadOnlyList<LogRow> rows, LogRow r)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] == r) return true;
            return false;
        }

        void Toggle(LogRow r)
        {
            bool hide = !MessageHub.Filter.IsHidden(r.Kind, r.Vessel);
            MessageHub.SetHidden(r, hide);
            if (hide) justHidden.Add(r);
            else justHidden.Remove(r);
            resized?.Invoke();
        }
    }

    /// <summary>A row of the log: a bar on the left for danger, the text, Kerbalism's explanation, «who, when, how many
    /// times», and the button on the right.</summary>
    class RowView
    {
        internal const float ButtonWidth = 84;

        public readonly RectTransform Root;
        readonly Image back, bar;
        readonly TextMeshProUGUI text, sub, meta;
        readonly HsButton button;
        LogRow row;
        string textNow, subNow, metaNow;
        bool hiddenNow, hasState;

        public RowView(Transform parent, Action<LogRow> toggle)
        {
            var h = HsUi.Horizontal(parent, "message", HsStyle.ColGap,
                new RectOffset(HsStyle.Step * 3, HsStyle.Step, HsStyle.Step * 2, HsStyle.Step * 2));
            h.childAlignment = TextAnchor.UpperLeft;
            Root = (RectTransform)h.transform;
            Root.gameObject.AddComponent<CanvasRenderer>();
            back = Root.gameObject.AddComponent<Image>();
            back.color = Color.clear;
            back.raycastTarget = false;
            HsUi.Layout(Root, -1, -1, 1);

            // the bar of a danger: the row's whole height at its left edge, outside the layout
            var b = HsUi.Node(Root, "bar");
            b.anchorMin = new Vector2(0, 0);
            b.anchorMax = new Vector2(0, 1);
            b.pivot = new Vector2(0, 0.5f);
            b.sizeDelta = new Vector2(HsStyle.WarningBar, 0);
            b.anchoredPosition = Vector2.zero;
            b.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            b.gameObject.AddComponent<CanvasRenderer>();
            bar = b.gameObject.AddComponent<Image>();
            bar.color = HsStyle.Ember;
            bar.raycastTarget = false;

            var c = HsUi.Vertical(Root, "texts", HsStyle.Step / 2);
            HsUi.Layout(c, -1, -1, 1);
            text = HsUi.Text(c.transform, "", HsStyle.SizeTable, HsStyle.Birch);
            text.richText = false;
            sub = HsUi.Text(c.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            sub.richText = false;
            meta = HsUi.Text(c.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            button = HsButton.Create(Root, MsgText.L("Hide"), () => toggle(row), false, ButtonWidth);
        }

        /// <summary>Show a row; true when any of its texts changed (its height may have: the window fits it). A row's text
        /// changes in place: messages that differ in numbers are one row with the last text (MessageLog).</summary>
        public bool Set(LogRow r, bool hidden, double now, bool stripe)
        {
            bool changed = false;
            var stripeColor = stripe ? HsStyle.Stripe : Color.clear;
            if (back.color != stripeColor) back.color = stripeColor;
            if (row != r || !hasState || hidden != hiddenNow || r.Text != textNow || r.Sub != subNow)
            {
                row = r;
                hiddenNow = hidden;
                textNow = r.Text;
                subNow = r.Sub;
                hasState = true;
                HsUi.Set(text, r.Text, hidden ? HsStyle.Mist : HsStyle.Birch);
                HsUi.Set(sub, r.Sub, hidden ? HsStyle.Mist : HsStyle.Lichen);
                var subOn = r.Sub.Length > 0;
                if (sub.gameObject.activeSelf != subOn) HsUi.Show(sub, subOn);
                HsUi.Show(bar, MsgText.Serious(r.Severity) && !hidden);
                button.SetText(MsgText.L(hidden ? "Show" : "Hide"));
                button.SetTip(hidden ? MsgText.L("ShowTip") : MsgText.HideTip(r));
                changed = true;
            }
            var m = Meta(r, hidden, now);
            if (m != metaNow)
            {
                metaNow = m;
                HsUi.Set(meta, m);
                changed = true;
            }
            return changed;
        }

        static string Meta(LogRow r, bool hidden, double now)
        {
            var parts = new List<string>(5);
            if (r.Severity != MessageSeverity.None)
            {
                var word = MsgText.L("Sev_" + r.Severity);
                parts.Add(MsgText.Serious(r.Severity) && !hidden ? MsgText.Warn(word) : word);
            }
            if (hidden) parts.Add(MsgText.L("HiddenMark"));
            parts.Add(MsgText.From(r.Vessel, r.VesselName, r.Source));
            parts.Add(MsgText.Ago(now - r.Last));
            if (r.Count > 1) parts.Add(MsgText.L("Times", r.Count));
            return string.Join(", ", parts.ToArray());
        }
    }

    /// <summary>The tab «Скрытые»: the hidden kinds of this game, a sample text, whose, «Вернуть».</summary>
    class HiddenTab
    {
        public RectTransform Root;
        TextMeshProUGUI empty, problem;
        RectTransform list;
        Action resized;
        readonly List<HiddenView> views = new List<HiddenView>();
        int filterVersion = -1;

        public void Build(Transform body, Action onResize)
        {
            resized = onResize;
            var v = HsUi.Vertical(body, "hidden", 0);
            HsUi.Layout(v, -1, -1, 1);
            Root = (RectTransform)v.transform;
            problem = HsUi.Text(Root, "", HsStyle.SizeLabel, HsStyle.Ember);
            HsUi.Show(problem, false);
            HsUi.Text(Root, MsgText.L("HiddenNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(Root, HsStyle.GroupGap);
            empty = HsUi.Text(Root, MsgText.L("HiddenEmpty"), HsStyle.SizeTable, HsStyle.Lichen);
            var l = HsUi.Vertical(Root, "rows", 0);
            HsUi.Layout(l, -1, -1, 1);
            list = (RectTransform)l.transform;
        }

        public bool Refresh()
        {
            var filter = MessageHub.Filter;
            bool changed = MsgText.ShowProblems(problem);
            var all = filter.All;
            if (filter.Version != filterVersion)
            {
                filterVersion = filter.Version;
                while (views.Count < all.Count) views.Add(new HiddenView(list, h =>
                {
                    MessageHub.Show(h);
                    resized?.Invoke();
                }));
                for (int i = 0; i < views.Count; i++)
                {
                    bool on = i < all.Count;
                    if (views[i].Root.gameObject.activeSelf != on)
                    {
                        HsUi.Show(views[i].Root, on);
                        changed = true;
                    }
                }
                bool none = all.Count == 0;
                if (empty.gameObject.activeSelf != none)
                {
                    HsUi.Show(empty, none);
                    changed = true;
                }
            }
            // newest hidden first
            for (int i = 0; i < all.Count; i++)
                changed |= views[i].Set(all[all.Count - 1 - i], i % 2 == 1);
            return changed;
        }
    }

    class HiddenView
    {
        public readonly RectTransform Root;
        readonly Image back;
        readonly TextMeshProUGUI text, meta;
        HiddenKind kind;
        string metaNow;

        public HiddenView(Transform parent, Action<HiddenKind> show)
        {
            var h = HsUi.Horizontal(parent, "hidden", HsStyle.ColGap,
                new RectOffset(HsStyle.Step * 3, HsStyle.Step, HsStyle.Step * 2, HsStyle.Step * 2));
            h.childAlignment = TextAnchor.UpperLeft;
            Root = (RectTransform)h.transform;
            Root.gameObject.AddComponent<CanvasRenderer>();
            back = Root.gameObject.AddComponent<Image>();
            back.color = Color.clear;
            back.raycastTarget = false;
            HsUi.Layout(Root, -1, -1, 1);
            var c = HsUi.Vertical(Root, "texts", HsStyle.Step / 2);
            HsUi.Layout(c, -1, -1, 1);
            text = HsUi.Text(c.transform, "", HsStyle.SizeTable, HsStyle.Birch);
            text.richText = false;
            meta = HsUi.Text(c.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            var b = HsButton.Create(Root, MsgText.L("Show"), () => show(kind), false, RowView.ButtonWidth);
            b.SetTip(MsgText.L("ShowTip"));
        }

        public bool Set(HiddenKind h, bool stripe)
        {
            bool changed = false;
            var stripeColor = stripe ? HsStyle.Stripe : Color.clear;
            if (back.color != stripeColor) back.color = stripeColor;
            if (kind != h)
            {
                kind = h;
                HsUi.Set(text, h.Text);
                changed = true;
            }
            var who = h.Vessel != 0 ? MsgText.From(h.Vessel, h.VesselName, MessageSource.Kerbalism) : MsgText.L("AllVessels");
            var m = h.Count > 0 ? MsgText.L("HiddenMeta", who, h.Count) : who;
            if (m != metaNow)
            {
                metaNow = m;
                HsUi.Set(meta, m);
            }
            return changed;
        }
    }
}
