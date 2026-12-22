using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KSP.UI;
using KSP.UI.Screens;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace WindowCloseButtons
{
    /// <summary>
    /// Close buttons «×» at the top right and the bottom left corners of every stock app window (the apps of the toolbar, UIApp:
    /// messages, resources, the alarm clock, action groups, contracts, the engineer's report, Δv, the maneuver tool…). A press
    /// does what the second press of the app's toolbar button does: the button goes dark (ApplicationLauncherButton.SetFalse →
    /// the app's Hide, see <see cref="Unpress"/>), and the next press opens the window again. The apps are searched a few times
    /// after the scene starts, their frames twice a second (some apps make theirs only when first shown); a frame gets each
    /// button once.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class StockAppCloser : MonoBehaviour
    {
        internal const string ButtonName = "WindowCloseButtons_Close";
        internal const string BottomButtonName = "WindowCloseButtons_CloseBottom";
        const float ScanEvery = 0.5f;
        const float Size = 16, Margin = 3;

        float nextScan;
        static readonly Dictionary<Type, FieldInfo[]> FrameFields = new Dictionary<Type, FieldInfo[]>();
        static readonly HashSet<string> Failed = new HashSet<string>();
        static readonly HashSet<string> Decorated = new HashSet<string>();

        static readonly PropertyInfo HoverProperty = typeof(UIApp).GetProperty("hover", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly MethodInfo HideMethod = typeof(UIApp).GetMethod("Hide", BindingFlags.Instance | BindingFlags.NonPublic);
        /// <summary>The app's own hiding of its window (abstract: Invoke goes to the override).</summary>
        static readonly MethodInfo HideAppMethod = typeof(UIApp).GetMethod("HideApp", BindingFlags.Instance | BindingFlags.NonPublic);
        /// <summary>The alarm clock's frame: «the pointer is over me» — its HideApp refuses while it is set.</summary>
        static readonly FieldInfo AlarmFrameHover = typeof(AlarmClockUIFrame).GetField("hover", BindingFlags.Instance | BindingFlags.NonPublic);
        /// <summary>The keyboard lock the alarm clock's frame sets while the pointer is over it, released only when the pointer leaves —
        /// a hidden frame gets no «leave».</summary>
        const string AlarmClockLock = "UIAlarmClockApp";
        static bool lookupsChecked;

        /// <summary>The apps of this scene. Searching all objects is costly (every part prefab's modules are objects too): the apps
        /// are searched at these seconds after the scene starts (the spawner makes them then; the launcher a few frames later),
        /// and their frames — cheap, from the cached apps — twice a second.</summary>
        static readonly float[] SearchAt = { 0.5f, 2, 5, 12, 30 };
        readonly List<UIApp> apps = new List<UIApp>();
        float sceneStart;
        int searches;

        void Start()
        {
            sceneStart = Time.realtimeSinceStartup;
            if (lookupsChecked) return;
            lookupsChecked = true;
            var missing = new List<string>();
            if (HoverProperty?.GetSetMethod(true) == null) missing.Add("UIApp.hover");
            if (HideMethod == null) missing.Add("UIApp.Hide");
            if (HideAppMethod == null) missing.Add("UIApp.HideApp");
            if (AlarmFrameHover == null) missing.Add("AlarmClockUIFrame.hover");
            if (missing.Count > 0)
                Log.Warning($"not found in the game: {string.Join(", ", missing)} — a close button may leave its window open (then it says so here)");
        }

        void Update()
        {
            if (Time.realtimeSinceStartup < nextScan) return;
            nextScan = Time.realtimeSinceStartup + ScanEvery;
            if (searches < SearchAt.Length && Time.realtimeSinceStartup - sceneStart >= SearchAt[searches])
            {
                searches++;
                try
                {
                    foreach (var found in FindObjectsOfType<UIApp>())
                        if (!apps.Contains(found)) apps.Add(found);
                }
                catch (Exception e)
                {
                    Once("scan", $"finding the app windows failed: {e}");
                }
            }
            apps.RemoveAll(a => a == null);   // destroyed
            foreach (var app in apps)
            {
                List<MonoBehaviour> frames;
                try
                {
                    frames = Frames(app).ToList();
                }
                catch (Exception e)
                {
                    Once(app.GetType().Name, $"{app.GetType().Name}: its window frames not found, no close buttons — {e}");
                    continue;
                }
                foreach (var frame in frames)
                    Decorate(app, frame);
            }
        }

        /// <summary>The window frames an app holds (fields of type GenericAppFrame or MessageSystemAppFrame, prefabs left out).</summary>
        static IEnumerable<MonoBehaviour> Frames(UIApp app)
        {
            var type = app.GetType();
            if (!FrameFields.TryGetValue(type, out var fields))
            {
                var list = new List<FieldInfo>();
                for (var t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                    foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        if ((typeof(GenericAppFrame).IsAssignableFrom(f.FieldType) || typeof(MessageSystemAppFrame).IsAssignableFrom(f.FieldType))
                            && f.Name.IndexOf("prefab", StringComparison.OrdinalIgnoreCase) < 0)
                            list.Add(f);
                FrameFields[type] = fields = list.ToArray();
            }
            foreach (var f in fields)
                if (f.GetValue(app) is MonoBehaviour frame && frame != null)
                    yield return frame;
        }

        static void Decorate(UIApp app, MonoBehaviour frame)
        {
            var root = frame.transform as RectTransform;
            if (root == null) return;
            var header = frame is GenericAppFrame g ? g.header : (frame as MessageSystemAppFrame)?.header;
            string key = app.GetType().Name + "/" + frame.GetType().Name;
            // each «×» on its own: one that fails must not stop the other, nor the app's other frames (the scan repeats)
            bool top = false, bottom = false;
            try { top = AddButton(root, header, ButtonName, new Vector2(1, 1), app, frame); }
            catch (Exception e) { Once(key + "/top", $"{key}: the top right close button failed — {e}"); }
            try { bottom = AddButton(root, header, BottomButtonName, Vector2.zero, app, frame); }
            catch (Exception e) { Once(key + "/bottom", $"{key}: the bottom left close button failed — {e}"); }
            if (root.Find(BottomButtonName) is RectTransform cross && root.gameObject.activeInHierarchy)
            {
                try { PlaceBottom(root, cross); }
                catch (Exception e) { Once(key + "/place", $"{key}: placing the bottom left close button failed — {e}"); }
            }
            if (frame is AlarmClockUIFrame alarm)
            {
                try { FoldedAlarmPane.Attach(alarm); }
                catch (Exception e) { Once(key + "/pane", $"{key}: hiding the folded «Add alarm» panel failed — {e}"); }
            }
            if (!top && !bottom) return;
            if (Decorated.Add(key))
                Log.Info($"close buttons added: {key} (frame {root.rect.width:F0} x {root.rect.height:F0})");
        }

        /// <summary>
        /// The bottom left «×» at the bottom of what is seen of the window, on every scan (windows grow and shrink): the frame's
        /// own rectangle may end above it — the action groups' frame is 48 high, its body hangs below it — so the lowest of the
        /// frame's direct children counts, of those that stand in the frame's width: the alarm clock keeps the area of its «Add
        /// alarm» panel always on, wholly left of the window and longer than it. If a control of the window (a button, a toggle; not a row of a scrolled list, those
        /// move) is in that corner — the messages' «delete all» — the «×» stands just left of the window's bottom corner instead:
        /// not under it — in the Space Center and the editor the toolbar is a row at the bottom and the windows stand on it, so
        /// under the window are its buttons; left of a window it is empty with the toolbar at the bottom and at the right.
        /// </summary>
        static void PlaceBottom(RectTransform root, RectTransform cross)
        {
            Rect r = root.rect;
            float bottom = r.yMin;
            for (int i = 0; i < root.childCount; i++)
            {
                if (!(root.GetChild(i) is RectTransform child) || !child.gameObject.activeSelf || child == cross || child.name == ButtonName)
                    continue;
                if (Beside(root, child)) continue;
                bottom = Mathf.Min(bottom, LocalRect(root, child).yMin);
            }
            var inside = new Rect(r.xMin + Margin, bottom + Margin, Size, Size);
            float x = CoversControl(root, inside) ? r.xMin - Margin - Size : r.xMin + Margin;
            var pos = new Vector2(x - r.xMin, bottom + Margin - r.yMin);   // anchored at the frame's bottom left (see MakeButton)
            if ((cross.anchoredPosition - pos).sqrMagnitude > 0.25f)
                cross.anchoredPosition = pos;
        }

        /// <summary>Whether the frame's direct child <paramref name="child"/> stands wholly beside the window (an edge may touch).</summary>
        static bool Beside(RectTransform root, RectTransform child)
        {
            Rect r = root.rect, c = LocalRect(root, child);
            return Mathf.Min(c.xMax, r.xMax) - Mathf.Max(c.xMin, r.xMin) <= 1;
        }

        /// <summary>Whether a control of the window (a Selectable not in a scrolled list, not a «×» of ours, not of an area beside
        /// the window: the alarm clock's folded «Add alarm» panel lies behind the window, cut off by its area's mask) overlaps
        /// <paramref name="area"/> (the frame's local coordinates).</summary>
        static bool CoversControl(RectTransform root, Rect area)
        {
            foreach (var control in root.GetComponentsInChildren<Selectable>())
            {
                if (control.name == ButtonName || control.name == BottomButtonName) continue;
                var list = control.GetComponentInParent<ScrollRect>();
                if (list != null && list.transform.IsChildOf(root)) continue;
                Transform top = control.transform;
                while (top.parent != null && top.parent != root) top = top.parent;
                if (top.parent == root && top != control.transform && top is RectTransform part && Beside(root, part)) continue;
                if (LocalRect(root, (RectTransform)control.transform).Overlaps(area)) return true;
            }
            return false;
        }

        static readonly Vector3[] Corners = new Vector3[4];

        /// <summary>The rectangle of <paramref name="child"/> in the local coordinates of <paramref name="root"/>.</summary>
        static Rect LocalRect(RectTransform root, RectTransform child)
        {
            child.GetWorldCorners(Corners);
            Vector2 min = root.InverseTransformPoint(Corners[0]), max = min;
            for (int k = 1; k < 4; k++)
            {
                Vector2 p = root.InverseTransformPoint(Corners[k]);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>The «×» <paramref name="name"/> at <paramref name="corner"/> of the frame, unless it has it already; true — made now.</summary>
        static bool AddButton(RectTransform root, TMP_Text header, string name, Vector2 corner, UIApp app, MonoBehaviour frame)
        {
            if (root.Find(name) != null) return false;
            try
            {
                MakeButton(root, header, name, corner, () => Close(app, frame));
                return true;
            }
            catch
            {
                // a half-built button would stop every retry (the frame «has» it): taken off, the next scan tries again
                var half = root.Find(name);
                if (half != null) Destroy(half.gameObject);
                throw;
            }
        }

        /// <summary>A small «×» button at <paramref name="corner"/> of <paramref name="root"/> ((1, 1) — top right, (0, 0) — bottom
        /// left), in the font of the title.</summary>
        static Button MakeButton(RectTransform root, TMP_Text header, string name, Vector2 corner, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = (RectTransform)go.transform;
            rt.SetParent(root, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = corner;
            rt.sizeDelta = new Vector2(Size, Size);
            rt.anchoredPosition = new Vector2(corner.x > 0.5f ? -Margin : Margin, corner.y > 0.5f ? -Margin : Margin);
            go.AddComponent<LayoutElement>().ignoreLayout = true;   // a layout group of the frame must not place it

            var image = go.GetComponent<Image>();
            image.color = new Color(0, 0, 0, 0.35f);
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 0.55f, 0.45f, 1f);
            colors.pressedColor = new Color(1f, 0.35f, 0.3f, 1f);
            button.colors = colors;
            button.onClick.AddListener(() =>
            {
                try
                {
                    onClick();
                }
                catch (Exception e)
                {
                    Log.Error($"closing the window failed: {e}");
                }
            });

            var textGo = new GameObject("x", typeof(RectTransform));
            var trt = (RectTransform)textGo.transform;
            trt.SetParent(rt, false);
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = trt.offsetMax = Vector2.zero;
            var text = textGo.AddComponent<TextMeshProUGUI>();
            if (header != null && header.font != null) text.font = header.font;
            text.text = "×";
            text.fontSize = 16;
            text.alignment = TextAlignmentOptions.Midline;   // by the glyph itself: «×» sits low on the line of «Center»
            text.color = new Color(0.92f, 0.92f, 0.92f, 1f);
            text.raycastTarget = false;
            go.transform.SetAsLastSibling();
            return button;
        }

        /// <summary>
        /// As the second press of the toolbar button (it un-presses, the app's Hide). The pointer is on the window at the press,
        /// and the stock code keeps a window up while it is: UIApp.hideApp waits for «hover» to clear, the alarm clock's HideApp
        /// for its frame's own «hover» — both are cleared first. The app's «live» flag goes false even when its HideApp refused,
        /// so the window itself is checked: still up — the app's HideApp once more, then a warning. The alarm clock's keyboard
        /// lock (set while the pointer is over its frame, released only by the pointer leaving) is released for a hidden frame.
        /// A window shown only by hovering the toolbar button hides on its own when the pointer reaches the «×» (it is outside the
        /// stock hover area), as when the pointer leaves the window.
        /// </summary>
        static void Close(UIApp app, MonoBehaviour frame)
        {
            if (app == null || frame == null) return;
            HoverProperty?.GetSetMethod(true)?.Invoke(app, new object[] { false });
            if (frame is AlarmClockUIFrame) AlarmFrameHover?.SetValue(frame, false);
            var b = app.appLauncherButton;
            if (b != null && b.toggleButton != null && b.toggleButton.CurrentState == UIRadioButton.State.True)
                Unpress(b);
            if (app.IsShowing)
                HideMethod?.Invoke(app, null);
            if (frame.gameObject.activeSelf && !app.IsShowing)
                HideAppMethod?.Invoke(app, null);
            if (frame is AlarmClockUIFrame && !frame.gameObject.activeSelf)
                InputLockManager.RemoveControlLock(AlarmClockLock);
            if (frame.gameObject.activeSelf)
                Log.Warning($"{app.GetType().Name}: its window is still on screen after the close button (app live: {app.IsShowing})");
        }

        /// <summary>
        /// The toolbar button goes dark as by a second click: SetFalse calls the app's «off», and the click's own handler
        /// (onLeftClickBtn — the launcher's «mutually exclusive» list) forgets the button as the pinned one; without it the launcher
        /// pins the closed app again the next time the pointer leaves a toolbar button (MutuallyExclusiveStockApplistHOVEROUT).
        /// The stock code does the same after changing a button's state (UIApp spawner, line ~1215556 of the decompile).
        /// </summary>
        internal static void Unpress(ApplicationLauncherButton b)
        {
            b.SetFalse(true);
            b.onLeftClickBtn?.Invoke(b.toggleButton);
        }

        /// <summary>
        /// For tests (the MCP bridge calls it by reflection): presses the top right «×» of the window of the app whose class is
        /// <paramref name="appType"/> (MessageSystem, ContractsApp…), as a click does — through the button's own handler. Answers
        /// what happened.
        /// </summary>
        public static string Press(string appType) => PressButton(appType, ButtonName);

        /// <summary>For tests: as <see cref="Press"/>, the bottom left «×».</summary>
        public static string PressBottom(string appType) => PressButton(appType, BottomButtonName);

        static string PressButton(string appType, string name)
        {
            foreach (var app in FindObjectsOfType<UIApp>())
            {
                if (app == null || app.GetType().Name != appType) continue;
                foreach (var frame in Frames(app))
                {
                    var t = frame.transform.Find(name);
                    var button = t != null ? t.GetComponent<Button>() : null;
                    if (button == null) return $"{appType}: no close button {name} on its window";
                    bool before = frame.gameObject.activeSelf;
                    button.onClick.Invoke();
                    return $"{appType}: window on screen {before} -> {frame.gameObject.activeSelf}, app live {app.IsShowing}, " +
                           $"toolbar button {app.appLauncherButton?.toggleButton?.CurrentState}" +
                           (frame is AlarmClockUIFrame ? $", keyboard lock {InputLockManager.GetControlLock(AlarmClockLock)}" : "");
                }
                return $"{appType}: no window frame";
            }
            return $"{appType}: no such app in this scene";
        }

        static void Once(string key, string message)
        {
            if (Failed.Add(key)) Log.Error(message);
        }
    }
}
