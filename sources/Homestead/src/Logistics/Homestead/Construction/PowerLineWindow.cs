using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Solar;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The window «Линии электропередачи» of a node (7.5; С37, С43; skill homestead-ui): the power free at it and the kits on its
    /// warehouse; its lines — a row a pair: the other node, the way, the lines and what they carry; which way and how many kW go, «Задать»,
    /// «Снять» (one line); the other nodes of the body, the nearest first, with the cable a line to each takes and «Проложить» — as many
    /// lines as the field says. Tab «Солнечные поля» (С32–С35; Solar/SolarFields): the node's fields — the way, the stations and what they
    /// give of what the lines carry, what one station gives at the field's light, «Поставить» (a station of the warehouse, JobsField),
    /// «Убрать»; below — a new field at a point, or where the active vessel stands. Opened by the warehouse tab. In the Space Center, the
    /// tracking station and flight.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class PowerLineWindow : MonoBehaviour
    {
        const float Width = 600, ButtonWidth = 92, FieldWidth = 84, SideWidth = 100, LimitWidth = 130, CableWidth = 150, PointSide = 60;
        const int TabLines = 0, TabFields = 1;

        static PowerLineWindow instance;

        HsWindow window;
        TextMeshProUGUI freeLine, storeLine, none, layNone;
        RectTransform linesTab, fieldsTab, lineRows, layRows, fieldRows;
        HsField count, latField, lonField;
        HsButton latSide, lonSide, hereButton;
        TextMeshProUGUI noFields;
        bool south, west;
        string body, biome;

        sealed class FieldRow
        {
            public string Name;
            public TextMeshProUGUI Title, Power, Light;
            public HsButton Put, Remove;
        }

        readonly List<FieldRow> fields = new List<FieldRow>();
        string fieldsShown;

        sealed class PairRow
        {
            public int Id;
            public TextMeshProUGUI Title, Limit;
            public HsButton Side, Set, Down;
            public HsField Kw;
            public bool Give = true;
            public int Shown = int.MinValue;
        }

        sealed class LayRow
        {
            public string To;
            public TextMeshProUGUI Title, Cable;
            public HsButton Lay;
        }

        readonly List<PairRow> pairs = new List<PairRow>();
        readonly List<LayRow> lays = new List<LayRow>();
        string pairsShown, laysShown, failed;
        float refreshedAt;

        static string L(string key, params object[] args) => PowerLines.L(key, args);
        static string F(string key, params object[] args) => SolarFields.L(key, args);

        static bool SceneHasWindow =>
            HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.FLIGHT || HighLogic.LoadedScene == GameScenes.TRACKSTATION;

        void Start()
        {
            if (!SceneHasWindow)
            {
                Destroy(this);
                return;
            }
            instance = this;
        }

        void OnDestroy()
        {
            window?.Destroy();
            window = null;
            if (instance == this) instance = null;
        }

        /// <summary>The window of body:biome. Null — open; else why not (for the player).</summary>
        internal static string Show(string body, string biome)
        {
            if (instance == null || HsCanvas.Get() == null) return L("Failed");
            try
            {
                instance.Open(body, biome);
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] lines: the window of {body}:{biome} did not open: {e}");
                instance.window?.Destroy();   // half built: made anew at the next open
                instance.window = null;
                return L("Failed");
            }
        }

        void Open(string b, string bi)
        {
            if (window == null) Build();
            body = b;
            biome = bi;
            pairsShown = laysShown = fieldsShown = null;
            window.Visible = true;
            window.SelectTab(window.CurrentTab);
            Refresh();
        }

        void Build()
        {
            pairs.Clear();
            lays.Clear();
            fields.Clear();
            pairsShown = laysShown = fieldsShown = null;
            window = new HsWindow("powerlines", L("Title"), GameDatabase.Instance.GetTexture("Homestead/Icons/House", false), Width);
            window.Closed = HsDropdown.Close;
            window.AddTab(L("TabTitle"));
            window.AddTab(F("TabTitle"));
            freeLine = HsUi.Text(window.Body, "", HsStyle.SizeHeader, HsStyle.Birch, true);
            storeLine = HsUi.Text(window.Body, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(window.Body, HsStyle.GroupGap);
            linesTab = (RectTransform)HsUi.Vertical(window.Body, "lines", 0).transform;
            fieldsTab = (RectTransform)HsUi.Vertical(window.Body, "fields", 0).transform;
            BuildLines(linesTab);
            BuildFields(fieldsTab);
            window.TabChanged = tab =>
            {
                HsDropdown.Close();
                HsUi.Show(linesTab, tab == TabLines);
                HsUi.Show(fieldsTab, tab == TabFields);
                if (window.Visible) Refresh();
            };
            window.SelectTab(TabLines);
        }

        void BuildLines(Transform root)
        {
            HsUi.Text(root, L("HeadLines"), HsStyle.SizeHeader, HsStyle.Birch, true);
            none = HsUi.Text(root, L("HeadNone"), HsStyle.SizeLabel, HsStyle.Lichen);
            lineRows = (RectTransform)HsUi.Vertical(root, "pairs", 0).transform;
            HsUi.Gap(root, HsStyle.GroupGap);
            var head = new HsRow(root, false, HsStyle.FieldHeight + HsStyle.Step * 2).FlushRight();
            head.Label(L("HeadLay"), -1, HsStyle.SizeHeader, HsStyle.Birch, true);
            head.Label(L("LayCount"), SideWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            count = HsField.Create(head.T, FieldWidth);
            count.Text = "1";
            HsUi.Text(root, L("LayNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            layNone = HsUi.Text(root, L("LayNone"), HsStyle.SizeLabel, HsStyle.Lichen);
            layRows = (RectTransform)HsUi.Vertical(root, "lay", 0).transform;
        }

        void BuildFields(Transform root)
        {
            HsUi.Text(root, F("Note"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.Step * 2);
            noFields = HsUi.Text(root, F("None"), HsStyle.SizeLabel, HsStyle.Lichen);
            fieldRows = (RectTransform)HsUi.Vertical(root, "fieldrows", 0).transform;
            HsUi.Gap(root, HsStyle.GroupGap);
            HsUi.Text(root, F("NewHead"), HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Text(root, F("NewNote", LineKits.N(Bases.BasesOptions.MinRadius, 0)), HsStyle.SizeLabel, HsStyle.Lichen);
            var own = new HsRow(root, false, HsStyle.FieldHeight + HsStyle.Step * 2).FlushRight();
            own.Label(F("Latitude"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            latField = HsField.Create(own.T, FieldWidth).AsDecimal();
            latSide = HsButton.Create(own.T, "", () => Side(ref south), false, PointSide);
            own.Label(F("Longitude"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            lonField = HsField.Create(own.T, FieldWidth).AsDecimal();
            lonSide = HsButton.Create(own.T, "", () => Side(ref west), false, PointSide);
            var buttons = new HsRow(root, false, HsStyle.ButtonHeight + HsStyle.Step).FlushRight();
            HsUi.Layout(HsUi.Node(buttons.T, "space"), -1, -1, 1);
            hereButton = HsButton.Create(buttons.T, F("Here"), Here, false, SideWidth + ButtonWidth);
            HsButton.Create(buttons.T, F("Mark"), Mark, true, ButtonWidth);
            Sides();
        }

        void Side(ref bool side)
        {
            side = !side;
            Sides();
        }

        void Sides()
        {
            latSide.SetText(F(south ? "South" : "North"));
            lonSide.SetText(F(west ? "West" : "East"));
        }

        static Vessel Standing(string body)
        {
            var v = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            return v != null && v.mainBody != null && v.mainBody.name == body && v.LandedOrSplashed ? v : null;
        }

        /// <summary>«Место корабля»: the point of the active vessel into the fields.</summary>
        void Here()
        {
            var v = Standing(body);
            if (v == null) return;
            double lon = ((v.longitude + 180) % 360 + 360) % 360 - 180;
            latField.Text = Math.Abs(v.latitude).ToString("0.#####", CultureInfo.InvariantCulture);
            lonField.Text = Math.Abs(lon).ToString("0.#####", CultureInfo.InvariantCulture);
            south = v.latitude < 0;
            west = lon < 0;
            Sides();
        }

        static bool Parse(string text, double max, out double v) =>
            double.TryParse((text ?? "").Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v) && v <= max;

        void Mark()
        {
            bool lat = Parse(latField.Text, 90, out double la), lon = Parse(lonField.Text, 180, out double lo);
            latField.SetInvalid(!lat);
            lonField.SetInvalid(!lon);
            Act(() => !lat || !lon ? F("BadPoint") : SolarFields.Found(body, biome, south ? -la : la, west ? -lo : lo, out _));
        }

        void Fields()
        {
            var all = SolarFields.Of(body, biome);
            string sig = string.Join("|", all.Select(f => f.Name).ToArray());
            if (sig != fieldsShown)
            {
                fieldsShown = null;
                Clear(fieldRows);
                fields.Clear();
                for (int i = 0; i < all.Count; i++) fields.Add(Field(all[i].Name, i % 2 == 1));
                fieldsShown = sig;
            }
            HsUi.Show(noFields, all.Count == 0);
            bool here = Standing(body) != null;
            hereButton.SetEnabled(here, F("HereNo"));
            var stations = fields.Count > 0 ? Jobs.FieldStations(body, biome) : new List<Place>();
            foreach (var row in fields)
            {
                var f = all.FirstOrDefault(x => x.Name == row.Name);
                if (f == null) continue;
                var line = PowerLines.Between(body, biome, f.Name);
                HsUi.Set(row.Title, F("RowTitle", SolarFields.Title(f), LineKits.N(PowerLines.Way(body, biome, f.Name), 1), SolarFields.StationsIn(f).Count));
                HsUi.Set(row.Power, line == null ? F("RowNoLine") : F("RowPower", HomesteadUnits.Format(SolarFields.PowerOf(f)), HomesteadUnits.Format(PowerLines.Capacity(line))),
                    line == null ? HsStyle.Ember : HsStyle.Birch);
                double? pending = SolarSites.Pending(body, f.Name);
                HsUi.Set(row.Light, SolarSites.Both(f.Solar, out int still, out int tracking) ? F("RowLight", still, tracking)
                    : pending != null ? F("RowCounting", LineKits.N(pending.Value * 100, 0)) : F("RowDark"));
                string no = stations.Count == 0 ? F("NoStations") : line == null ? F("NoLine") : null;
                row.Put.SetEnabled(no == null, no);
                if (no == null) row.Put.SetTip(F("PutTip"));
                string keep = SolarFields.RemoveRefusal(f);
                row.Remove.SetEnabled(keep == null, keep);
            }
        }

        FieldRow Field(string name, bool stripe)
        {
            var row = new FieldRow { Name = name };
            var top = new HsRow(fieldRows, stripe).FlushRight();
            row.Title = top.Label("");
            row.Power = top.Number(CableWidth);
            var r = new HsRow(fieldRows, stripe, HsStyle.ButtonHeight + HsStyle.Step).FlushRight();
            row.Light = r.Label("", -1, HsStyle.SizeLabel, HsStyle.Lichen);
            row.Put = HsButton.Create(r.T, F("Put"), () => Pick(row), false, ButtonWidth);
            row.Remove = HsButton.Create(r.T, F("Remove"), () => Act(() => SolarFields.Remove(body, name)), false, ButtonWidth);
            return row;
        }

        /// <summary>«Поставить»: the stations of the warehouse, by kind.</summary>
        void Pick(FieldRow row)
        {
            var stations = Jobs.FieldStations(body, biome).GroupBy(p => JoiningModule.FromSnapshot(p.Part)?.Option?.DisplayName ?? p.PartName).ToList();
            HsDropdown.Open((RectTransform)row.Put.transform, stations.Select(g => new HsDropdown.Item { Text = g.Key, Note = F("OnStore", g.Count()) }).ToList(),
                i => Act(() => Jobs.QueueField(body, biome, row.Name, stations[i].First().Id)));
        }

        void Update()
        {
            if (window == null || !window.Visible || !SceneHasWindow || Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) Destroy(t.GetChild(i).gameObject);
        }

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            try
            {
                var depot = Valve.DebtValve.DepotOf(body, biome);
                if (depot == null)
                {
                    HsUi.Set(freeLine, L("Gone"), HsStyle.Ember);
                    return;
                }
                int free = depot.GetResources().Where(r => r.ResourceName == Solar.SolarSites.PowerResource).Sum(r => r.Available);
                HsUi.Set(freeLine, L("Free", biome, HomesteadUnits.Format(free)), HsStyle.Birch);
                LineKits.On(body, biome, out double km, out int sets);
                HsUi.Set(storeLine, km > 0 || sets > 0 ? L("OnStore", LineKits.N(km, 1), sets) : L("NoStore"));
                if (window.CurrentTab == TabFields) Fields();
                else
                {
                    Pairs();
                    Lays();
                }
                failed = null;
            }
            catch (Exception e)
            {
                if (failed != e.Message)
                {
                    failed = e.Message;
                    Debug.LogError($"[Homestead] lines: the window of {body}:{biome} not refreshed: {e}");
                }
                HsUi.Set(freeLine, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), HsStyle.Ember);
            }
        }

        void Pairs()
        {
            var lines = PowerLines.At(body, biome);
            string sig = string.Join("|", lines.Select(l => l.Id.ToString()).ToArray());
            if (sig != pairsShown)
            {
                pairsShown = null;
                Clear(lineRows);
                pairs.Clear();
                for (int i = 0; i < lines.Count; i++) pairs.Add(Pair(lines[i].Id, i % 2 == 1));
                pairsShown = sig;
            }
            HsUi.Show(none, lines.Count == 0);
            HsUi.Show(lineRows, lines.Count > 0);
            foreach (var row in pairs)
            {
                var l = lines.FirstOrDefault(x => x.Id == row.Id);
                if (l == null) continue;
                bool field = PowerLines.FieldOf(l) != null;
                int flow = field ? -PowerLines.Carried(l) : l.From(biome);
                HsUi.Set(row.Title, L(field ? "RowField" : "RowPair", PowerLines.TitleOf(body, l.Other(biome)), LineKits.N(l.Km, 1), l.Count));
                row.Side.SetEnabled(!field, L("FieldFlow"));
                row.Set.SetEnabled(!field, L("FieldFlow"));
                if (!field)
                {
                    // SetEnabled(true) takes the tip off
                    row.Side.SetTip(L("SideTip"));
                    row.Set.SetTip(L("SetTip"));
                }
                HsUi.Set(row.Limit, L("RowLimit", HomesteadUnits.Format(PowerLines.Capacity(l))));
                if (flow != row.Shown && !row.Kw.Focused)
                {
                    // the flow in force, until the player types another
                    row.Shown = flow;
                    if (flow != 0) row.Give = flow > 0;
                    row.Kw.Text = Math.Abs(flow).ToString();
                }
                row.Side.SetText(L(row.Give ? "GiveTo" : "TakeFrom"));
                string why = Jobs.LineDownRefusal(l, body, biome);
                row.Down.SetEnabled(why == null, why);
                if (why == null) row.Down.SetTip(L("DownTip"));
            }
        }

        PairRow Pair(int id, bool stripe)
        {
            var row = new PairRow { Id = id };
            var top = new HsRow(lineRows, stripe).FlushRight();
            row.Title = top.Label("");
            row.Limit = top.Number(LimitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            var r = new HsRow(lineRows, stripe, HsStyle.FieldHeight + HsStyle.Step * 2).FlushRight();
            row.Side = HsButton.Create(r.T, "", () =>
            {
                row.Give = !row.Give;
                Refresh();
            }, false, SideWidth);
            row.Kw = HsField.Create(r.T, FieldWidth);
            r.Label(L("Unit"), 36, HsStyle.SizeLabel, HsStyle.Lichen);
            row.Set = HsButton.Create(r.T, L("Set"), () => SetFlow(row), true, ButtonWidth);
            HsUi.Layout(HsUi.Node(r.T, "space"), -1, -1, 1);
            row.Down = HsButton.Create(r.T, L("Down"), () => Act(() => Jobs.QueueLineDown(body, biome, id)), false, ButtonWidth);
            return row;
        }

        void SetFlow(PairRow row)
        {
            int.TryParse(GroupedInput.Digits(row.Kw.Text), out int kw);   // empty — no flow; more than an int — refused as over the capacity below
            if (GroupedInput.Digits(row.Kw.Text).Length > 9) kw = int.MaxValue;
            row.Shown = int.MinValue;   // shown again as it came out
            Act(() => PowerLines.SetFlow(row.Id, biome, row.Give ? kw : -kw));
        }

        void Lays()
        {
            var near = PowerLines.Near(body, biome);
            string sig = string.Join("|", near.Select(n => n.Key).ToArray());
            if (sig != laysShown)
            {
                laysShown = null;
                Clear(layRows);
                lays.Clear();
                for (int i = 0; i < near.Count; i++)
                {
                    string to = near[i].Key;
                    var r = new HsRow(layRows, i % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step).FlushRight();
                    var row = new LayRow { To = to, Title = r.Label("") };
                    row.Cable = r.Number(CableWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                    row.Lay = HsButton.Create(r.T, L("Lay"), () => Act(() => Jobs.QueueLine(body, biome, to, Count)), false, ButtonWidth);
                    lays.Add(row);
                }
                laysShown = sig;
            }
            HsUi.Show(layNone, near.Count == 0);
            foreach (var row in lays)
            {
                string why = Jobs.LineRefusal(body, biome, row.To, Count, out _, out double cable);
                HsUi.Set(row.Title, L("LayRow", PowerLines.TitleOf(body, row.To), LineKits.N(near.First(n => n.Key == row.To).Value, 1)));
                HsUi.Set(row.Cable, cable > 0 ? L("LayCable", LineKits.N(cable, 1)) : "");
                row.Lay.SetEnabled(why == null, why);
            }
        }

        int Count => int.TryParse(GroupedInput.Digits(count.Text), out int n) ? n : 0;

        void Act(Func<string> action)
        {
            try
            {
                Messenger.DisplayMessage(action());
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] lines: a button of the window of {body}:{biome} failed: {e}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
            Refresh();
        }
    }
}
