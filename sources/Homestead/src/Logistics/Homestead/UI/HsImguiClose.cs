using UnityEngine;

namespace Homestead.UI
{
    /// <summary>
    /// The close cross of the windows still drawn by IMGUI (the Homestead window of depots and routes, its child windows, the
    /// passenger flights window of the space center): a small button of the game's skin in the top right corner, over the
    /// title line, with the cross of <see cref="HsCloseButton.Cross"/> (player's word 2026-11-14: a close cross in every
    /// window of ours).
    /// </summary>
    public static class HsImguiClose
    {
        const float Size = 20f, Edge = 4f, Inset = 4f;
        static GUIStyle style;

        /// <summary>
        /// Draw the cross in a window of <paramref name="windowWidth"/>; true — clicked. Call inside the window function
        /// before GUI.DragWindow (a click on it must not start a drag).
        /// </summary>
        public static bool Draw(float windowWidth)
        {
            if (style == null)
                style = new GUIStyle(HighLogic.Skin.button)
                {
                    padding = new RectOffset((int)Inset, (int)Inset, (int)Inset, (int)Inset),
                    margin = new RectOffset(0, 0, 0, 0),
                    imagePosition = ImagePosition.ImageOnly,
                };
            return GUI.Button(new Rect(windowWidth - Size - Edge, Edge, Size, Size), HsCloseButton.Cross, style);
        }
    }
}
