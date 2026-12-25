using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Service
{
    /// <summary>
    /// The window «ТО корабля» (todo/eng-tz.md Э9е, Э9г, Э9д; skill homestead-ui), one for every place of it (<see cref="ServiceMode"/>: a
    /// kerbal outside, a node's yard and workshops, the workshop on board): what the marked nodes take and «Обслужить» at the top (always in
    /// sight, however long the list), grey with what is missing; the ship's wear nodes serviced there — the same parts worn alike in
    /// one line, those that cannot be done at the end under their reason —; the materials and kits against what there is. Marked at
    /// first: every node that may be done and is worn at all (one just serviced would only waste its materials); a battery — from the least share
    /// on, which it is charged anyway (БТ15 (5)). Opened by the buttons of a
    /// part (for a kerbal outside; of a pod at a node; of the workshop); closes itself when the ship or the place is gone. Refreshed twice
    /// a second while open.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class ServiceWindow : MonoBehaviour
    {
        const float Width = 760, NodeWidth = 145, WearWidth = 100, StepWidth = 62, KitsWidth = 34, MassWidth = 48, UnitsWidth = 110, ButtonWidth = 130;
        static ServiceWindow instance;

        HsWindow window;
        TextMeshProUGUI main, note, lack, none;
        HsTooltipArea haveTip;
        HsButton go;
        RectTransform rows;
        HsRow columns, materialsHead;
        ServiceMode mode;
        Vessel ship;
        string signature, failed;
        float refreshedAt;
        /// <summary>The player's own marks, by node; a node without one — <see cref="Default"/>.</summary>
        readonly Dictionary<string, bool> marks = new Dictionary<string, bool>();
        /// <summary>Less worn than this is as new: not marked by itself.</summary>
        const double Fresh = 0.01;
        List<LiveNode> nodes = new List<LiveNode>();
        readonly Dictionary<string, string> blocked = new Dictionary<string, string>();
        readonly Dictionary<string, MaterialRow> materials = new Dictionary<string, MaterialRow>();
        readonly List<Action> refreshers = new List<Action>();
        MaterialRow kitsRow;
        string whyNot;

        sealed class MaterialRow
        {
            public HsRow Row;
            public TextMeshProUGUI Need, Have;
        }

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Service_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        void Start()
        {
            instance = this;
            GameEvents.OnGameSettingsApplied.Add(OnSettings);
            ServiceData.LinkBattery();
        }

        /// <summary>The switch may have changed in flight: the buttons of the loaded ships by it.</summary>
        void OnSettings()
        {
            foreach (var v in FlightGlobals.VesselsLoaded ?? new List<Vessel>())
                foreach (var p in v?.parts ?? new List<Part>())
                {
                    p?.Modules.GetModule<Ships.Homestead_PartRecord>()?.ServiceButtons();
                    p?.Modules.GetModule<Homestead_ModuleWorkshop>()?.Menu();
                }
            if (!ServiceData.On && window != null && window.Visible) window.Close();
        }

        void OnDestroy()
        {
            GameEvents.OnGameSettingsApplied.Remove(OnSettings);
            window?.Destroy();
            window = null;
            if (instance == this) instance = null;
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (mode == null || mode.Over)
            {
                window.Close();
                return;
            }
            if (Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        // ------------------------------------------------------------------ opening

        /// <summary>The window of the ship of a part (its button on EVA); a failure is said on the screen.</summary>
        internal static void Open(Part part)
        {
            string no = Show(part);
            if (no != null) Messenger.DisplayMessage(no);
        }

        /// <summary>Null — open; else why not (for the player).</summary>
        internal static string Show(Part part)
        {
            if (!ServiceData.On) return L("Off");
            if (part == null || part.vessel == null) return L("NotLoaded");
            return FlightService.Eva == null ? L("NoEva") : Show(new FlightMode { Ship = part.vessel, At = part });
        }

        /// <summary>The window of the ship of a part at the node it stands at: its yard, or its workshops (the buttons of a pod).</summary>
        internal static void OpenNode(Part part, bool yard)
        {
            string no;
            try
            {
                no = ShowNode(part, yard);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] service window: {part?.vessel?.vesselName} at a node did not open: {e}");
                no = Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            if (no != null) Messenger.DisplayMessage(no);
        }

        /// <summary>The window of the workshop on board (the button of its part).</summary>
        internal static void OpenAboard(Homestead_ModuleWorkshop w)
        {
            string no = ShowAboard(w);
            if (no != null) Messenger.DisplayMessage(no);
        }

        static string ShowAboard(Homestead_ModuleWorkshop w)
        {
            if (!ServiceData.On) return L("Off");
            return w == null || w.vessel == null || !w.vessel.loaded ? L("NotLoaded") : Show(new AboardMode { Ship = w.vessel, Workshop = w });
        }

        static string ShowNode(Part part, bool yard)
        {
            if (!ServiceData.On) return L("Off");
            if (part == null || part.vessel == null || !part.vessel.loaded) return L("NotLoaded");
            var m = yard ? (ServiceMode)YardMode.At(part.vessel) : ShopMode.At(part.vessel);
            return m == null ? Localizer.Format(yard ? "#LOC_Homestead_Upkeep_NoYard" : "#LOC_Homestead_Upkeep_NoShop") : Show(m);
        }

        /// <summary>Null — open; else why not (for the player).</summary>
        internal static string Show(ServiceMode m)
        {
            if (instance == null || HsCanvas.Get() == null)
            {
                Debug.LogError($"[Homestead] service window: {(instance == null ? "its object is not in this scene" : "the UI canvas is not up")}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            try
            {
                instance.OpenHere(m);
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] service window: {m.Ship?.vesselName} did not open: {e}");
                instance.window?.Destroy();   // half built: made anew at the next open
                instance.window = null;
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
        }

        void OpenHere(ServiceMode m)
        {
            if (window == null) Build();
            if (mode == null || ship != m.Ship || mode.GetType() != m.GetType()) marks.Clear();
            mode = m;
            ship = m.Ship;
            window.SetTitle(m.Title);
            HsUi.Set(go.Label, m.GoText);
            HsUi.Set(none, m.None);
            haveTip.Text = m.HaveTip;
            signature = null;
            failed = null;
            window.Visible = true;
            Refresh();
        }

        void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            window = new HsWindow("service", L("WindowTitle"), icon, Width, false);
            var t = window.Body;
            var top = HsUi.Horizontal(t, "top", HsStyle.ColGap);
            main = HsUi.Text(top.transform, "", HsStyle.SizeMain, HsStyle.Wheat, true, TextAlignmentOptions.MidlineLeft, -1, false);
            go = HsButton.Create(top.transform, L("Do"), Do, true, ButtonWidth);
            note = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            lack = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Ember);
            HsUi.Gap(t, HsStyle.GroupGap);
            columns = new HsRow(t, false);
            columns.Label(L("ColPart"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            columns.Label(L("ColNode"), NodeWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            Head(columns, WearWidth, "ColWear", "ColWearTip");
            Head(columns, StepWidth, "ColStep", null);
            Head(columns, KitsWidth, "ColKits", "ColKitsTip");
            Head(columns, MassWidth, "ColMass", "ColMassTip");
            rows = (RectTransform)HsUi.Vertical(t, "nodes", 0).transform;
            none = HsUi.Text(t, L("None"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(t, HsStyle.Step * 2);
            var all = HsUi.Horizontal(t, "marks", HsStyle.Step * 2);
            HsButton.Create(all.transform, L("MarkAll"), () => Mark(nodes.Select(n => n.Key), true), false, ButtonWidth);
            HsButton.Create(all.transform, L("MarkNone"), () => Mark(nodes.Select(n => n.Key), false), false, ButtonWidth);
            HsUi.Gap(t, HsStyle.GroupGap);
            materialsHead = new HsRow(t, false);
            materialsHead.Label(L("ColMaterial"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            Head(materialsHead, UnitsWidth, "ColNeed", null);
            haveTip = Head(materialsHead, UnitsWidth, "ColHave", "ColHaveTip");
            bool stripe = true;
            kitsRow = Row(t, L("Kits"), stripe);
            foreach (string m in ServiceData.Materials)
            {
                stripe = !stripe;
                materials[m] = Row(t, ServiceData.Title(m), stripe);
            }
        }

        static HsTooltipArea Head(HsRow row, float width, string key, string tip)
        {
            var c = row.Number(width, HsStyle.SizeLabel, HsStyle.Lichen);
            c.text = L(key);
            if (tip == null) return null;
            c.raycastTarget = true;
            return HsUi.Tooltip(c, L(tip));
        }

        static MaterialRow Row(Transform t, string label, bool stripe)
        {
            var r = new HsRow(t, stripe);
            r.Label(label);
            return new MaterialRow { Row = r, Need = r.Number(UnitsWidth), Have = r.Number(UnitsWidth) };
        }

        // ------------------------------------------------------------------ refresh

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                nodes = mode.Nodes();
                blocked.Clear();
                foreach (var n in nodes)
                {
                    string no = mode.Blocked(n);
                    if (no != null) blocked[n.Key] = no;
                }
                var groups = Groups();
                string sig = string.Join("|", groups.Select(g => g.Id).ToArray());
                if (sig != signature)
                {
                    signature = null;   // set only after a rebuild that went through
                    Rebuild(groups);
                    signature = sig;
                }
                foreach (var r in refreshers) r();
                var marked = Marked();
                var c = mode.Sum(marked);
                HsUi.Set(main, c.Main);
                string text = L("Note", ship.vesselName, marked.Count, nodes.Count) + (string.IsNullOrEmpty(c.Note) ? "" : "\n" + c.Note);
                bool fit = note.text != text;
                HsUi.Set(note, text);
                HsUi.Show(materialsHead.Group, marked.Count > 0);
                fit |= Fill(kitsRow, c.Kits > 0, c.Kits.ToString(), c.KitsHave.ToString(), c.KitsHave < c.Kits);
                foreach (var kv in materials)
                {
                    c.Materials.TryGetValue(kv.Key, out var line);
                    bool show = line != null && line.Need > 0;
                    fit |= Fill(kv.Value, show, show ? FlightService.Number(line.Need) : "", line?.Have ?? "", line?.Short == true);
                }
                string was = whyNot;
                whyNot = marked.Count == 0 ? nodes.Count == 0 ? mode.None : L(blocked.Count == nodes.Count ? "AllBlocked" : "NoneMarked") : c.Why;
                fit |= was != whyNot;
                go.SetEnabled(whyNot == null, whyNot);
                if (whyNot == null) go.SetTip(mode.GoTip);
                fit |= lack.gameObject.activeSelf != (whyNot != null);
                HsUi.Set(lack, whyNot ?? "");
                HsUi.Show(lack, whyNot != null);
                if (fit) window.FitHeight();
                failed = null;
            }
            catch (Exception e)
            {
                if (failed != e.Message)
                {
                    failed = e.Message;
                    Debug.LogError($"[Homestead] service window: {ship?.vesselName} not refreshed: {e}");
                }
                whyNot = Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
                go.SetEnabled(false, whyNot);
                HsUi.Set(lack, whyNot);
                HsUi.Show(lack, true);
            }
        }

        /// <summary>A line of the materials' table; hidden when nothing of it is needed. True — it appeared or went.</summary>
        static bool Fill(MaterialRow r, bool show, string need, string have, bool isShort)
        {
            HsUi.Set(r.Need, need);
            HsUi.Set(r.Have, have, isShort ? HsStyle.Ember : HsStyle.Birch);
            if (r.Row.Group.gameObject.activeSelf == show) return false;
            HsUi.Show(r.Row.Group, show);
            return true;
        }

        static bool Default(LiveNode n) =>
            n.Broken || n.Due || Shown(n) >= (n.Info.Battery ? ServiceData.Table.LeastShare : Fresh) || n.BatteryWear >= ServiceData.Table.LeastShare;
        bool IsMarked(LiveNode n) => !blocked.ContainsKey(n.Key) && (marks.TryGetValue(n.Key, out bool on) ? on : Default(n));
        List<LiveNode> Marked() => nodes.Where(IsMarked).ToList();

        /// <summary>The same nodes of the same parts in the same state, worn alike (to a percent) and marked alike at first: one line.</summary>
        sealed class Group
        {
            public string Id;
            public List<LiveNode> Nodes;
            public string Blocked;
            public double Sort;
        }

        static double Shown(LiveNode n) => double.IsNaN(n.Age) ? n.Wear : Math.Max(n.Age, n.Wear);

        List<Group> Groups() =>
            nodes.GroupBy(n => string.Join("/", n.Part.partInfo.name, n.Info.Type, n.Broken ? "b" : n.Due ? "d" : "", Default(n) ? "m" : "", blocked.TryGetValue(n.Key, out string no) ? no : "",
                    Math.Round(Shown(n) * 100).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    double.IsNaN(n.BatteryWear) ? "" : Math.Round(n.BatteryWear * 100).ToString(System.Globalization.CultureInfo.InvariantCulture)))
                .Select(g => new Group
                {
                    Id = g.Key + "×" + string.Join(",", g.Select(n => n.Part.flightID.ToString()).ToArray()), Nodes = g.ToList(),
                    Blocked = blocked.TryGetValue(g.First().Key, out string no) ? no : null, Sort = Shown(g.First()),
                })
                .OrderBy(g => g.Blocked != null).ThenBy(g => g.Blocked ?? "", StringComparer.Ordinal).ThenByDescending(g => g.Nodes[0].Broken).ThenByDescending(g => g.Sort)
                .ThenBy(g => g.Nodes[0].Part.partInfo.title, StringComparer.CurrentCulture).ToList();

        void Rebuild(List<Group> groups)
        {
            refreshers.Clear();
            for (int i = rows.childCount - 1; i >= 0; i--) Destroy(rows.GetChild(i).gameObject);
            HsUi.Show(columns.Group, groups.Count > 0);
            HsUi.Show(none, groups.Count == 0);
            bool stripe = false;
            string reason = null;
            foreach (var g in groups)
            {
                if (g.Blocked != reason)
                {
                    reason = g.Blocked;   // the blocked lines come last, by their reason: said once over them
                    HsUi.Gap(rows, HsStyle.Step);
                    HsUi.Text(rows, L("Not", reason), HsStyle.SizeLabel, HsStyle.Lichen);
                    stripe = false;
                }
                stripe = !stripe;
                Line(g, stripe);
            }
            window.FitHeight();
        }

        void Line(Group g, bool stripe)
        {
            var first = g.Nodes[0];
            var keys = g.Nodes.Select(n => n.Key).ToList();
            var row = new HsRow(rows, stripe);
            // of one state, so the marks of its nodes go together; the closure keeps this refresh's nodes: their values do not change in a line
            string title = (g.Nodes.Count > 1 ? g.Nodes.Count + " × " : "") + first.Part.partInfo.title;
            if (g.Blocked == null)
            {
                var mark = HsToggle.Create(row.T, title, () => g.Nodes.Any(IsMarked), on => Mark(keys, on));
                var label = mark.GetComponentInChildren<TextMeshProUGUI>();
                label.enableWordWrapping = false;
                label.overflowMode = TextOverflowModes.Ellipsis;
                HsUi.Tooltip(mark, title + "\n" + first.Title + "\n" + mode.Who(first)
                    + (double.IsNaN(first.BatteryWear) ? "" : "\n" + L("BatteryIn", NumberFormat.Number(first.BatteryWear * 100, 0, Ru) + " %")));
                refreshers.Add(mark.Refresh);
            }
            else
                row.Label(title, -1, HsStyle.SizeTable, HsStyle.Mist);
            var color = g.Blocked != null ? HsStyle.Mist : HsStyle.Birch;
            row.Label(first.Title, NodeWidth, HsStyle.SizeTable, color);
            string wear = NumberFormat.Number(Shown(first) * 100, 0, Ru) + " %";
            row.Number(WearWidth, HsStyle.SizeTable, first.Broken ? HsStyle.Ember : color).text =
                first.Critical ? L("WearCritical") : first.Broken ? L("WearBroken", wear) : first.Due ? L("WearDue", wear) : wear;
            row.Number(StepWidth, HsStyle.SizeTable, color).text = L("Step" + first.Info.Step.N);
            var needs = g.Nodes.Select(n => n.Need).ToList();
            row.Number(KitsWidth, HsStyle.SizeTable, color).text = needs.Sum(n => n.Kits).ToString();
            row.Number(MassWidth, HsStyle.SizeTable, color).text = FlightService.Number(needs.Sum(n => n.WorkT) * 1000);
        }

        void Mark(IEnumerable<string> keys, bool on)
        {
            foreach (string k in keys.ToList()) marks[k] = on;
            Refresh();
        }

        void Do() => Work();

        string Work()
        {
            var keys = new HashSet<string>(Marked().Select(n => n.Key));
            string said = mode.Do(keys, out bool done);
            Messenger.DisplayMessage(said);
            if (done)
                foreach (string k in keys) marks.Remove(k);   // serviced: not marked again by itself
            signature = null;
            Refresh();
            return said;
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Service.ServiceWindow)

        /// <summary>Test (MCP): the window of the part's ship, as its button on EVA opens it, and what it shows.</summary>
        public static string McpOpen(Part part) => Show(part) ?? McpState();

        /// <summary>Test (MCP): the window of the active vessel at its node — «yard» or «shop» — or of its own workshop («aboard»).</summary>
        public static string McpPlace(string place) =>
            (place == "aboard" ? ShowAboard(FlightGlobals.ActiveVessel?.FindPartModulesImplementing<Homestead_ModuleWorkshop>().FirstOrDefault())
                : ShowNode(FlightGlobals.ActiveVessel?.rootPart, place == "yard")) ?? McpState();

        /// <summary>Test (MCP): marks on or off — every node whose «part/node» holds <paramref name="filter"/> («» — all).</summary>
        public static string McpMark(string filter, bool on)
        {
            if (instance?.window == null || !instance.window.Visible) return "closed";
            instance.Mark(instance.nodes.Where(n => (n.Part.partInfo.name + "/" + n.Info.Type).Contains(filter ?? "")).Select(n => n.Key), on);
            return McpState();
        }

        /// <summary>Test (MCP): «Обслужить» — what it tells the player; grey — why.</summary>
        public static string McpDo()
        {
            if (instance?.window == null || !instance.window.Visible) return "closed";
            return instance.whyNot != null ? "grey: " + instance.whyNot : instance.Work();
        }

        /// <summary>Test (MCP): what the window shows.</summary>
        public static string McpState()
        {
            var w = instance;
            if (w == null) return "no window object in this scene";
            if (w.window == null || !w.window.Visible) return "closed";
            var lines = new List<string> { w.main.text, w.note.text };
            foreach (var g in w.Groups())
                lines.Add($"  [{(g.Blocked != null ? "-" : g.Nodes.Any(w.IsMarked) ? "x" : " ")}] {g.Nodes[0].Part.partInfo.name} {g.Nodes[0].Info.Type} " +
                          $"«{g.Nodes[0].Title}» ×{g.Nodes.Count}: wear {g.Nodes[0].Wear:0.###}, age {g.Nodes[0].Age:0.###}" +
                          (g.Nodes[0].Broken ? ", broken" : "") + (g.Nodes[0].Due ? ", due" : "") + (double.IsNaN(g.Nodes[0].BatteryWear) ? "" : $", battery {g.Nodes[0].BatteryWear:0.###}") + $", step {g.Nodes[0].Info.Step.N}" +
                          (g.Blocked != null ? " — " + g.Blocked : ""));
            lines.Add($"kits: {w.kitsRow.Need.text} / {w.kitsRow.Have.text}");
            lines.AddRange(w.materials.Select(m => $"{m.Key}: {m.Value.Need.text} / {m.Value.Have.text}"));
            lines.Add("button: " + (w.whyNot ?? "on"));
            return string.Join("\n", lines.ToArray());
        }
    }
}
