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
    /// The window «ТО корабля» (todo/eng-tz.md Э9е; skill homestead-ui): what the marked nodes take and «Обслужить» at the top (always in
    /// sight, however long the list), grey with what is missing; the ship's wear nodes serviced in flight — the same parts worn alike in
    /// one line, those the crew cannot do at the end under their reason —; the materials and kits against what the ship has. Marked at
    /// first: every node the crew can do that is worn at all (one just serviced would only waste its materials). Opened by the button of a part for a kerbal outside; closes itself when the
    /// kerbal goes in or the ship is gone. Refreshed twice a second while open.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public class ServiceWindow : MonoBehaviour
    {
        const float Width = 760, NodeWidth = 145, WearWidth = 100, StepWidth = 62, KitsWidth = 34, MassWidth = 48, UnitsWidth = 110, ButtonWidth = 130;
        static ServiceWindow instance;

        HsWindow window;
        TextMeshProUGUI main, note, lack, none;
        HsButton go;
        RectTransform rows;
        HsRow columns, materialsHead;
        Vessel ship;
        Part at;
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
        }

        /// <summary>The switch may have changed in flight: the buttons of the loaded ships by it.</summary>
        void OnSettings()
        {
            foreach (var v in FlightGlobals.VesselsLoaded ?? new List<Vessel>())
                foreach (var p in v?.parts ?? new List<Part>())
                    p?.Modules.GetModule<Ships.Homestead_PartRecord>()?.ServiceButtons();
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
            // docked off or destroyed, the part the kerbal works at no longer leads to this ship
            if (ship == null || !ship.loaded || at == null || at.vessel != ship || FlightService.Eva == null)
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
            if (FlightService.Eva == null) return L("NoEva");
            if (instance == null || HsCanvas.Get() == null)
            {
                Debug.LogError($"[Homestead] service window: {(instance == null ? "its object is not in this scene" : "the UI canvas is not up")}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            try
            {
                instance.OpenHere(part);
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] service window: {part.vessel.vesselName} did not open: {e}");
                instance.window?.Destroy();   // half built: made anew at the next open
                instance.window = null;
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
        }

        void OpenHere(Part part)
        {
            if (window == null) Build();
            if (ship != part.vessel) marks.Clear();
            ship = part.vessel;
            at = part;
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
            Head(materialsHead, UnitsWidth, "ColHave", "ColHaveTip");
            bool stripe = true;
            kitsRow = Row(t, L("Kits"), stripe);
            foreach (string m in ServiceData.Materials)
            {
                stripe = !stripe;
                materials[m] = Row(t, ServiceData.Title(m), stripe);
            }
        }

        static void Head(HsRow row, float width, string key, string tip)
        {
            var c = row.Number(width, HsStyle.SizeLabel, HsStyle.Lichen);
            c.text = L(key);
            if (tip == null) return;
            c.raycastTarget = true;
            HsUi.Tooltip(c, L(tip));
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
                var eva = FlightService.Eva;
                var board = FlightService.Board(ship);
                nodes = FlightService.Nodes(ship);
                blocked.Clear();
                foreach (var n in nodes)
                {
                    string no = FlightService.Blocked(n, eva, board);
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
                var c = FlightService.Sum(ship, eva, marked);
                HsUi.Set(main, L("Main", c.Need.Kits, FlightService.Number(c.Need.WorkT * 1000)));
                HsUi.Set(note, L("Note", ship.vesselName, marked.Count, nodes.Count));
                HsUi.Show(materialsHead.Group, marked.Count > 0);
                bool fit = Fill(kitsRow, c.Need.Kits > 0, c.Need.Kits.ToString(), c.Kits.ToString(), c.Kits < c.Need.Kits);
                foreach (var kv in materials)
                {
                    double need = c.Units.TryGetValue(kv.Key, out double u) ? u : 0;
                    fit |= Fill(kv.Value, need > 0, FlightService.Number(need), NumberFormat.Number(c.Have[kv.Key], c.Have[kv.Key] < 10 ? 2 : 1, Ru),
                        c.Lack.ContainsKey(kv.Key));
                }
                whyNot = marked.Count == 0 ? L(nodes.Count == 0 ? "None" : blocked.Count == nodes.Count ? "AllBlocked" : "NoneMarked") : FlightService.Away(eva, at) ?? FlightService.LackText(c);
                go.SetEnabled(whyNot == null, whyNot);
                if (whyNot == null) go.SetTip(L("DoTip"));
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

        static bool Default(LiveNode n) => n.Broken || n.Due || Shown(n) >= Fresh;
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
                    Math.Round(Shown(n) * 100).ToString(System.Globalization.CultureInfo.InvariantCulture)))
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
                HsUi.Tooltip(mark, title + "\n" + first.Title + "\n" + ServiceData.Who(first.Info.Step));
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
            string said = FlightService.Do(ship, at, keys, out bool done);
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
                          (g.Nodes[0].Broken ? ", broken" : "") + (g.Nodes[0].Due ? ", due" : "") + $", step {g.Nodes[0].Info.Step.N}" +
                          (g.Blocked != null ? " — " + g.Blocked : ""));
            lines.Add($"kits: {w.kitsRow.Need.text} / {w.kitsRow.Have.text}");
            lines.AddRange(w.materials.Select(m => $"{m.Key}: {m.Value.Need.text} / {m.Value.Have.text}"));
            lines.Add("button: " + (w.whyNot ?? "on"));
            return string.Join("\n", lines.ToArray());
        }
    }
}
