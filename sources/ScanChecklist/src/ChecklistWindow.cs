using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using KSP.Localization;
using KSP.UI.Screens;
using ScanChecklist.Core;
using ScanChecklist.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ScanChecklist
{
    /// <summary>
    /// The checklist window of the editor (VAB and SPH; todo/scan-checklist-tz.md): a body chosen from the list
    /// (bodies not discovered yet are not in it), SCANsat's coverage of it by each scan type, and at each scan
    /// not covered to 100 % whose scanner is unlocked a mark: green — the vessel carries a scanner of this scan, red — it does
    /// not (the hint of a red row lists the unlocked scanners with their altitudes). Counted again twice a second while open:
    /// the vessel, the body, the research (a node locked by a test) are all read anew; texts are written only when changed.
    /// Until the player drags it the window sits under Kerbal Engineer's editor window (<see cref="KerWindow"/>); then where he
    /// left it. Toolbar button; open or closed, the place and the body are kept in GameData/ScanChecklist/PluginData/Windows.cfg.
    /// Drawn with the window kit of Homestead (src/UI), colour only on the marks.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public class ChecklistWindow : MonoBehaviour
    {
        const string WindowId = "ScanChecklist";
        // Columns inside the window (340 − 2 × 12 − the scroll bar 6 = 310): the scan's name takes the rest.
        const float ColCoverage = 72, ColMark = 16, ArrowWidth = 28, BodyColumns = 3;
        /// <summary>Gap under Kerbal Engineer's window, screen pixels.</summary>
        const float KerGap = 6;
        /// <summary>Where the window first stands when Kerbal Engineer's window is not shown, screen pixels from the top
        /// left: where that window stands by default (BuildAdvanced.position 265, 45), right of the parts list.</summary>
        const float StartX = 265, StartY = 45;
        const float RefreshSeconds = 0.5f;

        static ChecklistWindow instance;

        ApplicationLauncherButton button;
        Texture2D icon;
        HsWindow window;
        bool moved;
        float nextAt, failUntil;
        string lastError;

        CelestialBody body;
        List<CelestialBody> bodies = new List<CelestialBody>();
        bool listOpen;

        TextMeshProUGUI bodyName, message, note;
        HsTooltipArea bodyTip;
        RectTransform listBox, table;
        readonly List<Row> rows = new List<Row>();
        string listShown;

        sealed class Row
        {
            public int Type;
            public HsRow Ui;
            public TextMeshProUGUI Coverage;
            public RawImage Mark;
            public HsTooltipArea Tip;
            public double Value;
            public Verdict Verdict;
        }

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        static string L(string key, params object[] args) => Localizer.Format("#ScanChecklist_" + key, args);

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            instance = this;
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Add(RemoveButton);
            GameEvents.onEditorShipModified.Add(OnShipModified);
        }

        void Start()
        {
            // The launcher is often ready before this scene's addons start: the event has gone by then.
            if (ApplicationLauncher.Ready) AddButton();
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherUnreadifying.Remove(RemoveButton);
            GameEvents.onEditorShipModified.Remove(OnShipModified);
            RemoveButton(GameScenes.EDITOR);
            window?.Destroy();
            window = null;
            if (icon != null) Destroy(icon);
        }

        void AddButton()
        {
            if (button != null || ApplicationLauncher.Instance == null) return;
            if (icon == null) icon = MakeIcon();
            button = ApplicationLauncher.Instance.AddModApplication(() => Show(true), () => Show(false), null, null, null, null,
                ApplicationLauncher.AppScenes.VAB | ApplicationLauncher.AppScenes.SPH, icon);
            // Open as the player left it; the first time — open (the point is not to forget a scanner).
            if (HsPrefs.Value(WindowId, "open") != "0") button.SetTrue(true);
        }

        void RemoveButton(GameScenes scene)
        {
            if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
            button = null;
        }

        void OnShipModified(ShipConstruct ship) => nextAt = 0;

        void Show(bool on)
        {
            if (on && window == null) Create();
            if (window == null) return;
            window.Visible = on;
            if (on) nextAt = 0;
            if (HsPrefs.Value(WindowId, "open") != (on ? "1" : "0")) HsPrefs.SetValue(WindowId, "open", on ? "1" : "0");
        }

        void Create()
        {
            if (HsCanvas.Get() == null) return;   // the game's UI is not there yet
            if (icon == null) icon = MakeIcon();
            window = new HsWindow(WindowId, L("Title"), icon, HsStyle.WindowWidth, false);
            window.Closed = () =>
            {
                button?.SetFalse(false);
                HsPrefs.SetValue(WindowId, "open", "0");
            };
            moved = HsPrefs.Value(WindowId, "moved") == "1";
            window.MovedByPlayer = () =>
            {
                if (moved) return;
                moved = true;
                HsPrefs.SetValue(WindowId, "moved", "1");
            };
            if (!moved) window.PlaceAt(ToCanvas(StartX, StartY));
            try
            {
                Build();
            }
            catch (Exception e)
            {
                // A half-built window is not kept: the button goes up, the next press tries again.
                Log.Error($"checklist window not built: {e}");
                window.Destroy();
                window = null;
                rows.Clear();
                button?.SetFalse(false);
            }
        }

        void Build()
        {
            var b = window.Body;
            message = HsUi.Text(b, "", HsStyle.SizeTable, HsStyle.Birch);
            HsUi.Show(message, false);

            // Body: «<», its name (a click opens the list), «>»
            var pick = HsUi.Horizontal(b, "body", HsStyle.Step * 2);
            HsUi.Layout(pick, -1, HsStyle.ButtonHeight, 1);
            HsButton.Create(pick.transform, "<", () => Step(-1), false, ArrowWidth).SetTip(L("TipPrev"));
            bodyName = HsUi.Text(pick.transform, "", HsStyle.SizeHeader, HsStyle.Wheat, true, TextAlignmentOptions.Midline, -1, false);
            bodyName.raycastTarget = true;
            bodyName.gameObject.AddComponent<HsClick>().Click = () =>
            {
                listOpen = !listOpen;
                listShown = null;
                nextAt = 0;
            };
            bodyTip = HsUi.Tooltip(bodyName, L("TipBody"));
            HsButton.Create(pick.transform, ">", () => Step(1), false, ArrowWidth).SetTip(L("TipNext"));

            listBox = (RectTransform)HsUi.Vertical(b, "bodies", HsStyle.Step, new RectOffset(0, 0, HsStyle.Step * 2, 0)).transform;
            HsUi.Show(listBox, false);

            HsUi.Gap(b, HsStyle.Step * 2);
            table = (RectTransform)HsUi.Vertical(b, "table", 0).transform;
            var head = new HsRow(table, false);
            head.Label(L("ColScan"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            var hc = head.Label(L("ColCoverage"), ColCoverage, HsStyle.SizeLabel, HsStyle.Lichen);
            hc.alignment = TextAlignmentOptions.MidlineRight;
            hc.GetComponent<HsKeepAlign>().Align = TextAlignmentOptions.MidlineRight;
            HsUi.Layout(HsUi.Node(head.T, "mark"), ColMark, HsStyle.RowHeight);
            for (int i = 0; i < ScanTypes.Rows.Length; i++)
            {
                var r = new Row { Type = ScanTypes.Rows[i], Ui = new HsRow(table, i % 2 == 0) };
                r.Ui.Label(L("Type_" + ScanTypes.Name(r.Type)));
                r.Coverage = r.Ui.Number(ColCoverage);
                var m = HsUi.Node(r.Ui.T, "mark");
                m.gameObject.AddComponent<CanvasRenderer>();
                r.Mark = m.gameObject.AddComponent<RawImage>();
                r.Mark.raycastTarget = false;
                r.Mark.color = Color.clear;
                HsUi.Layout(m, ColMark, ColMark);
                // The whole row answers the pointer: its hint says why there is a mark or none.
                r.Ui.Group.gameObject.GetComponent<Image>().raycastTarget = true;
                r.Tip = HsUi.Tooltip(r.Ui.Group, "");
                rows.Add(r);
            }
            HsUi.Gap(b, HsStyle.Step * 2);
            note = HsUi.Text(b, L("Note"), HsStyle.SizeNote, HsStyle.Lichen);
        }

        // ------------------------------------------------------------------ counting

        void Update()
        {
            if (window == null || !window.Visible) return;
            float now = Time.unscaledTime;
            if (now < nextAt || now < failUntil) return;   // failUntil: a change of the vessel does not hurry a failed count
            nextAt = now + RefreshSeconds;
            try
            {
                Recount();
                Follow();
            }
            catch (Exception e)
            {
                failUntil = now + 5;
                string text = e.ToString();
                if (text != lastError)   // the same failure again — not into the log every 5 s
                {
                    lastError = text;
                    Log.Error($"checklist not counted: {e}");
                }
                ShowFailure();
            }
        }

        /// <summary>A failed count leaves no mark from before: every row without a mark and «нет данных», the window says
        /// it failed (the log line above says why).</summary>
        void ShowFailure()
        {
            try
            {
                HsUi.Set(message, L("Failed"));
                HsUi.Show(message, true);
                foreach (var r in rows)
                {
                    r.Verdict = Verdict.NotUnlocked;
                    r.Value = double.NaN;
                    Paint(r.Mark, Verdict.NotUnlocked);
                    HsUi.Set(r.Coverage, L("NoData"));
                    r.Tip.Text = L("Failed");
                }
                window.FitHeight();
            }
            catch (Exception)
            {
                // the window itself is broken; the error is in the log already
            }
        }

        /// <summary>Only a message, no body row, table or note: SCANsat missing.</summary>
        void MessageOnly(string text)
        {
            HsUi.Set(message, text);
            HsUi.Show(message, true);
            HsUi.Show(bodyName.transform.parent, false);
            HsUi.Show(listBox, false);
            HsUi.Show(table, false);
            HsUi.Show(note, false);
            window.FitHeight();
        }

        void Recount()
        {
            if (!Coverage.Found)
            {
                MessageOnly(L("NoScanSat"));
                return;
            }
            HsUi.Show(bodyName.transform.parent, true);

            bodies = BodyList();
            if (body == null || !bodies.Contains(body))
            {
                string saved = HsPrefs.Value(WindowId, "body");
                body = bodies.FirstOrDefault(x => x.bodyName == saved) ?? bodies.FirstOrDefault(x => x.isHomeWorld) ?? bodies.FirstOrDefault();
            }
            HsUi.Set(bodyName, body != null ? Title(body) : L("NoBody"));
            RefreshList();
            if (body == null)
            {
                HsUi.Set(message, L("NoBodies"));
                HsUi.Show(message, true);
                HsUi.Show(table, false);
                HsUi.Show(note, false);
                window.FitHeight();
                return;
            }

            // Everything counted first, painted after: a failure half way leaves no row with its old mark.
            bool noScanners = Scanners.All.Count == 0;   // SCANsat changed: «nothing unlocked» would be a false all-clear
            var onShip = Scanners.OnShip(EditorLogic.fetch?.ship);
            bool comma = Ru;
            var counted = new List<(Row row, double value, Verdict verdict, string pct, string tip)>();
            foreach (var r in rows)
            {
                double value = Coverage.Of(body, r.Type);
                var unlocked = Scanners.UnlockedOf(r.Type);
                var carried = onShip.Where(p => (p.Value & r.Type) != 0).Select(p => p.Key).ToList();
                var verdict = Checklist.Judge(value, unlocked.Count > 0, carried.Count > 0);
                string pct = Checklist.Percent(value, comma);
                string tip = noScanners ? L("NoScanners") : Hint(value, verdict, unlocked, carried, comma);
                counted.Add((r, value, verdict, pct != null ? pct + " %" : L("NoData"), tip));
            }
            foreach (var c in counted)
            {
                c.row.Value = c.value;
                c.row.Verdict = c.verdict;
                HsUi.Set(c.row.Coverage, c.pct);
                Paint(c.row.Mark, c.verdict);
                c.row.Tip.Text = c.tip;
            }
            HsUi.Set(message, noScanners ? L("NoScanners") : "");
            HsUi.Show(message, noScanners);
            HsUi.Show(table, true);
            HsUi.Show(note, true);
            HsUi.Set(note, Coverage.Taken ? L("Note") : L("NoteNoData"));
            window.FitHeight();
        }

        static string Hint(double value, Verdict verdict, List<ScannerModule> unlocked, List<Part> carried, bool comma)
        {
            var sb = new StringBuilder();
            if (double.IsNaN(value)) sb.Append(L("TipNoData")).Append("\n\n");
            switch (verdict)
            {
                case Verdict.Full:
                    sb.Append(L("TipFull"));
                    break;
                case Verdict.NotUnlocked:
                    sb.Append(L("TipNotUnlocked"));
                    break;
                case Verdict.OnBoard:
                    sb.Append(L("TipOnBoard"));
                    foreach (var name in carried.Select(p => p.partInfo?.title ?? p.name).Distinct().OrderBy(n => n))
                        sb.Append("\n- ").Append(name);
                    break;
                case Verdict.Missing:
                    sb.Append(L("TipMissing"));
                    foreach (var m in unlocked.OrderBy(m => m.Part.title))
                        sb.Append("\n- ").Append(L("TipScanner", m.Part.title, Checklist.Km(m.MinAlt, comma), Checklist.Km(m.MaxAlt, comma),
                            Checklist.Km(m.BestAlt, comma)));
                    break;
            }
            return sb.ToString();
        }

        static void Paint(RawImage img, Verdict v)
        {
            switch (v)
            {
                case Verdict.OnBoard:
                    img.texture = Marks.Tick;
                    img.color = HsStyle.Leaf;
                    break;
                case Verdict.Missing:
                    img.texture = HsCloseButton.Cross;
                    img.color = HsStyle.Ember;
                    break;
                default:
                    img.color = Color.clear;
                    break;
            }
        }

        /// <summary>The bodies of the list: from the star outwards, each planet followed by its moons (by orbit size); a
        /// star itself is not listed, nor a body not discovered yet when the editor was entered.</summary>
        static List<CelestialBody> BodyList()
        {
            var list = new List<CelestialBody>();
            var all = FlightGlobals.Bodies ?? new List<CelestialBody>();
            var seen = new HashSet<CelestialBody>();
            void Add(CelestialBody b)
            {
                if (b == null || !seen.Add(b)) return;
                if (!b.isStar && Coverage.Discovered(b)) list.Add(b);
                foreach (var c in b.orbitingBodies.OrderBy(c => c.orbit?.semiMajorAxis ?? 0))
                    Add(c);
            }
            foreach (var root in all.Where(b => b != null && (b.referenceBody == null || b.referenceBody == b)))
                Add(root);
            foreach (var b in all)
                Add(b);   // anything not reached from a root
            return list;
        }

        static string Title(CelestialBody b) => b.displayName.LocalizeRemoveGender();

        void Step(int by)
        {
            if (bodies.Count == 0) return;
            int i = Math.Max(0, bodies.IndexOf(body));
            Choose(bodies[(i + by + bodies.Count) % bodies.Count]);
        }

        void Choose(CelestialBody b)
        {
            body = b;
            listOpen = false;
            listShown = null;
            HsPrefs.SetValue(WindowId, "body", b.bodyName);
            nextAt = 0;
        }

        /// <summary>The list of bodies under the name, three in a row; built again only when it changes.</summary>
        void RefreshList()
        {
            HsUi.Show(listBox, listOpen);
            if (!listOpen) return;
            string key = string.Join(",", bodies.Select(x => x.bodyName)) + "|" + body?.bodyName;
            if (key == listShown) return;
            for (int i = listBox.childCount - 1; i >= 0; i--)
                Destroy(listBox.GetChild(i).gameObject);
            HorizontalLayoutGroup line = null;
            for (int i = 0; i < bodies.Count; i++)
            {
                if (i % BodyColumns == 0)
                {
                    line = HsUi.Horizontal(listBox, "line", HsStyle.Step);
                    HsUi.Layout(line, -1, HsStyle.ButtonHeight, 1);
                }
                var b = bodies[i];
                var btn = HsButton.Create(line.transform, Title(b), () => Choose(b), b == body);
                btn.GetComponent<LayoutElement>().flexibleWidth = 1;
            }
            // The last line filled with empty space: its buttons as wide as the others.
            int rest = bodies.Count % (int)BodyColumns;
            if (line != null && rest != 0)
                for (int i = rest; i < BodyColumns; i++)
                    HsUi.Layout(HsUi.Node(line.transform, "empty"), -1, HsStyle.ButtonHeight, 1);
            listBox.gameObject.SetLayerRecursive(5, 0);
            listShown = key;   // only a list built to the end is kept: a failure half way builds it again next time
        }

        // ------------------------------------------------------------------ place

        /// <summary>Under Kerbal Engineer's window, its left edges in line, until the player moves the checklist.</summary>
        void Follow()
        {
            if (moved) return;
            var r = KerWindow.Rect();
            if (r.HasValue) window.PlaceAt(ToCanvas(r.Value.x, r.Value.yMax + KerGap));
        }

        /// <summary>Screen pixels from the top left (IMGUI) → the window's anchored position on the canvas.</summary>
        static Vector2 ToCanvas(float x, float y)
        {
            float scale = Mathf.Max(0.1f, HsCanvas.Get()?.Scale ?? 1);
            return new Vector2(x / scale, -y / scale);
        }

        // ------------------------------------------------------------------ MCP (tests)

        /// <summary>For tests (MCP reflect_invoke): the window's state in lines — body, then «type coverage verdict» per row,
        /// the window's place and Kerbal Engineer's rect; or why there is nothing.</summary>
        public static string McpState()
        {
            var w = instance;
            if (w == null) return "no editor";
            if (w.window == null || !w.window.Visible) return "window closed";
            var sb = new StringBuilder();
            sb.Append("found=").Append(Coverage.Found).Append(" taken=").Append(Coverage.Taken).Append(" body=").Append(w.body?.bodyName)
              .Append(" moved=").Append(w.moved).Append('\n');
            sb.Append("bodies=").Append(string.Join(",", w.bodies.Select(b => b.bodyName))).Append('\n');
            foreach (var r in w.rows)
                sb.Append(ScanTypes.Name(r.Type)).Append(' ').Append(r.Value.ToString("0.###", CultureInfo.InvariantCulture)).Append(' ')
                  .Append(r.Verdict).Append('\n');
            var p = w.window.Root.anchoredPosition;
            sb.Append("window=").Append(p.x.ToString("0", CultureInfo.InvariantCulture)).Append(',').Append(p.y.ToString("0", CultureInfo.InvariantCulture));
            var k = KerWindow.Rect();
            if (k.HasValue) sb.Append(" ker=").Append(k.Value.ToString());
            return sb.ToString();
        }

        /// <summary>For tests: choose a body by its name (bodyName); false when it is not in the list.</summary>
        public static bool McpSelect(string name)
        {
            var w = instance;
            var b = w?.bodies.FirstOrDefault(x => x.bodyName == name);
            if (b == null) return false;
            w.Choose(b);
            return true;
        }

        /// <summary>For tests: the hint of a row (SCANtype name), as the player sees it under the pointer.</summary>
        public static string McpHint(string type) => instance?.rows.FirstOrDefault(r => ScanTypes.Name(r.Type) == type)?.Tip.Text;

        // ------------------------------------------------------------------ icon

        /// <summary>The toolbar icon: a clipboard with three lines, a tick on the first.</summary>
        static Texture2D MakeIcon()
        {
            const int size = 38;
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false);
            var clear = new Color(0, 0, 0, 0);
            var white = new Color(0.95f, 0.95f, 0.95f, 1);
            var green = new Color(0.49f, 0.77f, 0.48f, 1);
            for (int x = 0; x < size; x++)
                for (int y = 0; y < size; y++)
                {
                    Color c = clear;
                    bool board = x >= 7 && x <= 30 && y >= 3 && y <= 32;
                    bool border = board && (x <= 8 || x >= 29 || y <= 4 || y >= 31);
                    if (board) c = border ? white : new Color(1, 1, 1, 0.15f);
                    if (x >= 14 && x <= 23 && y >= 31 && y <= 35) c = white;   // the clip
                    foreach (int ly in new[] { 24, 17, 10 })
                        if (x >= 18 && x <= 26 && y >= ly - 1 && y <= ly) c = white;
                    foreach (int ly in new[] { 24, 17, 10 })
                        if (x >= 11 && x <= 15 && y >= ly - 2 && y <= ly + 1) c = ly == 24 ? green : white;
                    tex.SetPixel(x, y, c);
                }
            tex.Apply();
            return tex;
        }
    }

    /// <summary>The green tick of a row: a white tick on a clear square, its edges smoothed, tinted by the image (as the
    /// kit's close cross — the game font has no «✓»).</summary>
    static class Marks
    {
        static Texture2D tick;

        public static Texture2D Tick
        {
            get
            {
                if (tick != null) return tick;
                const int n = 32;
                const float half = 2.2f;
                tick = new Texture2D(n, n, TextureFormat.RGBA32, true)
                {
                    name = "ScanChecklistTick",
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.DontUnloadUnusedAsset,
                };
                var px = new Color32[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float d = Mathf.Min(Segment(x + 0.5f, y + 0.5f, 5, 16, 12.5f, 8), Segment(x + 0.5f, y + 0.5f, 12.5f, 8, 27, 25));
                        px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(half + 0.5f - d) * 255));
                    }
                tick.SetPixels32(px);
                tick.Apply(true, true);
                return tick;
            }
        }

        static float Segment(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            float t = Mathf.Clamp01(((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy));
            float ex = ax + t * dx - px, ey = ay + t * dy - py;
            return Mathf.Sqrt(ex * ex + ey * ey);
        }
    }
}
