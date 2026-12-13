using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction;
using Homestead.UI;
using Homestead.UI.Core;
using Homestead.Yard.Core;
using KSP.Localization;
using KSP.UI.Screens;
using TMPro;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// The window «Верфь колонии» (todo/shipyard-roster-tz.md, Y-5, Y-7; rules_roster.txt РС14, РС17, РС23, РС25, РС32, РС38; portion
    /// 7-6г-2): for the node picked — its limit of a ship's dry mass (the main number: modules × 60 t), «Поставить корабль» (the
    /// game's craft browser; the order's numbers and a question before the money is taken; a container is warned of, РС32), the
    /// queue (each ship: built of all, paid, what holds it; its materials gathered, needed, the flow of each in kg a day with the
    /// term at the flow typed; «Выше», «Ниже», «Авто» — fills the fields only, «Задать потоки», «Отменить») and the roster (each
    /// ship: dry mass and what a scrap gives back; its tanks — filled, capacity, kg to pour (empty — full) and the flow in kg a day;
    /// «Заправить», «Остановить», «Авто»; the crew list from the node's guests; the warnings; «Разобрать»). Opened from the
    /// colonies window's tab «Верфь»; shown in the Space Center, the tracking station and flight. Refreshed twice a second while
    /// open, rebuilt when the set of nodes, orders or their state changes (what the player typed and did not apply is kept). Every
    /// change goes through YardOrders' public methods (as the MCP bridge's) or the queue's own (Jobs.Up, Jobs.Cancel); a request
    /// above what is free is cut by them — the window says so and shows the real reserve. The launch (7-6д) is not here yet.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class YardWindow : MonoBehaviour
    {
        const float Width = 720, NameWidth = 170, NumberWidth = 84, FieldWidth = 74, TermWidth = 84, ButtonWidth = 96;
        static YardWindow instance;

        HsWindow window;
        RectTransform nodesRow, list;
        TextMeshProUGUI main, mainNote, empty;
        HsButton place;
        string signature, chosen;
        float refreshedAt;
        readonly List<Action> refreshers = new List<Action>();
        PopupDialog dialog;
        /// <summary>The game's craft browser opened by «Поставить корабль»: closed with the window.</summary>
        CraftBrowserDialog browser;
        /// <summary>The fields and terms of the rows built, by order id (and «id|resource» for the terms) — for <see cref="McpPress"/>.</summary>
        readonly Dictionary<string, Dictionary<string, HsField>> queueFields = new Dictionary<string, Dictionary<string, HsField>>(),
            pourFields = new Dictionary<string, Dictionary<string, HsField>>(), flowFields = new Dictionary<string, Dictionary<string, HsField>>();
        readonly Dictionary<string, TextMeshProUGUI> terms = new Dictionary<string, TextMeshProUGUI>();
        /// <summary>What the window last wrote into each flow field (the reserve it shows).</summary>
        readonly Dictionary<HsField, string> shown = new Dictionary<HsField, string>();

        static bool SceneHasWindow => HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.TRACKSTATION
                                      || HighLogic.LoadedScene == GameScenes.FLIGHT;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_YardW_" + key, args);

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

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
            if (instance == this) instance = null;
            HsDropdown.Close();
            CloseDialog();
            window?.Destroy();
            window = null;
        }

        /// <summary>Open the window at the node body:biome (null — the one picked before, or the first with a yard).</summary>
        public static void Show(string body = null, string biome = null) => instance?.Open(body, biome);

        void Open(string body, string biome)
        {
            try
            {
                if (window == null)
                {
                    if (HsCanvas.Get() == null) return;
                    Build();
                }
                if (body != null && biome != null) chosen = body + ":" + biome;
                window.Visible = true;
                signature = null;
                Refresh();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard window failed to open: {e}");
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
                window?.Destroy();
                window = null;
            }
        }

        void Build()
        {
            var icon = GameDatabase.Instance.GetTexture("Homestead/Icons/House", false);
            window = new HsWindow("yard", L("Title"), icon, Width, false);
            window.Closed += HsDropdown.Close;
            window.Closed += CloseDialog;
            var body = HsUi.Vertical(window.Body, "yard", 0);
            HsUi.Layout(body, -1, -1, 1);
            nodesRow = (RectTransform)HsUi.Horizontal(body.transform, "nodes", HsStyle.Step).transform;
            HsUi.Gap(body.transform, HsStyle.Step * 2);
            main = HsUi.Text(body.transform, "", HsStyle.SizeMain, HsStyle.Wheat, true);
            mainNote = HsUi.Text(body.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            mainNote.enableWordWrapping = true;
            HsUi.Gap(body.transform, HsStyle.Step * 2);
            var placeRow = new HsRow(body.transform, false, HsStyle.FieldHeight + HsStyle.Step / 2);
            place = HsButton.Create(placeRow.T, L("Place"), PickCraft, true, 200);
            HsUi.Gap(body.transform, HsStyle.SectionGap);
            list = (RectTransform)HsUi.Vertical(body.transform, "orders", 0).transform;
            empty = HsUi.Text(body.transform, L("NoNodes"), HsStyle.SizeTable, HsStyle.Lichen);
            empty.enableWordWrapping = true;
        }

        void Update()
        {
            if (window == null || !window.Visible) return;
            if (Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        // ------------------------------------------------------------------ what is shown

        /// <summary>The nodes with a yard: a module there (its limit above 0) or an order, by key «body:biome».</summary>
        static List<string> Nodes()
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            var reg = Routes.Fleets.Registry;
            if (reg != null)
                foreach (var d in reg.GetDepots())
                    if (Shipyard.LimitT(d) > 0) set.Add(d.Body + ":" + d.Biome);
            foreach (var o in YardScenario.Instance?.Orders ?? new List<YardOrder>())
                set.Add(o.Body + ":" + o.Biome);
            return set.ToList();
        }

        static void Split(string node, out string body, out string biome)
        {
            int at = node.LastIndexOf(':');
            body = node.Substring(0, at);
            biome = node.Substring(at + 1);
        }

        static IDepot Depot(string body, string biome)
        {
            IDepot d = null;
            Routes.Fleets.Registry?.TryGetDepot(body, biome, out d);
            return d;
        }

        /// <summary>The node's orders still in the queue, in the queue's order (an order without its work — last), and its roster.</summary>
        static List<YardOrder> Queue(string body, string biome)
        {
            var jobs = ConstructionScenario.JobsOf(body, biome);
            return (YardScenario.Instance?.At(body, biome) ?? Enumerable.Empty<YardOrder>()).Where(o => !o.Built)
                .OrderBy(o =>
                {
                    int i = jobs.FindIndex(j => j.IsYard && j.OrderId == o.Id);
                    return i < 0 ? int.MaxValue : i;
                }).ToList();
        }

        /// <summary>The node's roster: its built ships, and a built container that did not fall on the warehouse (to scrap it).</summary>
        static List<YardOrder> Roster(string body, string biome) =>
            (YardScenario.Instance?.At(body, biome) ?? Enumerable.Empty<YardOrder>()).Where(o => o.Built).ToList();

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                var nodes = Nodes();
                if (chosen == null || !nodes.Contains(chosen)) chosen = nodes.FirstOrDefault();
                string sig = string.Join("#", nodes.ToArray()) + "|" + chosen;
                if (chosen != null)
                {
                    Split(chosen, out string b, out string m);
                    sig += "|" + string.Join("#", Queue(b, m).Select(o => o.Id).ToArray()) + "|" +
                           string.Join("#", Roster(b, m).Select(o => o.Id + ":" + string.Join(",", o.Tanks.Keys.ToArray())).ToArray());
                }
                if (sig != signature)
                {
                    signature = sig;
                    Rebuild(nodes);
                    window.FitHeight();
                }
                foreach (var r in refreshers) r();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard window: refresh failed: {e}");
                // hidden without «×»: its question and the craft browser must not stay to act for a window not shown
                CloseDialog();
                window.Visible = false;
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), 6f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) Destroy(t.GetChild(i).gameObject);
        }

        static void Say(string s)
        {
            if (!string.IsNullOrEmpty(s)) ScreenMessages.PostScreenMessage(s, 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        void Rebuild(List<string> nodes)
        {
            // what the player typed and did not apply survives the rebuild (another order built or placed meanwhile)
            var typed = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var group in new[] { ("queue", queueFields), ("pour", pourFields), ("flow", flowFields) })
                foreach (var order in group.Item2)
                    foreach (var kv in order.Value)
                        if (kv.Value != null && Typed(kv.Value) && !string.IsNullOrEmpty(kv.Value.Text))
                            typed[group.Item1 + "|" + order.Key + "|" + kv.Key] = kv.Value.Text;
            refreshers.Clear();
            queueFields.Clear();
            pourFields.Clear();
            flowFields.Clear();
            terms.Clear();
            shown.Clear();
            try
            {
                Build(nodes);
            }
            finally
            {
                foreach (var group in new[] { ("queue", queueFields), ("pour", pourFields), ("flow", flowFields) })
                    foreach (var order in group.Item2)
                        foreach (var kv in order.Value)
                            if (typed.TryGetValue(group.Item1 + "|" + order.Key + "|" + kv.Key, out string text))
                                kv.Value.Text = text;
            }
        }

        void Build(List<string> nodes)
        {
            HsDropdown.Close();
            Clear(nodesRow);
            Clear(list);
            // more than one node — a button each, the picked one marked
            if (nodes.Count > 1)
                foreach (var n in nodes)
                {
                    string node = n;
                    var b = HsButton.Create(nodesRow, node, () =>
                    {
                        chosen = node;
                        signature = null;
                        Refresh();
                    }, node == chosen, -1);
                }
            HsUi.Show(nodesRow, nodes.Count > 1);
            HsUi.Show(empty, chosen == null);
            HsUi.Show(main, chosen != null);
            HsUi.Show(mainNote, chosen != null);
            HsUi.Show(place, chosen != null);
            if (chosen == null) return;
            Split(chosen, out string body, out string biome);
            refreshers.Add(() => Header(body, biome));

            var queue = Queue(body, biome);
            HsUi.Text(list, L("Queue"), HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Gap(list, HsStyle.Step);
            if (queue.Count == 0)
                HsUi.Text(list, L("QueueEmpty"), HsStyle.SizeTable, HsStyle.Lichen);
            for (int i = 0; i < queue.Count; i++)
            {
                if (i > 0) Divider();
                OrderBlock(queue[i]);
            }

            HsUi.Gap(list, HsStyle.SectionGap);
            var roster = Roster(body, biome);
            HsUi.Text(list, L("Roster"), HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Gap(list, HsStyle.Step);
            if (roster.Count == 0)
                HsUi.Text(list, L("RosterEmpty"), HsStyle.SizeTable, HsStyle.Lichen);
            for (int i = 0; i < roster.Count; i++)
            {
                if (i > 0) Divider();
                ShipBlock(roster[i]);
            }
        }

        void Divider()
        {
            HsUi.Gap(list, HsStyle.GroupGap);
            HsUi.Box(list, "divider", HsStyle.Mist, -1, 1);
            HsUi.Gap(list, HsStyle.GroupGap);
        }

        /// <summary>The main number — the node's limit of a ship's dry mass (РС36), the modules under it; «Поставить» grey when no
        /// module, the switch off or the money module off.</summary>
        void Header(string body, string biome)
        {
            var depot = Depot(body, biome);
            int limit = Shipyard.LimitT(depot);
            double per = YardCraft.PerModuleT;
            int modules = per > 0 ? (int)Math.Round(limit / per) : 0;
            HsUi.Set(main, L("Main", NumberFormat.Whole(limit, Ru)));
            HsUi.Set(mainNote, limit > 0 ? L("MainNote", body + ":" + biome, modules, NumberFormat.Whole(per, Ru))
                                         : L("MainNoteNone", body + ":" + biome));
            string why = depot == null ? Messenger.MISSING_DEPOT_MESSAGE
                : !YardParameters.On ? Localizer.Format("#LOC_Homestead_Yard_Off")
                : !Finance.Finances.Enabled || Finance.FinanceScenario.Instance == null ? Localizer.Format("#LOC_Homestead_Yard_NotReady")
                : limit <= 0 ? Localizer.Format("#LOC_Homestead_Yard_RefuseNoModule", NumberFormat.Whole(per, Ru))
                : null;
            place.SetEnabled(why == null, why);
        }

        // ------------------------------------------------------------------ placing (Y-5)

        void PickCraft()
        {
            if (chosen == null) return;
            string node = chosen;
            HsDropdown.Close();
            CloseDialog();
            try
            {
                browser = CraftBrowserDialog.Spawn(EditorFacility.VAB, HighLogic.SaveFolder, (path, type) =>
                {
                    browser = null;
                    // the window was closed meanwhile: no question for a window not shown
                    if (window != null && window.Visible) Picked(node, path);
                }, () => browser = null, false);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard window: the craft browser not opened: {e}");
                Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        /// <summary>The craft picked: its numbers at the node and the question; a refusal of the estimate — the message alone; a
        /// refusal by the departments (ОТ36) — the question with the departments, the refusal and «Назад» only.</summary>
        void Picked(string node, string path)
        {
            try
            {
                Split(node, out string body, out string biome);
                var craft = ConfigNode.Load(path);
                if (craft == null)
                {
                    Say(Localizer.Format("#LOC_Homestead_Yard_RefuseLoad"));
                    return;
                }
                var e = YardCraft.Estimate(craft, Shipyard.LimitT(Depot(body, biome)));
                string why = YardOrders.Refusal(e) ?? YardOrders.FrameRefusal(craft);
                if (why != null)
                {
                    Say(why);
                    return;
                }
                string name = Localizer.Format(craft.GetValue("ship") ?? "");
                var lines = new List<string>
                {
                    L("AskShip", name, node),
                    L("AskNumbers", Num(e.DryMassT), e.Parts, Num(e.WorkT)),
                    L("AskPrice", NumberFormat.Whole(e.Price, Ru), NumberFormat.Whole(e.ShieldAblatorFunds, Ru)),
                };
                // ОТ36 (D-8): what it needs by department here; a body without one of them — the question says why, no «Поставить»
                var departments = YardOrders.DepartmentLines(body, e, name, out string lacks);
                if (departments.Count > 0)
                {
                    lines.Add("");
                    lines.AddRange(departments);
                }
                if (lacks != null)
                {
                    lines.Add("");
                    lines.Add(lacks);
                    Ask(L("AskTitle"), string.Join("\n", lines.ToArray()), null, null);
                    return;
                }
                lines.Add("");
                lines.Add(L("AskMaterials"));
                // under a tonne in kg: «Electronics 0,4 кг», not «0,000 т»
                foreach (var kv in e.Materials.Tonnes.Where(kv => kv.Value > 0))
                    lines.Add("  " + YardOrders.ResTitle(kv.Key) + " " + (kv.Value >= 1 ? L("Tonnes", Num(kv.Value))
                        : Localizer.Format("#LOC_Homestead_Yard_Kg", NumberFormat.Number(kv.Value * 1000, kv.Value < 0.01 ? 2 : 1, Ru))));
                if (e.Materials.UraniumUnits > 0)
                    lines.Add("  " + YardOrders.ResTitle(e.Materials.Uranium) + " " + Localizer.Format("#LOC_Homestead_Yard_Units", Num(e.Materials.UraniumUnits)));
                lines.Add("");
                lines.Add(L("AskAuto"));
                string container = YardOrders.ContainerNote(craft);
                if (container != null)
                {
                    lines.Add("");
                    lines.Add(container);
                }
                Ask(L("AskTitle"), string.Join("\n", lines.ToArray()), L("PlaceDo"), () =>
                {
                    string said = YardOrders.Place(body, biome, craft, null, out var o);
                    Say(said ?? L("Placed", o.Name, node, NumberFormat.Whole(o.Price, Ru)));
                    signature = null;
                    Refresh();
                });
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard window: the craft {path} not placed: {e}");
                Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        /// <summary>A question with <paramref name="yes"/> doing <paramref name="act"/>; null <paramref name="yes"/> — a refusal to
        /// read, «Назад» only.</summary>
        void Ask(string title, string text, string yes, Action act)
        {
            CloseDialog();
            var options = new List<DialogGUIBase>();
            if (yes != null)
                options.Add(new DialogGUIButton(yes, () =>
                {
                    dialog = null;
                    try
                    {
                        act();
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] yard window: «{yes}» failed: {e}");
                        Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                    }
                }));
            options.Add(new DialogGUIButton(L("No"), () => dialog = null));
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadYardAsk", text, title, HighLogic.UISkin, 460, options.ToArray()), false, HighLogic.UISkin);
        }

        /// <summary>The window's question and the craft browser closed (the window closes, hides or picks another craft).</summary>
        void CloseDialog()
        {
            try
            {
                dialog?.Dismiss();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] yard window: the question not closed: {e.Message}");
            }
            dialog = null;
            try
            {
                if (browser != null) browser.Dismiss();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] yard window: the craft browser not closed: {e.Message}");
            }
            browser = null;
        }

        // ------------------------------------------------------------------ the queue (РС14, РС38)

        static string Num(double v) => NumberFormat.Number(Math.Max(0, v), v < 1 ? 3 : v < 10 ? 2 : 1, Ru) ?? "0";

        /// <summary>The whole number typed in a field (the row's unit: kg or g), -1 — nothing or not a number (the fields take digits only).</summary>
        internal static long Kg(HsField field)
        {
            string digits = GroupedInput.Digits(field.Text);
            return digits.Length > 0 && long.TryParse(digits, out long kg) ? kg : -1;
        }

        internal static double StepKg(string stream) =>
            Colonies.Units.Table.TryGet(stream, out var info) && info.StepKg > 0 ? info.StepKg : 0;

        /// <summary>A flow field counts grams a day when a step of its stream is under a kilogram (oxygen: 1,41 g a step — 63 steps
        /// would show as «0» kg), else kilograms.</summary>
        internal static bool Grams(double stepKg) => stepKg > 0 && stepKg < 1;

        /// <summary>The field's units in a kilogram.</summary>
        static double PerKg(bool grams) => grams ? 1000 : 1;

        /// <summary>Steps a day for the number typed (the row's unit a day): the nearest whole step, at least one (0 — none). The field
        /// shows the steps as a whole number: rounding up would turn the 18,9 kg of 5 steps shown as «19» into 6.</summary>
        internal static int Steps(long typed, double stepKg) => typed <= 0 || !(stepKg > 0) ? 0
            : (int)Math.Min(int.MaxValue, Math.Max(1, Math.Round(typed / PerKg(Grams(stepKg)) / stepKg)));

        /// <summary>The player typed into the field since the window last wrote it: a field he did not touch is never applied.</summary>
        bool Typed(HsField f) => !shown.TryGetValue(f, out string s) || f.Text != s;

        /// <summary>Steps a day in the row's unit (kg or g a day), a whole number.</summary>
        internal static string KgText(int steps, double stepKg) => NumberFormat.Whole(Math.Max(0, steps) * stepKg * PerKg(Grams(stepKg)), Ru);

        /// <summary>The unit after a field: «кг» or «г».</summary>
        internal static string Unit(bool grams) => L(grams ? "UnitG" : "UnitKg");

        const float UnitWidth = 24;

        void OrderBlock(YardOrder o)
        {
            string id = o.Id;
            var box = HsUi.Vertical(list, "order", HsStyle.Step / 2);
            HsUi.Text(box.transform, o.Name, HsStyle.SizeTable, HsStyle.Birch, true).enableWordWrapping = true;
            var line = HsUi.Text(box.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            line.enableWordWrapping = true;
            var state = HsUi.Text(box.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            state.enableWordWrapping = true;
            HsUi.Gap(box.transform, HsStyle.Step);

            var head = new HsRow(box.transform, false).FlushRight();
            head.Label(L("ColMaterial"), NameWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColGot");
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColNeed");
            head.Label(L("ColFlow"), FieldWidth + HsStyle.ColGap + UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(TermWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColTerm");
            var fields = new Dictionary<string, HsField>(StringComparer.Ordinal);
            int row = 0;
            foreach (var s in o.Stocks.Values.ToList())
            {
                string name = s.Name;
                double stepKg = StepKg(name);
                var r = new HsRow(box.transform, row++ % 2 == 1, HsStyle.FieldHeight + HsStyle.Step / 2).FlushRight();
                r.Label(YardOrders.ResTitle(name), NameWidth);
                var got = r.Number(NumberWidth);
                var need = r.Number(NumberWidth);
                var field = HsField.Create(r.T, FieldWidth);
                r.Label(Unit(Grams(stepKg)), UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                var term = r.Number(TermWidth);
                fields[name] = field;
                terms[id + "|" + name] = term;
                // the field shows the reserve from the start: a number the player typed and the rebuild put back stays
                int writtenFlow = s.Flow;
                field.Text = s.In ? "" : KgText(s.Flow, stepKg);
                shown[field] = field.Text;
                refreshers.Add(() =>
                {
                    var now = YardScenario.Instance?.Find(id);
                    if (now == null || !now.Stocks.TryGetValue(name, out var st)) return;
                    HsUi.Set(got, YardOrders.Amount(now, st, st.Got));
                    HsUi.Set(need, YardOrders.Amount(now, st, st.Need));
                    // the field follows the reserve unless the player typed another number
                    if (!field.Focused && (!Typed(field) || st.Flow != writtenFlow))
                    {
                        field.Text = st.In ? "" : KgText(st.Flow, stepKg);
                        shown[field] = field.Text;
                        writtenFlow = st.Flow;
                    }
                    if (st.In)
                    {
                        HsUi.Set(term, L("In"), HsStyle.Lichen);
                        return;
                    }
                    // the term at the flow in the field (РС38: «подсказка меняется при правке»)
                    int steps = !Typed(field) ? st.Flow : Steps(Kg(field), stepKg);
                    double days = steps > 0 && st.PerStep > 0 ? st.Left / (steps * st.PerStep) : double.PositiveInfinity;
                    HsUi.Set(term, double.IsInfinity(days) ? L("NoFlow") : Jobs.Days(days), double.IsInfinity(days) ? HsStyle.Ember : HsStyle.Birch);
                });
            }

            queueFields[id] = fields;
            HsUi.Gap(box.transform, HsStyle.Step);
            var buttons = new HsRow(box.transform, false, HsStyle.FieldHeight + HsStyle.Step / 2);
            var up = HsButton.Create(buttons.T, L("Up"), () => Move(id, true), false, ButtonWidth);
            var down = HsButton.Create(buttons.T, L("Down"), () => Move(id, false), false, ButtonWidth);
            HsButton.Create(buttons.T, L("Auto"), () => AutoFields(id, fields), false, ButtonWidth).SetTip(L("AutoTip"));
            HsButton.Create(buttons.T, L("SetFlows"), () => SetFlows(id, fields), true, ButtonWidth + 30);
            HsButton.Create(buttons.T, L("Cancel"), () => AskCancel(id), false, ButtonWidth);

            refreshers.Add(() =>
            {
                var now = YardScenario.Instance?.Find(id);
                if (now == null) return;
                var job = YardOrders.JobOf(now);
                // the place in the node's whole queue (other works too): «Выше» and «Ниже» move the ship past the work next to it
                var jobs = job == null ? null : ConstructionScenario.JobsOf(job.Body, job.Biome);
                int at = jobs?.IndexOf(job) ?? -1;
                HsUi.Set(line, L("OrderLine", Jobs.Tonnes(job?.Done ?? 0), Jobs.Tonnes(now.WorkT), NumberFormat.Whole(now.Price, Ru),
                    Jobs.Tonnes(now.DryT), at + 1, jobs?.Count ?? 0));
                // no work in the queue — said; a work the queue has not looked at yet (just placed) — nothing for a moment
                if (job == null)
                    HsUi.Set(state, L("NoWork"), HsStyle.Ember);
                else
                    HsUi.Set(state, job.State ?? "", job.Goes ? HsStyle.Lichen : HsStyle.Ember);
                up.SetEnabled(at > 0, job == null ? L("NoWork") : L("UpFirst"));
                down.SetEnabled(at >= 0 && at < jobs.Count - 1, job == null ? L("NoWork") : L("DownLast"));
            });
        }

        void Move(string id, bool up)
        {
            var o = YardScenario.Instance?.Find(id);
            var job = o == null ? null : YardOrders.JobOf(o);
            if (job == null)
            {
                Say(o == null ? Localizer.Format("#LOC_Homestead_Yard_NoOrder") : L("NoWork"));
                return;
            }
            if (up)
                Say(Jobs.Up(job.Id));
            else
            {
                // «Ниже» — the work under it goes above it
                var jobs = ConstructionScenario.JobsOf(job.Body, job.Biome);
                int i = jobs.IndexOf(job);
                if (i >= 0 && i + 1 < jobs.Count) Say(Jobs.Up(jobs[i + 1].Id));
            }
            signature = null;
            Refresh();
        }

        /// <summary>
        /// РС38: «Авто» fills the fields of the order's materials, nothing is set. A material with no free stream at all — the fields
        /// stay (else the others would get every free stream for a ship that cannot be built, the same as YardOrders.SetAuto refuses);
        /// no brigade at the node — «очков нет» said too.
        /// </summary>
        void AutoFields(string id, Dictionary<string, HsField> fields)
        {
            var o = YardScenario.Instance?.Find(id);
            if (o == null)
            {
                Say(Localizer.Format("#LOC_Homestead_Yard_NoOrder"));
                return;
            }
            var depot = Depot(o.Body, o.Biome);
            if (depot == null)
            {
                Say(Messenger.MISSING_DEPOT_MESSAGE);
                return;
            }
            var job = YardOrders.JobOf(o);
            var a = YardOrders.Auto(o, depot, job != null ? job.Left : o.WorkT, out string why);
            if (a == null)
            {
                Say(why);
                return;
            }
            if (a.NoFlow != null)
            {
                Say(L("AutoNoFlow", YardOrders.ResTitle(a.NoFlow)));
                return;
            }
            foreach (var kv in a.FlowSteps)
                if (fields.TryGetValue(kv.Key, out var f) && o.Stocks.TryGetValue(kv.Key, out var s) && !s.In)
                    f.Text = KgText(kv.Value, StepKg(kv.Key));
            if (o.Stocks.Values.All(s => s.In))
            {
                Say(L("AutoAllIn"));
                return;
            }
            string said = L("AutoDone", a.Bottleneck == null ? L("Brigades") : YardOrders.ResTitle(a.Bottleneck), Jobs.Days(a.Days));
            if (double.IsInfinity(a.BrigadeDays)) said += "\n" + L("AutoNoPoints");
            Say(said);
        }

        /// <summary>
        /// The flows typed set for each material whose field the player changed (YardOrders.SetFlow). A request above what is
        /// free is cut by it: the message names the flow that stood, and the field shows it. A field that is no number is named.
        /// </summary>
        void SetFlows(string id, Dictionary<string, HsField> fields)
        {
            var o = YardScenario.Instance?.Find(id);
            if (o == null)
            {
                Say(Localizer.Format("#LOC_Homestead_Yard_NoOrder"));
                return;
            }
            var said = new List<string>();
            var bad = new List<string>();
            int set = 0;
            foreach (var kv in fields)
            {
                var field = kv.Value;
                if (!o.Stocks.TryGetValue(kv.Key, out var s) || s.In || !Typed(field)) continue;
                long typed = Kg(field);
                field.SetInvalid(typed < 0);
                if (typed < 0)
                {
                    bad.Add(YardOrders.ResTitle(kv.Key));
                    continue;
                }
                double stepKg = StepKg(kv.Key);
                int steps = Steps(typed, stepKg);
                string why = steps == s.Flow ? null : YardOrders.SetFlow(id, kv.Key, steps);
                if (why != null)
                {
                    said.Add(why);
                    continue;
                }
                set++;
                if (s.Flow < steps)
                    said.Add(L("FlowCut", YardOrders.ResTitle(kv.Key), KgText(s.Flow, stepKg) + " " + Unit(Grams(stepKg))));
                // the field shows what stood
                field.Text = KgText(s.Flow, stepKg);
                shown[field] = field.Text;
            }
            if (bad.Count > 0) said.Add(L("FieldBad", string.Join(", ", bad.ToArray())));
            if (set > 0) said.Insert(0, L("FlowsSet", o.Name));
            Say(said.Count > 0 ? string.Join("\n", said.ToArray()) : L("FlowsNothing"));
            Refresh();
        }

        // ------------------------------------------------------------------ the roster (РС14, РС17, РС23, РС25)

        /// <summary>«Отменить»: the question (what comes back, what is lost), then the queue's own cancel of the ship's work (РС8); an
        /// order with no work in the queue — the order's own cancel, after the same question.</summary>
        void AskCancel(string id)
        {
            var o = YardScenario.Instance?.Find(id);
            if (o == null)
            {
                Say(Localizer.Format("#LOC_Homestead_Yard_NoOrder"));
                return;
            }
            var job = YardOrders.JobOf(o);
            if (job == null)
            {
                Ask(L("CancelTitle"), L("CancelNoWork", o.Name, o.Body + ":" + o.Biome, NumberFormat.Whole(o.Price, Ru)), L("Cancel"), () =>
                {
                    Say(YardOrders.Cancel(id) ?? L("CancelledAlone"));
                    signature = null;
                    Refresh();
                });
                return;
            }
            Ask(L("CancelTitle"), YardOrders.CancelText(job), L("Cancel"), () =>
            {
                Say(Jobs.Cancel(job.Id));
                signature = null;
                Refresh();
            });
        }

        /// <summary>«Разобрать»: the question, then the scrap (РС25).</summary>
        void AskScrap(string id)
        {
            var now = YardScenario.Instance?.Find(id);
            if (now == null)
            {
                Say(Localizer.Format("#LOC_Homestead_Yard_NoOrder"));
                return;
            }
            Ask(L("ScrapTitle"), YardOrders.ScrapText(now), L("Scrap"), () =>
            {
                string name = now.Name, node = now.Body + ":" + now.Biome, money = NumberFormat.Whole(now.Price, Ru);
                string why = YardOrders.Scrap(id);
                Say(why ?? Localizer.Format("#LOC_Homestead_Yard_Scrapped", name, node, money));
                signature = null;
                Refresh();
            });
        }

        void ScrapButton(Transform row, string id) => HsButton.Create(row, L("Scrap"), () => AskScrap(id), false, ButtonWidth);

        /// <summary>«Запустить»: the question (where, who, what is still going on), then the launch (РС26).</summary>
        void AskLaunch(string id)
        {
            var now = YardScenario.Instance?.Find(id);
            if (now == null)
            {
                Say(Localizer.Format("#LOC_Homestead_Yard_NoOrder"));
                return;
            }
            Ask(L("LaunchTitle"), YardOrders.LaunchText(now), L("Launch"), () =>
            {
                // launched — YardOrders.Launch says so on the screen itself; the window says only a refusal
                string why = YardOrders.Launch(id);
                if (why != null) Say(why);
                signature = null;
                Refresh();
            });
        }

        void ShipBlock(YardOrder o)
        {
            string id = o.Id;
            var box = HsUi.Vertical(list, "ship", HsStyle.Step / 2);
            HsUi.Text(box.transform, o.Name, HsStyle.SizeTable, HsStyle.Birch, true).enableWordWrapping = true;
            if (o.Container)
            {
                // РС31: a container falls on the warehouse when built — here only one that could not (KSP.log says why)
                HsUi.Text(box.transform, L("ContainerStuck"), HsStyle.SizeLabel, HsStyle.Ember).enableWordWrapping = true;
                HsUi.Gap(box.transform, HsStyle.Step);
                ScrapButton(new HsRow(box.transform, false, HsStyle.FieldHeight + HsStyle.Step / 2).T, id);
                return;
            }
            HsUi.Text(box.transform, L("ShipLine", Jobs.Tonnes(o.DryT), NumberFormat.Whole(o.Price, Ru)), HsStyle.SizeLabel, HsStyle.Lichen)
                .enableWordWrapping = true;
            try
            {
                YardOrders.Prepare(o);
            }
            catch (Exception e)
            {
                // one ship whose tanks do not read does not close the window: its block says so, «Разобрать» still works
                Debug.LogError($"[Homestead] yard window: the tanks of «{o.Name}» not read: {e}");
                HsUi.Text(box.transform, L("TanksUnread"), HsStyle.SizeLabel, HsStyle.Ember).enableWordWrapping = true;
                HsUi.Gap(box.transform, HsStyle.Step);
                ScrapButton(new HsRow(box.transform, false, HsStyle.FieldHeight + HsStyle.Step / 2).T, id);
                return;
            }
            HsUi.Gap(box.transform, HsStyle.Step);

            var pour = new Dictionary<string, HsField>(StringComparer.Ordinal);
            var flows = new Dictionary<string, HsField>(StringComparer.Ordinal);
            pourFields[id] = pour;
            flowFields[id] = flows;
            if (o.Tanks.Count > 0)
            {
                var head = new HsRow(box.transform, false).FlushRight();
                head.Label(L("ColTank"), TankNameWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                head.Number(TankNumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColNow");
                head.Number(TankNumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColCap");
                HsHint.On(head.Label(L("ColPour"), FieldWidth + HsStyle.ColGap + UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen), "Yard_Pour");
                head.Label(L("ColFlow"), FieldWidth + HsStyle.ColGap + UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                head.Number(TermWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColTerm");
                int row = 0;
                foreach (var t in o.Tanks.Values.ToList())
                    TankRow(box.transform, id, t, row++ % 2 == 1, pour, flows);
            }
            else
                HsUi.Text(box.transform, L("NoTanks"), HsStyle.SizeTable, HsStyle.Lichen);

            HsUi.Gap(box.transform, HsStyle.Step);
            var crew = HsUi.Text(box.transform, "", HsStyle.SizeLabel, HsStyle.Birch);
            crew.enableWordWrapping = true;
            var warnings = HsUi.Text(box.transform, "", HsStyle.SizeLabel, HsStyle.Ember);
            warnings.enableWordWrapping = true;

            HsUi.Gap(box.transform, HsStyle.Step);
            var buttons = new HsRow(box.transform, false, HsStyle.FieldHeight + HsStyle.Step / 2);
            HsButton.Create(buttons.T, L("Auto"), () => RefuelAutoFields(id, pour, flows), false, ButtonWidth).SetTip(L("AutoTip"));
            HsButton.Create(buttons.T, L("Refuel"), () => Refuel(id, pour, flows), true, ButtonWidth);
            var stop = HsButton.Create(buttons.T, L("StopRefuel"), () => StopAll(id), false, ButtonWidth);
            HsButton crewButton = null;
            crewButton = HsButton.Create(buttons.T, L("Crew"), () => PickCrew(id, crewButton), false, ButtonWidth);
            HsUi.Gap(box.transform, HsStyle.Step / 2);
            var last = new HsRow(box.transform, false, HsStyle.FieldHeight + HsStyle.Step / 2);
            var launch = HsButton.Create(last.T, L("Launch"), () => AskLaunch(id), true, ButtonWidth);
            ScrapButton(last.T, id);

            refreshers.Add(() =>
            {
                var now = YardScenario.Instance?.Find(id);
                if (now == null) return;
                int seats = now.Facts?.Seats ?? 0;
                var missing = YardOrders.CrewMissingNow(now);
                launch.SetEnabled(missing.Count == 0, L("LaunchCrewTip", string.Join(", ", missing.Select(kv => kv.Key).ToArray())));
                string text = L("CrewLine", seats, now.Crew.Count > 0 ? string.Join(", ", now.Crew.ToArray()) : L("CrewNone"));
                if (missing.Count > 0) text += "\n" + L("CrewMissing", string.Join(", ", missing.Select(kv => kv.Key).ToArray()));
                HsUi.Set(crew, text, missing.Count > 0 ? HsStyle.Ember : HsStyle.Birch);
                var w = YardOrders.WarningTexts(now);
                HsUi.Set(warnings, string.Join("\n", w.Select(x => "- " + x).ToArray()));
                HsUi.Show(warnings, w.Count > 0);
                stop.SetEnabled(now.Tanks.Values.Any(t => t.Refuelling), L("StopNone"));
                crewButton.SetEnabled(seats > 0, L("CrewNoSeats"));
            });
        }

        const float TankNameWidth = 130, TankNumberWidth = 80;

        /// <summary>The pour field of a tank counts grams when all its tanks hold under 10 kg (the cabin's nitrogen: 1,243 kg), else kg.</summary>
        static bool PourGrams(YardTank t) => t.Capacity * t.DensityT < 0.01;

        /// <summary>The number typed in a tank's pour field → units of its resource (its density).</summary>
        static double Units(long typed, YardTank t) => t.DensityT > 0 ? typed / PerKg(PourGrams(t)) / 1000d / t.DensityT : 0;

        void TankRow(Transform box, string id, YardTank tank, bool stripe, Dictionary<string, HsField> pour, Dictionary<string, HsField> flows)
        {
            string resource = tank.Resource;
            double stepKg = StepKg(tank.Stream);
            var r = new HsRow(box, stripe, HsStyle.FieldHeight + HsStyle.Step / 2).FlushRight();
            r.Label(YardOrders.ResTitle(resource), TankNameWidth);
            var now = r.Number(TankNumberWidth);
            var cap = r.Number(TankNumberWidth);
            var q = HsField.Create(r.T, FieldWidth);
            r.Label(Unit(PourGrams(tank)), UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            var f = HsField.Create(r.T, FieldWidth);
            r.Label(Unit(Grams(stepKg)), UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            var term = r.Number(TermWidth);
            pour[resource] = q;
            flows[resource] = f;
            terms[id + "|" + resource] = term;
            // the field shows the reserve from the start: a number the player typed and the rebuild put back stays
            int writtenFlow = tank.Stock.Flow;
            f.Text = tank.Stock.Flow > 0 ? KgText(tank.Stock.Flow, stepKg) : "";
            shown[f] = f.Text;
            refreshers.Add(() =>
            {
                var o = YardScenario.Instance?.Find(id);
                if (o == null || !o.Tanks.TryGetValue(resource, out var t)) return;
                HsUi.Set(now, YardOrders.TankAmount(t, t.Filled));
                HsUi.Set(cap, YardOrders.TankAmount(t, t.Capacity));
                if (!f.Focused && (!Typed(f) || t.Stock.Flow != writtenFlow))
                {
                    f.Text = t.Stock.Flow > 0 ? KgText(t.Stock.Flow, stepKg) : "";
                    shown[f] = f.Text;
                    writtenFlow = t.Stock.Flow;
                }
                if (t.Room <= RosterRules.Eps && !t.Refuelling)
                {
                    HsUi.Set(term, L("Full"), HsStyle.Lichen);
                    return;
                }
                // the term of what «Заправить» would do: the amount typed in «долить» (empty: a refuelling going on keeps its
                // target, else up to full), at the flow typed (untouched: the reserve)
                long typedPour = Kg(q);
                double left = typedPour > 0 ? Math.Min(Units(typedPour, t), t.Room) : t.Refuelling ? t.Stock.Left : t.Room;
                int steps = !Typed(f) ? t.Stock.Flow : Steps(Kg(f), stepKg);
                double days = steps > 0 && t.Stock.PerStep > 0 ? left / (steps * t.Stock.PerStep) : double.PositiveInfinity;
                if (double.IsInfinity(days))
                    HsUi.Set(term, t.Refuelling ? L("NoFlow") : "", t.Refuelling ? HsStyle.Ember : HsStyle.Lichen);
                else
                    HsUi.Set(term, Jobs.Days(days), t.Refuelling ? HsStyle.Birch : HsStyle.Lichen);
            });
        }

        void RefuelAutoFields(string id, Dictionary<string, HsField> pour, Dictionary<string, HsField> flows)
        {
            var o = YardScenario.Instance?.Find(id);
            if (o == null)
            {
                Say(Localizer.Format("#LOC_Homestead_Yard_NoOrder"));
                return;
            }
            var asked = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var kv in pour)
                if (o.Tanks.TryGetValue(kv.Key, out var t))
                {
                    long kg = Kg(kv.Value);
                    asked[kv.Key] = kg > 0 ? Units(kg, t) : t.Refuelling ? t.Stock.Left : t.Room;
                }
            var a = YardOrders.RefuelAuto(id, asked, out string why);
            if (a == null)
            {
                Say(why);
                return;
            }
            foreach (var kv in a.FlowSteps)
                if (flows.TryGetValue(kv.Key, out var f) && o.Tanks.TryGetValue(kv.Key, out var t) && kv.Value > 0)
                    f.Text = KgText(kv.Value, StepKg(t.Stream));
            // a tank with no stream at the node does not set the term (YardOrders.RefuelAuto): it is only named
            var said = new List<string>();
            if (a.Bottleneck != null) said.Add(L("AutoDoneRefuel", YardOrders.ResTitle(a.Bottleneck), Jobs.Days(a.Days)));
            if (a.NoFlow != null) said.Add(L("AutoNoStream", YardOrders.ResTitle(a.NoFlow)));
            Say(said.Count > 0 ? string.Join("\n", said.ToArray()) : L("AutoNothing"));
        }

        /// <summary>
        /// «Заправить»: each tank whose fields the player changed — the flow typed (untouched: its reserve; 0: the refuelling of that
        /// tank stops), what its pour field asks (empty: a refuelling going on keeps its target, else up to full). A tank he did not
        /// touch is left as it is; one skipped is named with why; a flow cut to what is free is said, and its field shows it.
        /// </summary>
        void Refuel(string id, Dictionary<string, HsField> pour, Dictionary<string, HsField> flows)
        {
            var o = YardScenario.Instance?.Find(id);
            if (o == null)
            {
                Say(Localizer.Format("#LOC_Homestead_Yard_NoOrder"));
                return;
            }
            var said = new List<string>();
            int started = 0;
            foreach (var kv in flows)
            {
                if (!o.Tanks.TryGetValue(kv.Key, out var t)) continue;
                var f = kv.Value;
                string title = YardOrders.ResTitle(kv.Key);
                double stepKg = StepKg(t.Stream);
                pour.TryGetValue(kv.Key, out var q);
                long kgPour = q != null ? Kg(q) : -1;
                bool flowTyped = Typed(f);
                if (!flowTyped && kgPour <= 0) continue;
                long typedFlow = flowTyped ? Kg(f) : -1;
                if (flowTyped && typedFlow == 0 && t.Refuelling)
                {
                    // a flow of 0: this tank's refuelling stops, what was filled stays
                    string stopped = YardOrders.StopRefuel(id, kv.Key);
                    said.Add(stopped ?? L("RefuelStoppedOne", title));
                    continue;
                }
                int steps = flowTyped ? Steps(typedFlow, stepKg) : t.Stock.Flow;
                if (steps <= 0)
                {
                    said.Add(L("RefuelNeedFlow", title));
                    continue;
                }
                // a refuelling going on keeps its target when nothing is poured more (NaN: YardOrders.Refuel keeps it)
                double units = kgPour > 0 ? Units(kgPour, t) : t.Refuelling ? double.NaN : t.Room;
                if (!double.IsNaN(units) && !(units > RosterRules.Eps))
                {
                    said.Add(Localizer.Format("#LOC_Homestead_Yard_TankFull", title));
                    continue;
                }
                string why = YardOrders.Refuel(id, kv.Key, units, steps);
                if (why != null)
                {
                    said.Add(why);
                    continue;
                }
                started++;
                if (q != null) q.Text = "";
                if (t.Stock.Flow < steps)
                    said.Add(L("FlowCut", title, KgText(t.Stock.Flow, stepKg) + " " + Unit(Grams(stepKg))));
                // the field shows what stood
                f.Text = KgText(t.Stock.Flow, stepKg);
                shown[f] = f.Text;
            }
            if (started > 0) said.Insert(0, L("RefuelStarted", o.Name));
            Say(said.Count > 0 ? string.Join("\n", said.ToArray()) : L("RefuelNothing"));
            Refresh();
        }

        void StopAll(string id)
        {
            var o = YardScenario.Instance?.Find(id);
            if (o == null)
            {
                Say(Localizer.Format("#LOC_Homestead_Yard_NoOrder"));
                return;
            }
            var refused = new List<string>();
            foreach (var t in o.Tanks.Values.Where(t => t.Refuelling).ToList())
            {
                string why = YardOrders.StopRefuel(id, t.Resource);
                if (why != null) refused.Add(why);
            }
            Say(refused.Count > 0 ? string.Join("\n", refused.ToArray()) : L("Stopped", o.Name));
            Refresh();
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Yard.YardWindow)

        /// <summary>
        /// Tests: a button of the open window pressed as a click does (the bridge cannot click a canvas), then the fields and terms of
        /// the order <paramref name="id"/>. <paramref name="what"/>: «field» — <paramref name="arg"/> «queue|pour|flow:Resource=text»
        /// typed into a field; «auto», «setflows», «up», «down», «cancel» — the queue's buttons; «refuelauto», «refuel», «stop»,
        /// «scrap», «launch» — the roster's (a question opens for «cancel», «scrap» and «launch»: the bridge's dialog_choose answers it);
        /// «place» — the craft file <paramref name="arg"/> (relative to the game's folder) picked in the browser (the question opens);
        /// «show» — nothing pressed. The messages said are the screen's.
        /// </summary>
        public static string McpPress(string what, string id, string arg)
        {
            var w = instance;
            if (w == null || w.window == null || !w.window.Visible) return "the window is not open (YardWindow.Show(body, biome))";
            // not rebuilt on purpose: a field typed by the call before must stay
            w.Refresh();
            switch (what)
            {
                case "field":
                {
                    var bits = (arg ?? "").Split(new[] { ':' }, 2);
                    var kv = bits.Length == 2 ? bits[1].Split(new[] { '=' }, 2) : new string[0];
                    var map = bits[0] == "queue" ? w.queueFields : bits[0] == "pour" ? w.pourFields : bits[0] == "flow" ? w.flowFields : null;
                    if (map == null || kv.Length != 2 || !map.TryGetValue(id, out var fields) || !fields.TryGetValue(kv[0], out var field))
                        return "no such field: " + arg;
                    field.Text = kv[1];
                    break;
                }
                case "auto": if (w.queueFields.TryGetValue(id, out var qf)) w.AutoFields(id, qf); else return "no order in the queue " + id; break;
                case "setflows": if (w.queueFields.TryGetValue(id, out var sf)) w.SetFlows(id, sf); else return "no order in the queue " + id; break;
                case "up": w.Move(id, true); break;
                case "down": w.Move(id, false); break;
                case "refuelauto":
                case "refuel":
                    if (!w.pourFields.TryGetValue(id, out var pf) || !w.flowFields.TryGetValue(id, out var ff)) return "no ship in the roster " + id;
                    if (what == "refuel") w.Refuel(id, pf, ff);
                    else w.RefuelAutoFields(id, pf, ff);
                    break;
                case "stop": w.StopAll(id); break;
                case "cancel": w.AskCancel(id); break;
                case "scrap": w.AskScrap(id); break;
                case "launch": w.AskLaunch(id); break;
                case "place":
                    w.Picked(w.chosen, System.IO.Path.IsPathRooted(arg) ? arg : System.IO.Path.Combine(KSPUtil.ApplicationRootPath, arg));
                    break;
                case "show": break;
                default: return "unknown: " + what;
            }
            w.Refresh();
            var sb = new System.Text.StringBuilder($"node {w.chosen}; main «{w.main.text}», note «{w.mainNote.text}»");
            foreach (var group in new[] { ("queue", w.queueFields), ("pour", w.pourFields), ("flow", w.flowFields) })
                if (group.Item2.TryGetValue(id ?? "", out var fs))
                    foreach (var kv in fs)
                        sb.Append($"\n{group.Item1}:{kv.Key} = «{kv.Value.Text}»" +
                                  (group.Item1 != "pour" && w.terms.TryGetValue(id + "|" + kv.Key, out var t) ? $", term «{t.text}»" : ""));
            return sb.ToString();
        }

        /// <summary>РС17: the node's guests (and whoever is in the list) — a pick puts a kerbal in the list or takes him out.</summary>
        void PickCrew(string id, HsButton button)
        {
            var o = YardScenario.Instance?.Find(id);
            if (o == null)
            {
                Say(Localizer.Format("#LOC_Homestead_Yard_NoOrder"));
                return;
            }
            var offered = YardOrders.CrewOffered(o);
            var all = offered.Union(o.Crew).ToList();
            if (all.Count == 0)
            {
                Say(L("NoGuests", o.Body + ":" + o.Biome));
                return;
            }
            var items = all.Select(k => new HsDropdown.Item
            {
                Text = k,
                Note = o.Crew.Contains(k) ? L("InList") : offered.Contains(k) ? L("Guest") : L("NotGuest"),
                Current = o.Crew.Contains(k),
            }).ToList();
            HsDropdown.Open((RectTransform)button.transform, items, i =>
            {
                var now = YardScenario.Instance?.Find(id);
                if (now == null) return;
                var list = now.Crew.ToList();
                if (list.Contains(all[i])) list.Remove(all[i]);
                else list.Add(all[i]);
                Say(YardOrders.SetCrew(id, list));
                Refresh();
            });
        }
    }
}
