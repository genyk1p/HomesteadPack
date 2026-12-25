using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction;
using Homestead.Departments.Core;
using Homestead.Finance;
using Homestead.UI;
using Homestead.UI.Core;
using Homestead.Yard;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.Departments
{
    /// <summary>
    /// The window «Постройка модуля на месте» (todo/departments-tz.md, D-8; rules_departments.txt ОТ22, ОТ23, ОТ25, ОТ30; skill
    /// homestead-ui), opened by «Построить модуль» of the Warehouse tab at any node but Kerbin's surface. The node and its body's
    /// departments; the node's builds in its queue — the line, the state, each material gathered, its reserve (a field) and term,
    /// «Авто», «Задать потоки», «Отменить» (as the yard's window); the pairs part + recipe open in the tree — the departments each
    /// needs and whether the body has them, the mass, the price (the work × the experience), «Построить» (grey while the body
    /// lacks a department, the tooltip says which). «Построить» asks first: the materials by kind with the node's free stream, the
    /// «Авто» reserve and its term, the price and the experience, the account after and the payday's forecast (as the VAB's,
    /// FinanceScenario.PaydayPreview); a refusal — the question says it and offers no «Построить». Every check is
    /// ModuleBuilds.Check — the one Place itself makes. In the Space Center, the tracking station and flight.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class ModuleBuildWindow : MonoBehaviour
    {
        const float NameWidth = 150, NumberWidth = 70, FieldWidth = 70, UnitWidth = 24, TermWidth = 70, ButtonWidth = 96;
        const float ModuleWidth = 250, MassWidth = 60, PriceWidth = 80;
        /// <summary>The list of pairs read again every so many refreshes (a tech node researched, a field trial passed).</summary>
        const int PairsEvery = 10;

        static ModuleBuildWindow instance;

        HsWindow window;
        TextMeshProUGUI nodeLine, deptLine, buildsNone, listNone;
        HsRow listHead;
        RectTransform builds, list;
        string body, biome;
        PopupDialog dialog;
        float refreshedAt = -100;
        int refreshes;
        /// <summary>The builds' work ids and the pairs shown: the rows are made again only when it changes.</summary>
        string signature;
        List<(string part, string key, string title)> pairs = new List<(string, string, string)>();
        readonly List<Action> refreshers = new List<Action>();
        readonly Dictionary<int, Dictionary<string, HsField>> flowFields = new Dictionary<int, Dictionary<string, HsField>>();
        /// <summary>What the window last wrote into each flow field (the reserve it shows).</summary>
        readonly Dictionary<HsField, string> shown = new Dictionary<HsField, string>();
        readonly Dictionary<string, TextMeshProUGUI> terms = new Dictionary<string, TextMeshProUGUI>(StringComparer.Ordinal);
        /// <summary>Whether each pair's «Построить» is on now, by «part|RecipeKey» (for McpState).</summary>
        readonly Dictionary<string, bool> buildOn = new Dictionary<string, bool>(StringComparer.Ordinal);
        /// <summary>Errors said in KSP.log at this node — each kind once (a new one too); cleared when the node changes.</summary>
        readonly HashSet<string> said = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The last error of a refresh, for McpState; null — the last refresh went through.</summary>
        string lastError;
        /// <summary>A block or row of the last rebuild did not build: the window says so until a rebuild goes through.</summary>
        bool rebuildFailed;
        /// <summary>Pairs of the list the game has not (no part, no such recipe): said in KSP.log once a game.</summary>
        static readonly HashSet<string> unresolvedSaid = new HashSet<string>(StringComparer.Ordinal);

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_DeptW_" + key, args);
        static string Y(string key, params object[] args) => Localizer.Format("#LOC_Homestead_YardW_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string Money(double v) => NumberFormat.Whole(v, Ru) ?? "0";
        static string T(double v) => NumberFormat.Number(Math.Max(0, v), v < 10 ? 2 : 1, Ru) ?? "0";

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
            CloseDialog();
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

        /// <summary>The window at the node body:biome. Null — open; else why not (for the player).</summary>
        internal static string Show(string body, string biome)
        {
            if (instance == null)
            {
                Debug.LogError($"[Homestead] module build window: {body}:{biome} — the window's object is not in this scene");
                return L("Failed");
            }
            try
            {
                return instance.OpenHere(body, biome);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] module build window: {body}:{biome} did not open: {e}");
                // half built: made anew at the next open
                instance.CloseDialog();
                instance.window?.Destroy();
                instance.window = null;
                instance.signature = null;
                return L("Failed");
            }
        }

        string OpenHere(string b, string bi)
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.TryGetDepot(b, bi, out var depot) || depot == null) return L("NoDepot", ModuleBuilds.BodyTitle(b));
            // ОТ22: on Kerbin's surface the construction department puts modules up
            if (Colonies.Places.IsHomeSurfaceDepot(b, bi))
                return HomeSites.SitesWindow.Here ? HomeSites.SitesWindow.Show(b + ":" + bi) : Localizer.Format("#LOC_Homestead_Dept_HomeSurface");
            if (HsCanvas.Get() == null)
            {
                Debug.LogError($"[Homestead] module build window: {b}:{bi} — the UI canvas is not up");
                return L("Failed");
            }
            if (window == null) Build();
            if (b != body || bi != biome)
            {
                // 5: a question of the other node must not place at this one
                CloseDialog();
                signature = null;
                said.Clear();
            }
            body = b;
            biome = bi;
            refreshes = 0;
            window.Visible = true;
            if (!Refresh())
            {
                window.Visible = false;
                return L("Failed");
            }
            window.FitHeight();
            return null;
        }

        void Build()
        {
            window = new HsWindow("modulebuild", L("Title"), null, HsStyle.FinanceWidth, false);
            window.Closed = CloseDialog;
            var root = window.Body;
            nodeLine = HsUi.Text(root, "", HsStyle.SizeHeader, HsStyle.Birch, true);
            deptLine = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.GroupGap);
            HsUi.Text(root, L("Builds"), HsStyle.SizeHeader, HsStyle.Birch, true);
            buildsNone = HsUi.Text(root, L("BuildsNone"), HsStyle.SizeLabel, HsStyle.Lichen);
            builds = (RectTransform)HsUi.Vertical(root, "builds", HsStyle.GroupGap).transform;
            HsUi.Gap(root, HsStyle.SectionGap);
            HsUi.Text(root, L("List"), HsStyle.SizeHeader, HsStyle.Birch, true);
            HsUi.Text(root, L("ListNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.Step);
            listNone = HsUi.Text(root, L("ListNone"), HsStyle.SizeLabel, HsStyle.Lichen);
            listHead = new HsRow(root, false).FlushRight();
            listHead.Label(L("ColModule"), ModuleWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            listHead.Number(MassWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColMass");
            listHead.Number(PriceWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColPrice");
            list = (RectTransform)HsUi.Vertical(root, "pairs", 0).transform;
        }

        static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) Destroy(t.GetChild(i).gameObject);
        }

        static void Say(string s)
        {
            if (!string.IsNullOrEmpty(s)) ScreenMessages.PostScreenMessage(s, 8f, ScreenMessageStyle.UPPER_CENTER);
        }

        string NodeTitle() => body + ":" + biome;

        // ------------------------------------------------------------------ what is shown

        /// <summary>The pairs part + recipe of the list, open in this game (ModuleBuilds.Resolve: researched, the recipe open), by title.</summary>
        static List<(string part, string key, string title)> OpenPairs()
        {
            var table = DepartmentList.Table;
            var open = new List<(string part, string key, string title)>();
            if (table == null) return new List<(string, string, string)>();
            foreach (var b in table.Builds)
            {
                var p = ModuleBuilds.Resolve(b.Part, b.RecipeKey, out string why);
                if (p == null && unresolvedSaid.Add(b.Part + "|" + b.RecipeKey))
                    Debug.LogWarning($"[Homestead] module build window: {b.Part} {b.RecipeKey} of the list not shown — {why}");
                if (p != null && p.Closed == null) open.Add((b.Part, b.RecipeKey, p.Title));
            }
            return open.OrderBy(x => x.title, StringComparer.CurrentCulture).ToList();
        }

        /// <summary>The body's departments: which it has and which it lacks; Kerbin — none needed.</summary>
        string DeptText()
        {
            if (!DepartmentParameters.On) return Localizer.Format("#LOC_Homestead_Dept_Off");
            if (DepartmentPresence.IsHome(body)) return L("Home");
            var present = DepartmentPresence.On(body, Routes.Fleets.Registry);
            var lack = DeptSet.H | DeptSet.N | DeptSet.P;
            lack &= ~present;
            string have = present == DeptSet.None ? L("HaveNone") : ModuleBuilds.Names(present);
            string s = L("Have", ModuleBuilds.BodyTitle(body), have);
            return lack == DeptSet.None ? s : s + " " + L("Lack", ModuleBuilds.Names(lack));
        }

        List<JobRecord> NodeBuilds() =>
            ConstructionScenario.JobsOf(body, biome).Where(j => j.IsModule && j.Build != null).ToList();

        /// <summary>A failure said in KSP.log once per kind at this node (the window refreshes twice a second).</summary>
        void LogOnce(string what, Exception e)
        {
            lastError = $"{what}: {e.GetType().Name}: {e.Message}";
            if (said.Add(what + "|" + e.GetType().Name + "|" + e.Message))
                Debug.LogError($"[Homestead] module build window: {body}:{biome}: {what}: {e}");
        }

        /// <summary>The texts anew. Any failure — KSP.log says it once, the window's line says so; false only when the window's own
        /// lines or the rebuild of its rows failed (a row that fails leaves the window open: its other rows and buttons work).</summary>
        bool Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null || !window.Visible) return true;
            bool top = true, rows = true;
            try
            {
                HsUi.Set(nodeLine, L("Node", NodeTitle()));
                HsUi.Set(deptLine, DeptText(), DepartmentParameters.On ? HsStyle.Lichen : HsStyle.Ember);
                if (refreshes++ % PairsEvery == 0) pairs = OpenPairs();
                var jobs = NodeBuilds();
                string sig = string.Join(",", jobs.Select(j => j.Id.ToString()).ToArray()) + "|" +
                             string.Join(",", pairs.Select(p => p.part + "/" + p.key).ToArray());
                if (sig != signature)
                {
                    signature = sig;   // first: a rebuild that fails is not tried again twice a second
                    rebuildFailed = true;   // until it goes through
                    Rebuild(jobs);
                }
            }
            catch (Exception e)
            {
                LogOnce("refresh", e);
                top = false;
            }
            foreach (var r in refreshers)
            {
                try
                {
                    r();
                }
                catch (Exception e)
                {
                    LogOnce("a row", e);
                    rows = false;
                }
            }
            if (top && rows && !rebuildFailed) lastError = null;
            else HsUi.Set(deptLine, L("RefreshFailed"), HsStyle.Ember);
            return top;
        }

        /// <summary>The rows anew; <see cref="rebuildFailed"/> stays set when a block or a row did not build.</summary>
        void Rebuild(List<JobRecord> jobs)
        {
            bool failed = false;
            refreshers.Clear();
            flowFields.Clear();
            shown.Clear();
            terms.Clear();
            buildOn.Clear();
            Clear(builds);
            Clear(list);
            HsUi.Show(buildsNone, jobs.Count == 0);
            foreach (var j in jobs)
            {
                try
                {
                    BuildBlock(j.Id);
                }
                catch (Exception e)
                {
                    LogOnce("the build " + j.Id, e);
                    failed = true;
                }
            }
            // 6: no list read is not «nothing open»
            bool noList = DepartmentList.Table == null;
            HsUi.Set(listNone, noList ? Localizer.Format("#LOC_Homestead_Dept_NoList") : L("ListNone"), noList ? HsStyle.Ember : HsStyle.Lichen);
            HsUi.Show(listNone, pairs.Count == 0);
            HsUi.Show(listHead.Group, pairs.Count > 0);
            int row = 0;
            foreach (var (part, key, title) in pairs)
            {
                try
                {
                    PairRow(part, key, title, row++ % 2 == 1);
                }
                catch (Exception e)
                {
                    LogOnce("the row " + part + " " + key, e);
                    failed = true;
                }
            }
            window.FitHeight();
            rebuildFailed = failed;
        }

        // ------------------------------------------------------------------ the node's builds (ОТ25, ОТ30)

        static JobRecord Job(int id)
        {
            var j = ConstructionScenario.Job(id);
            return j != null && j.IsModule && j.Build != null ? j : null;
        }

        void BuildBlock(int id)
        {
            var j0 = Job(id);
            if (j0 == null) return;
            var box = HsUi.Vertical(builds, "build", HsStyle.Step / 2);
            HsUi.Text(box.transform, j0.Build.Name, HsStyle.SizeTable, HsStyle.Birch, true);
            var line = HsUi.Text(box.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            var state = HsUi.Text(box.transform, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(box.transform, HsStyle.Step);

            var head = new HsRow(box.transform, false).FlushRight();
            head.Label(Y("ColMaterial"), NameWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Y("ColGot");
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Y("ColNeed");
            head.Label(Y("ColFlow"), FieldWidth + HsStyle.ColGap + UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(TermWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Y("ColTerm");
            var fields = new Dictionary<string, HsField>(StringComparer.Ordinal);
            int row = 0;
            foreach (var s0 in j0.Build.Stocks.Values.ToList())
            {
                string name = s0.Name;
                double stepKg = YardWindow.StepKg(name);
                var r = new HsRow(box.transform, row++ % 2 == 1, HsStyle.FieldHeight + HsStyle.Step / 2).FlushRight();
                r.Label(YardOrders.ResTitle(name), NameWidth);
                var got = r.Number(NumberWidth);
                var need = r.Number(NumberWidth);
                var field = HsField.Create(r.T, FieldWidth);
                r.Label(YardWindow.Unit(YardWindow.Grams(stepKg)), UnitWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                var term = r.Number(TermWidth);
                fields[name] = field;
                terms[id + "|" + name] = term;
                int writtenFlow = s0.Flow;
                field.Text = s0.In ? "" : YardWindow.KgText(s0.Flow, stepKg);
                shown[field] = field.Text;
                refreshers.Add(() =>
                {
                    var j = Job(id);
                    if (j == null || !j.Build.Stocks.TryGetValue(name, out var st)) return;
                    HsUi.Set(got, YardOrders.Amount(j.Build, st, st.Got));
                    HsUi.Set(need, YardOrders.Amount(j.Build, st, st.Need));
                    // the field follows the reserve unless the player typed another number
                    if (!field.Focused && (!Typed(field) || st.Flow != writtenFlow))
                    {
                        field.Text = st.In ? "" : YardWindow.KgText(st.Flow, stepKg);
                        shown[field] = field.Text;
                        writtenFlow = st.Flow;
                    }
                    if (st.In)
                    {
                        HsUi.Set(term, Y("In"), HsStyle.Lichen);
                        return;
                    }
                    // the term at the flow in the field (ОТ25: «подсказка со сроком»)
                    int steps = !Typed(field) ? st.Flow : YardWindow.Steps(YardWindow.Kg(field), stepKg);
                    double days = steps > 0 && st.PerStep > 0 ? st.Left / (steps * st.PerStep) : double.PositiveInfinity;
                    HsUi.Set(term, double.IsInfinity(days) ? Y("NoFlow") : Jobs.Days(days), double.IsInfinity(days) ? HsStyle.Ember : HsStyle.Birch);
                });
            }
            flowFields[id] = fields;
            HsUi.Gap(box.transform, HsStyle.Step);
            var buttons = new HsRow(box.transform, false, HsStyle.FieldHeight + HsStyle.Step / 2);
            HsButton.Create(buttons.T, Y("Auto"), () => AutoFields(id), false, ButtonWidth).SetTip(Y("AutoTip"));
            HsButton.Create(buttons.T, Y("SetFlows"), () => SetFlows(id), true, ButtonWidth + 30);
            HsButton.Create(buttons.T, Y("Cancel"), () => AskCancel(id), false, ButtonWidth);

            refreshers.Add(() =>
            {
                var j = Job(id);
                if (j == null) return;
                var all = ConstructionScenario.JobsOf(j.Body, j.Biome);
                HsUi.Set(line, L("BuildLine", Jobs.Tonnes(j.Done), Jobs.Tonnes(j.Work), Money(j.Build.Paid), all.IndexOf(j) + 1, all.Count));
                HsUi.Set(state, j.State ?? "", j.Goes ? HsStyle.Lichen : HsStyle.Ember);
            });
        }

        bool Typed(HsField f) => !shown.TryGetValue(f, out string s) || f.Text != s;

        /// <summary>ОТ25 «Авто»: fills the fields of the build's materials (YardOrders.Auto, as the yard's window), nothing is set.</summary>
        void AutoFields(int id)
        {
            var j = Job(id);
            if (j == null || !flowFields.TryGetValue(id, out var fields))
            {
                Say(Localizer.Format("#LOC_Homestead_Job_Gone"));
                return;
            }
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.TryGetDepot(j.Body, j.Biome, out var depot) || depot == null)
            {
                Say(Messenger.MISSING_DEPOT_MESSAGE);
                return;
            }
            var a = YardOrders.Auto(j.Build, depot, j.Left, out string why);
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
                if (fields.TryGetValue(kv.Key, out var f) && j.Build.Stocks.TryGetValue(kv.Key, out var s) && !s.In)
                    f.Text = YardWindow.KgText(kv.Value, YardWindow.StepKg(kv.Key));
            if (j.Build.Stocks.Values.All(s => s.In))
            {
                Say(Y("AutoAllIn"));
                return;
            }
            string said = Y("AutoDone", a.Bottleneck == null ? Y("Brigades") : YardOrders.ResTitle(a.Bottleneck), Jobs.Days(a.Days));
            if (double.IsInfinity(a.BrigadeDays)) said += "\n" + L("AutoNoPoints");
            Say(said);
        }

        /// <summary>The flows typed set for each material whose field the player changed (ModuleBuilds.SetFlow; above what is free —
        /// cut, the message names what stood).</summary>
        void SetFlows(int id)
        {
            var j = Job(id);
            if (j == null || !flowFields.TryGetValue(id, out var fields))
            {
                Say(Localizer.Format("#LOC_Homestead_Job_Gone"));
                return;
            }
            var said = new List<string>();
            var bad = new List<string>();
            int set = 0;
            foreach (var kv in fields)
            {
                var field = kv.Value;
                if (!j.Build.Stocks.TryGetValue(kv.Key, out var s) || s.In || !Typed(field)) continue;
                long typed = YardWindow.Kg(field);
                field.SetInvalid(typed < 0);
                if (typed < 0)
                {
                    bad.Add(YardOrders.ResTitle(kv.Key));
                    continue;
                }
                double stepKg = YardWindow.StepKg(kv.Key);
                int steps = YardWindow.Steps(typed, stepKg);
                string why = steps == s.Flow ? null : ModuleBuilds.SetFlow(id, kv.Key, steps);
                if (why != null)
                {
                    said.Add(why);
                    continue;
                }
                set++;
                if (s.Flow < steps)
                    said.Add(Y("FlowCut", YardOrders.ResTitle(kv.Key), YardWindow.KgText(s.Flow, stepKg) + " " + YardWindow.Unit(YardWindow.Grams(stepKg))));
                field.Text = YardWindow.KgText(s.Flow, stepKg);
                shown[field] = field.Text;
            }
            if (bad.Count > 0) said.Add(Y("FieldBad", string.Join(", ", bad.ToArray())));
            if (set > 0) said.Insert(0, L("FlowsSet", j.Build.Name));
            Say(said.Count > 0 ? string.Join("\n", said.ToArray()) : Y("FlowsNothing"));
            Refresh();
        }

        /// <summary>ОТ30: the question (what comes back, what is lost), then the queue's cancel.</summary>
        void AskCancel(int id)
        {
            var j = Job(id);
            if (j == null)
            {
                Say(Localizer.Format("#LOC_Homestead_Job_Gone"));
                return;
            }
            Ask(Y("CancelTitle"), ModuleBuilds.CancelText(j), Y("Cancel"), () =>
            {
                Say(Jobs.Cancel(id));
                signature = null;
                Refresh();
            });
        }

        // ------------------------------------------------------------------ the pairs (ОТ23)

        void PairRow(string part, string key, string pairTitle, bool stripe)
        {
            var box = HsUi.Vertical(list, "pair", 0);
            var r = new HsRow(box.transform, stripe, HsStyle.FieldHeight + HsStyle.Step / 2).FlushRight();
            var title = r.Label("", ModuleWidth);
            var mass = r.Number(MassWidth);
            var price = r.Number(PriceWidth);
            var button = HsButton.Create(r.T, L("Build"), () => AskBuild(part, key), false, ButtonWidth);
            var needs = HsUi.Text(box.transform, "", HsStyle.SizeNote, HsStyle.Lichen);
            needs.margin = new Vector4(HsStyle.Step * 3, 0, 0, HsStyle.Step);
            refreshers.Add(() =>
            {
                ModuleBuilds.Plan plan;
                try
                {
                    plan = ModuleBuilds.Check(body, biome, part, key, null);
                }
                catch (Exception)
                {
                    HsUi.Set(needs, L("RowFailed"), HsStyle.Ember);
                    button.SetEnabled(false, L("RowFailed"));
                    buildOn[part + "|" + key] = false;
                    throw;
                }
                HsUi.Set(title, plan.Pair?.Title ?? pairTitle);
                HsUi.Set(mass, plan.Build != null ? NumberFormat.Number(plan.Build.MassT, 1, Ru) : "");
                HsUi.Set(price, double.IsNaN(plan.Price) ? "" : Money(plan.Price));
                bool home = DepartmentPresence.IsHome(body);
                if (plan.Build == null || double.IsNaN(plan.Price))
                    HsUi.Set(needs, plan.Refusal ?? "", HsStyle.Ember);
                else if (plan.Missing != DeptSet.None)
                    HsUi.Set(needs, L("Lacks", ModuleBuilds.Names(plan.Missing)), HsStyle.Ember);
                else if (home || plan.Build.Needed == DeptSet.None)
                    HsUi.Set(needs, L("NeedsNone"), HsStyle.Lichen);
                else
                    HsUi.Set(needs, L("Needs", ModuleBuilds.Names(plan.Build.Needed)), HsStyle.Lichen);
                // grey while the body lacks a department (the cheapest thing to see); the rest the question says
                bool blocked = plan.Build == null || double.IsNaN(plan.Price) || plan.Missing != DeptSet.None || !DepartmentParameters.On;
                button.SetEnabled(!blocked, plan.Refusal);
                buildOn[part + "|" + key] = !blocked;
            });
        }

        /// <summary>ОТ23: «Построить» — the question with the materials, the term, the price and the payday; a refusal says why.</summary>
        void AskBuild(string part, string key)
        {
            // the node asked about: the window may show another by the press
            string b0 = body, bi0 = biome, node0 = NodeTitle();
            try
            {
                var plan = ModuleBuilds.Check(b0, bi0, part, key, null);
                var lines = new List<string> { L("Ask", plan.Pair?.Title ?? part, node0) };
                var b = plan.Build;
                var o = plan.Order;
                if (b != null && o != null)
                {
                    lines.Add(L("AskNumbers", T(b.MassT), T(plan.Work)));
                    if (!double.IsNaN(plan.Price))
                        lines.Add(L("AskPrice", Money(plan.Price), Money(b.WorkF), NumberFormat.Number(plan.Multiplier, 2, Ru),
                            NumberFormat.Number(plan.Pieces, plan.Pieces == Math.Floor(plan.Pieces) ? 0 : 2, Ru)));
                    lines.Add("");
                    lines.Add(L("AskMaterials"));
                    YardOrders.SetSteps(o);
                    double longest = 0;
                    string slowest = null;
                    foreach (var s in o.Stocks.Values)
                    {
                        if (s.PerStep <= 0)
                        {
                            lines.Add("  " + L("AskMaterialNoStep", YardOrders.ResTitle(s.Name), YardOrders.Amount(o, s, s.Need)));
                            continue;
                        }
                        int free = plan.Free != null && plan.Free.TryGetValue(s.Name, out int f) ? f : 0;
                        if (free <= 0)
                        {
                            lines.Add("  " + L("AskMaterialNoFlow", YardOrders.ResTitle(s.Name), YardOrders.Amount(o, s, s.Need)));
                            continue;
                        }
                        int r = plan.Reserve != null && plan.Reserve.TryGetValue(s.Name, out int rr) ? rr : 0;
                        double days = r > 0 ? s.Need / (r * s.PerStep) : double.PositiveInfinity;
                        if (days > longest)
                        {
                            longest = days;
                            slowest = s.Name;
                        }
                        if (plan.Reserve == null)
                            lines.Add("  " + L("AskMaterialFree", YardOrders.ResTitle(s.Name), YardOrders.Amount(o, s, s.Need),
                                YardOrders.Amount(o, s, free * s.PerStep)));
                        else
                            lines.Add("  " + L("AskMaterial", YardOrders.ResTitle(s.Name), YardOrders.Amount(o, s, s.Need),
                                YardOrders.Amount(o, s, free * s.PerStep), r > 0 ? YardOrders.Amount(o, s, r * s.PerStep) : "-",
                                double.IsInfinity(days) ? Y("NoFlow") : Jobs.Days(days)));
                    }
                    if (plan.Reserve != null && slowest != null && !double.IsInfinity(longest))
                        lines.Add(L("AskTerm", Jobs.Days(longest), YardOrders.ResTitle(slowest)));
                }
                // ЗК22: what this module would bring by Kerbin's contracts, on top of what is mined already
                var contract = ContractLines(plan.Pair, b0, bi0);
                if (contract.Count > 0) lines.Add("");
                lines.AddRange(contract);
                lines.Add("");
                if (plan.Refusal == null)
                {
                    lines.Add(L("AskAuto"));
                    lines.AddRange(PaydayLines(plan.Price));
                }
                else
                    lines.Add(plan.Refusal);
                string text = string.Join("\n", lines.ToArray());
                string more = plan.Pair?.Info != null && b != null && Training.AcademyRules.IsPart(plan.Pair.Info) ? plan.Pair.Info.description : null;   // ТУ20: the advice before the purchase
                if (plan.Refusal != null)
                {
                    Ask(L("AskTitle"), text, null, null, more);
                    return;
                }
                Ask(L("AskTitle"), text, L("AskGo"), () =>
                {
                    string refused = ModuleBuilds.Place(b0, bi0, part, key, null, out var job);
                    Say(refused ?? L("Placed", job.Build.Name, node0, Money(job.Build.Paid)));
                    signature = null;
                    Refresh();
                }, more);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] module build window: «{part}» {key} at {b0}:{bi0}: the question failed: {e}");
                Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        /// <summary>What the module would bring by Kerbin's contracts at this base (its output there); empty — no good of theirs, or it does not work there.</summary>
        static List<string> ContractLines(ModuleBuilds.Pair pair, string body, string biome) => Exports.ExportFacts.PlanLines(() =>
        {
            var module = pair == null ? null : JoiningModule.VariantsOf(pair.Info.partPrefab).ElementAtOrDefault(pair.Index);
            return module == null ? null : Homestead_ConverterModule.RecipeOnBody(module, body, out _, out _, false, biome, Routes.Fleets.Registry)?.OutputIngredients;
        });

        /// <summary>The account after the price and the next payday's forecast (as the VAB's question, ShipDoors.Confirm).</summary>
        internal static List<string> PaydayLines(double price)
        {
            var lines = new List<string>();
            var s = FinanceScenario.Instance;
            if (s == null || Funding.Instance == null) return lines;
            double funds = Funding.Instance.Funds;
            lines.Add(L("AskFunds", FinTab.F(funds), FinTab.F(funds - price)));
            var p = s.PaydayPreview(funds - price);
            var cuts = new List<string>();
            for (int i = 0; i < 3; i++)
                if (p.Cuts[i] > 0) cuts.Add(Localizer.Format("#LOC_Homestead_Ships_AskCutDept", FinTab.DeptName((Finance.Core.Dept)i), FinTab.F(p.Cuts[i])));
            if (cuts.Count > 0)
                lines.Add(Localizer.Format("#LOC_Homestead_Ships_AskCut", FinTab.Date(s.NextPayday), string.Join(", ", cuts.ToArray()), FinTab.F(p.Severance)));
            if (p.CloseFacilities)
                lines.Add(Localizer.Format("#LOC_Homestead_Ships_AskClosure"));
            return lines;
        }

        // ------------------------------------------------------------------ the question

        /// <summary>A question with <paramref name="yes"/> doing <paramref name="act"/>; null <paramref name="yes"/> — «Закрыть» only. <paramref name="more"/> — the academy's
        /// «Когда ставить и кто учит»: a button that opens that text over the question.</summary>
        void Ask(string title, string text, string yes, Action act, string more = null)
        {
            CloseDialog();
            var options = new List<DialogGUIBase>();
            if (more != null) options.Add(new DialogGUIButton(Localizer.Format("#LOC_Homestead_Course_When"), () => Advice(more), false));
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
                        Debug.LogError($"[Homestead] module build window: «{yes}» failed: {e}");
                        Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                    }
                }));
            options.Add(new DialogGUIButton(L(yes != null ? "No" : "Close"), () => dialog = null));
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadModuleBuildAsk", text, title, HighLogic.UISkin, 480, options.ToArray()), false, HighLogic.UISkin);
        }

        /// <summary>The academy's advice over the question; the question stays under it.</summary>
        void Advice(string text)
        {
            advice?.Dismiss();
            advice = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadAcademyAdvice", UI.Core.TextLayout.Indented(text), Localizer.Format("#LOC_Homestead_Academy_Part_Title"), HighLogic.UISkin, 560,
                    new DialogGUIButton(L("Close"), () => advice = null)), false, HighLogic.UISkin);
        }

        PopupDialog advice;

        void CloseDialog()
        {
            try
            {
                dialog?.Dismiss();
                advice?.Dismiss();
                advice = null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] module build window: the question not closed: {e.Message}");
            }
            dialog = null;
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP): opens the window at body:biome; its state.</summary>
        public static string McpShow(string body, string biome) => Show(body, biome) ?? McpState(false);

        /// <summary>
        /// Test (MCP): a button pressed as a click does (the bridge cannot click a canvas). <paramref name="what"/>: «build» —
        /// «Построить» of the pair <paramref name="arg"/> «part|RecipeKey» (the question opens: dialog_choose answers it); «field» —
        /// <paramref name="arg"/> «jobId|Resource=text» typed into a flow field; «auto», «setflows», «cancel» — the buttons of the
        /// build <paramref name="arg"/> (its work id; «cancel» asks first). Then the window's state.
        /// </summary>
        public static string McpPress(string what, string arg)
        {
            var w = instance;
            if (w?.window == null || !w.window.Visible) return "the window is not open (McpShow(body, biome))";
            w.Refresh();
            switch (what)
            {
                case "build":
                {
                    var bits = (arg ?? "").Split('|');
                    if (bits.Length != 2) return "arg: part|RecipeKey";
                    w.AskBuild(bits[0], bits[1]);
                    break;
                }
                case "field":
                {
                    var bits = (arg ?? "").Split(new[] { '|' }, 2);
                    var kv = bits.Length == 2 ? bits[1].Split(new[] { '=' }, 2) : new string[0];
                    if (kv.Length != 2 || !int.TryParse(bits[0], out int id) || !w.flowFields.TryGetValue(id, out var fs)
                        || !fs.TryGetValue(kv[0], out var field))
                        return "no such field: " + arg;
                    field.Text = kv[1];
                    break;
                }
                case "auto":
                case "setflows":
                case "cancel":
                {
                    if (!int.TryParse(arg, out int id)) return "arg: the work's id";
                    if (what == "auto") w.AutoFields(id);
                    else if (what == "setflows") w.SetFlows(id);
                    else w.AskCancel(id);
                    break;
                }
                default: return "unknown: " + what;
            }
            w.Refresh();
            return McpState(false);
        }

        /// <summary>Test (MCP): what the window shows — the node, the departments, each build's fields and terms, and (with
        /// <paramref name="withPairs"/>) each pair's row.</summary>
        public static string McpState(bool withPairs = true)
        {
            var w = instance;
            if (w?.window == null) return "no window";
            w.Refresh();
            var sb = new System.Text.StringBuilder($"visible={w.window.Visible} «{w.nodeLine.text}» | «{w.deptLine.text}»" +
                                                   (w.lastError != null ? $" | FAILED «{w.lastError}»" : ""));
            foreach (var j in w.NodeBuilds())
            {
                sb.Append($"\nbuild {j.Id} «{j.Build.Name}» state «{j.State}»");
                if (w.flowFields.TryGetValue(j.Id, out var fs))
                    foreach (var kv in fs)
                        sb.Append($"\n  {kv.Key} = «{kv.Value.Text}»" + (w.terms.TryGetValue(j.Id + "|" + kv.Key, out var t) ? $", term «{t.text}»" : ""));
            }
            sb.Append($"\npairs {w.pairs.Count}" + (withPairs ? ":" : ""));
            foreach (var (part, key, _) in withPairs ? w.pairs : new List<(string, string, string)>())
            {
                var plan = ModuleBuilds.Check(w.body, w.biome, part, key, null);
                bool on = w.buildOn.TryGetValue(part + "|" + key, out var b) && b;
                sb.Append($"\n  {part} {key} «{plan.Pair?.Title}» {plan.Build?.MassT:0.###} t, price {plan.Price:F0}, button {(on ? "on" : "grey")}" +
                          (plan.Refusal != null ? $" — {plan.Refusal.Split('\n')[0]}" : ""));
            }
            return sb.ToString();
        }
    }
}
