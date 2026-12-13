using UnityEngine;

namespace Homestead.UI
{
    /// <summary>
    /// A window of its own still drawn by IMGUI (the route's transfers, the question before a sample is dropped): the game's skin, the
    /// close cross, dragged by any free place, its bottom right corner pulls the size. New windows are <see cref="HsWindow"/>.
    /// The owner calls <see cref="Draw"/> in its OnGUI; the window itself draws in <see cref="Body"/>.
    /// </summary>
    public abstract class HsImguiWindow
    {
        const float MinWidth = 200f, MinHeight = 100f, Corner = 16f;
        /// <summary>So much of the window stays on the screen, whatever way it is dragged.</summary>
        const float Kept = 48f;

        /// <summary>The numbers of these windows for the game's IMGUI, one after another from a place of ours.</summary>
        static int nextId = "Homestead.UI.HsImguiWindow".GetHashCode();

        readonly int id = nextId++;
        readonly bool sizable;
        Rect place;

        protected HsImguiWindow(string title, float width, float height, bool sizable)
        {
            Title = title;
            this.sizable = sizable;
            place = new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
        }

        public string Title { get; set; }

        public bool Shown { get; private set; }

        /// <summary>The window's size now, for what is drawn over its whole.</summary>
        protected Vector2 Size => place.size;

        public virtual void Show() => Shown = true;

        public virtual void Hide() => Shown = false;

        public void Draw()
        {
            if (!Shown || UnderGameScreen()) return;
            var skin = GUI.skin;
            GUI.skin = HighLogic.Skin;
            place.x = Mathf.Clamp(place.x, Kept - place.width, Screen.width - Kept);
            place.y = Mathf.Clamp(place.y, 0, Screen.height - Kept);
            place = GUILayout.Window(id, place, Frame, Title, GUILayout.MinWidth(MinWidth), GUILayout.MinHeight(MinHeight));
            GUI.skin = skin;
        }

        /// <summary>The contents, by GUILayout.</summary>
        protected abstract void Body();

        /// <summary>Drawn after the contents, over them (an open drop-down list).</summary>
        protected virtual void Over() { }

        void Frame(int _)
        {
            Body();
            Over();
            if (sizable) PullCorner();
            if (HsImguiClose.Draw(place.width)) Hide();
            GUI.DragWindow();
        }

        void PullCorner()
        {
            var corner = new Rect(place.width - Corner, place.height - Corner, Corner, Corner);
            int control = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            switch (e.GetTypeForControl(control))
            {
                case EventType.MouseDown:
                    if (e.button != 0 || !corner.Contains(e.mousePosition)) break;
                    GUIUtility.hotControl = control;
                    e.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != control) break;
                    place.width = Mathf.Clamp(place.width + e.delta.x, MinWidth, Screen.width);
                    place.height = Mathf.Clamp(place.height + e.delta.y, MinHeight, Screen.height);
                    e.Use();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != control) break;
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
                case EventType.Repaint:
                    for (int i = 1; i <= 3; i++)   // three dots along the corner
                        GUI.DrawTexture(new Rect(corner.xMax - 4 * i, corner.yMax - 4 * (4 - i), 2, 2), Texture2D.whiteTexture);
                    break;
            }
        }

        /// <summary>The flight's pause menu or its results are up: they are drawn under IMGUI, so the window waits.</summary>
        static bool UnderGameScreen() =>
            HighLogic.LoadedSceneIsFlight && (PauseMenu.exists && PauseMenu.isOpen || KSP.UI.Dialogs.FlightResultsDialog.isDisplaying);
    }
}
