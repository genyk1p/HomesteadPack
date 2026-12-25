using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.UI;
using Homestead.Yard;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Ports
{
    /// <summary>
    /// The window of a fuel port (Ф4-6): the node it takes from, the ship's tanks — the table of the yard's refuelling (FuelTable) — «Авто», «Заправить»,
    /// «Остановить»; where the port does not work — why. In a route's sample away from its ends it says the time will count in every flight (ГМ25).
    /// Refreshed twice a second; closes with the port's ship.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class PortWindow : MonoBehaviour
    {
        const float Width = 720, ButtonWidth = 110;
        static PortWindow instance;

        HsWindow window;
        RectTransform list;
        TextMeshProUGUI main, note, warning;
        HsButton auto, refuel, stop;
        Part port;
        PortFill order;
        FuelTable table;
        string signature;
        float refreshedAt;
        readonly List<Action> refreshers = new List<Action>();
        readonly Dictionary<HsField, string> shown = new Dictionary<HsField, string>();

        static string L(string key, params object[] args) => PortFills.L(key, args);

        void Start() => instance = this;

        void OnDestroy()
        {
            if (instance == this) instance = null;
            window?.Destroy();
            window = null;
        }

        public static void Show(Part port) => instance?.Open(port);

        void Open(Part p)
        {
            try
            {
                if (window == null)
                {
                    if (HsCanvas.Get() == null) return;
                    Build();
                }
                if (p != port) table = null;   // what was typed for another ship stays with it
                port = p;
                order = null;
                signature = null;
                window.Visible = true;
                Refresh();
            }
            catch (Exception e)
            {
                Failed("open", e);
            }
        }

        void Failed(string what, Exception e)
        {
            Debug.LogError($"[Homestead] port window: {what} failed: {e}");
            ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
            window?.Destroy();
            window = null;
        }

        void Build()
        {
            window = new HsWindow("port", L("Title"), GameDatabase.Instance.GetTexture("Homestead/Icons/House", false), Width, false);
            var body = HsUi.Vertical(window.Body, "port", 0);
            HsUi.Layout(body, -1, -1, 1);
            main = HsUi.Text(body.transform, "", HsStyle.SizeHeader, HsStyle.Birch, true);
            note = HsUi.Text(body.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            note.enableWordWrapping = true;
            HsUi.Gap(body.transform, HsStyle.Step * 2);
            list = (RectTransform)HsUi.Vertical(body.transform, "tanks", HsStyle.Step / 2).transform;
            warning = HsUi.Text(body.transform, "", HsStyle.SizeLabel, HsStyle.Ember);
            warning.enableWordWrapping = true;
            HsUi.Gap(body.transform, HsStyle.Step);
            var row = new HsRow(body.transform, false, HsStyle.FieldHeight + HsStyle.Step / 2);
            auto = HsButton.Create(row.T, Localizer.Format("#LOC_Homestead_YardW_Auto"), () => table?.Auto(), false, ButtonWidth);
            auto.SetTip(Localizer.Format("#LOC_Homestead_YardW_AutoTip"));
            refuel = HsButton.Create(row.T, Localizer.Format("#LOC_Homestead_YardW_Refuel"), () =>
            {
                table?.Refuel();
                Refresh();
            }, true, ButtonWidth);
            stop = HsButton.Create(row.T, Localizer.Format("#LOC_Homestead_YardW_StopRefuel"), () =>
            {
                table?.StopAll();
                Refresh();
            }, false, ButtonWidth);
        }

        void Update()
        {
            if (window == null || !window.Visible || Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            // the scene is on its way out: its scenarios are gone before its windows
            if (window == null || PortScenario.Instance == null || Routes.Fleets.Registry == null) return;
            // Unity's own null: a wrecked or unloaded part
            if (port == null || port.vessel == null || !port.vessel.loaded)
            {
                window.Visible = false;
                return;
            }
            try
            {
                order = PortFills.Order(port, order);
                string why = PortFills.Refusal(port.vessel, out _, out _);
                bool going = order.Going, works = why == null || going;
                var tanks = order.Ports.Values.Select(t => t.Tank).OrderBy(t => t.Resource, StringComparer.Ordinal).ToList();
                string sig = order.Id + "|" + works + "|" + string.Join(",", tanks.Select(t => t.Resource + (FuelTable.PourGrams(order, t) ? "g" : "")).ToArray());
                if (sig != signature)
                {
                    signature = sig;
                    Rebuild(works, tanks);
                    window.FitHeight();
                }
                HsUi.Set(main, L(works ? "Main" : "MainNone", order.Ship, order.Node));
                HsUi.Set(note, why != null && !going ? why : going ? L("StatusName") + ": " + PortFills.StatusText(order) : L("Note"));
                foreach (var r in refreshers) r();
                string said = works ? SampleNote() : "";
                if (warning.text != said)
                {
                    HsUi.Set(warning, said);
                    window.FitHeight();
                }
                HsUi.Show(warning, said.Length > 0);
                auto.SetEnabled(works && tanks.Count > 0, why ?? L("NoTanks"));
                refuel.SetEnabled(why == null && tanks.Count > 0, why ?? L("NoTanks"));
                stop.SetEnabled(going, Localizer.Format("#LOC_Homestead_YardW_StopNone"));
            }
            catch (Exception e)
            {
                Failed("refresh", e);
            }
        }

        /// <summary>ГМ25: the ship flies a route's sample and this node is not its end — the time here is a part of the way of every flight.</summary>
        string SampleNote()
        {
            foreach (var m in Homestead.Routes.Samples.Recording(port.vessel))
            {
                string key = m.PortPlace(order.Body, order.Biome);
                if (key == null) continue;
                double days = table?.LongestDays() ?? 0;
                return days > 0 ? L(key, Construction.Jobs.Days(days)) : "";   // no flow typed yet — nothing to say
            }
            return "";
        }

        void Rebuild(bool works, List<Yard.Core.YardTank> tanks)
        {
            // what the player typed and did not apply survives (a tank opened or closed, another ship docked) — in the unit it was typed in
            var typed = table == null ? new List<KeyValuePair<string, string>>()
                : table.Pour.Select(p => new KeyValuePair<string, string>(p.Key, p.Value.Text)).Where(p => !string.IsNullOrEmpty(p.Value)).ToList();
            var grams = table?.Grams;
            refreshers.Clear();
            shown.Clear();
            table = null;
            for (int i = list.childCount - 1; i >= 0; i--)
            {
                // gone only at the end of the frame: off now, or the window would fit its height to it
                list.GetChild(i).gameObject.SetActive(false);
                Destroy(list.GetChild(i).gameObject);
            }
            if (!works) return;
            if (tanks.Count == 0)
            {
                HsUi.Text(list, L("NoTanks"), HsStyle.SizeTable, HsStyle.Lichen);
                return;
            }
            table = new FuelTable(() => order, (resource, units, steps) => PortFills.Refuel(order, port, resource, units, steps), resource => TankOrders.Stop(order, resource),
                (IDictionary<string, double> pour, out string why) => TankOrders.Auto(order, pour, out why), shown);
            table.Build(list, tanks, refreshers);
            foreach (var t in typed)
                if (table.Pour.TryGetValue(t.Key, out var field) && table.Grams[t.Key] == grams[t.Key]) field.Text = t.Value;
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Ports.PortWindow)

        /// <summary>Test (MCP): the window of the port and what it shows; <paramref name="what"/>: «open», «auto», «refuel», «stop», «pour» or «flow» with
        /// <paramref name="arg"/> «Resource=text», «show».</summary>
        public static string McpPress(Part port, string what, string arg)
        {
            var w = instance;
            if (w == null) return "no window object in this scene";
            if (what == "open") w.Open(port);
            if (w.window == null || !w.window.Visible) return "closed";
            var kv = (arg ?? "").Split(new[] { '=' }, 2);
            switch (what)
            {
                case "auto": w.table?.Auto(); break;
                case "refuel": w.table?.Refuel(); break;
                case "stop": w.table?.StopAll(); break;
                case "pour":
                case "flow":
                    if (w.table == null || kv.Length != 2 || !(what == "pour" ? w.table.Pour : w.table.Flows).TryGetValue(kv[0], out var field)) return "no such field: " + arg;
                    field.Text = kv[1];
                    break;
            }
            w.Refresh();
            var lines = new List<string> { w.main.text, w.note.text };
            if (w.warning.text.Length > 0) lines.Add("! " + w.warning.text);
            if (w.table != null)
                foreach (var f in w.table.Flows)
                    lines.Add($"{f.Key}: pour «{w.table.Pour[f.Key].Text}» flow «{f.Value.Text}» term «{w.table.Terms[f.Key].text}»");
            return string.Join("\n", lines.ToArray());
        }
    }
}
