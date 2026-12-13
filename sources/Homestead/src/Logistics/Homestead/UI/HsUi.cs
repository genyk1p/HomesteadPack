using System;
using Homestead.UI.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Homestead.UI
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
                Debug.LogError($"[Homestead] window button «{Label.text}» failed: {ex}");
                ScreenMessages.PostScreenMessage(KSP.Localization.Localizer.Format("#LOC_Homestead_UI_ActionFailed", Label.text),
                    8f, ScreenMessageStyle.UPPER_CENTER);
            }
        }
    }

    /// <summary>A switch: a square (Wheat inside when on) and a label; a click flips it.</summary>
    public class HsToggle : MonoBehaviour, IPointerClickHandler
    {
        Image mark;
        Func<bool> get;
        Action<bool> set;

        public static HsToggle Create(Transform parent, string label, Func<bool> get, Action<bool> set)
        {
            var row = HsUi.Horizontal(parent, "toggle", HsStyle.Step * 2);
            row.gameObject.AddComponent<CanvasRenderer>();
            var hit = row.gameObject.AddComponent<Image>();
            hit.color = Color.clear;   // takes the clicks of the whole line
            HsUi.Layout(row, -1, HsStyle.RowHeight, 1);
            // A square with a Lichen frame of 1 (Spruce alone is hardly seen on Pine), Wheat inside when on.
            var box = HsUi.Box(row.transform, "box", HsStyle.Lichen, HsStyle.ToggleBox, HsStyle.ToggleBox);
            int f = HsStyle.ToggleFrame, mp = HsStyle.ToggleMarkPad;
            var inner = HsUi.Vertical(box.transform, "in", 0, new RectOffset(f, f, f, f));
            inner.childAlignment = TextAnchor.MiddleCenter;
            var irt = (RectTransform)inner.transform;
            irt.anchorMin = Vector2.zero;
            irt.anchorMax = Vector2.one;
            irt.offsetMin = irt.offsetMax = Vector2.zero;
            var back = HsUi.Box(inner.transform, "back", HsStyle.Spruce, HsStyle.ToggleField, HsStyle.ToggleField);
            var markWrap = HsUi.Vertical(back.transform, "markWrap", 0, new RectOffset(mp, mp, mp, mp));
            var mrt = (RectTransform)markWrap.transform;
            mrt.anchorMin = Vector2.zero;
            mrt.anchorMax = Vector2.one;
            mrt.offsetMin = mrt.offsetMax = Vector2.zero;
            var t = row.gameObject.AddComponent<HsToggle>();
            t.mark = HsUi.Box(markWrap.transform, "mark", HsStyle.Wheat, HsStyle.ToggleMark, HsStyle.ToggleMark);
            HsUi.Text(row.transform, label, HsStyle.SizeTable, HsStyle.Birch, false, TextAlignmentOptions.MidlineLeft, -1, true);
            t.get = get;
            t.set = set;
            t.Refresh();
            return t;
        }

        public void Refresh() => HsUi.Show(mark, get());

        public void OnPointerClick(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            set(!get());
            Refresh();
        }
    }

    /// <summary>
    /// A number field: Spruce, the number right-aligned, a Wheat frame in focus, an Ember frame when the value is refused.
    /// While it has focus, the game's keyboard controls are locked (digits would fire action groups).
    /// </summary>
    public class HsField : MonoBehaviour
    {
        public TMP_InputField Input;
        Image frame;
        Image caret;            // own caret of the empty field (UpdateCaret)
        bool invalid, focused, emptyCaret;
        float blinkStart;
        string lockId;
        public Action Changed;

        /// <summary>Digits a field takes: characterLimit counts the separators too (MaxDigits + 3 characters), and an edit
        /// that would still make more digits (a digit typed over a selected separator) is undone by Regroup.</summary>
        public const int MaxDigits = 12;
        // The field as it was before the player's edit (Regrouped): remembered after every regroup and at the end of each frame.
        string lastText = "";
        int lastCaret;
        bool lastSelection, regrouping;

        public static HsField Create(Transform parent, float width)
        {
            var rt = HsUi.Node(parent, "field");
            rt.gameObject.SetActive(false);
            rt.gameObject.AddComponent<CanvasRenderer>();
            var f = rt.gameObject.AddComponent<HsField>();
            f.frame = rt.gameObject.AddComponent<Image>();
            f.frame.color = HsStyle.Spruce;
            HsUi.Layout(rt, width, HsStyle.FieldHeight);

            var inner = HsUi.Node(rt, "back");
            inner.anchorMin = Vector2.zero;
            inner.anchorMax = Vector2.one;
            inner.offsetMin = new Vector2(1, 1);
            inner.offsetMax = new Vector2(-1, -1);
            inner.gameObject.AddComponent<CanvasRenderer>();
            var ib = inner.gameObject.AddComponent<Image>();
            ib.color = HsStyle.Spruce;
            ib.raycastTarget = false;

            var area = HsUi.Node(rt, "area");
            area.anchorMin = Vector2.zero;
            area.anchorMax = Vector2.one;
            area.offsetMin = new Vector2(HsStyle.Step * 2, 1);
            area.offsetMax = new Vector2(-HsStyle.Step * 2, -1);
            // No RectMask2D of its own: inside the window's scrolled body the text then escaped the body's mask and showed
            // above the window when scrolled out (seen in the game). The number is short (characterLimit) and fits.

            var trt = HsUi.Node(area, "text");
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = trt.offsetMax = Vector2.zero;
            trt.gameObject.AddComponent<CanvasRenderer>();
            var text = trt.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = HsStyle.Font;
            text.fontSize = HsStyle.SizeTable;
            text.color = HsStyle.Birch;
            text.alignment = TextAlignmentOptions.MidlineRight;
            text.enableWordWrapping = false;
            trt.gameObject.AddComponent<HsKeepAlign>().Align = TextAlignmentOptions.MidlineRight;

            // The game's TextMeshPro puts its caret wrong while the field is empty: from the middle of the field up past its top
            // edge (seen in the game 2026-11-13; with a digit in the field it is right). An empty field hides that caret and
            // shows this one, where the first digit will stand: the right edge of the text, in the middle.
            var crt = HsUi.Node(area, "caret");
            crt.anchorMin = crt.anchorMax = new Vector2(1, 0.5f);
            crt.pivot = new Vector2(1, 0.5f);
            crt.sizeDelta = new Vector2(HsStyle.FieldCaretWidth, HsStyle.FieldCaretHeight);
            crt.anchoredPosition = Vector2.zero;
            crt.gameObject.AddComponent<CanvasRenderer>();
            f.caret = crt.gameObject.AddComponent<Image>();
            f.caret.color = HsStyle.Birch;
            f.caret.raycastTarget = false;
            crt.gameObject.SetActive(false);

            var input = rt.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = area;
            input.textComponent = text;
            input.fontAsset = HsStyle.Font;
            input.pointSize = HsStyle.SizeTable;
            // A whole number with its thousands split by U+00A0 while typing (todo/number-grouping-tz.md): onValidateInput lets
            // only digits in (typed or pasted, one character at a time), the separators come only through the text setter
            // (Regrouped), which TextMeshPro does not validate. Custom: no «-» or other rule of a content type.
            input.contentType = TMP_InputField.ContentType.Custom;
            input.characterValidation = TMP_InputField.CharacterValidation.None;
            input.onValidateInput = (t, i, c) => GroupedInput.IsDigit(c) ? c : '\0';
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.characterLimit = MaxDigits + (MaxDigits - 1) / 3;
            input.caretColor = HsStyle.Birch;
            input.customCaretColor = true;
            input.selectionColor = new Color(HsStyle.Wheat.r, HsStyle.Wheat.g, HsStyle.Wheat.b, 0.35f);
            input.targetGraphic = f.frame;
            input.transition = Selectable.Transition.None;
            f.Input = input;
            f.lockId = "HomesteadField" + rt.gameObject.GetInstanceID();
            input.onSelect.AddListener(_ => f.Focus(true));
            input.onDeselect.AddListener(_ => f.Focus(false));
            input.onEndEdit.AddListener(_ => f.Focus(false));
            input.onValueChanged.AddListener(f.Regrouped);
            rt.gameObject.SetActive(true);
            return f;
        }

        public bool Focused => focused;

        /// <summary>A fraction field (the one-way routes' trips a month, «0,33»): digits and one decimal mark («,» or «.»),
        /// no grouping of thousands; the text is set and read as it is.</summary>
        public bool Decimal { get; private set; }

        /// <summary>Makes this field a fraction field (<see cref="Decimal"/>); call right after <see cref="Create"/>.</summary>
        public HsField AsDecimal()
        {
            Decimal = true;
            Input.onValidateInput = (t, i, c) =>
                GroupedInput.IsDigit(c) ? c
                : (c == ',' || c == '.') && t.IndexOf(',') < 0 && t.IndexOf('.') < 0 ? c : '\0';
            return this;
        }

        /// <summary>The field's text, thousands split by U+00A0 («3 000»): read the number with <see cref="GroupedInput.Digits"/>.
        /// Set: the digits of the value, grouped. A <see cref="Decimal"/> field: the text as it is.</summary>
        public string Text
        {
            get => Input.text;
            set
            {
                string t = Decimal ? value ?? "" : GroupedInput.Group(GroupedInput.Digits(value));
                if (Input.text != t) Input.text = t;
            }
        }

        /// <summary>After every change of the text (typed, erased, pasted, set): the separators rebuilt, the caret after the same
        /// digit (GroupedInput.Regroup). TextMeshPro has already moved its string position when it calls this, and recomputes its
        /// drawn caret from the string position when the label is redrawn — so the string position is the one to set.</summary>
        void Regrouped(string s)
        {
            if (regrouping || Decimal)
                return;
            string t = GroupedInput.Regroup(lastText, lastCaret, lastSelection, s, Input.stringPosition, out int pos, MaxDigits);
            if (t != s)
            {
                regrouping = true;
                try { Input.text = t; }
                finally { regrouping = false; }
            }
            Input.stringPosition = pos;
            Remember();
            Changed?.Invoke();
        }

        void Remember()
        {
            lastText = Input.text;
            lastCaret = Input.stringPosition;
            lastSelection = Input.selectionStringAnchorPosition != Input.selectionStringFocusPosition;
        }

        /// <summary>After the frame's keys and clicks: what the next edit starts from (a click or an arrow moves the caret
        /// without a change of the text).</summary>
        void LateUpdate()
        {
            if (Input != null) Remember();
        }

        public void SetInvalid(bool on)
        {
            invalid = on;
            Paint();
        }

        void Focus(bool on)
        {
            focused = on;
            if (on) InputLockManager.SetControlLock(ControlTypes.KEYBOARDINPUT, lockId);
            else InputLockManager.RemoveControlLock(lockId);
            Paint();
        }

        void Paint()
        {
            var c = invalid ? HsStyle.Ember : focused ? HsStyle.Wheat : HsStyle.Spruce;
            if (frame.color != c) frame.color = c;
        }

        /// <summary>The lock follows the field's real focus every frame: after Enter or Esc the field stays selected, and a
        /// second click focuses it again without onSelect (TMP_InputField), so the select/deselect events alone would leave
        /// the player typing digits into the game's action groups (review 2026-11-12).</summary>
        void Update()
        {
            if (Input == null)
                return;
            if (Input.isFocused != focused) Focus(Input.isFocused);
            UpdateCaret();
        }

        /// <summary>Focused and empty: TextMeshPro's caret made invisible, own caret blinking at TextMeshPro's rate, from
        /// the moment the field became empty (as TextMeshPro restarts its blink on a key).</summary>
        void UpdateCaret()
        {
            bool empty = focused && string.IsNullOrEmpty(Input.text);
            if (empty != emptyCaret)
            {
                emptyCaret = empty;
                Input.caretColor = empty ? Color.clear : HsStyle.Birch;
                blinkStart = Time.unscaledTime;
            }
            float rate = Input.caretBlinkRate;
            bool on = empty && (rate <= 0 || Mathf.Repeat(Time.unscaledTime - blinkStart, 1f / rate) < 0.5f / rate);
            if (caret.gameObject.activeSelf != on) caret.gameObject.SetActive(on);
        }

        void OnDisable()
        {
            InputLockManager.RemoveControlLock(lockId);
            focused = false;
            if (caret != null) caret.gameObject.SetActive(false);
        }
    }
}
