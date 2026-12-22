using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Bases.Core;
using Homestead.Construction.Core;
using Homestead.UI;
using KSP.Localization;
using KSP.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Homestead.Construction
{
    /// <summary>
    /// The window «План базы» (ECONOMY_draft.txt 24.11, Р87, Р88, Р90, Р94; Р33 «партия одной кнопкой … игрок может подвинуть»; stage 7,
    /// portion 7-2б; skill homestead-ui): the base's circle from above, a texel a 10 m cell — the ground by its slab's concrete (flat
    /// to steep, counted a few cells a frame and kept, Р90), the modules and slabs of the plan, the squares of the queue, the vessels,
    /// the depot's zone and the pad. «Ближе» / «Дальше» — 21 to 161 cells a side, «К депо», the four ways; the cell under the pointer
    /// is told in a line. Opened from the Warehouse tab: «План базы» shows it (a click on a cell centres the view there); «На плане»
    /// under a module or its batch places the batch — its squares as «Распаковать» would pick them, a square of the list chosen, then
    /// a click on the plan moves it to the nearest cell it may stand on (Р88 «доцентровка»); the concrete and the refusal are counted
    /// again, «Поставить в очередь» queues the batch on these squares (Jobs.Queue). In the Space Center, the tracking station and flight.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class BasePlanWindow : MonoBehaviour
    {
        const string HouseIconPath = "Homestead/Icons/House";
        /// <summary>Cells a side of the view, nearest first (Р87: «у окна масштаб»); the window opens at the second.</summary>
        static readonly int[] Views = { 21, 41, 81, 161 };
        /// <summary>Time a frame given to counting the ground of the view's cells (34 heights each: the slope and the slab), ms.</summary>
        const double CountMs = 4;
        /// <summary>The steep end of the ground's colours: a slope of this many degrees (the slab lies across it) (решено разработчиком).</summary>
        const double SteepDeg = 5;

        static BasePlanWindow instance;

        HsWindow window;
        TextMeshProUGUI header, viewLine, info, batchHead, totals;
        RawImage map;
        RectTransform mapRect, placeBox, squareList;
        Texture2D tex;
        /// <summary>The map's texels, kept between paints.</summary>
        Color32[] px;
        HsButton queueButton;
        readonly List<HsButton> squareButtons = new List<HsButton>();

        string body, biome;
        BaseSite site;
        CelestialBody cb;
        GridCell centre;
        int view = 1;

        // the plan as it stands (refreshed twice a second)
        BasePlan.Taken taken;
        readonly Dictionary<GridCell, string> modules = new Dictionary<GridCell, string>();
        /// <summary>7.5: the fields of the modules that take more than a cell, by their cells — the module's title.</summary>
        readonly Dictionary<GridCell, string> fields = new Dictionary<GridCell, string>();
        readonly Dictionary<GridCell, string> works = new Dictionary<GridCell, string>();
        float refreshedAt = -100;
        bool dirty;
        /// <summary>The kept ground of the base's cells (BasePlan) and whether every cell of the view is counted.</summary>
        Dictionary<GridCell, double> ground;
        bool viewCounted;
        readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();

        // placing a batch
        List<DeploySource> batch;
        List<PickedSquare> squares;
        int chosen;
        string batchTitles;

        static bool SceneHasWindow =>
            HighLogic.LoadedScene == GameScenes.SPACECENTER || HighLogic.LoadedScene == GameScenes.FLIGHT
            || HighLogic.LoadedScene == GameScenes.TRACKSTATION;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Plan_" + key, args);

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
            if (tex != null) Destroy(tex);
            if (instance == this) instance = null;
        }

        // ------------------------------------------------------------------ opening

        /// <summary>The plan of body:biome, to look at. Null — open; else why not (for the player).</summary>
        internal static string Show(string body, string biome) => Open(body, biome, null);

        /// <summary>The plan of body:biome placing the batch <paramref name="sources"/> (places of the warehouse). Null — open; else why
        /// not.</summary>
        internal static string Place(string body, string biome, IList<DeploySource> sources) => Open(body, biome, sources);

        static string Open(string body, string biome, IList<DeploySource> sources)
        {
            if (instance == null) return L("Failed");
            try
            {
                return instance.OpenHere(body, biome, sources);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] plan: the window of {body}:{biome} did not open: {e}");
                return L("Failed");
            }
        }

        string OpenHere(string b, string bi, IList<DeploySource> sources)
        {
            var s = BasePlan.SiteOf(b, bi);
            var body0 = FlightGlobals.GetBodyByName(b);
            if (s == null || body0 == null) return L("NoPlan", $"{b}:{bi}");
            if (HsCanvas.Get() == null) return L("Failed");
            List<PickedSquare> proposed = null;
            string titles = null;
            if (sources != null)
            {
                var plan = Jobs.Check(b, bi, sources, out var slabs);
                if (plan.LightFor != null && plan.Refusal == null) return L("LightFirst");
                // a waste route to pick: «Поставить в очередь» asks it (Jobs.Queue), the squares are the batch's all the same
                if (slabs == null && plan.AskRoutes != null && plan.Refusal == null) slabs = Jobs.SlabsOf(plan, Jobs.Source);
                if (slabs == null || slabs.Squares.Count == 0 || slabs.Squares.Any(q => !q.HasCell))
                    return plan.Refusal ?? L("NoSquares");
                proposed = slabs.Squares.Select(q => new PickedSquare
                {
                    HasCell = q.HasCell, Cell = q.Cell, NeedsSlab = q.NeedsSlab, SlabT = q.SlabT, Angle = q.Angle, Field = q.Field, CellId = q.CellId, Title = q.Title, Key = q.Key,
                    Kind = q.Kind,
                }).ToList();
                titles = plan.Items.Count > 0 ? plan.Titles : "";
            }
            if (window == null) Build();
            body = b;
            biome = bi;
            site = s;
            cb = body0;
            batch = sources?.ToList();
            squares = proposed;
            batchTitles = titles;
            chosen = 0;
            centre = new GridCell(0, 0);
            if (squares != null && squares.Count > 0) centre = squares[0].Cell;
            ground = BasePlan.GroundOf(cb, site);
            viewCounted = false;
            window.Visible = true;
            HsUi.Show(placeBox, batch != null);
            BuildSquareRows();
            refreshedAt = -100;
            Refresh();
            window.FitHeight();
            return null;
        }

        void Build()
        {
            var house = GameDatabase.Instance.GetTexture(HouseIconPath, false);
            window = new HsWindow("baseplan", L("Title"), house, HsStyle.PlanWidth, false);
            window.Closed = () => { batch = null; squares = null; };
            var body0 = window.Body;
            header = HsUi.Text(body0, "", HsStyle.SizeHeader, HsStyle.Birch, true);
            viewLine = HsUi.Text(body0, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Gap(body0, HsStyle.Step);

            var mapNode = HsUi.Node(body0, "map");
            mapNode.gameObject.AddComponent<CanvasRenderer>();
            map = mapNode.gameObject.AddComponent<RawImage>();
            map.raycastTarget = true;
            HsUi.Layout(map, HsStyle.PlanMap, HsStyle.PlanMap);
            mapRect = mapNode;
            mapNode.gameObject.AddComponent<PlanMapClick>().Click = OnMapClick;

            var row = HsUi.Horizontal(body0, "view", HsStyle.Step, new RectOffset(0, 0, HsStyle.Step, 0));
            HsButton.Create(row.transform, L("ZoomIn"), () => Zoom(-1));
            HsButton.Create(row.transform, L("ZoomOut"), () => Zoom(+1));
            HsButton.Create(row.transform, L("ToDepot"), () => MoveView(new GridCell(0, 0)));
            HsButton.Create(row.transform, L("West"), () => Pan(-1, 0));
            HsButton.Create(row.transform, L("North"), () => Pan(0, 1));
            HsButton.Create(row.transform, L("South"), () => Pan(0, -1));
            HsButton.Create(row.transform, L("East"), () => Pan(1, 0));

            info = HsUi.Text(body0, "", HsStyle.SizeLabel, HsStyle.Birch);
            HsUi.Layout(info, -1, HsStyle.RowHeight * 2, 1);
            Legend(body0);

            var box = HsUi.Vertical(body0, "place", HsStyle.Step, new RectOffset(0, 0, HsStyle.GroupGap, 0));
            placeBox = (RectTransform)box.transform;
            batchHead = HsUi.Text(placeBox, "", HsStyle.SizeLabel, HsStyle.Lichen);
            var list = HsUi.Vertical(placeBox, "squares", HsStyle.Step);
            squareList = (RectTransform)list.transform;
            totals = HsUi.Text(placeBox, "", HsStyle.SizeLabel, HsStyle.Birch);
            var buttons = HsUi.Horizontal(placeBox, "buttons", HsStyle.Step);
            queueButton = HsButton.Create(buttons.transform, L("Queue"), QueueBatch, true);
            HsButton.Create(buttons.transform, L("Cancel"), () => window.Close());
        }

        void Legend(Transform parent)
        {
            var keys = new (Color c, string text)[]
            {
                (HsStyle.PlanFlat, L("KeyFlat")), (HsStyle.PlanSteep, L("KeySteep", SteepDeg.ToString("0", CultureInfo.InvariantCulture))),
                (HsStyle.PlanModule, L("KeyModule")), (HsStyle.PlanField, L("KeyField")), (HsStyle.PlanSlab, L("KeySlab")), (HsStyle.PlanWork, L("KeyWork")),
                (HsStyle.PlanVessel, L("KeyVessel")), (HsStyle.PlanDepot, L("KeyDepot")), (HsStyle.Wheat, L("KeyBatch")),
                (HsStyle.PlanZone, L("KeyZone")),
            };
            for (int i = 0; i < keys.Length; i += 3)
            {
                var row = HsUi.Horizontal(parent, "legend", HsStyle.Step * 2);
                foreach (var (c, text) in keys.Skip(i).Take(3))
                {
                    HsUi.Box(row.transform, "key", c, HsStyle.PlanKey, HsStyle.PlanKey);
                    var t = HsUi.Text(row.transform, text, HsStyle.SizeNote, HsStyle.Lichen, false, TextAlignmentOptions.Left, -1, false);
                    HsUi.Layout(t, -1, -1, 0);
                }
            }
        }

        void BuildSquareRows()
        {
            foreach (var b in squareButtons) Destroy(b.gameObject);
            squareButtons.Clear();
            if (squares == null) return;
            for (int i = 0; i < squares.Count; i++)
            {
                int at = i;
                squareButtons.Add(HsButton.Create(squareList, "", () => { chosen = at; dirty = true; refreshedAt = -100; }));
            }
        }

        // ------------------------------------------------------------------ the view

        void Zoom(int step)
        {
            view = Mathf.Clamp(view + step, 0, Views.Length - 1);
            viewCounted = false;
            dirty = true;
        }

        void Pan(int dx, int dy)
        {
            int n = Math.Max(1, Views[view] / 4);
            MoveView(new GridCell(centre.X + dx * n, centre.Y + dy * n));
        }

        void MoveView(GridCell to)
        {
            centre = to;
            viewCounted = false;
            dirty = true;
        }

        int Side => Views[view];

        GridCell CellOfTexel(int i, int j) => new GridCell(centre.X - Side / 2 + i, centre.Y - Side / 2 + j);

        /// <summary>The cell under a point of the screen; false — not on the map.</summary>
        bool CellAt(Vector2 screen, Camera cam, out GridCell cell)
        {
            cell = default(GridCell);
            if (mapRect == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(mapRect, screen, cam, out var local)) return false;
            var r = mapRect.rect;
            float u = (local.x - r.xMin) / r.width, v = (local.y - r.yMin) / r.height;
            if (u < 0 || u >= 1 || v < 0 || v >= 1) return false;
            cell = CellOfTexel(Mathf.FloorToInt(u * Side), Mathf.FloorToInt(v * Side));
            return true;
        }

        void OnMapClick(PointerEventData e)
        {
            try
            {
                if (!CellAt(e.position, e.pressEventCamera, out var cell)) return;
                if (squares == null)
                {
                    MoveView(cell);   // to look at: the view comes there
                    return;
                }
                MoveChosen(cell);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Homestead] plan: a click on the plan of {body}:{biome} failed: {ex}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        /// <summary>Р88: the chosen square to the nearest cell to <paramref name="cell"/> it may stand on (not on another of the batch).</summary>
        string MoveChosen(GridCell cell)
        {
            if (squares == null || chosen < 0 || chosen >= squares.Count) return "no square chosen";
            var sq = squares[chosen];
            var moved = BasePlan.Nearest(body, biome, cell, sq, squares.Where((q, i) => i != chosen), out string why);
            if (moved == null)
            {
                Messenger.DisplayMessage(why);
                return why;
            }
            squares[chosen] = moved;
            refreshedAt = -100;
            dirty = true;
            return null;
        }

        void QueueBatch()
        {
            if (batch == null || squares == null) return;
            try
            {
                int before = ConstructionScenario.JobsOf(body, biome).Count;
                var lines = Jobs.Queue(body, biome, batch, null, squares);
                foreach (var line in lines) Messenger.DisplayMessage(line);
                // queued — or a dialog asks the waste's route (no lines) and queues these squares itself: the placing is over
                if (ConstructionScenario.JobsOf(body, biome).Count > before || lines.Count == 0)
                {
                    // queued: the plan stays open to look at
                    batch = null;
                    squares = null;
                    HsUi.Show(placeBox, false);
                    BuildSquareRows();
                    refreshedAt = -100;
                    window.FitHeight();
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] plan: queueing the batch at {body}:{biome} from the plan failed: {e}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
            }
        }

        // ------------------------------------------------------------------ refresh and paint

        void Update()
        {
            if (window == null || !window.Visible) return;
            try
            {
                if (Time.realtimeSinceStartup - refreshedAt >= HsStyle.RefreshSeconds) Refresh();
                CountGround();
                if (dirty) Paint();
                Hover();
            }
            catch (Exception e)
            {
                if (lastError != e.Message)
                {
                    lastError = e.Message;
                    Debug.LogError($"[Homestead] plan: the window of {body}:{biome} failed: {e}");
                }
            }
        }

        string lastError;

        void Refresh()
        {
            refreshedAt = Time.realtimeSinceStartup;
            if (site == null || cb == null) return;
            taken = BasePlan.TakenOf(body, biome, site, cb);
            modules.Clear();
            fields.Clear();
            foreach (var c in ConstructionScenario.CellsOf(body, biome).Where(c => c.HasCell && c.HasModule))
            {
                modules[c.Cell] = c.Module;
                foreach (var f in c.Field) fields[f] = c.Module;
            }
            works.Clear();
            foreach (var j in ConstructionScenario.JobsOf(body, biome))
            {
                if (j.IsSlab && j.HasCell && !works.ContainsKey(j.Cell)) works[j.Cell] = j.Titles ?? j.Where;
                foreach (var q in j.Squares.Where(q => q.HasCell))
                    foreach (var c in q.Cells)
                        if (!works.ContainsKey(c)) works[c] = q.Title;
            }
            HsUi.Set(header, L("Header", site.Name, cb.displayName.LocalizeRemoveGender(), site.Radius.ToString("0", CultureInfo.InvariantCulture),
                PlanGrid.ByDistance(site.Radius).Count.ToString("N0", Ru ? RuGroups : (IFormatProvider)CultureInfo.InvariantCulture)));
            // 8.5: the batch being placed shows its reactors' zones as well
            if (taken.Zones != null && squares != null)
                foreach (var q in squares.Where(q => q.HasCell)) taken.Zones.Add(q.Cell, q.Kind, q.Title);
            int unplaced = taken.Zones == null ? 0 : BaseZones.Unplaced(body, biome);
            HsUi.Set(viewLine, L("View", Side, Side * (int)PlanGrid.CellM) + (unplaced > 0 ? "\n" + L("ZoneUnknown", unplaced) : ""));
            if (squares != null)
            {
                HsUi.Set(batchHead, L("Batch", batchTitles));
                for (int i = 0; i < squares.Count && i < squareButtons.Count; i++)
                {
                    var q = squares[i];
                    string slab = !q.NeedsSlab ? L("SquareNoSlab") : q.CellId > 0 ? L("SquareOnSlab") : L("SquareNewSlab", T(q.SlabT));
                    squareButtons[i].SetText(L("Square", i + 1, q.Title, q.Where, slab));
                    squareButtons[i].Label.color = i == chosen ? HsStyle.Wheat : HsStyle.Birch;
                }
                var plan = Jobs.Check(body, biome, batch, out var sp, null, squares);
                // a waste route to pick (asked at «Поставить в очередь»): the squares' concrete all the same
                if (sp == null && plan.AskRoutes != null && plan.Refusal == null)
                {
                    sp = Jobs.SlabsOf(plan, Jobs.Source, squares);
                    if (sp?.Refusal != null) plan.Refusal = sp.Refusal;
                }
                bool ok = plan.Refusal == null && plan.LightFor == null;
                HsUi.Set(totals, ok ? (sp?.Note ?? "") : (plan.Refusal ?? L("LightFirst")), ok ? HsStyle.Birch : HsStyle.Ember);
                queueButton.SetEnabled(ok, plan.Refusal ?? L("LightFirst"));
            }
            dirty = true;
        }

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static readonly NumberFormatInfo RuGroups = new NumberFormatInfo { NumberGroupSeparator = " ", NumberGroupSizes = new[] { 3 } };

        static string T(double t) => Colonies.Units.Tonnes(Math.Round(Math.Max(0, t) * 10) * 100);

        /// <summary>The cells of the view whose ground is not counted yet, for a few ms a frame (Р90; kept by BasePlan for the session);
        /// once the whole view is counted, nothing till it moves.</summary>
        void CountGround()
        {
            if (site == null || cb == null || ground == null || viewCounted) return;
            watch.Reset();
            watch.Start();
            int counted = 0;
            bool left = false;
            for (int j = 0; j < Side && !left; j++)
                for (int i = 0; i < Side; i++)
                {
                    var c = CellOfTexel(i, j);
                    if (!PlanGrid.Inside(c, site.Radius) || ground.ContainsKey(c)) continue;
                    if (watch.Elapsed.TotalMilliseconds >= CountMs)
                    {
                        left = true;
                        break;
                    }
                    BasePlan.SlabTonnes(cb, site, c);
                    counted++;
                }
            watch.Stop();
            if (!left) viewCounted = true;
            if (counted > 0) dirty = true;
        }

        void Paint()
        {
            dirty = false;
            if (site == null || cb == null) return;
            int n = Side;
            if (tex == null || tex.width != n)
            {
                if (tex != null) Destroy(tex);
                tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
                {
                    name = "HomesteadBasePlan", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                };
                map.texture = tex;
            }
            var numbers = BasePlan.Numbers;
            double flat = numbers == null ? 0 : numbers.TPerM3 * numbers.FootM2 * numbers.MinM;
            double steep = numbers == null ? 1 : numbers.TPerM3 * numbers.FootM2 * (numbers.MinM + numbers.FootShortM * Math.Tan(SteepDeg * Math.PI / 180) / 2);
            var batchCells = new Dictionary<GridCell, int>();
            var batchFields = new HashSet<GridCell>();
            if (squares != null)
                for (int i = 0; i < squares.Count; i++)
                {
                    if (squares[i].HasCell) batchCells[squares[i].Cell] = i;
                    batchFields.UnionWith(squares[i].Field);
                }
            if (px == null || px.Length != n * n) px = new Color32[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    var c = CellOfTexel(i, j);
                    Color col;
                    if (!PlanGrid.Inside(c, site.Radius)) col = Color.clear;
                    else if (batchCells.TryGetValue(c, out int k)) col = k == chosen ? HsStyle.PlanChosen : HsStyle.Wheat;
                    else if (taken != null && taken.Vessels.ContainsKey(c)) col = HsStyle.PlanVessel;
                    else if (modules.ContainsKey(c)) col = HsStyle.PlanModule;
                    else if (fields.ContainsKey(c)) col = HsStyle.PlanField;
                    else if (batchFields.Contains(c)) col = Color.Lerp(HsStyle.PlanFlat, HsStyle.Wheat, 0.5f);
                    else if (works.ContainsKey(c)) col = HsStyle.PlanWork;
                    else if (taken != null && taken.EmptySlabs.ContainsKey(c)) col = HsStyle.PlanSlab;
                    else if (taken != null && taken.Held.Contains(c)) col = HsStyle.PlanDepot;
                    else
                    {
                        col = ground != null && ground.TryGetValue(c, out double t) && !double.IsNaN(t)
                            ? Color.Lerp(HsStyle.PlanFlat, HsStyle.PlanSteep, (float)Math.Max(0, Math.Min(1, (t - flat) / Math.Max(1e-6, steep - flat))))
                            : HsStyle.PlanUnknown;
                        if (taken?.Zones?.ZoneAt(c) != null) col = Color.Lerp(col, HsStyle.PlanZone, HsStyle.PlanZoneShare);
                    }
                    px[j * n + i] = col;
                }
            tex.SetPixels32(px);
            tex.Apply(false);
        }

        /// <summary>The line of the cell under the pointer: its ground and what holds it.</summary>
        void Hover()
        {
            var cam = UIMasterController.Instance != null ? UIMasterController.Instance.uiCamera : null;
            if (!CellAt(Input.mousePosition, cam, out var c)) return;
            HsUi.Set(info, Describe(c));
        }

        string Describe(GridCell c)
        {
            if (!PlanGrid.Inside(c, site.Radius)) return L("CellOut", c);
            string what = null;
            if (squares != null && squares.FindIndex(q => q.HasCell && q.Cell.Equals(c)) is int k && k >= 0)
                what = L("CellBatch", k + 1, squares[k].Title);
            else if (taken != null && taken.Vessels.TryGetValue(c, out string vessel)) what = L("CellVessel", vessel);
            else if (modules.TryGetValue(c, out string module)) what = L("CellModule", module);
            else if (fields.TryGetValue(c, out string field)) what = L("CellField", field);
            else if (squares?.Find(q => q.Field.Contains(c)) is PickedSquare of) what = L("CellField", of.Title);
            else if (works.TryGetValue(c, out string work)) what = L("CellWork", work);
            else if (taken != null && taken.EmptySlabs.ContainsKey(c)) what = L("CellSlab");
            else if (PlanGrid.DepotZone(c)) what = L("CellDepot");
            else if (taken != null && taken.Held.Contains(c)) what = L("CellPad");
            // the slab that lies or is queued there says its own concrete (one queued before 0.9.9 lies along the meridian: another number)
            double own = ConstructionScenario.CellsOf(body, biome).Where(x => x.HasCell && x.HasSlab && x.Cell.Equals(c)).Select(x => x.SlabT)
                .Concat(ConstructionScenario.JobsOf(body, biome).Where(j => j.IsSlab && j.HasCell && j.Cell.Equals(c)).Select(j => j.SlabT)).FirstOrDefault();
            string line = own > 0 ? L("Cell", c, T(own))
                : ground == null || !ground.TryGetValue(c, out double t) ? L("CellUnknown", c)
                : double.IsNaN(t) ? L("CellUnread", c)
                : L("Cell", c, T(t));
            if (taken?.Zones?.ZoneAt(c) is ZoneMap.Core zone)
                what = what == null ? L("CellZone", zone.Title) : what + "; " + L("CellZone", zone.Title);
            return what == null ? line : line + "\n" + what;
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP): opens the plan of body:biome to look at. The window's state.</summary>
        public static string McpShow(string body, string biome) => Open(body, biome, null) ?? McpState();

        /// <summary>Test (MCP): opens the plan placing places «12,13» of body:biome. The window's state.</summary>
        public static string McpPlace(string body, string biome, string places)
        {
            var list = new List<DeploySource>();
            foreach (var raw in (places ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = ConstructionScenario.Find(int.Parse(raw.TrimStart('p'), CultureInfo.InvariantCulture));
                if (p == null) return $"no place {raw}";
                list.Add(DeploySource.OfPlace(p));
            }
            return Open(body, biome, list) ?? McpState();
        }

        /// <summary>Test (MCP): chooses square <paramref name="index"/> (from 0) and «clicks» the cell x, y of the plan.</summary>
        public static string McpMove(int index, int x, int y)
        {
            if (instance?.squares == null) return "not placing a batch";
            instance.chosen = index;
            return instance.MoveChosen(new GridCell(x, y)) ?? McpState();
        }

        /// <summary>Test (MCP): the view — zoom step (−1 nearer, +1 farther) and the centre's cell.</summary>
        public static string McpView(int zoomStep, int x, int y)
        {
            if (instance?.window == null) return "no window";
            instance.Zoom(zoomStep);
            instance.MoveView(new GridCell(x, y));
            return McpState();
        }

        /// <summary>Test (MCP): «Поставить в очередь».</summary>
        public static string McpQueue()
        {
            if (instance?.squares == null) return "not placing a batch";
            instance.QueueBatch();
            return McpState();
        }

        /// <summary>Test (MCP): what the window shows — the node, the view, the batch's squares, the totals, the line of a cell.</summary>
        public static string McpState(int x = int.MinValue, int y = 0)
        {
            var w = instance;
            if (w?.window == null) return "no window";
            w.Refresh();
            var lines = new List<string>
            {
                $"visible={w.window.Visible} {w.body}:{w.biome} view {w.Side}×{w.Side} at {w.centre}; {w.header?.text} | {w.viewLine?.text}",
            };
            if (w.squares != null)
            {
                lines.Add($"placing «{w.batchTitles}», chosen {w.chosen}; queue enabled — {w.totals?.color == HsStyle.Birch}");
                for (int i = 0; i < w.squares.Count; i++)
                    lines.Add($"  {i}: {w.squares[i].Where} slab={w.squares[i].NeedsSlab} new={w.squares[i].SlabT:0.###} cell={w.squares[i].CellId} «{w.squares[i].Title}»");
                lines.Add("totals: " + w.totals?.text);
            }
            if (x != int.MinValue && w.site != null) lines.Add("cell: " + w.Describe(new GridCell(x, y)).Replace("\n", " | "));
            return string.Join("\n", lines);
        }
    }

    /// <summary>A click on the plan's map (with the camera of the press, for the cell under it).</summary>
    public class PlanMapClick : MonoBehaviour, IPointerClickHandler
    {
        public Action<PointerEventData> Click;

        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) Click?.Invoke(e);
        }
    }
}
