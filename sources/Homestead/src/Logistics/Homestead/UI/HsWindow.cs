using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Homestead.UI
{
    /// <summary>
    /// A window of the new Homestead interface (todo/homestead-ui-design.md, «Составные части»): Pine, no frame; a Spruce
    /// title bar of 28 with the Homestead house and the name, dragged by it, closed by «×»; a row of tabs (a window of one
    /// page has none); the body scrolls
    /// past 70 % of the screen (a window with a side column — the help — scrolls the two apart); a «?» beside the «×» opens the help
    /// page of the window or of its open tab (Help/Core/HelpPlaces, by the window's id and the tab's key). Position and tab are kept in GameData/Homestead/PluginData/Windows.cfg, never in the save.
    /// While the pointer is over it, clicks and the wheel do not reach the scene.
    /// </summary>
    public class HsWindow
    {
        public readonly string Id;
        public readonly RectTransform Root;
        /// <summary>The scrolled body: tabs put their content here.</summary>
        public readonly RectTransform Body;
        /// <summary>The side column, always shown, with its own scroll; null — a window without one.</summary>
        public readonly RectTransform Side;
        public Action Closed;

        readonly RectTransform tabsRow;
        readonly float tabsWidth;
        /// <summary>How many tabs <see cref="FlowTabs"/> has placed, and in how many rows.</summary>
        int tabsFlowed, tabRows = 1;
        readonly bool withTabs;
        readonly LayoutElement scrollSize, sideSize;
        readonly ScrollRect scroll, sideScroll;
        readonly HsButton help;
        readonly HsRefit refit;
        readonly List<Tab> tabs = new List<Tab>();
        int tab = -1;
        public Action<int> TabChanged;

        sealed class Tab
        {
            public TextMeshProUGUI Text;
            /// <summary>The tab's word for its help page (HelpPlaces); null — the window's own page.</summary>
            public string Key;
            public Transform Wrap;
            public Image Underline;
        }

        TextMeshProUGUI titleText;

        /// <summary>Another title (a window that serves several places).</summary>
        public void SetTitle(string title)
        {
            if (titleText != null && titleText.text != title) titleText.text = title;
        }

        /// <param name="withTabs">false — a window of one page (the start window): no row of tabs.</param>
        /// <param name="side">The width of the side column (<see cref="Side"/>); 0 — none.</param>
        public HsWindow(string id, string title, Texture icon, float width, bool withTabs = true, float side = 0)
        {
            this.withTabs = withTabs;
            Id = id;
            var canvas = HsCanvas.Get();
            Root = HsUi.Node(canvas.Root, "HomesteadWindow_" + id);
            Root.anchorMin = Root.anchorMax = new Vector2(0, 1);
            Root.pivot = new Vector2(0, 1);
            Root.gameObject.AddComponent<CanvasRenderer>();
            var bg = Root.gameObject.AddComponent<Image>();
            bg.color = HsStyle.Pine;
            var v = Root.gameObject.AddComponent<VerticalLayoutGroup>();
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = v.childForceExpandHeight = false;
            var fit = Root.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            HsUi.Layout(Root, width);
            Root.gameObject.AddComponent<HsWindowLock>();
            refit = Root.gameObject.AddComponent<HsRefit>();
            refit.Window = this;

            // Title bar
            var bar = HsUi.Horizontal(Root, "title", HsStyle.Step * 2, new RectOffset(HsStyle.Pad, HsStyle.Step * 2, 0, 0));
            bar.gameObject.AddComponent<CanvasRenderer>();
            bar.gameObject.AddComponent<Image>().color = HsStyle.Spruce;
            HsUi.Layout(bar, -1, HsStyle.TitleHeight, 1);
            bar.gameObject.AddComponent<HsDrag>().Window = this;
            if (icon != null)
            {
                var irt = HsUi.Node(bar.transform, "icon");
                irt.gameObject.AddComponent<CanvasRenderer>();
                var raw = irt.gameObject.AddComponent<RawImage>();
                raw.texture = icon;
                raw.color = HsStyle.Birch;
                raw.raycastTarget = false;
                HsUi.Layout(raw, HsStyle.IconSize, HsStyle.IconSize);
            }
            titleText = HsUi.Text(bar.transform, title, HsStyle.SizeHeader, HsStyle.Birch, true, TextAlignmentOptions.MidlineLeft, -1, false);
            help = HsButton.Create(bar.transform, "?", () => Homestead.Help.HelpWindow.Toggle(HelpPages, this), false, HsStyle.CloseSize);
            help.SetTip(KSP.Localization.Localizer.Format("#LOC_Homestead_Help_Tip"));
            HsCloseButton.Create(bar.transform, Close);
            ShowHelp();

            // Tabs
            if (withTabs)
            {
                var tabsWrap = HsUi.Vertical(Root, "tabs", 0, new RectOffset(HsStyle.Pad, HsStyle.Pad, HsStyle.Step, 0));
                var row = HsUi.Horizontal(tabsWrap.transform, "row", HsStyle.Pad);
                HsUi.Layout(row, -1, HsStyle.TabHeight, 1);
                tabsRow = (RectTransform)row.transform;
                HsUi.Box(tabsWrap.transform, "line", HsStyle.Spruce, -1, 1);
                tabsWidth = width - 2 * HsStyle.Pad;
            }

            // Scrolled body, beside it the side column with a scroll of its own
            Transform parent = Root;
            if (side > 0)
            {
                var row = HsUi.Horizontal(Root, "columns", 0);
                row.childAlignment = TextAnchor.UpperLeft;
                HsUi.Layout(row, -1, -1, 1);
                parent = row.transform;
                sideScroll = MakeScroll(parent, "side", out sideSize, out var sideBody);
                sideSize.preferredWidth = sideSize.minWidth = side;
                sideSize.flexibleWidth = 0;
                Side = sideBody;
                var line = HsUi.Box(parent, "line", HsStyle.Spruce, 1);
                line.GetComponent<LayoutElement>().flexibleHeight = 1;
                row.childForceExpandHeight = true;
            }
            scroll = MakeScroll(parent, "scroll", out scrollSize, out var body);
            Body = body;

            Root.gameObject.SetLayerRecursive(5, 0);
            var p = HsPrefs.Get(id);
            Root.anchoredPosition = p.HasValue ? new Vector2(p.Value.x, p.Value.y) : new Vector2(HsStyle.WindowStartX, HsStyle.WindowStartY);
            Root.gameObject.SetActive(false);
        }

        /// <summary>An area as wide as its place, its content scrolled with the wheel or the bar.</summary>
        static ScrollRect MakeScroll(Transform parent, string name, out LayoutElement size, out RectTransform body)
        {
            var srt = HsUi.Node(parent, name);
            var scroll = srt.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = HsStyle.ScrollSpeed;
            scroll.inertia = false;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            size = HsUi.Layout(srt, -1, 100, 1);
            var viewport = HsUi.Node(srt, "viewport");
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = viewport.offsetMax = Vector2.zero;
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<CanvasRenderer>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear;   // the wheel works over empty space too
            scroll.viewport = viewport;
            var content = HsUi.Vertical(viewport, "content", 0,
                new RectOffset(HsStyle.Pad, HsStyle.Pad + (int)HsStyle.ScrollbarWidth, HsStyle.Pad, HsStyle.Pad));
            body = (RectTransform)content.transform;
            body.anchorMin = new Vector2(0, 1);
            body.anchorMax = new Vector2(1, 1);
            body.pivot = new Vector2(0, 1);
            body.anchoredPosition = Vector2.zero;
            body.sizeDelta = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = body;

            var sb = HsUi.Node(srt, "scrollbar");
            sb.anchorMin = new Vector2(1, 0);
            sb.anchorMax = new Vector2(1, 1);
            sb.pivot = new Vector2(1, 1);
            sb.sizeDelta = new Vector2(HsStyle.ScrollbarWidth, 0);
            sb.anchoredPosition = Vector2.zero;
            var slide = HsUi.Node(sb, "slide");
            slide.anchorMin = Vector2.zero;
            slide.anchorMax = Vector2.one;
            slide.offsetMin = slide.offsetMax = Vector2.zero;
            var handle = HsUi.Node(slide, "handle");
            handle.anchorMin = Vector2.zero;
            handle.anchorMax = Vector2.one;
            handle.offsetMin = handle.offsetMax = Vector2.zero;
            handle.gameObject.AddComponent<CanvasRenderer>();
            var himg = handle.gameObject.AddComponent<Image>();
            himg.color = HsStyle.Mist;
            sb.gameObject.AddComponent<CanvasRenderer>();
            sb.gameObject.AddComponent<Image>().color = Color.clear;
            var bar = sb.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.handleRect = handle;
            bar.targetGraphic = himg;
            bar.transition = Selectable.Transition.None;
            scroll.verticalScrollbar = bar;
            return scroll;
        }

        /// <summary>The help pages of what the window shows now, the first there is counts (HelpPlaces); null — it has none.</summary>
        string[] HelpPages => Homestead.Help.Core.HelpPlaces.Of(Id, tab >= 0 && tab < tabs.Count ? tabs[tab].Key : null);

        void ShowHelp() => HsUi.Show(help, HelpPages != null);

        /// <summary>The body at a place: 1 — its top (another page of the same window), 0 — its end.</summary>
        public void ScrollTo(float at) => scroll.verticalNormalizedPosition = at;

        /// <summary>Test (MCP): the «?» of the window pressed — the page the help shows then; «no ?» — the window or its open tab has none.</summary>
        public string McpHelp()
        {
            if (!help.gameObject.activeInHierarchy) return "no ?";
            Homestead.Help.HelpWindow.Toggle(HelpPages, this);
            return Homestead.Help.HelpWindow.McpState().Split('\n')[0];
        }

        /// <summary>The side column scrolled just so far that <paramref name="item"/> of it is seen whole.</summary>
        public void ShowInSide(RectTransform item)
        {
            if (sideScroll == null || item == null) return;
            float room = Side.rect.height - sideScroll.viewport.rect.height;
            if (room <= 0) return;
            var at = Side.InverseTransformPoint(item.TransformPoint(item.rect.center));
            float top = -at.y - item.rect.height / 2, y = Side.anchoredPosition.y;
            if (top < y) y = top - HsStyle.Pad;
            else if (top + item.rect.height > y + sideScroll.viewport.rect.height) y = top + item.rect.height + HsStyle.Pad - sideScroll.viewport.rect.height;
            Side.anchoredPosition = new Vector2(Side.anchoredPosition.x, Mathf.Clamp(y, 0, room));
        }

        public bool Visible
        {
            get => Root != null && Root.gameObject.activeSelf;
            set
            {
                if (Root == null || Root.gameObject.activeSelf == value) return;
                Root.gameObject.SetActive(value);
                if (value)
                {
                    Raise();
                    Clamp();
                    FitHeight();
                }
                else
                {
                    HsTooltip.Instance?.Hide();
                    SavePrefs();
                }
            }
        }

        /// <summary>Over the other windows of the mod: just opened, or asked for again while another lies over it (they are drawn in the order they were made).</summary>
        public void Raise() => Root.SetAsLastSibling();

        public void Close()
        {
            Visible = false;
            Closed?.Invoke();
        }

        public void Destroy()
        {
            if (Root == null) return;
            if (Visible) SavePrefs();
            HsTooltip.Instance?.Hide();
            UnityEngine.Object.Destroy(Root.gameObject);
        }

        /// <param name="key">The tab's word in the table of the help pages (HelpPlaces); null — the window's own page.</param>
        public int AddTab(string label, string key = null)
        {
            if (tabsRow == null) throw new InvalidOperationException($"window «{Id}» was made without tabs");
            int index = tabs.Count;
            var wrap = HsUi.Vertical(tabsRow, "tab", 0);
            wrap.gameObject.AddComponent<CanvasRenderer>();
            wrap.gameObject.AddComponent<Image>().color = Color.clear;
            var t = new Tab
            {
                Key = key,
                Text = HsUi.Text(wrap.transform, label, HsStyle.SizeTable, HsStyle.Lichen, false, TextAlignmentOptions.Midline, -1, false),
            };
            HsUi.Layout(t.Text, -1, HsStyle.TabHeight - HsStyle.TabUnderline, -1);
            t.Wrap = wrap.transform;
            t.Underline = HsUi.Box(wrap.transform, "underline", HsStyle.Wheat, -1, HsStyle.TabUnderline);
            wrap.gameObject.AddComponent<HsClick>().Click = () => SelectTab(index);
            tabs.Add(t);
            return index;
        }

        /// <summary>Tabs whose names do not fit whole in one row go into two or more, as even as they come: the colonies window in flight has twelve, and squeezed names could not be read. Done
        /// once the window is shown: a text not shown yet does not know its width.</summary>
        void FlowTabs()
        {
            if (!withTabs || tabsFlowed == tabs.Count) return;
            tabsFlowed = tabs.Count;
            var need = tabs.Select(t => LayoutUtility.GetPreferredWidth(t.Text.rectTransform) + 1 + HsStyle.Pad).ToList();
            float all = need.Sum();
            tabRows = Mathf.Max(1, Mathf.CeilToInt((all - HsStyle.Pad) / tabsWidth));
            if (tabRows == 1) return;
            var row = tabsRow;
            float used = 0;
            int n = 1;
            for (int i = 0; i < tabs.Count; i++)
            {
                // the next row begins where this one has its share of the names
                if (n < tabRows && used + need[i] / 2 > all * n / tabRows)
                {
                    var next = HsUi.Horizontal(tabsRow.parent, "row", HsStyle.Pad);
                    HsUi.Layout(next, -1, HsStyle.TabHeight, 1);
                    next.transform.SetSiblingIndex(row.GetSiblingIndex() + 1);   // above the line
                    row = (RectTransform)next.transform;
                    n++;
                }
                used += need[i];
                if (n > 1) tabs[i].Wrap.SetParent(row, false);
            }
        }

        public int CurrentTab => tab;

        public void SelectTab(int index)
        {
            if (index < 0 || index >= tabs.Count) index = 0;
            tab = index;
            for (int i = 0; i < tabs.Count; i++)
            {
                HsUi.Set(tabs[i].Text, tabs[i].Text.text, i == tab ? HsStyle.Birch : HsStyle.Lichen);
                tabs[i].Underline.color = i == tab ? HsStyle.Wheat : Color.clear;
            }
            ShowHelp();
            TabChanged?.Invoke(tab);
            scroll.verticalNormalizedPosition = 1;
            FitHeight();
        }

        public int SavedTab => HsPrefs.Get(Id)?.tab ?? 0;

        /// <summary>The body as tall as its content, but the window not above 70 % of the screen; past it, a scroll bar.
        /// Fitted now and again in the next frames: right after a text or a tab is switched on, its width is not laid out
        /// yet and wrapped text reports a height several times too large (seen in the game).</summary>
        public void FitHeight()
        {
            if (Root == null) return;
            refit.Frames = HsRefit.Again;
            FitNow();
        }

        internal void FitNow()
        {
            if (Root == null || !Root.gameObject.activeInHierarchy) return;
            FlowTabs();
            LayoutRebuilder.ForceRebuildLayoutImmediate(Body);
            float want = LayoutUtility.GetPreferredHeight(Body);
            if (Side != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(Side);
                want = Mathf.Max(want, LayoutUtility.GetPreferredHeight(Side));
            }
            float scale = HsCanvas.Get()?.Scale ?? 1;
            float other = HsStyle.TitleHeight + (withTabs ? HsStyle.TabHeight * tabRows + HsStyle.Step + 1 : 0);
            float max = Mathf.Max(HsStyle.MinBodyHeight, Screen.height / Mathf.Max(0.1f, scale) * HsStyle.MaxHeightShare - other);
            float h = Mathf.Min(want, max);
            if (Mathf.Abs(scrollSize.preferredHeight - h) > 0.5f)
            {
                scrollSize.preferredHeight = scrollSize.minHeight = h;
                if (sideSize != null) sideSize.preferredHeight = sideSize.minHeight = h;
            }
        }

        public void Moved()
        {
            Clamp();
            SavePrefs();
        }

        /// <summary>Keep the title bar on the screen.</summary>
        void Clamp()
        {
            float scale = HsCanvas.Get()?.Scale ?? 1;
            float w = Screen.width / scale, h = Screen.height / scale;
            var p = Root.anchoredPosition;
            float width = Root.rect.width > 0 ? Root.rect.width : HsStyle.FinanceWidth;
            p.x = Mathf.Clamp(p.x, -width + HsStyle.KeepOnScreen, w - HsStyle.KeepOnScreen);
            p.y = Mathf.Clamp(p.y, -h + HsStyle.TitleHeight, 0);
            Root.anchoredPosition = p;
        }

        void SavePrefs() => HsPrefs.Set(Id, Root.anchoredPosition.x, Root.anchoredPosition.y, Math.Max(0, tab));
    }

    /// <summary>Fits the window's height again for a few frames after a change (<see cref="HsWindow.FitHeight"/>).</summary>
    public class HsRefit : MonoBehaviour
    {
        public const int Again = 3;
        public HsWindow Window;
        public int Frames;

        void LateUpdate()
        {
            if (Frames <= 0) return;
            Frames--;
            Window?.FitNow();
        }
    }

    /// <summary>Drags the window by its title bar.</summary>
    public class HsDrag : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public HsWindow Window;

        public void OnBeginDrag(PointerEventData e) { }

        public void OnDrag(PointerEventData e)
        {
            float scale = HsCanvas.Get()?.Scale ?? 1;
            Window.Root.anchoredPosition += e.delta / Mathf.Max(0.1f, scale);
        }

        public void OnEndDrag(PointerEventData e) => Window.Moved();
    }

    /// <summary>A click on an object without a button look (tabs).</summary>
    public class HsClick : MonoBehaviour, IPointerClickHandler
    {
        public Action Click;

        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) Click?.Invoke();
        }
    }

    /// <summary>
    /// The «×» at the right of a title bar: a square button with a cross drawn from a texture made here, not a glyph — a text
    /// follows the text rules, and a «×» squeezed by a button's padding was cut to nothing by the «...» of a narrow text
    /// (Homestead 0.8.27, player's screenshot 2026-11-14: «no close cross in our windows»).
    /// </summary>
    public class HsCloseButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        Image back;
        Action click;
        static Texture2D cross;

        public static HsCloseButton Create(Transform parent, Action onClick)
        {
            var rt = HsUi.Node(parent, "close");
            rt.gameObject.AddComponent<CanvasRenderer>();
            var b = rt.gameObject.AddComponent<HsCloseButton>();
            b.back = rt.gameObject.AddComponent<Image>();
            b.back.color = HsStyle.Spruce;
            b.click = onClick;
            HsUi.Layout(rt, HsStyle.CloseSize, HsStyle.CloseSize);
            var c = HsUi.Node(rt, "cross");
            c.anchorMin = c.anchorMax = c.pivot = new Vector2(0.5f, 0.5f);
            c.sizeDelta = new Vector2(HsStyle.CloseCross, HsStyle.CloseCross);
            c.anchoredPosition = Vector2.zero;
            c.gameObject.AddComponent<CanvasRenderer>();
            var img = c.gameObject.AddComponent<RawImage>();
            img.texture = Cross;
            img.color = HsStyle.Birch;
            img.raycastTarget = false;
            return b;
        }

        /// <summary>A white cross; where its strokes' centre lines end: 5 of 32 texels from the edge (the clear edge is ~2.8).</summary>
        public static Texture2D Cross => cross != null ? cross : cross = Stroke("HomesteadCloseCross", 5, 5, 27, 27, 5, 27, 27, 5);

        /// <summary>A white drawing of straight strokes on a clear square of 32 texels, its edges smoothed; tinted by the image showing it.</summary>
        /// <param name="segments">x, y from the lower left corner to x, y — four numbers a stroke.</param>
        public static Texture2D Stroke(string name, params float[] segments)
        {
            const int n = 32;
            const float half = 1.7f;   // half the stroke, texels
            var made = new Texture2D(n, n, TextureFormat.RGBA32, true)
            {
                name = name,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontUnloadUnusedAsset,
            };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = float.MaxValue;
                    for (int i = 0; i + 3 < segments.Length; i += 4)
                        d = Mathf.Min(d, Segment(x + 0.5f, y + 0.5f, segments[i], segments[i + 1], segments[i + 2], segments[i + 3]));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(half + 0.5f - d) * 255));
                }
            made.SetPixels32(px);
            made.Apply(true, true);
            return made;
        }

        /// <summary>Distance from a point to a segment.</summary>
        static float Segment(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            float t = Mathf.Clamp01(((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy));
            float ex = ax + t * dx - px, ey = ay + t * dy - py;
            return Mathf.Sqrt(ex * ex + ey * ey);
        }

        public void OnPointerEnter(PointerEventData e) => back.color = HsStyle.SpruceHover;

        public void OnPointerExit(PointerEventData e) => back.color = HsStyle.Spruce;

        void OnDisable()
        {
            if (back != null) back.color = HsStyle.Spruce;
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            try
            {
                click?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Homestead] window close failed: {ex}");
            }
        }
    }

    /// <summary>While the pointer is over the window: no clicks on buildings, parts or the map, no camera wheel.</summary>
    public class HsWindowLock : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        const ControlTypes Locks = ControlTypes.KSC_FACILITIES | ControlTypes.CAMERACONTROLS | ControlTypes.TWEAKABLES_ANYCONTROL
                                   | ControlTypes.VESSEL_SWITCHING | ControlTypes.EDITOR_ICON_HOVER | ControlTypes.EDITOR_ICON_PICK
                                   | ControlTypes.EDITOR_PAD_PICK_PLACE | ControlTypes.EDITOR_PAD_PICK_COPY
                                   | ControlTypes.EDITOR_GIZMO_TOOLS | ControlTypes.EDITOR_ROOT_REFLOW
                                   | ControlTypes.MAP_UI | ControlTypes.TARGETING | ControlTypes.MANNODE_ADDEDIT
                                   | ControlTypes.MANNODE_DELETE | ControlTypes.TRACKINGSTATION_UI;
        string id;
        bool locked;

        void Awake() => id = "HomesteadWindow" + gameObject.GetInstanceID();

        public void OnPointerEnter(PointerEventData e)
        {
            if (locked) return;
            InputLockManager.SetControlLock(Locks, id);
            locked = true;
        }

        public void OnPointerExit(PointerEventData e) => Unlock();

        void OnDisable() => Unlock();

        void OnDestroy() => Unlock();

        void Unlock()
        {
            if (!locked) return;
            InputLockManager.RemoveControlLock(id);
            locked = false;
        }
    }

    /// <summary>Window positions and tabs: GameData/Homestead/PluginData/Windows.cfg (not the save; ModuleManager skips
    /// PluginData).</summary>
    public static class HsPrefs
    {
        static ConfigNode root;
        static string FilePath => Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "Homestead", "PluginData", "Windows.cfg");

        static ConfigNode Root
        {
            get
            {
                if (root != null) return root;
                try
                {
                    root = File.Exists(FilePath) ? ConfigNode.Load(FilePath) : null;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Homestead] window settings not read ({FilePath}): {e.Message}");
                }
                return root ?? (root = new ConfigNode());
            }
        }

        public static (float x, float y, int tab)? Get(string id)
        {
            foreach (var n in Root.GetNodes("WINDOW"))
            {
                if (n.GetValue("id") != id) continue;
                float x = 0, y = 0;
                int tab = 0;
                if (!n.TryGetValue("x", ref x) || !n.TryGetValue("y", ref y)) return null;
                n.TryGetValue("tab", ref tab);
                return (x, y, tab);
            }
            return null;
        }

        /// <summary>A text a window keeps beside its place (the help — its last page); null — none.</summary>
        public static string GetText(string id, string key) =>
            Root.GetNodes("WINDOW").FirstOrDefault(n => n.GetValue("id") == id)?.GetValue(key);

        /// <summary>Kept in memory; written to the file with the window's place (<see cref="Set"/>, as the window closes).</summary>
        public static void SetText(string id, string key, string value) => Node(id).SetValue(key, value, true);

        static ConfigNode Node(string id)
        {
            var node = Root.GetNodes("WINDOW").LastOrDefault(n => n.GetValue("id") == id);
            if (node != null) return node;
            node = Root.AddNode("WINDOW");
            node.AddValue("id", id);
            return node;
        }

        public static void Set(string id, float x, float y, int tab)
        {
            var node = Node(id);
            node.SetValue("x", x.ToString("0", CultureInfo.InvariantCulture), true);
            node.SetValue("y", y.ToString("0", CultureInfo.InvariantCulture), true);
            node.SetValue("tab", tab, true);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                Root.Save(FilePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] window settings not saved ({FilePath}): {e.Message}");
            }
        }
    }
}
