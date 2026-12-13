using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Service.Core;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Service
{
    /// <summary>
    /// The window «Материалы ТО» of the editor (todo/eng-tz.md Э9е; skill homestead-ui): the kits and materials one maintenance in flight of the
    /// ship takes against what it carries, for how many sessions that is, and «Залить» of the supply containers for N sessions.
    /// Opened from the menu of a supply container, a pod or a probe core. Refreshed twice a second while open.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public class MaterialsWindow : MonoBehaviour
    {
        const float Width = 660, UnitsWidth = 92, ButtonWidth = 28, CountWidth = 24;
        static MaterialsWindow instance;

        HsWindow window;
        TextMeshProUGUI main, note, who, count, said, fullHead;
        HsButton fill, less;
        readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        Row kits, mix;
        int sessions = 1;
        float refreshedAt;
        string failed;

        sealed class Row
        {
            public HsRow Line;
            public TextMeshProUGUI Need, Full, Have, Room;
        }

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Service_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        void Start() => instance = this;

        void OnDestroy()
        {
            window?.Destroy();
            window = null;
            if (instance == this) instance = null;
        }

        void Update()
        {
            if (window == null || !window.Visible || Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        internal static void Open()
        {
            string no = Show();
            if (no != null) Messenger.DisplayMessage(no);
        }

        /// <summary>Null — open; else why not (for the player).</summary>
        internal static string Show()
        {
            if (!ServiceData.On) return L("Off");
            if (instance == null || HsCanvas.Get() == null)
            {
                Debug.LogError($"[Homestead] materials window: {(instance == null ? "its object is not in this scene" : "the UI canvas is not up")}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            try
            {
                if (instance.window == null) instance.Build();
                instance.window.Visible = true;
                HsUi.Set(instance.said, "");
                instance.Refresh();
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] materials window did not open: {e}");
                instance.window?.Destroy();   // half built: made anew at the next open
                instance.window = null;
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
        }

        void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            window = new HsWindow("servicematerials", L("MaterialsTitle"), icon, Width, false);
            var t = window.Body;
            main = HsUi.Text(t, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            note = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            who = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(t, HsStyle.GroupGap);
            var head = new HsRow(t, false);
            head.Label(L("ColMaterial"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(UnitsWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColSession");
            fullHead = head.Number(UnitsWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            fullHead.text = L("ColFull");
            fullHead.raycastTarget = true;
            HsUi.Tooltip(fullHead, L("ColFullTip"));
            head.Number(UnitsWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColAboard");
            head.Number(UnitsWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColRoom");
            bool stripe = true;
            kits = Line(t, L("Kits"), stripe);
            mix = Line(t, L("MixRow"), stripe = !stripe);
            foreach (string m in ServiceData.Materials) rows[m] = Line(t, ServiceData.Title(m), stripe = !stripe);
            HsUi.Gap(t, HsStyle.GroupGap);
            var act = HsUi.Horizontal(t, "act", HsStyle.Step * 2);
            HsUi.Text(act.transform, L("Sessions"), HsStyle.SizeTable, HsStyle.Birch, false, TextAlignmentOptions.MidlineLeft, -1, false);
            less = HsButton.Create(act.transform, "-", () => Step(-1), false, ButtonWidth);
            count = HsUi.Text(act.transform, "1", HsStyle.SizeTable, HsStyle.Birch, false, TextAlignmentOptions.Midline, CountWidth, false);
            HsButton.Create(act.transform, "+", () => Step(1), false, ButtonWidth);
            fill = HsButton.Create(act.transform, L("Fill"), () => FillTanks(), true);
            said = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Ember);
        }

        static Row Line(Transform t, string label, bool stripe)
        {
            var r = new HsRow(t, stripe);
            r.Label(label);
            return new Row { Line = r, Need = r.Number(UnitsWidth), Full = r.Number(UnitsWidth), Have = r.Number(UnitsWidth), Room = r.Number(UnitsWidth) };
        }

        void Step(int d)
        {
            sessions = Mathf.Clamp(sessions + d, 0, 99);
            Refresh();
        }

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                var p = EditorMaterials.Make();
                HsUi.Set(main, p.Session.Nodes == 0 ? L("SessionNone") : L("SessionMain", p.Session.Kits, FlightService.Number(p.Session.WorkT * 1000)));
                HsUi.Set(note, L("SessionNote", p.Session.Nodes, p.Shop, p.Yard));
                var top = p.Steps.OrderByDescending(s => s.N).FirstOrDefault();
                HsUi.Set(who, top == null ? "" : L("SessionWho", ServiceData.Who(top)));
                bool full = p.HasFull;
                HsUi.Show(fullHead, full);
                Set(kits, p.Session.Kits.ToString(), p.Full.Kits.ToString(), p.Kits.ToString(), "", p.Kits < p.Session.Kits, full);
                Set(mix, p.Session.Nodes == 0 ? "" : L("Litres", FlightService.Number(p.MixLitres)), "", L("Litres", NumberFormat.Number(p.MixHave, 1, Ru)),
                    L("Litres", NumberFormat.Number(p.MixRoom, 0, Ru)), false, full);
                foreach (var kv in rows)
                {
                    double need = p.SessionUnits.TryGetValue(kv.Key, out double u) ? u : 0, worn = p.FullUnits.TryGetValue(kv.Key, out double f) ? f : 0;
                    Set(kv.Value, FlightService.Number(need), FlightService.Number(worn), NumberFormat.Number(p.Have[kv.Key], 1, Ru),
                        NumberFormat.Number(p.Room[kv.Key], 0, Ru), p.Have[kv.Key] < need * (1 - 1e-6) - 1e-6, full);
                }
                HsUi.Set(count, sessions.ToString());
                less.SetEnabled(sessions > 0, L("FillZero"));
                // a ship without nodes of its own (a supply ship): «for N» of it would empty the tanks
                fill.SetEnabled(p.Tanks.Count > 0 && p.Session.Nodes > 0, L(p.Tanks.Count == 0 ? "FillNoTanks" : "FillNoNodes"));
                if (p.Tanks.Count > 0 && p.Session.Nodes > 0) fill.SetTip(sessions > 0 ? L("FillTip", sessions) : L("FillZero"));
                if (failed != null) HsUi.Set(said, "");   // it works again: its failure is not kept on the screen
                failed = null;
                window.FitHeight();
            }
            catch (Exception e)
            {
                if (failed != e.Message)
                {
                    failed = e.Message;
                    Debug.LogError($"[Homestead] materials window not refreshed: {e}");
                }
                fill.SetEnabled(false, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                HsUi.Set(said, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), HsStyle.Ember);
            }
        }

        static void Set(Row r, string need, string full, string have, string room, bool isShort, bool showFull)
        {
            HsUi.Set(r.Need, need);
            HsUi.Show(r.Full, showFull);
            HsUi.Set(r.Full, full);
            HsUi.Set(r.Have, have, isShort ? HsStyle.Ember : HsStyle.Birch);
            HsUi.Set(r.Room, room);
        }

        string FillTanks()
        {
            var f = EditorMaterials.Fill(sessions);
            string text = f.Short.Count == 0 ? (sessions > 0 ? L("Filled", sessions) : L("FilledNone"))
                : L("FilledShort", string.Join(", ", f.Short.Select(kv => L("LackUnits", ServiceData.Title(kv.Key), FlightService.Number(kv.Value))).ToArray()).TrimEnd('.'));
            HsUi.Set(said, text, f.Short.Count == 0 ? HsStyle.Lichen : HsStyle.Ember);
            Refresh();
            return text;
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Service.MaterialsWindow)

        /// <summary>Test (MCP): the window, as its button opens it, and what it shows.</summary>
        public static string McpOpen() => Show() ?? McpState();

        /// <summary>Test (MCP): «Залить» for N sessions — what it says and shows after.</summary>
        public static string McpFill(int n)
        {
            if (instance?.window == null || !instance.window.Visible) return "closed";
            instance.sessions = Mathf.Clamp(n, 0, 99);
            return instance.FillTanks() + "\n" + McpState();
        }

        /// <summary>Test (MCP): what the window shows.</summary>
        public static string McpState()
        {
            var w = instance;
            if (w == null) return "no window object in this scene";
            if (w.window == null || !w.window.Visible) return "closed";
            string T(string name, Row r) => $"{name}: {r.Need.text} | {(r.Full.gameObject.activeSelf ? r.Full.text : "-")} | {r.Have.text} | {r.Room.text}";
            var lines = new List<string> { w.main.text, w.note.text, w.who.text, T("kits", w.kits), T("mix", w.mix) };
            lines.AddRange(w.rows.Select(r => T(r.Key, r.Value)));
            lines.Add("sessions " + w.sessions + (w.failed != null ? "; failed: " + w.failed : ""));
            return string.Join("\n", lines.ToArray());
        }
    }
}
