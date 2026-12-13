using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Homestead.UI
{
    /// <summary>
    /// A drop-down list over the windows (todo/homestead-ui-design.md, «Составные части»; first user — the crew of a launch,
    /// todo/crew-picker-tz.md): opened under a button, as wide as it but not narrower than HsStyle.DropdownMinWidth; a pick runs the action and closes the list, a click
    /// anywhere past the list closes it without a pick (a clear cover over the whole screen takes that click, so nothing
    /// under it — a building of the space center, the window itself — gets it). Rows of a button's height: a text on the
    /// left, a quiet note on the right; the row of the value now is Wheat. A long list scrolls; near the bottom of the screen
    /// it opens upwards. One list at a time; it closes itself when its button is gone or switched off (window closed, scene
    /// changed).
    /// </summary>
    public class HsDropdown : MonoBehaviour
    {
        public struct Item
        {
            public string Text;
            /// <summary>The right column, Lichen; may be empty.</summary>
            public string Note;
            /// <summary>The value now (Wheat).</summary>
            public bool Current;
        }

        static HsDropdown open;
        RectTransform under;
        Action<int> pick;
        /// <summary>The items' texts: the log and the message of a failed pick name the item.</summary>
        string[] texts;

        /// <summary>Is a list of this button open now (a click on the button itself never reaches it while open — the cover
        /// takes it).</summary>
        public static bool IsOpenUnder(RectTransform button) => open != null && open.under == button;

        public static void Close()
        {
            if (open == null) return;
            var go = open.gameObject;
            open = null;
            Destroy(go);
        }

        /// <summary>Open a list under <paramref name="button"/>; <paramref name="pick"/> gets the index of the chosen item.</summary>
        public static void Open(RectTransform button, IList<Item> items, Action<int> pick)
        {
            Close();
            var canvas = HsCanvas.Get();
            if (canvas == null || button == null || items == null || items.Count == 0)
            {
                Debug.LogWarning($"[Homestead] drop-down not opened: canvas {(canvas != null ? "ok" : "none")}, button " +
                                 $"{(button != null ? "ok" : "none")}, items {items?.Count ?? 0}");
                return;
            }

            var cover = HsUi.Node(canvas.Root, "HomesteadDropdown");
            cover.anchorMin = Vector2.zero;
            cover.anchorMax = Vector2.one;
            cover.offsetMin = cover.offsetMax = Vector2.zero;
            cover.gameObject.AddComponent<CanvasRenderer>();
            cover.gameObject.AddComponent<Image>().color = Color.clear;
            cover.gameObject.AddComponent<HsClick>().Click = Close;
            cover.gameObject.AddComponent<HsWindowLock>();   // a click past the list does not reach the space center
            var dd = cover.gameObject.AddComponent<HsDropdown>();
            dd.under = button;
            dd.pick = pick;
            dd.texts = items.Select(i => i.Text).ToArray();
            open = dd;
            try
            {
                dd.Fill(cover, button, items);
            }
            catch
            {
                Close();   // not a clear cover over the screen eating the next click
                throw;
            }
        }

        void Fill(RectTransform cover, RectTransform button, IList<Item> items)
        {
            // Where: the button's corners in the cover's own units (the cover is the whole canvas, scale included).
            var corners = new Vector3[4];
            button.GetWorldCorners(corners);   // bottom left, top left, top right, bottom right
            Vector2 bl = cover.InverseTransformPoint(corners[0]);
            Vector2 tl = cover.InverseTransformPoint(corners[1]);
            Vector2 br = cover.InverseTransformPoint(corners[3]);
            var area = cover.rect;
            float width = Mathf.Max(HsStyle.DropdownMinWidth, br.x - bl.x);
            float want = items.Count * HsStyle.DropdownRow + 2;
            float below = bl.y - area.yMin, above = area.yMax - tl.y;
            bool up = want > below && above > below;
            float height = Mathf.Min(want, HsStyle.DropdownMaxHeight, Mathf.Max(HsStyle.DropdownRow * 3, up ? above : below));

            var panel = HsUi.Node(cover, "list");
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0, up ? 0 : 1);
            panel.sizeDelta = new Vector2(width, height);
            panel.anchoredPosition = new Vector2(Mathf.Clamp(bl.x, area.xMin, area.xMax - width), up ? tl.y : bl.y);
            panel.gameObject.AddComponent<CanvasRenderer>();
            panel.gameObject.AddComponent<Image>().color = HsStyle.Lichen;   // a frame of 1 around the Spruce list
            // A click on the list but not on a row (the frame, the scroll bar's track) would go up to the cover and close the
            // list: this handler takes it and does nothing.
            panel.gameObject.AddComponent<HsClick>();
            var inner = HsUi.Node(panel, "inner");
            inner.anchorMin = Vector2.zero;
            inner.anchorMax = Vector2.one;
            inner.offsetMin = Vector2.one;
            inner.offsetMax = -Vector2.one;
            inner.gameObject.AddComponent<CanvasRenderer>();
            inner.gameObject.AddComponent<Image>().color = HsStyle.Spruce;   // the wheel scrolls over any part of the list

            var scroll = inner.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = HsStyle.ScrollSpeed;
            scroll.inertia = false;
            var viewport = HsUi.Node(inner, "viewport");
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = viewport.offsetMax = Vector2.zero;
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = viewport;
            bool scrolls = want > height;
            var content = HsUi.Vertical(viewport, "content", 0, new RectOffset(0, scrolls ? (int)HsStyle.ScrollbarWidth : 0, 0, 0));
            var crt = (RectTransform)content.transform;
            crt.anchorMin = new Vector2(0, 1);
            crt.anchorMax = new Vector2(1, 1);
            crt.pivot = new Vector2(0, 1);
            crt.anchoredPosition = Vector2.zero;
            crt.sizeDelta = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = crt;
            if (scrolls) scroll.verticalScrollbar = Bar(inner);

            int currentAt = -1;
            for (int i = 0; i < items.Count; i++)
            {
                HsDropdownRow.Create(crt, items[i], i, this);
                if (items[i].Current && currentAt < 0) currentAt = i;
            }
            cover.gameObject.SetLayerRecursive(5, 0);
            // The value now in sight: a long list opens scrolled to it.
            if (scrolls && currentAt > 0)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(crt);
                float top = currentAt * HsStyle.DropdownRow, room = want - height;
                scroll.verticalNormalizedPosition = Mathf.Clamp01(1 - Mathf.Min(top, room) / Mathf.Max(1, room));
            }
        }

        static Scrollbar Bar(RectTransform host)
        {
            var sb = HsUi.Node(host, "scrollbar");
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
            return bar;
        }

        internal void Picked(int index)
        {
            var action = pick;
            Close();
            try
            {
                action?.Invoke(index);
            }
            catch (Exception e)
            {
                string what = texts != null && index >= 0 && index < texts.Length ? texts[index] : index.ToString();
                Debug.LogError($"[Homestead] drop-down pick «{what}» (item {index}) failed: {e}");
                ScreenMessages.PostScreenMessage(KSP.Localization.Localizer.Format("#LOC_Homestead_UI_ActionFailed", what),
                    8f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        void Update()
        {
            // The button's window closed or the scene changed: the list must not stay over the next screen.
            if (under == null || !under.gameObject.activeInHierarchy) Close();
        }

        void OnDestroy()
        {
            if (open == this) open = null;
        }
    }

    /// <summary>A row of a drop-down list: text, note; SpruceHover under the pointer; a click picks it.</summary>
    public class HsDropdownRow : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        Image back;
        int index;
        HsDropdown list;

        public static void Create(Transform parent, HsDropdown.Item item, int index, HsDropdown list)
        {
            var h = HsUi.Horizontal(parent, "item", HsStyle.ColGap, new RectOffset(HsStyle.Step * 2, HsStyle.Step * 2, 0, 0));
            h.gameObject.AddComponent<CanvasRenderer>();
            var row = h.gameObject.AddComponent<HsDropdownRow>();
            row.back = h.gameObject.AddComponent<Image>();
            row.back.color = HsStyle.Spruce;
            row.index = index;
            row.list = list;
            HsUi.Layout(h, -1, HsStyle.DropdownRow, 1);
            HsUi.Text(h.transform, item.Text, HsStyle.SizeTable, item.Current ? HsStyle.Wheat : HsStyle.Birch, false,
                TMPro.TextAlignmentOptions.MidlineLeft, -1, false);
            if (!string.IsNullOrEmpty(item.Note))
                HsUi.Text(h.transform, item.Note, HsStyle.SizeLabel, HsStyle.Lichen, false, TMPro.TextAlignmentOptions.MidlineRight,
                    HsStyle.DropdownNoteWidth, false);
        }

        public void OnPointerEnter(PointerEventData e) => back.color = HsStyle.SpruceHover;

        public void OnPointerExit(PointerEventData e) => back.color = HsStyle.Spruce;

        public void OnPointerClick(PointerEventData e)
        {
            // a drag of the list (scroll) is not a pick
            if (e.button != PointerEventData.InputButton.Left || e.dragging) return;
            list.Picked(index);
        }
    }
}
