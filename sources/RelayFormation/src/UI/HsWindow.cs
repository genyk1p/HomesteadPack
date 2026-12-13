// Copied from FlightSheet 0.4.3 (KSPMods/FlightSheet/src/UI; there from Homestead 0.8.41, same author, GPL v3): the window kit of the
// Homestead windows, so this mod looks like them and does not need Homestead. A fix to the kit belongs in all copies
// (Homestead, NearbyTransfer, FlightSheet, ScanChecklist, LauncherRating, RelayFormation).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RelayFormation.UI
{
    /// <summary>
    /// A window of the Homestead interface (todo/homestead-ui-design.md, «Составные части»): Pine, no frame; a Spruce
    /// title bar of 28 with the mod's icon and the name, dragged by it, closed by «×»; a row of tabs (a window of one
    /// page has none); the body scrolls
    /// past 70 % of the screen. Position and tab are kept in GameData/RelayFormation/PluginData/Windows.cfg, never in the save.
    /// While the pointer is over it, clicks and the wheel do not reach the scene.
    /// </summary>
    public class HsWindow
    {
        public readonly string Id;
        public readonly RectTransform Root;
        /// <summary>The scrolled body: tabs put their content here.</summary>
        public readonly RectTransform Body;
        public Action Closed;
        /// <summary>Only in this copy: called after the player dragged the window (its place is kept from then on).</summary>
        public Action MovedByPlayer;

        readonly RectTransform tabsRow;
        readonly bool withTabs;
        readonly LayoutElement scrollSize;
        readonly ScrollRect scroll;
        readonly HsRefit refit;
        readonly List<Tab> tabs = new List<Tab>();
        int tab = -1;
        public Action<int> TabChanged;

        sealed class Tab
        {
            public TextMeshProUGUI Text;
            public Image Underline;
        }

        /// <param name="withTabs">false — a window of one page (the start window): no row of tabs.</param>
        public HsWindow(string id, string title, Texture icon, float width, bool withTabs = true)
        {
            this.withTabs = withTabs;
            Id = id;
            var canvas = HsCanvas.Get();
            Root = HsUi.Node(canvas.Root, "RelayFormationWindow_" + id);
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
            HsUi.Text(bar.transform, title, HsStyle.SizeHeader, HsStyle.Birch, true, TextAlignmentOptions.MidlineLeft, -1, false);
            HsCloseButton.Create(bar.transform, Close);

            // Tabs
            if (withTabs)
            {
                var tabsWrap = HsUi.Vertical(Root, "tabs", 0, new RectOffset(HsStyle.Pad, HsStyle.Pad, HsStyle.Step, 0));
                var row = HsUi.Horizontal(tabsWrap.transform, "row", HsStyle.Pad);
                HsUi.Layout(row, -1, HsStyle.TabHeight, 1);
                tabsRow = (RectTransform)row.transform;
                HsUi.Box(tabsWrap.transform, "line", HsStyle.Spruce, -1, 1);
            }

            // Scrolled body
            var srt = HsUi.Node(Root, "scroll");
            scroll = srt.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = HsStyle.ScrollSpeed;
            scroll.inertia = false;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            scrollSize = HsUi.Layout(srt, -1, 100, 1);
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
            Body = (RectTransform)content.transform;
            Body.anchorMin = new Vector2(0, 1);
            Body.anchorMax = new Vector2(1, 1);
            Body.pivot = new Vector2(0, 1);
            Body.anchoredPosition = Vector2.zero;
            Body.sizeDelta = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = Body;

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
            var bar2 = sb.gameObject.AddComponent<Scrollbar>();
            bar2.direction = Scrollbar.Direction.BottomToTop;
            bar2.handleRect = handle;
            bar2.targetGraphic = himg;
            bar2.transition = Selectable.Transition.None;
            scroll.verticalScrollbar = bar2;

            Root.gameObject.SetLayerRecursive(5, 0);
            var p = HsPrefs.Get(id);
            Root.anchoredPosition = p.HasValue ? new Vector2(p.Value.x, p.Value.y) : new Vector2(HsStyle.WindowStartX, HsStyle.WindowStartY);
            Root.gameObject.SetActive(false);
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

        public int AddTab(string label)
        {
            if (tabsRow == null) throw new InvalidOperationException($"window «{Id}» was made without tabs");
            int index = tabs.Count;
            var wrap = HsUi.Vertical(tabsRow, "tab", 0);
            wrap.gameObject.AddComponent<CanvasRenderer>();
            wrap.gameObject.AddComponent<Image>().color = Color.clear;
            var t = new Tab
            {
                Text = HsUi.Text(wrap.transform, label, HsStyle.SizeTable, HsStyle.Lichen, false, TextAlignmentOptions.Midline, -1, false),
            };
            HsUi.Layout(t.Text, -1, HsStyle.TabHeight - HsStyle.TabUnderline, -1);
            t.Underline = HsUi.Box(wrap.transform, "underline", HsStyle.Wheat, -1, HsStyle.TabUnderline);
            wrap.gameObject.AddComponent<HsClick>().Click = () => SelectTab(index);
            tabs.Add(t);
            return index;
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
            LayoutRebuilder.ForceRebuildLayoutImmediate(Body);
            float want = LayoutUtility.GetPreferredHeight(Body);
            float scale = HsCanvas.Get()?.Scale ?? 1;
            float other = HsStyle.TitleHeight + (withTabs ? HsStyle.TabHeight + HsStyle.Step + 1 : 0);
            float max = Mathf.Max(HsStyle.MinBodyHeight, Screen.height / Mathf.Max(0.1f, scale) * HsStyle.MaxHeightShare - other);
            float h = Mathf.Min(want, max);
            if (Mathf.Abs(scrollSize.preferredHeight - h) > 0.5f)
            {
                scrollSize.preferredHeight = h;
                scrollSize.minHeight = h;
            }
        }

        /// <summary>The player dragged the window by its title bar (HsDrag).</summary>
        public void Moved()
        {
            Clamp();
            SavePrefs();
            MovedByPlayer?.Invoke();
        }

        /// <summary>Only in this copy: put the window at a place of the mod's choice (under Kerbal Engineer's window), kept on
        /// the screen; not a move by the player.</summary>
        public void PlaceAt(Vector2 anchored)
        {
            if (Root == null) return;
            Root.anchoredPosition = anchored;
            Clamp();
        }

        /// <summary>Keep the title bar on the screen.</summary>
        void Clamp()
        {
            float scale = HsCanvas.Get()?.Scale ?? 1;
            float w = Screen.width / scale, h = Screen.height / scale;
            var p = Root.anchoredPosition;
            float width = Root.rect.width > 0 ? Root.rect.width : HsStyle.WindowWidth;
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

        /// <summary>A white cross on a clear square, its edges smoothed; tinted by the image showing it.</summary>
        public static Texture2D Cross
        {
            get
            {
                if (cross != null) return cross;
                const int n = 32;
                const float half = 1.7f, margin = 5f;   // half the stroke; where its centre line ends (the clear edge is ~2.8), texels
                cross = new Texture2D(n, n, TextureFormat.RGBA32, true)
                {
                    name = "RelayFormationCloseCross",
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.DontUnloadUnusedAsset,
                };
                var px = new Color32[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float d = Mathf.Min(Segment(x + 0.5f, y + 0.5f, margin, margin, n - margin, n - margin),
                            Segment(x + 0.5f, y + 0.5f, margin, n - margin, n - margin, margin));
                        px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(half + 0.5f - d) * 255));
                    }
                cross.SetPixels32(px);
                cross.Apply(true, true);
                return cross;
            }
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
                Debug.LogError($"[RelayFormation] window close failed: {ex}");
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

        void Awake() => id = "RelayFormationWindow" + gameObject.GetInstanceID();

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

    /// <summary>Window positions and tabs: GameData/RelayFormation/PluginData/Windows.cfg (not the save; ModuleManager skips
    /// PluginData). Other values of a window too (Value / SetValue, as in FlightSheet's copy; here the body, open, moved).</summary>
    public static class HsPrefs
    {
        static ConfigNode root;
        static string FilePath => Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "RelayFormation", "PluginData", "Windows.cfg");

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
                    Debug.LogWarning($"[RelayFormation] window settings not read ({FilePath}): {e.Message}");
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

        /// <summary>A value of the window kept with its position (RelayFormation: the chosen body, moved by the player); null when none.</summary>
        public static string Value(string id, string key)
        {
            foreach (var n in Root.GetNodes("WINDOW"))
                if (n.GetValue("id") == id) return n.GetValue(key);
            return null;
        }

        public static void SetValue(string id, string key, string value)
        {
            Node(id).SetValue(key, value ?? "", true);
            Save();
        }

        static ConfigNode Node(string id)
        {
            foreach (var n in Root.GetNodes("WINDOW"))
                if (n.GetValue("id") == id) return n;
            var node = Root.AddNode("WINDOW");
            node.AddValue("id", id);
            return node;
        }

        public static void Set(string id, float x, float y, int tab)
        {
            var node = Node(id);
            node.SetValue("x", x.ToString("0", CultureInfo.InvariantCulture), true);
            node.SetValue("y", y.ToString("0", CultureInfo.InvariantCulture), true);
            node.SetValue("tab", tab, true);
            Save();
        }

        static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                Root.Save(FilePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[RelayFormation] window settings not saved ({FilePath}): {e.Message}");
            }
        }
    }
}
