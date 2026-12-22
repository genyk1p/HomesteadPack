using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction;
using Homestead.Departments;
using Homestead.Finance;
using Homestead.Finance.Core;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.HomeSites
{
    /// <summary>
    /// The window «Стройка на Кербине» of the Space Center (Ф-19; ФН42, ФН46; skill homestead-ui): what the construction department puts up
    /// on Kerbin's surface without a ship. Above — its output and its jobs on Kerbin, each with its state and «Отменить». Tab «Новое депо» —
    /// the Space Center's own depot; a biome with the veins a depot would have there, its flattest sites (FlatSites, as the tab «Места» in
    /// flight) and a point of the player's own. Tab «Модули» — a depot and the modules open in the tree that may stand there: what each takes
    /// and gives a day, its mass and price; a module the depot's sums do not close for is said (it may be queued: it stands once they do).
    /// Every press asks first: the price, the term, the account and the payday. Opened by the tab «Отделы» of the finance window and by the
    /// warehouse tab of a depot on Kerbin.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public class SitesWindow : MonoBehaviour
    {
        const float Width = 620, ButtonWidth = 96, MassWidth = 56, PriceWidth = 84, LeftWidth = 100, PickWidth = 280, NoteIndent = 12;
        const float NumberColumn = 24, PointWidth = 210, FlatWidth = 70, SlopeWidth = 60, HeightWidth = 70, FieldWidth = 70, SideWidth = 60;
        /// <summary>The modules are checked again every so many refreshes (the depot's sums, a tech node, the money).</summary>
        const int ModulesEvery = 4;
        const int TabDepot = 0, TabModules = 1;

        static SitesWindow instance;

        HsWindow window;
        TextMeshProUGUI deptLine, jobsNone;
        RectTransform jobRows, depotTab, modulesTab;
        // «Новое депо»
        TextMeshProUGUI depotLine, veins, sitesNote;
        HsButton centerButton, biomePick, searchButton, pointButton, latSide, lonSide;
        HsRow siteHead;
        RectTransform siteRows;
        HsField latField, lonField;
        string biome;
        List<SiteCandidate> sites;
        bool south, west;
        // «Модули»
        HsButton depotPick;
        TextMeshProUGUI modulesNone;
        HsRow moduleHead;
        RectTransform moduleRows;
        string node;
        bool fitting;

        sealed class ModuleRow
        {
            public string Part, Key;
            public Sites.ModulePlan Plan;
            public TextMeshProUGUI Title, Mass, Price, Needs, Trouble;
            public HsButton Button;
        }

        readonly List<ModuleRow> modules = new List<ModuleRow>();
        readonly List<Action> jobRefreshers = new List<Action>();
        string jobsShown, modulesShown;
        float refreshedAt;
        int refreshes;
        string failed;
        PopupDialog dialog;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_KSite_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string N(double v, int decimals) => NumberFormat.Number(v, decimals, Ru) ?? "0";

        void Start() => instance = this;

        void OnDestroy()
        {
            Closed();
            window?.Destroy();
            window = null;
            if (instance == this) instance = null;
        }

        void Update()
        {
            // the scene being left has no scenarios any more
            if (window == null || !window.Visible || HighLogic.LoadedScene != GameScenes.SPACECENTER
                || Time.realtimeSinceStartup - refreshedAt < HsStyle.RefreshSeconds) return;
            Refresh();
        }

        // ------------------------------------------------------------------ opening

        /// <summary>The window is of the Space Center only.</summary>
        public static bool Here => instance != null;

        public static void Open() => Say(Show(null));

        /// <summary>The window, on the modules of the depot «body:biome», or — null — on the tab it was left. Null — open; else why not.</summary>
        public static string Show(string depot)
        {
            if (instance == null) return L("OnlyCenter");
            if (HsCanvas.Get() == null)
            {
                Debug.LogError("[Homestead] Kerbin sites window: the UI canvas is not up");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            try
            {
                var w = instance;
                bool built = w.window != null;
                if (!built) w.Build();
                if (depot != null) w.PickDepot(depot);
                w.window.Visible = true;
                w.window.SelectTab(depot != null ? TabModules : built ? w.window.CurrentTab : w.window.SavedTab);
                w.refreshes = 0;
                w.Refresh();
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] Kerbin sites window: did not open: {e}");
                instance.Closed();
                instance.window?.Destroy();   // half built: made anew at the next open
                instance.window = null;
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
        }

        static void Say(string text)
        {
            if (!string.IsNullOrEmpty(text)) Messenger.DisplayMessage(text);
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

        static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) Destroy(t.GetChild(i).gameObject);
        }

        void Build()
        {
            jobsShown = modulesShown = null;
            modules.Clear();
            jobRefreshers.Clear();
            window = new HsWindow("kerbinsites", L("Title"), GameDatabase.Instance.GetTexture("Homestead/Icons/House", false), Width);
            window.Closed = Closed;
            window.AddTab(L("TabDepot"));
            window.AddTab(L("TabModules"));
            var root = window.Body;
            deptLine = HsUi.Text(root, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(root, HsStyle.Step * 2);
            HsUi.Text(root, L("Jobs"), HsStyle.SizeHeader, HsStyle.Birch, true);
            jobsNone = HsUi.Text(root, L("JobsNone"), HsStyle.SizeLabel, HsStyle.Lichen);
            jobRows = (RectTransform)HsUi.Vertical(root, "jobs", 0).transform;
            HsUi.Gap(root, HsStyle.GroupGap);
            depotTab = (RectTransform)HsUi.Vertical(root, "depot", 0).transform;
            BuildDepot(depotTab);
            modulesTab = (RectTransform)HsUi.Vertical(root, "modules", 0).transform;
            BuildModules(modulesTab);
            window.TabChanged = tab =>
            {
                HsDropdown.Close();
                HsUi.Show(depotTab, tab == TabDepot);
                HsUi.Show(modulesTab, tab == TabModules);
                if (!window.Visible) return;
                refreshes = 0;
                Refresh();
            };
        }

        void BuildDepot(Transform t)
        {
            HsUi.Text(t, L("DepotHead"), HsStyle.SizeHeader, HsStyle.Birch, true);
            depotLine = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(t, HsStyle.Step * 2);
            var center = new HsRow(t, false, HsStyle.ButtonHeight + HsStyle.Step).FlushRight();
            center.Label(L("Center"));
            centerButton = HsButton.Create(center.T, L("Found"), () => AskDepot(0, 0, true), false, ButtonWidth);
            var pick = new HsRow(t, false, HsStyle.ButtonHeight + HsStyle.Step).FlushRight();
            pick.Label(L("Biome"));
            biomePick = HsButton.Create(pick.T, L("PickBiome"), PickBiome, false, PickWidth);
            searchButton = HsButton.Create(pick.T, L("Search"), Search, true, 150);
            veins = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(t, HsStyle.Step * 2);
            siteHead = new HsRow(t, false).FlushRight();
            siteHead.Number(NumberColumn, HsStyle.SizeLabel, HsStyle.Lichen);
            siteHead.Label(L("ColPoint"), PointWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            siteHead.Number(FlatWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColFlat");
            siteHead.Number(SlopeWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColSlope");
            siteHead.Number(HeightWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColHeight");
            HsUi.Layout(HsUi.Node(siteHead.T, "space"), -1, -1, 1);
            siteRows = (RectTransform)HsUi.Vertical(t, "sites", 0).transform;
            sitesNote = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(t, HsStyle.GroupGap);
            HsUi.Text(t, L("OwnPoint"), HsStyle.SizeTable, HsStyle.Birch, true);
            HsUi.Text(t, L("OwnPointNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            var own = new HsRow(t, false, HsStyle.FieldHeight + HsStyle.Step * 2).FlushRight();
            own.Label(L("Latitude"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            latField = HsField.Create(own.T, FieldWidth).AsDecimal();
            latSide = HsButton.Create(own.T, "", () => Side(ref south), false, SideWidth);
            own.Label(L("Longitude"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            lonField = HsField.Create(own.T, FieldWidth).AsDecimal();
            lonSide = HsButton.Create(own.T, "", () => Side(ref west), false, SideWidth);
            pointButton = HsButton.Create(own.T, L("Found"), FoundAtPoint, false, ButtonWidth);
            Sides();
        }

        void Side(ref bool side)
        {
            side = !side;
            Sides();
        }

        void Sides()
        {
            latSide.SetText(L(south ? "South" : "North"));
            lonSide.SetText(L(west ? "West" : "East"));
        }

        void BuildModules(Transform t)
        {
            var pick = new HsRow(t, false, HsStyle.ButtonHeight + HsStyle.Step).FlushRight();
            pick.Label(L("Depot"), -1, HsStyle.SizeHeader, HsStyle.Birch, true);
            depotPick = HsButton.Create(pick.T, L("NoDepots"), PickDepot, false, PickWidth);
            HsUi.Text(t, L("ModulesNote"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsToggle.Create(t, L("OnlyFitting"), () => fitting, on =>
            {
                fitting = on;
                refreshes = 0;
                Refresh();
            });
            HsUi.Gap(t, HsStyle.Step * 2);
            moduleHead = new HsRow(t, false).FlushRight();
            moduleHead.Label(L("ColModule"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            moduleHead.Number(MassWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColMass");
            moduleHead.Number(PriceWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = L("ColPrice");
            HsUi.Layout(HsUi.Node(moduleHead.T, "space"), ButtonWidth);
            moduleRows = (RectTransform)HsUi.Vertical(t, "rows", 0).transform;
            modulesNone = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
        }

        // ------------------------------------------------------------------ refresh

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (window == null) return;
            try
            {
                string no = Sites.NotReady();
                if (no != null) HsUi.Set(deptLine, no, HsStyle.Ember);
                else DeptLine();
                JobRows();
                if (window.CurrentTab == TabDepot) RefreshDepot();
                else if (refreshes++ % ModulesEvery == 0) RefreshModules();
                else
                {
                    // the list of modules was not looked at now: its failure still stands
                    if (failed != null) HsUi.Set(deptLine, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), HsStyle.Ember);
                    return;
                }
                failed = null;
            }
            catch (Exception e)
            {
                if (failed != e.Message)
                {
                    failed = e.Message;
                    Debug.LogError($"[Homestead] Kerbin sites window: not refreshed: {e}");
                }
                HsUi.Set(deptLine, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"), HsStyle.Ember);
            }
        }

        void DeptLine()
        {
            var fin = FinanceScenario.Instance;
            double left = fin.Buildings.Jobs.Where(j => !j.Done).Sum(j => j.Left), perDay = fin.ConstructionPerDay();
            string term = Term(0);
            // no output and no growth: the department has no sum
            if (Term(1) == null) HsUi.Set(deptLine, L("DeptStopped", Sites.T(left)), HsStyle.Ember);
            else HsUi.Set(deptLine, left > 0 && term != null ? L("Dept", N(perDay, 1), Sites.T(left), term) : L("DeptFree", N(perDay, 1)), HsStyle.Lichen);
        }

        /// <summary>«12 сут» until the department has done its queue and <paramref name="more"/> t, and a slab has set; null — never, at
        /// its sum of now.</summary>
        static string Term(double more, double setDays = 0)
        {
            double days = Sites.Days(more) + setDays;
            return double.IsInfinity(days) || double.IsNaN(days) ? null : Jobs.Days(days);
        }

        /// <summary>The work of a job and its term in a question; without a term — that the department does not work now.</summary>
        static string AskWork(double work, double setDays = 0)
        {
            string term = Term(work, setDays);
            return term != null ? L("AskWork", Sites.T(work), term) : L("AskWorkStopped", Sites.T(work));
        }

        void JobRows()
        {
            var jobs = Sites.All.ToList();
            string sig = string.Join("|", jobs.Select(j => j.FacilityId).ToArray());
            if (sig != jobsShown)
            {
                jobsShown = null;   // set only after a rebuild that went through
                Clear(jobRows);
                jobRefreshers.Clear();
                int n = 0;
                foreach (var j in jobs) JobRow(j.FacilityId, n++ % 2 == 1);
                HsUi.Show(jobRows, jobs.Count > 0);
                HsUi.Show(jobsNone, jobs.Count == 0);
                jobsShown = sig;
                refreshes = 0;   // what is queued changes what the modules may be
                window.FitHeight();
            }
            foreach (var r in jobRefreshers) r();
        }

        void JobRow(string id, bool stripe)
        {
            var row = new HsRow(jobRows, stripe, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            var title = row.Label("");
            var left = row.Number(LeftWidth);
            HsButton.Create(row.T, L("Cancel"), () => AskCancel(id), false, ButtonWidth);
            var state = Note(jobRows);
            jobRefreshers.Add(() =>
            {
                var j = Sites.Job(id);
                if (j == null) return;
                HsUi.Set(title, Sites.Title(j));
                HsUi.Set(left, L("LeftOf", Sites.T(j.Left), Sites.T(j.Total)));
                string s = Sites.State(j);
                HsUi.Set(state, s, j.Why != null ? HsStyle.Ember : HsStyle.Lichen);
                HsUi.Show(state, s.Length > 0);
            });
        }

        /// <summary>A quiet line under a row, a step in.</summary>
        static TextMeshProUGUI Note(Transform t)
        {
            var note = HsUi.Text(t, "", HsStyle.SizeNote, HsStyle.Lichen);
            note.margin = new Vector4(NoteIndent, 0, 0, HsStyle.Step);
            return note;
        }

        void RefreshDepot()
        {
            var p = Sites.CheckDepotPart();
            bool priced = !double.IsNaN(p.Price) && p.MassT > 0;
            string term = priced ? Term(p.MassT) : null;
            HsUi.Set(depotLine, p.Refusal ?? (term != null ? L("DepotLine", Sites.Money(p.Price), Sites.T(p.MassT), term)
                    : priced ? L("DepotLineStopped", Sites.Money(p.Price), Sites.T(p.MassT)) : ""),
                p.Refusal != null ? HsStyle.Ember : HsStyle.Lichen);
            string center = p.Refusal ?? Sites.CheckDepot(0, 0, true).Refusal;
            centerButton.SetEnabled(center == null, center);
            searchButton.SetEnabled(biome != null, L("PickBiomeFirst"));
            pointButton.SetEnabled(p.Refusal == null, p.Refusal);
            HsUi.Show(siteHead.Group, sites != null && sites.Count > 0);
            HsUi.Show(siteRows, sites != null && sites.Count > 0);
            HsUi.Set(sitesNote, sites == null ? L("SitesHint", N(BasesOptions.MaxSlope, 0)) : sites.Count == 0 ? L("SitesNone") : "");
            HsUi.Show(sitesNote, sites == null || sites.Count == 0);
            HsUi.Show(veins, veins.text.Length > 0);
        }

        void PickBiome()
        {
            var home = Sites.Home;
            var biomes = Sites.DryBiomes();
            HsDropdown.Open((RectTransform)biomePick.transform, biomes.Select(b => new HsDropdown.Item
            {
                Text = Sites.BiomeTitle(b), Current = b == biome,
                Note = L("DepotsIn", BasesScenario.Catalog.Bases.Count(x => x.Body == home.name && x.Biome == b)),
            }).ToList(), i => SetBiome(biomes[i]));
        }

        void SetBiome(string b)
        {
            biome = b;
            sites = null;
            Clear(siteRows);
            biomePick.SetText(Sites.BiomeTitle(b));
            // the veins of the biome by its first cell: the map gives a biome the same resources everywhere
            var cells = ScanGate.Cells(Sites.Home, b);
            HsUi.Set(veins, cells.Count == 0 ? "" : Sites.VeinsText(b, cells[0].Key, cells[0].Value) ?? "");
            Refresh();
            window.FitHeight();
        }

        /// <summary>The flat sites of the biome, as the tab «Места» in flight finds them.</summary>
        void Search()
        {
            var home = Sites.Home;
            if (home == null || biome == null) return;
            var at = Time.realtimeSinceStartup;
            sites = FlatSites.Find(ScanGate.Cells(home, biome), Bases.Terrain.Height(home), Bases.Terrain.Usable(home, biome), home.Radius,
                BasesOptions.MaxSlope, BasesOptions.Radius);
            sites.RemoveAll(s => s.FlatRadius < FlatSites.Rings[0]);
            Debug.Log($"[Homestead] Kerbin sites window: {sites.Count} sites in {biome}, {Time.realtimeSinceStartup - at:F1} s");
            Clear(siteRows);
            for (int i = 0; i < sites.Count; i++)
            {
                var s = sites[i];
                var row = new HsRow(siteRows, i % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
                row.Number(NumberColumn).text = (i + 1).ToString();
                row.Label(Sites.Coordinates(s.Latitude, s.Longitude), PointWidth);
                row.Number(FlatWidth).text = N(s.FlatRadius, 0);
                row.Number(SlopeWidth).text = N(s.Slope, 1);
                row.Number(HeightWidth).text = N(s.Altitude, 0);
                HsUi.Layout(HsUi.Node(row.T, "space"), -1, -1, 1);
                HsButton.Create(row.T, L("Found"), () => AskDepot(s.Latitude, s.Longitude, false), false, ButtonWidth);
            }
            Refresh();
            window.FitHeight();
        }

        void FoundAtPoint()
        {
            bool lat = Parse(latField.Text, 90, out double la), lon = Parse(lonField.Text, 180, out double lo);
            latField.SetInvalid(!lat);
            lonField.SetInvalid(!lon);
            if (!lat || !lon) Say(L("BadPoint"));
            else AskDepot(south ? -la : la, west ? -lo : lo, false);
        }

        static bool Parse(string text, double max, out double v) =>
            double.TryParse((text ?? "").Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v) && v <= max;

        // ------------------------------------------------------------------ the modules

        static string Name(IDepot d) => d.Body + ":" + d.Biome;

        void PickDepot()
        {
            var depots = Sites.Depots();
            if (depots.Count == 0) return;
            HsDropdown.Open((RectTransform)depotPick.transform, depots.Select(d => new HsDropdown.Item
            {
                Text = Name(d), Current = Name(d) == node, Note = L("InQueue", Sites.All.Count(j => !j.IsDepot && j.Body + ":" + j.Biome == Name(d))),
            }).ToList(), i =>
            {
                PickDepot(Name(depots[i]));
                Refresh();
            });
        }

        void PickDepot(string depot)
        {
            CloseDialog();   // a question of the other depot
            node = depot;
            modulesShown = null;
            refreshes = 0;
        }

        static bool Split(string depot, out string body, out string bi)
        {
            int at = depot?.IndexOf(':') ?? -1;
            body = at > 0 ? depot.Substring(0, at) : null;
            bi = at > 0 ? depot.Substring(at + 1) : null;
            return at > 0;
        }

        void RefreshModules()
        {
            var depots = Sites.Depots();
            // only a change picks: it closes the question open now
            string pick = depots.Any(d => Name(d) == node) ? node : depots.Count > 0 ? Name(depots[0]) : null;
            if (pick != node) PickDepot(pick);
            depotPick.SetText(node ?? L("NoDepots"));
            var plans = new List<(string part, string key, Sites.ModulePlan plan)>();
            if (Split(node, out string body, out string bi)) Sites.StartLight(body, bi);
            if (node != null)
                foreach (var (part, key) in Sites.Pairs())
                {
                    var plan = Sites.CheckModule(body, bi, part, key);
                    if (plan.Pair == null || plan.Closed || plan.Banned || fitting && (plan.Lacks != null || plan.Refusal != null)) continue;
                    plans.Add((part, key, plan));
                }
            string sig = node + "|" + string.Join("|", plans.Select(p => p.part + "/" + p.key).ToArray());
            if (sig != modulesShown)
            {
                modulesShown = null;
                Clear(moduleRows);
                modules.Clear();
                foreach (var p in plans) modules.Add(ModuleRowOf(p.part, p.key, modules.Count % 2 == 1));
                HsUi.Show(moduleHead.Group, plans.Count > 0);
                HsUi.Show(moduleRows, plans.Count > 0);
                HsUi.Set(modulesNone, L(node == null ? "ModulesNoDepot" : fitting ? "ModulesNoneFit" : "ModulesNone"));
                HsUi.Show(modulesNone, plans.Count == 0);
            }
            bool refit = sig != modulesShown;
            for (int i = 0; i < plans.Count; i++) refit |= Fill(modules[i], plans[i].plan);
            modulesShown = sig;
            if (refit) window.FitHeight();
        }

        ModuleRow ModuleRowOf(string part, string key, bool stripe)
        {
            var row = new HsRow(moduleRows, stripe, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            var m = new ModuleRow { Part = part, Key = key, Title = row.Label(""), Mass = row.Number(MassWidth), Price = row.Number(PriceWidth) };
            m.Button = HsButton.Create(row.T, L("PutUp"), () => AskModule(part, key), false, ButtonWidth);
            m.Needs = Note(moduleRows);
            m.Trouble = Note(moduleRows);
            return m;
        }

        /// <summary>The row of a module; true — a line came or went.</summary>
        static bool Fill(ModuleRow m, Sites.ModulePlan p)
        {
            m.Plan = p;
            HsUi.Set(m.Title, p.Pair.Title);
            HsUi.Set(m.Mass, N(p.MassT, 1));
            HsUi.Set(m.Price, double.IsNaN(p.Price) ? "" : Sites.Money(p.Price));
            string needs = Needs(p.Recipe), trouble = p.Refusal ?? (p.Lacks != null ? L("Lacks", p.Lacks) : "");
            bool changed = m.Needs.gameObject.activeSelf != needs.Length > 0 || m.Trouble.gameObject.activeSelf != trouble.Length > 0;
            HsUi.Set(m.Needs, needs);
            HsUi.Show(m.Needs, needs.Length > 0);
            HsUi.Set(m.Trouble, trouble, HsStyle.Ember);
            HsUi.Show(m.Trouble, trouble.Length > 0);
            m.Button.SetEnabled(p.Refusal == null, p.Refusal);
            return changed;
        }

        /// <summary>«Берёт в сутки: … Даёт: …».</summary>
        static string Needs(IRecipe r)
        {
            if (r == null) return "";
            string takes = Sites.Amounts(r.InputIngredients), gives = Sites.Amounts(r.OutputIngredients);
            return takes.Length == 0 ? L("Gives", gives) : gives.Length == 0 ? L("Takes", takes) : L("TakesGives", takes, gives);
        }

        // ------------------------------------------------------------------ questions

        void AskDepot(double lat, double lon, bool center)
        {
            var p = Sites.CheckDepot(lat, lon, center);
            string where = center ? L("Center") : L("AskPlace", Sites.BiomeTitle(p.Biome ?? ""), Sites.Coordinates(lat, lon));
            if (p.Refusal != null)
            {
                Ask(L("AskDepotTitle"), where + "\n\n" + p.Refusal, null, null);
                return;
            }
            var lines = new List<string>
            {
                where, "", L("AskPrice", Sites.Money(p.Price), N(p.Multiplier, 2), N(p.Pieces, 0)), AskWork(p.MassT),
                Sites.VeinsText(p.Biome, p.Lat, p.Lon) ?? "", "",
            };
            lines.AddRange(ModuleBuildWindow.PaydayLines(p.Price));
            lines.Add("");
            lines.Add(L("AskDepotNote"));
            Ask(L("AskDepotTitle"), string.Join("\n", lines.ToArray()), L("Found"), () =>
            {
                string why = Sites.QueueDepot(lat, lon, center, out var j);
                return why ?? L("Queued", Sites.Title(j), Sites.Money(j.Paid));
            });
        }

        void AskModule(string part, string key)
        {
            string at = node;
            if (!Split(at, out string body, out string bi)) return;
            var p = Sites.CheckModule(body, bi, part, key);
            string title = L("AskModule", p.Pair?.Title ?? part, at);
            if (p.Refusal != null)
            {
                Ask(L("AskModuleTitle"), title + "\n\n" + p.Refusal, null, null);
                return;
            }
            var lines = new List<string>
            {
                title, "", L("AskPrice", Sites.Money(p.Price), N(p.Multiplier, 2), N(p.Pieces, p.Pieces == Math.Floor(p.Pieces) ? 0 : 2)),
                AskWork(p.Work, p.SetDays),
            };
            if (p.SlabT > 0) lines.Add(L("AskSlab", Sites.T(p.SlabT), N(p.SetDays, 0)));
            string needs = Needs(p.Recipe);
            if (needs.Length > 0) lines.Add(needs);
            if (p.Lacks != null) lines.Add(L("AskLacks", p.Lacks));
            lines.Add("");
            lines.AddRange(ModuleBuildWindow.PaydayLines(p.Price));
            Ask(L("AskModuleTitle"), string.Join("\n", lines.ToArray()), L("PutUp"), () =>
            {
                if (p.AskRoutes == null) return Queue(body, bi, part, key, null);
                Waste.WasteSites.AskRoute(p.AskRoutes, way =>
                {
                    // called by the dialog's button: nothing above it would catch or say a failure
                    try
                    {
                        Say(Queue(body, bi, part, key, way));
                    }
                    catch (Exception e)
                    {
                        Failed($"queueing {part} {key} at {at} after the waste's way was picked", e);
                    }
                });
                return null;
            });
        }

        static string Queue(string body, string bi, string part, string key, string waste) =>
            Sites.QueueModule(body, bi, part, key, waste, out var j) ?? L("Queued", Sites.Title(j), Sites.Money(j.Paid));

        void AskCancel(string id) => AskCancel(id, Refresh, d => dialog = d, CloseDialog);

        /// <summary>The question before a job's cancel — also from the tab «Отделы» of the finance window.</summary>
        internal static void AskCancel(string id, Action after, Action<PopupDialog> shown = null, Action before = null)
        {
            var j = Sites.Job(id);
            if (j == null)
            {
                Say(L("Gone"));
                after();
                return;
            }
            before?.Invoke();
            var d = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadKerbinCancel", Sites.CancelText(j), L("CancelTitle"), HighLogic.UISkin, 420,
                    new DialogGUIButton(L("CancelYes"), () =>
                    {
                        shown?.Invoke(null);
                        try
                        {
                            Say(Sites.Cancel(id));
                            after();
                        }
                        catch (Exception e)
                        {
                            Failed("cancelling " + id, e);
                        }
                    }),
                    new DialogGUIButton(L("No"), () => shown?.Invoke(null))),
                false, HighLogic.UISkin);
            shown?.Invoke(d);
        }

        static void Failed(string what, Exception e)
        {
            Debug.LogError($"[Homestead] Kerbin sites window: {what} failed: {e}");
            Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
        }

        /// <summary>A question; null <paramref name="yes"/> — «Закрыть» only. <paramref name="act"/> returns the message.</summary>
        void Ask(string title, string text, string yes, Func<string> act)
        {
            CloseDialog();
            var options = new List<DialogGUIBase>();
            if (yes != null)
                options.Add(new DialogGUIButton(yes, () =>
                {
                    dialog = null;
                    try
                    {
                        Say(act());
                    }
                    catch (Exception e)
                    {
                        Failed("«" + title + "»", e);
                    }
                    refreshes = 0;
                    Refresh();
                }));
            options.Add(new DialogGUIButton(L(yes != null ? "No" : "Close"), () => dialog = null));
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadKerbinSite", text, title, HighLogic.UISkin, 460, options.ToArray()), false, HighLogic.UISkin);
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.HomeSites.SitesWindow)

        /// <summary>Test (MCP): the window, on the modules of «body:biome» or — "" — on its tab; what it shows.</summary>
        public static string McpShow(string depot) => Show(string.IsNullOrEmpty(depot) ? null : depot) ?? McpState();

        /// <summary>Test (MCP): a press — «tab» 0 | 1, «biome» name, «search», «site» number, «center», «point» "lat;lon", «module»
        /// "part|key", «fitting», «cancel» id; questions are answered with dialog_choose.</summary>
        public static string McpPress(string what, string arg)
        {
            var w = instance;
            if (w?.window == null || !w.window.Visible) return "closed";
            switch (what)
            {
                case "tab": w.window.SelectTab(int.Parse(arg, CultureInfo.InvariantCulture)); break;
                case "biome": w.SetBiome(arg); break;
                case "search": w.Search(); break;
                case "center": w.AskDepot(0, 0, true); break;
                case "site":
                    var s = w.sites[int.Parse(arg, CultureInfo.InvariantCulture) - 1];
                    w.AskDepot(s.Latitude, s.Longitude, false);
                    break;
                case "point":
                    var f = arg.Split(';');
                    w.latField.Text = f[0].TrimStart('-');
                    w.lonField.Text = f[1].TrimStart('-');
                    w.south = f[0].StartsWith("-");
                    w.west = f[1].StartsWith("-");
                    w.Sides();
                    w.FoundAtPoint();
                    break;
                case "module": w.AskModule(arg.Split('|')[0], arg.Split('|')[1]); break;
                case "fitting":
                    w.fitting = !w.fitting;
                    w.refreshes = 0;
                    w.Refresh();
                    break;
                case "cancel": w.AskCancel(arg); break;
                default: return "unknown: " + what;
            }
            return (w.dialog != null ? "asked\n" : "") + McpState();
        }

        /// <summary>Test (MCP): what the window shows.</summary>
        public static string McpState()
        {
            var w = instance;
            if (w?.window == null || !w.window.Visible) return "closed";
            var lines = new List<string> { $"tab {w.window.CurrentTab} «{w.deptLine.text}»", Sites.McpList() };
            if (w.window.CurrentTab == TabDepot)
            {
                lines.Add($"{w.depotLine.text} | center on {Sites.CheckDepot(0, 0, true).Refusal ?? "yes"} | biome {w.biome} | {w.veins.text}");
                if (w.sites != null) lines.AddRange(w.sites.Select((s, i) => $"  {i + 1}: {s.Latitude:F4};{s.Longitude:F4} flat {s.FlatRadius:F0} slope {s.Slope:F2} alt {s.Altitude:F0}"));
            }
            else
            {
                lines.Add($"depot {w.node}, {w.modules.Count} modules, only fitting {w.fitting}, the first ten:");
                lines.AddRange(w.modules.Take(10).Select(m => $"  {m.Part}|{m.Key} «{m.Title.text}» {m.Mass.text} t {m.Price.text} | {m.Needs.text} | {m.Trouble.text}"));
            }
            if (w.failed != null) lines.Add("failed: " + w.failed);
            return string.Join("\n", lines.ToArray());
        }
    }
}
