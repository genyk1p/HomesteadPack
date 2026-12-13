// Copied from FlightSheet 0.4.3 (KSPMods/FlightSheet/src/UI; there from Homestead 0.8.41, same author, GPL v3): the window kit of the
// Homestead windows, so this mod looks like them and does not need Homestead. A fix to the kit belongs in all copies
// (Homestead, NearbyTransfer, FlightSheet, ScanChecklist, LauncherRating).
using System;
using LauncherRating.UI.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LauncherRating.UI
{
    /// <summary>
    /// Builders of the parts of the new Homestead windows (todo/homestead-ui-design.md, «Составные части»): uGUI made by
    /// code, the way KsmGui of Kerbalism does it. Colours, font sizes, gaps and the parts' sizes come from <see cref="HsStyle"/>.
    /// </summary>
    public static class HsUi
    {
        public static RectTransform Node(Transform parent, string name)
        {
            var go = new GameObject(name);
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            go.layer = 5;
            return rt;
        }

        public static LayoutElement Layout(Component c, float width = -1, float height = -1, float flexWidth = -1,
                                           float minHeight = -1)
        {
            var le = c.gameObject.GetComponent<LayoutElement>() ?? c.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = width;
            le.minWidth = width;
            le.preferredHeight = height;
            le.minHeight = minHeight >= 0 ? minHeight : height;
            le.flexibleWidth = flexWidth;
            return le;
        }

        public static VerticalLayoutGroup Vertical(Transform parent, string name, float spacing = 0, RectOffset pad = null)
        {
            var rt = Node(parent, name);
            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing;
            v.padding = pad ?? new RectOffset(0, 0, 0, 0);
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = v.childForceExpandHeight = false;
            v.childAlignment = TextAnchor.UpperLeft;
            return v;
        }

        public static HorizontalLayoutGroup Horizontal(Transform parent, string name, float spacing = 0, RectOffset pad = null)
        {
            var rt = Node(parent, name);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.padding = pad ?? new RectOffset(0, 0, 0, 0);
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleLeft;
            return h;
        }

        /// <summary>A text; <paramref name="width"/> below 0 — flexible width.</summary>
        public static TextMeshProUGUI Text(Transform parent, string s, float size, Color color, bool bold = false,
                                           TextAlignmentOptions align = TextAlignmentOptions.Left, float width = -1,
                                           bool wrap = true)
        {
            var rt = Node(parent, "text");
            rt.gameObject.AddComponent<CanvasRenderer>();
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.font = HsStyle.Font;
            t.fontSize = size;
            t.color = color;
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.alignment = align;
            t.enableWordWrapping = wrap;
            // A one-line text squeezed by its row — a cell of a fixed width, or a flexible one the columns beside it leave short
            // (a long name of a science topic ran into the next columns, player's screenshot 2026-11-14) — ends in «...».
            t.overflowMode = !wrap ? TextOverflowModes.Ellipsis : TextOverflowModes.Overflow;
            t.lineSpacing = HsStyle.LineSpacing;
            t.richText = true;
            t.raycastTarget = false;
            t.text = s ?? "";
            rt.gameObject.AddComponent<HsKeepAlign>().Align = align;
            if (width >= 0) Layout(t, width);
            else Layout(t, flexWidth: 1);
            return t;
        }

        /// <summary>Write a text only when it changed: every write rebuilds the text mesh (todo/homestead-ui-design.md).</summary>
        public static void Set(TMP_Text t, string s)
        {
            if (t != null && t.text != (s ?? "")) t.text = s ?? "";
        }

        public static void Set(TMP_Text t, string s, Color c)
        {
            if (t == null) return;
            Set(t, s);
            if (t.color != c) t.color = c;
        }

        public static void Show(Component c, bool on)
        {
            if (c != null && c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
        }

        /// <summary>A plain rectangle of a colour (no sprite: tables and buttons are square, a ledger, not app cards).</summary>
        public static Image Box(Transform parent, string name, Color color, float width = -1, float height = -1)
        {
            var rt = Node(parent, name);
            rt.gameObject.AddComponent<CanvasRenderer>();
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            Layout(img, width, height, width < 0 ? 1 : -1);
            return img;
        }

        /// <summary>Empty space of a height (between groups 16, sections 24).</summary>
        public static void Gap(Transform parent, float height) => Layout(Node(parent, "gap"), -1, height);

        public static HsTooltipArea Tooltip(Component c, string text)
        {
            var area = c.gameObject.GetComponent<HsTooltipArea>() ?? c.gameObject.AddComponent<HsTooltipArea>();
            area.Text = text;
            return area;
        }
    }

    /// <summary>The TextMeshPro of KSP loses a text's alignment when its object is switched off and on (KsmGui of Kerbalism
    /// sets it again in its Enabled setter): set it again on every enable.</summary>
    public class HsKeepAlign : MonoBehaviour
    {
        public TextAlignmentOptions Align;
        TMP_Text text;

        // AddComponent on an active object runs OnEnable at once, before Align is given: 0 means «not given yet».
        void OnEnable()
        {
            if ((int)Align == 0) return;
            if (text == null) text = GetComponent<TMP_Text>();
            if (text != null && text.alignment != Align) text.alignment = Align;
        }
    }

    /// <summary>A table row: cells left to right with a gap of 12; every second row on Stripe.</summary>
    public class HsRow
    {
        public readonly HorizontalLayoutGroup Group;
        readonly Image back;

        public HsRow(Transform parent, bool stripe, float height = HsStyle.RowHeight)
        {
            Group = HsUi.Horizontal(parent, "row", HsStyle.ColGap, new RectOffset(HsStyle.Step, HsStyle.Step, 0, 0));
            Group.gameObject.AddComponent<CanvasRenderer>();
            back = Group.gameObject.AddComponent<Image>();
            back.color = stripe ? HsStyle.Stripe : Color.clear;
            back.raycastTarget = false;
            HsUi.Layout(Group, -1, height, 1);
        }

        public Transform T => Group.transform;

        /// <summary>No inner margin at the right: a row ending in a button. With the margin a striped row stuck out past the
        /// buttons of the rows above and below by it (player's screenshot 2026-11-16, «Очередь стройки»); without it the
        /// stripe ends where the buttons end. Give it to the table's header too, so the columns stay in line.</summary>
        public HsRow FlushRight()
        {
            Group.padding = new RectOffset(HsStyle.Step, 0, 0, 0);
            return this;
        }

        public void Stripe(bool on)
        {
            var c = on ? HsStyle.Stripe : Color.clear;
            if (back.color != c) back.color = c;
        }

        public TextMeshProUGUI Label(string s, float width = -1, float size = HsStyle.SizeTable, Color? color = null,
                                     bool bold = false) =>
            HsUi.Text(T, s, size, color ?? HsStyle.Birch, bold, TextAlignmentOptions.MidlineLeft, width, false);

        public TextMeshProUGUI Number(float width, float size = HsStyle.SizeTable, Color? color = null, bool bold = false) =>
            HsUi.Text(T, "", size, color ?? HsStyle.Birch, bold, TextAlignmentOptions.MidlineRight, width, false);
    }

    /// <summary>A button: Spruce, 13 Birch text (Wheat on the main button of a window), a verb of what happens. A grey button
    /// (Mist text) does nothing and its tooltip says why, with the number in the way.</summary>
    public class HsButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        public TextMeshProUGUI Label;
        Image back;
        HsTooltipArea tip;
        bool main, enabledNow = true, over;
        Action click;

        public static HsButton Create(Transform parent, string label, Action onClick, bool main = false, float width = -1)
        {
            var rt = HsUi.Node(parent, "button");
            rt.gameObject.AddComponent<CanvasRenderer>();
            var b = rt.gameObject.AddComponent<HsButton>();
            b.back = rt.gameObject.AddComponent<Image>();
            b.back.color = HsStyle.Spruce;
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(HsStyle.Step * 3, HsStyle.Step * 3, 0, 0);
            h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = h.childForceExpandHeight = false;
            h.childAlignment = TextAnchor.MiddleCenter;
            b.main = main;
            b.click = onClick;
            b.Label = HsUi.Text(rt, label, HsStyle.SizeTable, main ? HsStyle.Wheat : HsStyle.Birch, false,
                TextAlignmentOptions.Center, -1, false);
            // A label is never cut: a narrow button («-», «+» of 28) leaves its text no room inside the padding, and the «...»
            // of a squeezed text (HsUi.Text) cut it to nothing (0.8.27); centred, it runs into the padding instead.
            b.Label.overflowMode = TextOverflowModes.Overflow;
            HsUi.Layout(b.Label, -1, -1, -1);
            HsUi.Layout(rt, width, HsStyle.ButtonHeight);
            b.tip = rt.gameObject.AddComponent<HsTooltipArea>();
            return b;
        }

        /// <summary>Enabled, or grey with the reason in its tooltip.</summary>
        public void SetEnabled(bool on, string whyNot = null)
        {
            enabledNow = on;
            tip.Text = on ? null : whyNot;
            var c = !on ? HsStyle.Mist : main ? HsStyle.Wheat : HsStyle.Birch;
            if (Label.color != c) Label.color = c;
            Paint();
        }

        public void SetText(string s) => HsUi.Set(Label, s);

        /// <summary>The tooltip of an enabled button (what it will do, with its number).</summary>
        public void SetTip(string s)
        {
            if (enabledNow) tip.Text = s;
        }

        void Paint()
        {
            var c = over && enabledNow ? HsStyle.SpruceHover : HsStyle.Spruce;
            if (back.color != c) back.color = c;
        }

        public void OnPointerEnter(PointerEventData e)
        {
            over = true;
            Paint();
        }

        public void OnPointerExit(PointerEventData e)
        {
            over = false;
            Paint();
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (!enabledNow || e.button != PointerEventData.InputButton.Left) return;
            try
            {
                click?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[LauncherRating] window button «{Label.text}» failed: {ex}");
                ScreenMessages.PostScreenMessage(KSP.Localization.Localizer.Format("#LauncherRating_ActionFailed", Label.text),
                    8f, ScreenMessageStyle.UPPER_CENTER);
            }
        }
    }
}
