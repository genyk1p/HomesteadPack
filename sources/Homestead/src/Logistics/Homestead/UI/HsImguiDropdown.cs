using System;
using Homestead.UI.Core;
using UnityEngine;

namespace Homestead.UI
{
    /// <summary>
    /// A drop-down list of the windows still drawn by IMGUI: a button with the picked item, and under it, over everything else in the
    /// window, the list while it is open. It keeps no items and no choice of its own: both are asked of the window each time.
    ///
    /// IMGUI gives a click to the control drawn first, and what is drawn last is on top: so the open list takes its clicks in
    /// <see cref="Button"/>, before the controls under it, and is drawn in <see cref="List"/>, which the window calls after all of them.
    /// Both are called in the window's own coordinates (not inside a scroll view).
    /// A pick is handed over at the next layout pass: what it changes in the window must not change between the layout and the event.
    /// </summary>
    public sealed class HsImguiDropdown
    {
        const float RowHeight = 22f, ButtonHeight = 20f, Pad = 2f;
        const int MostRows = 16, WheelRows = 3;
        static readonly Color Back = new Color(0.13f, 0.16f, 0.15f, 1f), Lit = new Color(0.30f, 0.40f, 0.35f, 1f), Bar = new Color(0.62f, 0.69f, 0.65f, 1f);

        /// <summary>The one list open at a time.</summary>
        static HsImguiDropdown open;
        static GUIStyle row;

        readonly Func<GUIContent[]> items;
        readonly Func<int> picked;
        readonly Action<int> pick;

        Rect button, list;
        int first, seen, lastFrame;
        int? chosen;

        public HsImguiDropdown(Func<GUIContent[]> items, Func<int> picked, Action<int> pick)
        {
            this.items = items;
            this.picked = picked;
            this.pick = pick;
        }

        /// <summary>Another tab: the open list goes with the one it was on (the tabs' own buttons take the click before the list sees it).</summary>
        public static void CloseOpen() => open = null;

        /// <summary>The button, in the layout where it stands.</summary>
        public void Button()
        {
            var e = Event.current;
            // the window was not drawn for a while (closed): its list does not come back by itself
            if (open == this && Time.frameCount > lastFrame + 1) open = null;
            lastFrame = Time.frameCount;
            if (e.type == EventType.Layout && chosen != null)
            {
                int i = chosen.Value;
                chosen = null;
                if (i < items().Length) pick(i);
            }
            var all = items();
            if (open == this) Clicks(e, all.Length);
            int at = picked();
            var caption = at >= 0 && at < all.Length ? all[at] : GUIContent.none;
            if (GUILayout.Button(caption, HighLogic.Skin.button, GUILayout.Height(ButtonHeight)))
            {
                open = open == this || all.Length == 0 ? null : this;
                if (open == this) seen = 0;   // measured when drawn
            }
            if (e.type == EventType.Repaint) button = GUILayoutUtility.GetLastRect();
        }

        /// <summary>The open list, over what the window has drawn. <paramref name="window"/> — the window's size.</summary>
        public void List(Vector2 window)
        {
            if (open != this || Event.current.type != EventType.Repaint) return;
            if (Time.frameCount != lastFrame)   // its button is not on the tab now: nothing would take the list's clicks
            {
                open = null;
                return;
            }
            var all = items();
            if (row == null)
                row = new GUIStyle { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(6, 10, 0, 0), normal = { textColor = Color.white },
                                     font = HighLogic.Skin.font, fontSize = HighLogic.Skin.button.fontSize, clipping = TextClipping.Clip };
            int fits = PopupRows.Seen(all.Length, window.y - button.yMax - 2 * Pad, RowHeight, MostRows);
            first = seen == 0 ? PopupRows.Around(picked(), all.Length, fits) : PopupRows.First(first, all.Length, fits);
            seen = fits;
            float width = button.width;
            foreach (var item in all)
                width = Mathf.Max(width, row.CalcSize(item).x);
            width = Mathf.Min(width, window.x - 2 * Pad);
            list = new Rect(Mathf.Clamp(button.x, Pad, Mathf.Max(Pad, window.x - Pad - width)), button.yMax + Pad, width, seen * RowHeight);

            Fill(new Rect(list.x - 1, list.y - 1, list.width + 2, list.height + 2), Bar);
            Fill(list, Back);
            int under = list.Contains(Event.current.mousePosition)
                ? PopupRows.At(Event.current.mousePosition.y - list.y, RowHeight, first, all.Length, seen) : -1;
            for (int i = first; i < first + seen; i++)
            {
                var at = new Rect(list.x, list.y + (i - first) * RowHeight, list.width, RowHeight);
                if (i == under) Fill(at, Lit);
                row.fontStyle = i == picked() ? FontStyle.Bold : FontStyle.Normal;
                row.Draw(at, all[i], false, false, false, false);
            }
            if (seen < all.Length)   // how far the list is scrolled
                Fill(new Rect(list.xMax - 4, list.y + list.height * first / all.Length, 3, list.height * seen / all.Length), Bar);
        }

        void Clicks(Event e, int count)
        {
            if (e.type == EventType.ScrollWheel && list.Contains(e.mousePosition))
            {
                first = PopupRows.First(first + (e.delta.y > 0 ? WheelRows : -WheelRows), count, seen);
                e.Use();
            }
            else if (e.type == EventType.MouseDown)
            {
                if (list.Contains(e.mousePosition))
                {
                    int at = PopupRows.At(e.mousePosition.y - list.y, RowHeight, first, count, seen);
                    if (at >= 0) chosen = at;
                    open = null;
                    e.Use();   // nothing under the list is clicked, the window is not dragged
                }
                else if (!button.Contains(e.mousePosition))   // the button closes it itself
                    open = null;
            }
        }

        static void Fill(Rect at, Color colour)
        {
            var was = GUI.color;
            GUI.color = colour;
            GUI.DrawTexture(at, Texture2D.whiteTexture);
            GUI.color = was;
        }
    }
}
