// Copied from FlightSheet 0.4.3 (KSPMods/FlightSheet/src/UI; there from Homestead 0.8.41, same author, GPL v3): the window kit of the
// Homestead windows, so this mod looks like them and does not need Homestead. A fix to the kit belongs in all copies
// (Homestead, NearbyTransfer, FlightSheet, ScanChecklist, LauncherRating, RelayFormation).
using KSP.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RelayFormation.UI
{
    /// <summary>
    /// The canvas of the new Homestead windows: own Canvas under the game's UIMasterController, as KsmGui of Kerbalism
    /// (Unlicense) does it (todo/homestead-ui-design.md, «Чем рисовать»): the game's UI camera, layer 5, scale = the game's
    /// «UI scale» and follows its change. Lives as long as the UIMasterController (the whole game).
    /// </summary>
    public class HsCanvas : MonoBehaviour
    {
        static HsCanvas instance;

        public RectTransform Root { get; private set; }
        public Canvas Canvas { get; private set; }
        CanvasScaler scaler;

        /// <summary>The canvas; created on first use. Null before the game's UI exists (main menu loading).</summary>
        public static HsCanvas Get()
        {
            if (instance != null) return instance;
            if (UIMasterController.Instance == null) return null;
            instance = UIMasterController.Instance.gameObject.GetComponent<HsCanvas>()
                       ?? UIMasterController.Instance.gameObject.AddComponent<HsCanvas>();
            return instance;
        }

        public float Scale => scaler != null ? scaler.scaleFactor : 1;

        void Awake()
        {
            var go = new GameObject("RelayFormationCanvas");
            Root = go.AddComponent<RectTransform>();
            Canvas = go.AddComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceCamera;
            Canvas.pixelPerfect = false;
            Canvas.worldCamera = UIMasterController.Instance.uiCamera;
            Canvas.sortingLayerName = "ScreenMessages";
            Canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal
                                              | AdditionalCanvasShaderChannels.Tangent;
            Canvas.planeDistance = 475f;
            scaler = go.AddComponent<CanvasScaler>();
            scaler.scaleFactor = GameSettings.UI_SCALE;
            go.AddComponent<GraphicRaycaster>();
            var group = go.AddComponent<CanvasGroup>();
            group.alpha = 1;
            group.blocksRaycasts = true;
            group.interactable = true;
            Root.SetParent(UIMasterController.Instance.transform, false);
            go.SetLayerRecursive(5, 0);
            Canvas.ForceUpdateCanvases();
            GameEvents.onUIScaleChange.Add(OnScaleChange);

            HsTooltip.Create(UIMasterController.Instance.tooltipCanvas.transform);
        }

        void OnDestroy()
        {
            GameEvents.onUIScaleChange.Remove(OnScaleChange);
            if (instance == this) instance = null;
        }

        void OnScaleChange()
        {
            if (scaler != null) scaler.scaleFactor = GameSettings.UI_SCALE;
        }
    }

    /// <summary>The one tooltip of the new windows: Spruce background, 12 Birch text, 300 wide (wrapped), follows the pointer.</summary>
    public class HsTooltip : MonoBehaviour
    {
        public static HsTooltip Instance { get; private set; }
        RectTransform top;
        TextMeshProUGUI text;
        bool visible;

        public static void Create(Transform parent)
        {
            if (Instance != null) return;
            var go = new GameObject("RelayFormationTooltip");
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.pivot = new Vector2(0, 0);
            rt.sizeDelta = new Vector2(HsStyle.TooltipWidth, 0);
            go.AddComponent<CanvasRenderer>();
            var bg = go.AddComponent<Image>();
            bg.color = HsStyle.Spruce;
            bg.raycastTarget = false;
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(HsStyle.Step * 2, HsStyle.Step * 2, HsStyle.Step, HsStyle.Step);
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = v.childForceExpandHeight = false;
            var fit = go.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var tgo = new GameObject("text");
            tgo.AddComponent<RectTransform>().SetParent(rt, false);
            tgo.AddComponent<CanvasRenderer>();
            var t = tgo.AddComponent<TextMeshProUGUI>();
            t.font = HsStyle.Font;
            t.fontSize = HsStyle.SizeLabel;
            t.color = HsStyle.Birch;
            t.raycastTarget = false;
            t.enableWordWrapping = true;
            t.alignment = TextAlignmentOptions.TopLeft;

            go.SetLayerRecursive(5, 0);
            var tip = go.AddComponent<HsTooltip>();
            tip.top = rt;
            tip.text = t;
            Instance = tip;
            go.SetActive(false);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Show(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            gameObject.SetActive(true);
            text.text = s;
            LayoutRebuilder.ForceRebuildLayoutImmediate(top);
            visible = true;
            Follow();
        }

        public void Hide()
        {
            gameObject.SetActive(false);
            visible = false;
        }

        void Update()
        {
            if (visible) Follow();
        }

        /// <summary>Over the pointer; no room there — under it; none there either (a long hint, a big scale) — as high as it fits: a text is never cut by the edge of the screen.</summary>
        void Follow()
        {
            var screen = ((RectTransform)top.parent).rect;
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)top.parent, Input.mousePosition, UIMasterController.Instance.uiCamera, out Vector2 at);
            float w = top.rect.width, h = top.rect.height, x = Mathf.Max(screen.xMin, Mathf.Min(at.x - w / 2, screen.xMax - w)), y = at.y + 15;
            if (y + h > screen.yMax) y = at.y - 25 - h >= screen.yMin ? at.y - 25 - h : screen.yMax - h;
            top.localPosition = new Vector3(x, y, 0);
        }
    }

    /// <summary>Shows a tooltip while the pointer is over this object; the text may change while shown.</summary>
    public class HsTooltipArea : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        string text;
        bool over;

        public string Text
        {
            get => text;
            set
            {
                if (text == value) return;
                text = value;
                if (over)
                {
                    if (string.IsNullOrEmpty(text)) HsTooltip.Instance?.Hide();
                    else HsTooltip.Instance?.Show(text);
                }
            }
        }

        public void OnPointerEnter(PointerEventData e)
        {
            over = true;
            if (!string.IsNullOrEmpty(text)) HsTooltip.Instance?.Show(text);
        }

        public void OnPointerExit(PointerEventData e)
        {
            over = false;
            HsTooltip.Instance?.Hide();
        }

        void OnDisable()
        {
            if (over) HsTooltip.Instance?.Hide();
            over = false;
        }
    }
}
