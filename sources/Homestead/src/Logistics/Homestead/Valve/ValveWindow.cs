using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.UI;
using Homestead.UI.Core;
using Homestead.Valve.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Valve
{
    /// <summary>
    /// The window «Модули ноды» (todo/departments-tz.md, D-6, ОВ14 п. 5, ОВ15; skill homestead-ui): the modules recorded at a node —
    /// what each gives and takes (its tooltip), since when it stands — and «Разобрать», on while the colonies have a debt and no
    /// stream of the node falls below zero without the module; else grey, why under it. A module held only by modules of the node
    /// feeding on it (a pair feeding each other) gets «Вместе» instead: they are named under it and go with it. Each module has a
    /// mark; «Разобрать отмеченные» takes the marked set apart at once, checked as one. Every taking apart asks first: nothing comes
    /// back, which works would stand. The node is picked from those with modules. Opened by «Модули» of a depot (the colonies window) and
    /// «Разобрать модули» of the finances while there is a debt. Refreshed twice a second while open; rebuilt when the node or its
    /// modules change.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class ValveWindow : MonoBehaviour
    {
        const float Width = 720, MassWidth = 70, SinceWidth = 90, ButtonWidth = 100, NodeWidth = 320, QuestionWidth = 420;
        static ValveWindow instance;

        HsWindow window;
        HsButton pick, takeMarked;
        TextMeshProUGUI head, note, none, markedWhy;
        HsRow columns, markedRow;
        RectTransform rows;
        /// <summary>ОВ15: the modules marked at this node (cleared with another node).</summary>
        readonly HashSet<int> marked = new HashSet<int>();
        /// <summary>A module held only by modules of the node feeding on it: they go with it («Вместе»); absent — it goes alone.</summary>
        readonly Dictionary<int, List<int>> together = new Dictionary<int, List<int>>();
        /// <summary>«Разобрать отмеченные» now: null — on, else why not (for McpState).</summary>
        string markedNo;
        /// <summary>The last row refresh failure said in KSP.log (once).</summary>
        string rowFailed;
        string body, biome, signature, failed;
        float refreshedAt;
        readonly List<Action> refreshers = new List<Action>();
        /// <summary>Each module's «Разобрать» now: null — on, else why not (for McpState).</summary>
        readonly Dictionary<int, string> why = new Dictionary<int, string>();
        PopupDialog dialog;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Valve_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static bool SceneHasWindow =>
            HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.FLIGHT
            || HighLogic.LoadedScene == GameScenes.TRACKSTATION;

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
            Closed();
            window?.Destroy();
            window = null;
            if (instance == this) instance = null;
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        // ------------------------------------------------------------------ opening

        /// <summary>The window at the node (null — the first with modules); a failure is said on the screen.</summary>
        internal static void Open(string b, string bi)
        {
            string no = Show(b, bi);
            if (no != null) Messenger.DisplayMessage(no);
        }

        /// <summary>Null — open; else why not (for the player).</summary>
        internal static string Show(string b, string bi)
        {
            if (instance == null || HsCanvas.Get() == null)
            {
                Debug.LogError($"[Homestead] valve window: {(instance == null ? "its object is not in this scene" : "the UI canvas is not up")}");
                return L("Failed");
            }
            try
            {
                instance.OpenHere(b, bi);
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] valve window: {b}:{bi} did not open: {e}");
                // half built: made anew at the next open
                instance.Closed();
                instance.window?.Destroy();
                instance.window = null;
                return L("Failed");
            }
        }

        void OpenHere(string b, string bi)
        {
            if (window == null) Build();
            Pick(b, bi);
            window.Visible = true;
            Refresh();
        }

        void Pick(string b, string bi)
        {
            CloseDialog();   // a question of the other node must not take a module apart here
            if (b == null)
            {
                var first = DebtValve.Nodes().FirstOrDefault();
                b = first?.Body;
                bi = first?.Biome;
            }
            if (b != body || bi != biome) marked.Clear();
            body = b;
            biome = bi;
            signature = null;
            failed = null;
        }

        void Closed()
        {
            CloseDialog();
            HsDropdown.Close();
        }

        void CloseDialog()
        {
            if (dialog != null) dialog.Dismiss();
            dialog = null;
        }

        void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            window = new HsWindow("valve", L("Title"), icon, Width, false);
            window.Closed += Closed;
            var root = HsUi.Vertical(window.Body, "valve", 0);
            HsUi.Layout(root, -1, -1, 1);
            var t = root.transform;
            head = HsUi.Text(t, "", HsStyle.SizeHeader, HsStyle.Birch, true);
            note = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(t, HsStyle.GroupGap);
            var nodeRow = new HsRow(t, false, HsStyle.ButtonHeight);
            nodeRow.Label(L("Node"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            pick = HsButton.Create(nodeRow.T, "", PickNode, false, NodeWidth);
            HsUi.Gap(t, HsStyle.Step * 2);
            columns = new HsRow(t, false).FlushRight();
            columns.Label(L("ColModule"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            columns.Number(MassWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColMass");
            columns.Number(SinceWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColSince");
            columns.Label("", ButtonWidth);
            rows = (RectTransform)HsUi.Vertical(t, "modules", 0).transform;
            none = HsUi.Text(t, L("None"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(t, HsStyle.Step * 2);
            markedRow = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
            markedRow.Label(L("MarkedHint"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            takeMarked = HsButton.Create(markedRow.T, L("TakeMarked", 0), AskMarked, false, NodeWidth);
            markedWhy = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Show(markedWhy, false);
        }

        void PickNode()
        {
            var nodes = DebtValve.Nodes();
            if (nodes.Count == 0) return;
            HsDropdown.Open((RectTransform)pick.transform, nodes.Select(d => new HsDropdown.Item
            {
                Text = DebtValve.Node(d.Body, d.Biome), Note = L("Count", d.Modules.Count), Current = d.Body == body && d.Biome == biome,
            }).ToList(), i =>
            {
                Pick(nodes[i].Body, nodes[i].Biome);
                Refresh();
            });
        }

        // ------------------------------------------------------------------ refresh

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                var depot = body == null ? null : DebtValve.DepotOf(body, biome);
                string sig = $"{body}:{biome}|" + (depot == null ? "-" : string.Join("#", depot.Modules.Select(m => m.Id.ToString()).ToArray()));
                if (sig != signature)
                {
                    // the signature only after a rebuild that went through: a failed one is tried again at the next refresh
                    signature = null;
                    Rebuild(depot);
                    signature = sig;
                    window.FitHeight();
                }
                string closed = DebtValve.Closed();
                HsUi.Set(head, closed == null ? L("Debt", NumberFormat.Whole(DebtValve.Debt(), Ru)) : L("HeadClosed"), HsStyle.Birch);
                HsUi.Set(note, closed ?? L("DebtNote"));
                bool changed = false;
                foreach (var r in refreshers)
                {
                    // one row's failure must not freeze the others and «Разобрать отмеченные»
                    try
                    {
                        r();
                    }
                    catch (Exception e)
                    {
                        if (rowFailed != e.Message)
                        {
                            rowFailed = e.Message;
                            Debug.LogError($"[Homestead] valve window: {body}:{biome}: a module's row not refreshed (logged once): {e}");
                        }
                    }
                }
                foreach (var kv in shownWhy) changed |= kv.Value();
                changed |= RefreshMarked(depot);
                if (changed) window.FitHeight();
                failed = null;
            }
            catch (Exception e)
            {
                // the window stays open and says so; KSP.log once until a refresh goes through
                if (failed != e.Message)
                {
                    failed = e.Message;
                    Debug.LogError($"[Homestead] valve window: {body}:{biome} not refreshed: {e}");
                }
                HsUi.Set(head, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), HsStyle.Ember);
            }
        }

        /// <summary>The refresh of a module's «why not» line: true when it appeared or went (the window fits its height).</summary>
        readonly Dictionary<int, Func<bool>> shownWhy = new Dictionary<int, Func<bool>>();

        void Rebuild(Depot depot)
        {
            refreshers.Clear();
            shownWhy.Clear();
            why.Clear();
            together.Clear();
            for (int i = rows.childCount - 1; i >= 0; i--) Destroy(rows.GetChild(i).gameObject);
            bool any = depot != null && depot.Modules.Count > 0;
            pick.SetText(body == null ? L("NoNode") : DebtValve.Node(body, biome));
            pick.SetEnabled(DebtValve.Nodes().Count > 0, L("None"));
            HsUi.Show(columns.Group, any);
            HsUi.Show(rows, any);
            HsUi.Show(none, !any);
            HsUi.Show(markedRow.Group, any);
            marked.RemoveWhere(id => depot == null || depot.Modules.All(m => m.Id != id));
            if (!any) return;
            int n = 0;
            foreach (var r in depot.Modules.OrderBy(m => m.Title, StringComparer.CurrentCulture).ThenBy(m => m.Id))
                Row(depot, r, n++ % 2 == 1);
        }

        void Row(Depot depot, ModuleRecord r, bool stripe)
        {
            int id = r.Id;
            var row = new HsRow(rows, stripe, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            // the module's mark (ОВ15) — its title is the mark's label
            var mark = HsToggle.Create(row.T, r.Title, () => marked.Contains(id), on =>
            {
                if (on) marked.Add(id);
                else marked.Remove(id);
                Refresh();
            });
            HsUi.Tooltip(mark, DebtValve.Describe(r));
            row.Number(MassWidth).text = NumberFormat.Number(r.MassT, 1, Ru);
            row.Number(SinceWidth).text = KSPUtil.PrintDateCompact(r.Ut, false);
            var take = HsButton.Create(row.T, L("Take"), () => AskRow(id), false, ButtonWidth);
            var line = HsUi.Text(rows, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Show(line, false);
            refreshers.Add(() =>
            {
                mark.Refresh();   // a mark may change without a click on it (another node's marks cleared, MCP)
                string closed = DebtValve.Closed();
                string no = closed ?? DebtValve.Holds(depot, r);
                // ОВ15: held only by modules of the node feeding on it — «Вместе» takes them all (unless the set is held too: why)
                var tw = closed == null && no != null ? DebtValve.Together(depot, r) : null;
                bool go = tw != null && tw.Held == null;
                if (go) together[id] = tw.With.Select(p => p.Id).ToList();
                else together.Remove(id);
                why[id] = go ? null : no;
                take.SetText(go ? L("TakeTogether") : L("Take"));
                take.SetEnabled(no == null || go, no);
                string with = tw == null ? ""
                    : "\n  " + (go ? L("Partners", DebtValve.Names(tw.With)) : L("PartnersHeld", DebtValve.Names(tw.With), tw.Held.Replace("\n", "; ")));
                // the reason of this module only: no debt is said once, in the head
                string held = closed == null && no != null ? TextLayout.Indented("  " + no.Replace("\n", "\n  ") + with) : "";
                HsUi.Set(line, held);
            });
            shownWhy[id] = () =>
            {
                bool on = line.text.Length > 0;
                if (line.gameObject.activeSelf == on) return false;
                HsUi.Show(line, on);
                return true;
            };
        }

        // ------------------------------------------------------------------ taking apart

        /// <summary>RefreshMarked: «Разобрать отмеченные (N)» — on when the marked set may go together, else grey, why under it.
        /// True when the line appeared or went (the window fits its height).</summary>
        bool RefreshMarked(Depot depot)
        {
            var set = depot == null ? new List<ModuleRecord>() : depot.Modules.Where(m => marked.Contains(m.Id)).ToList();
            string closed = DebtValve.Closed();
            markedNo = set.Count == 0 ? L("MarkedNone") : closed ?? DebtValve.Holds(depot, set);
            takeMarked.SetText(L("TakeMarked", set.Count));
            takeMarked.SetEnabled(markedNo == null, markedNo);
            string text = closed == null && set.Count > 0 && markedNo != null ? TextLayout.Indented("  " + markedNo.Replace("\n", "\n  ")) : "";
            HsUi.Set(markedWhy, text);
            bool on = text.Length > 0;
            if (markedWhy.gameObject.activeSelf == on) return false;
            HsUi.Show(markedWhy, on);
            return true;
        }

        /// <summary>«Разобрать» / «Вместе» of a row: the module, with the modules it goes with.</summary>
        void AskRow(int id)
        {
            var ids = new List<int> { id };
            if (together.TryGetValue(id, out var with)) ids.AddRange(with);
            Ask(ids);
        }

        void AskMarked()
        {
            if (marked.Count == 0)
            {
                Messenger.DisplayMessage(L("MarkedNone"));
                return;
            }
            // a mark whose module went meanwhile: Ask says so
            Ask(marked.OrderBy(x => x).ToList());
        }

        /// <summary>The question before modules go: which (a set — each named), nothing comes back, the works that would stand.</summary>
        void Ask(IList<int> ids)
        {
            CloseDialog();
            string b = body, bi = biome;
            var depot = DebtValve.DepotOf(b, bi);
            var set = ids.Distinct().Select(id => depot?.Modules.FirstOrDefault(m => m.Id == id)).ToList();
            if (set.Count == 0 || set.Any(m => m == null))
            {
                Messenger.DisplayMessage(set.Count > 1 ? L("GoneSome") : L("Gone"));
                Refresh();
                return;
            }
            var stops = DebtValve.Stops(depot, set);
            string node = DebtValve.Node(b, bi);
            string text = set.Count == 1 ? L("AskText", set[0].Title, node)
                : L("AskSetText", node, string.Join("\n", set.Select(m => "  «" + m.Title + "»").ToArray()));
            if (stops.Count > 0) text += "\n\n" + DebtValve.StopsText(stops);
            var go = set.Select(m => m.Id).ToList();
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadValve", TextLayout.Indented(text), set.Count == 1 ? L("AskTitle") : L("AskSetTitle"),
                    HighLogic.UISkin, QuestionWidth,
                    new DialogGUIButton(L("Take"), () =>
                    {
                        dialog = null;
                        // called by the dialog's button: nothing above it would catch or say a failure
                        try
                        {
                            Messenger.DisplayMessage(DebtValve.Dismantle(b, bi, go));
                        }
                        catch (Exception e)
                        {
                            Debug.LogError($"[Homestead] valve window: taking modules {string.Join(",", go.Select(x => x.ToString()).ToArray())} of {b}:{bi} apart failed: {e}");
                            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                        }
                        Refresh();
                    }),
                    new DialogGUIButton(L("Keep"), () => dialog = null)),
                false, HighLogic.UISkin);
        }

        // ------------------------------------------------------------------ MCP

        /// <summary>Test (MCP): the window at the node («» — the first with modules), and what it shows.</summary>
        public static string McpShow(string b, string bi) => Show(string.IsNullOrEmpty(b) ? null : b, bi) ?? McpState();

        /// <summary>Test (MCP): «Разобрать» of module <paramref name="id"/> — the question it asks (answer it with dialog_choose);
        /// grey — why.</summary>
        public static string McpTake(int id)
        {
            if (instance == null || instance.window == null || !instance.window.Visible) return "the window is not open";
            if (!instance.why.TryGetValue(id, out string no)) return $"no row of module {id}";
            if (no != null) return "grey: " + no;
            instance.AskRow(id);
            return instance.dialog == null ? "not asked"
                : instance.together.TryGetValue(id, out var with) ? "asked, together with " + string.Join(",", with.Select(x => x.ToString()).ToArray()) : "asked";
        }

        /// <summary>Test (MCP): the mark of module <paramref name="id"/> on or off, as a click on it.</summary>
        public static string McpMark(int id, bool on)
        {
            if (instance == null || instance.window == null || !instance.window.Visible) return "the window is not open";
            if (!instance.why.ContainsKey(id)) return $"no row of module {id}";
            if (on) instance.marked.Add(id);
            else instance.marked.Remove(id);
            instance.Refresh();
            return "marked: " + string.Join(",", instance.marked.OrderBy(x => x).Select(x => x.ToString()).ToArray());
        }

        /// <summary>Test (MCP): «Разобрать отмеченные» — the question it asks (answer it with dialog_choose); grey — why.</summary>
        public static string McpTakeMarked()
        {
            if (instance == null || instance.window == null || !instance.window.Visible) return "the window is not open";
            if (instance.markedNo != null) return "grey: " + instance.markedNo;
            instance.AskMarked();
            return instance.dialog != null ? "asked" : "not asked";
        }

        /// <summary>Test (MCP): what the window shows, one line each.</summary>
        public static string McpState()
        {
            var w = instance;
            if (w == null) return "no window object in this scene";
            if (w.window == null || !w.window.Visible) return "closed";
            var lines = new List<string> { w.head.text, w.note.text, w.pick.Label.text };
            var depot = w.body == null ? null : DebtValve.DepotOf(w.body, w.biome);
            if (depot != null)
                lines.AddRange(depot.Modules.Select(m => $"  #{m.Id} {m.Title}{(w.marked.Contains(m.Id) ? " [marked]" : "")}: "
                    + (w.why.TryGetValue(m.Id, out string no) ? no ?? (w.together.TryGetValue(m.Id, out var with)
                        ? "together with " + string.Join(",", with.Select(x => x.ToString()).ToArray()) : "on") : "no row")));
            if (w.none.gameObject.activeSelf) lines.Add(w.none.text);
            if (w.markedRow.Group.gameObject.activeSelf) lines.Add(w.takeMarked.Label.text + ": " + (w.markedNo?.Replace("\n", " / ") ?? "on"));
            if (w.failed != null) lines.Add("failed: " + w.failed);
            return string.Join("\n", lines.ToArray());
        }
    }
}
