using UnityEngine;

namespace Homestead.UI
{
    /// <summary>
    /// The «?» hints (<see cref="HsHint"/>, todo/ui-hints-tz.md) in the windows still drawn by IMGUI — the passenger flights
    /// window of the space center, the hiring area of the Astronaut Complex. The same keys <c>#LOC_Homestead_Hint_&lt;Id&gt;</c>;
    /// a caption is a <see cref="GUIContent"/> whose tooltip is the hint, and the window draws the tooltip under the mouse last
    /// (IMGUI fills <see cref="GUI.tooltip"/> only while the mouse is over such a control).
    /// </summary>
    public static class HsImguiHint
    {
        const float Width = 320f, Offset = 16f;
        static GUIStyle style;

        /// <summary>A caption with the «?» mark and the hint as its tooltip.</summary>
        public static GUIContent Label(string text, string id) => new GUIContent(text + " ?", HsHint.Text(id));

        /// <summary>
        /// Draw the tooltip of the control under the mouse, if it has one, inside <paramref name="area"/> (the window's or the
        /// area's own coordinates: 0, 0 is its top left corner). Call last in the window function or the area, so it is on top.
        /// </summary>
        public static void Draw(Rect area)
        {
            var tip = GUI.tooltip;
            if (string.IsNullOrEmpty(tip)) return;
            if (style == null)
            {
                style = new GUIStyle(HighLogic.Skin.box)
                {
                    wordWrap = true,
                    richText = true,   // <b> of a group's header; an item's indent is its leading spaces (HsHint.Text)
                    alignment = TextAnchor.UpperLeft,
                    padding = new RectOffset(8, 8, 6, 6),
                };
            }
            var content = new GUIContent(tip);
            float w = Mathf.Min(Width, Mathf.Max(80f, area.width - 8f));
            float h = style.CalcHeight(content, w);
            var mouse = Event.current.mousePosition;
            // Right of and below the mouse; moved back inside the area when it would run past its edge (IMGUI clips there).
            float x = Mathf.Clamp(mouse.x + Offset, 0f, Mathf.Max(0f, area.width - w));
            float y = mouse.y + Offset;
            if (y + h > area.height) y = Mathf.Max(0f, mouse.y - Offset - h);
            GUI.Box(new Rect(x, y, w, h), content, style);
        }
    }
}
