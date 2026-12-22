using KSP.UI;
using UnityEngine;

namespace WindowCloseButtons
{
    /// <summary>
    /// Keeps the alarm clock's folded «Add alarm» panel undrawn. The game never turns that panel off: folded, it is slid to the
    /// right, behind the window, and the mask of its area cuts it off — except one column of pixels where the mask's right edge and
    /// the panel's left edge meet, seen as a grey line under the window's left edge once the panel was opened and folded (3440 x 1440,
    /// UI scale 1.5). Sits on the frame of the alarm clock, so it runs only while the window is on screen.
    /// </summary>
    internal class FoldedAlarmPane : MonoBehaviour
    {
        AlarmClockUIFrame frame;
        CanvasGroup group;

        /// <summary>Puts it on the alarm clock's frame, unless it is there already.</summary>
        internal static void Attach(AlarmClockUIFrame frame)
        {
            if (frame.GetComponent<FoldedAlarmPane>() != null) return;
            var panel = frame.addAlarmTransition.panelTransform.gameObject;
            var group = panel.GetComponent<CanvasGroup>();
            if (group == null) group = panel.AddComponent<CanvasGroup>();
            var self = frame.gameObject.AddComponent<FoldedAlarmPane>();
            self.frame = frame;
            self.group = group;
        }

        /// <summary>
        /// After the frame's clicks and the sliding coroutine, before the drawing: a panel that starts to open is seen in that very
        /// frame. Only the alpha changes — on a panel turned off, the game could not prepare the fields of the alarm to show.
        /// </summary>
        void LateUpdate()
        {
            float alpha = Folded() ? 0 : 1;
            if (group.alpha != alpha) group.alpha = alpha;
        }

        /// <summary>
        /// Folded and at its place. Not by the game's own «Transitioning»: when the window is closed while the panel slides, it stays
        /// true until the next slide that comes to its end (CollapseImmediate stops the coroutine that would clear it). «collapsed»
        /// changes as soon as the sliding starts, the position only when it has come.
        /// </summary>
        bool Folded()
        {
            var slide = frame.addAlarmTransition;
            return slide.collapsed && (slide.panelTransform.anchoredPosition - slide.states[slide.StateIndex].position).sqrMagnitude < 0.25f;
        }
    }
}
