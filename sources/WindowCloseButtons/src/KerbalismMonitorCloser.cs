using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI;
using KSP.UI.Screens;
using UnityEngine;

namespace WindowCloseButtons
{
    /// <summary>
    /// Kerbalism's vessel monitor — the panel of its «vessels» toolbar button (KERBALISM.Launcher; in the editor the same panel
    /// is the planner) — has no close button: it closes by the second press of the toolbar button. Here it gets a «×» at its top
    /// right and its bottom left corners, the size of the stock windows' «×», in empty strips added above the first row and below
    /// the last (so the «×» covers none of Kerbalism's rows). A press un-presses the toolbar button if it is pressed, as the second
    /// press does, and hides the panel; Kerbalism keeps the panel open while the pointer is over it, so after the press the panel
    /// stays hidden until its toolbar button is pressed or hovered again. A press inside the panel shown only by hovering presses
    /// the toolbar button (<see cref="PinOnClick"/>, since 0.3.0), so the panel stays open. Kerbalism is found by name: without it (or with its
    /// members renamed) a line in KSP.log and nothing else. The vessel info windows of Kerbalism (KERBALISM.Window) have their
    /// own «×» already.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class KerbalismMonitorCloser : MonoBehaviour
    {
        /// <summary>Kerbalism's own empty strip above the first row (Launcher.On_gui: Space(10)).</summary>
        const float KerbalismTopStrip = 10;
        /// <summary>The «×» (as the stock windows' «×», 16) and its gap to the panel's edges.</summary>
        const float Size = 16, InsetX = 3, InsetY = 2;
        /// <summary>Added above the first row (with Kerbalism's strip: the «×» and its gaps) and below the last row.</summary>
        const float AddedTop = Size + 2 * InsetY - KerbalismTopStrip, AddedBottom = Size + 2 * InsetY;

        static FieldInfo winRect, launcherButton;
        /// <summary>Kerbalism's own scale of its panel (Styles.ScaleFloat: its UI scale × the game's); null — the game's only.</summary>
        static MethodInfo scaleFloat;
        /// <summary>The panel was closed by the «×» and the pointer may still be over it: keep it hidden (see the class).</summary>
        static bool closedByUs;
        /// <summary>The left button went down on a «×»: the panel closes when it comes up there (see <see cref="Prefix"/>).</summary>
        static bool pressing;
        static GUIStyle style;

        void Awake()
        {
            try
            {
                var t = AccessTools.TypeByName("KERBALISM.Launcher");
                if (t == null)
                {
                    Log.Info("Kerbalism is not installed: its monitor gets no close button");
                    return;
                }
                winRect = AccessTools.Field(t, "win_rect");
                launcherButton = AccessTools.Field(t, "vesselListLauncher");
                scaleFloat = AccessTools.Method("KERBALISM.Styles:ScaleFloat", new[] { typeof(float) });
                if (scaleFloat == null)
                    Log.Warning("Kerbalism's Styles.ScaleFloat not found: the monitor's close button follows the game's UI scale only");
                var onGui = AccessTools.Method(t, "On_gui");
                var monitorRender = AccessTools.Method("KERBALISM.Monitor:Render");
                var monitorHeight = AccessTools.Method("KERBALISM.Monitor:Height");
                var plannerRender = AccessTools.Method("KERBALISM.Planner.Planner:Render");
                var plannerHeight = AccessTools.Method("KERBALISM.Planner.Planner:Height");
                if (winRect?.FieldType != typeof(Rect) || launcherButton?.FieldType != typeof(ApplicationLauncherButton) || onGui == null
                    || monitorRender == null || monitorHeight?.ReturnType != typeof(float)
                    || plannerRender == null || plannerHeight?.ReturnType != typeof(float))
                {
                    winRect = null;   // Press: «not patched»
                    Log.Warning("Kerbalism is not as expected (Launcher.win_rect, vesselListLauncher, On_gui; Monitor and Planner.Planner " +
                                "Render, Height): its monitor gets no close button, and a click in it does not pin it");
                    return;
                }
                renders = new[] { monitorRender, plannerRender };
                heights = new[] { monitorHeight, plannerHeight };
                harmony = new Harmony("WindowCloseButtons.KerbalismMonitor");
                // Only On_gui here (KERBALISM.Launcher has no static constructor of its own). The strips (Render, Height) are
                // patched at the first drawing of the panel (AddStrips): Harmony runs the static constructor of the patched
                // method's class, and Planner.Planner's one builds Kerbalism's styles, which need Kerbalism's textures — loaded
                // only by Kerbalism's scenario (Kerbalism.OnLoad: Textures.Init, then UI.Init makes the Launcher). Run at the
                // game's start, as 0.2.0 did, it threw, and a static constructor that threw never runs again: Kerbalism was
                // broken for the whole session (its scenario failed to load, NullReferenceException every frame).
                harmony.Patch(onGui,
                    prefix: new HarmonyMethod(typeof(KerbalismMonitorCloser), nameof(Prefix)),
                    postfix: new HarmonyMethod(typeof(KerbalismMonitorCloser), nameof(Postfix)));
                Log.Info("Kerbalism's monitor gets close buttons (its empty strips at its first drawing)");
            }
            catch (Exception e)
            {
                winRect = null;   // Press: «not patched»
                Log.Error($"patching Kerbalism's monitor failed, it gets no close button and no pinning by a click: {e}");
            }
        }

        static Harmony harmony;
        static MethodInfo[] renders, heights;
        /// <summary>The strips above and below the panel's rows: 0 — not patched yet, 1 — patched, -1 — failed (no «×» then:
        /// without the strips a «×» would cover Kerbalism's rows).</summary>
        static int strips;

        /// <summary>
        /// Patches Kerbalism's Render and Height (the monitor's and the planner's) for the strips, once, at the first drawing of
        /// the panel (Launcher.On_gui, before its body: Height and Render of this very event are already the patched ones). By
        /// then Kerbalism has made its Launcher, so its styles are built (see <see cref="Awake"/>). Any failure takes back what
        /// was patched: a strip in Render without its room in Height (or the other way) would cut the panel's last row off.
        /// </summary>
        static void AddStrips()
        {
            try
            {
                foreach (var render in renders)
                    harmony.Patch(render, prefix: new HarmonyMethod(typeof(KerbalismMonitorCloser), nameof(RenderPrefix)),
                        postfix: new HarmonyMethod(typeof(KerbalismMonitorCloser), nameof(RenderPostfix)));
                foreach (var height in heights)
                    harmony.Patch(height, postfix: new HarmonyMethod(typeof(KerbalismMonitorCloser), nameof(HeightPostfix)));
                strips = 1;
                Log.Info("Kerbalism's monitor: empty strips added above and below its rows, close buttons in them");
            }
            catch (Exception e)
            {
                strips = -1;
                Log.Error($"Kerbalism's monitor: adding the empty strips failed, the monitor gets no close button: {e}");
                foreach (var m in renders.Concat(heights))
                {
                    try { harmony.Unpatch(m, HarmonyPatchType.All, harmony.Id); }
                    catch (Exception u) { Log.Error($"Kerbalism's monitor: taking back the strip patch of {m.DeclaringType}.{m.Name} failed: {u}"); }
                }
            }
        }

        static ApplicationLauncherButton Button(object launcher) => launcherButton.GetValue(launcher) as ApplicationLauncherButton;

        static bool Pinned(ApplicationLauncherButton b) =>
            b != null && b.toggleButton != null && b.toggleButton.CurrentState == UIRadioButton.State.True;

        /// <summary>Inside the panel's area, before Kerbalism's first row: the top strip grows to hold the «×».</summary>
        static void RenderPrefix() => GUILayout.Space(Scale(AddedTop));

        /// <summary>After Kerbalism's last row: the bottom strip for the «×».</summary>
        static void RenderPostfix() => GUILayout.Space(Scale(AddedBottom));

        /// <summary>The panel's height (Launcher.On_gui sizes its area by it) with the added strips.</summary>
        static void HeightPostfix(ref float __result) => __result += Scale(AddedTop + AddedBottom);

        /// <summary>The «×» at the top right of a panel at <paramref name="r"/> (GUI coordinates: y down), in the top strip.</summary>
        static Rect TopCross(Rect r)
        {
            float s = Scale(Size);
            return new Rect(r.xMax - s - Scale(InsetX), r.yMin + Scale(InsetY), s, s);
        }

        /// <summary>The «×» at the bottom left, in the bottom strip.</summary>
        static Rect BottomCross(Rect r)
        {
            float s = Scale(Size);
            return new Rect(r.xMin + Scale(InsetX), r.yMax - s - Scale(InsetY), s, s);
        }

        /// <summary>Where a click on a «×» counts: the «×», its gaps to the panel's edges and as much on the inner side, the whole
        /// height of its strip — the strips are empty, Kerbalism's rows start right beyond them.</summary>
        static Rect TopHit(Rect r)
        {
            var c = TopCross(r);
            float x = c.xMin - Scale(InsetX);
            return new Rect(x, r.yMin, r.xMax - x, Scale(KerbalismTopStrip + AddedTop));
        }

        static Rect BottomHit(Rect r)
        {
            var c = BottomCross(r);
            float h = Scale(AddedBottom);
            return new Rect(r.xMin, r.yMax - h, c.xMax + Scale(InsetX) - r.xMin, h);
        }

        static float Scale(float v)
        {
            try
            {
                if (scaleFloat != null) return (float)scaleFloat.Invoke(null, new object[] { v });
            }
            catch (Exception e)
            {
                scaleFloat = null;
                Fail("scale", e);
            }
            return v * GameSettings.UI_SCALE * GameSettings.UI_SCALE_APPS;
        }

        /// <summary>
        /// Before Kerbalism draws: the click on a «×» is taken here, ahead of Kerbalism's own controls (IMGUI gives an event to the
        /// first control that asks), by last frame's rectangle; and a panel closed by the «×» is kept hidden. The panel closes
        /// when the button comes up, not when it goes down: closing removes Kerbalism's input lock at once, and the editor picks a
        /// part, the map an orbit, by the button coming up (Input.GetMouseButtonUp in their Update) — in the frame it comes up
        /// their Update has run with the lock still on. A press elsewhere inside the panel pins it (<see cref="PinOnClick"/>) —
        /// also when the strips failed and there are no «×».
        /// </summary>
        static void Prefix(object __instance)
        {
            if (strips == 0) AddStrips();
            try
            {
                var b = Button(__instance);
                if (closedByUs)   // set only by a «×», so only with the strips
                {
                    if (b == null || Pinned(b) || b.IsHovering)
                        closedByUs = false;
                    else
                    {
                        var hidden = (Rect)winRect.GetValue(__instance);
                        hidden.width = 0;   // Kerbalism shows the panel only while the pointer is in a rectangle of non-zero width
                        winRect.SetValue(__instance, hidden);
                    }
                    return;
                }
                var r = (Rect)winRect.GetValue(__instance);
                var e = Event.current;
                if (e == null) return;
                // without the strips no «×» is drawn: then every press inside is the panel's
                bool onCross = strips == 1 && e.button == 0 && r.width > 0
                               && (TopHit(r).Contains(e.mousePosition) || BottomHit(r).Contains(e.mousePosition));
                if (e.type == EventType.MouseDown && onCross)
                {
                    e.Use();
                    pressing = true;
                }
                else if (e.type == EventType.MouseUp && pressing && e.button == 0)
                {
                    pressing = false;
                    if (!onCross) return;   // moved off the «×» before letting go: no close, as a button
                    e.Use();
                    Close(__instance, b);
                }
                else if (e.type == EventType.MouseDown && r.width > 0 && r.Contains(e.mousePosition))
                    PinOnClick(b);   // the event is left to Kerbalism's own controls
            }
            catch (Exception ex)
            {
                Fail("prefix", ex);
            }
        }

        /// <summary>After Kerbalism draws: the two «×» on top of the panel.</summary>
        static void Postfix(object __instance)
        {
            if (strips != 1) return;
            try
            {
                var r = (Rect)winRect.GetValue(__instance);
                if (r.width <= 0 || Event.current?.type != EventType.Repaint) return;
                var top = TopCross(r);
                int font = Mathf.Max(9, Mathf.RoundToInt(top.height * 0.95f));
                if (style == null || style.fontSize != font)
                {
                    style = new GUIStyle(GUI.skin.label)
                    {
                        alignment = TextAnchor.MiddleCenter, fontSize = font, fontStyle = FontStyle.Bold, padding = new RectOffset(0, 0, 0, 0),
                        clipping = TextClipping.Overflow,
                    };
                }
                var pointer = Event.current.mousePosition;
                var old = GUI.color;
                DrawCross(top, TopHit(r).Contains(pointer));
                DrawCross(BottomCross(r), BottomHit(r).Contains(pointer));
                GUI.color = old;
            }
            catch (Exception ex)
            {
                Fail("postfix", ex);
            }
        }

        /// <summary>A «×» as the stock windows' one: a dark square, a light cross, reddish under the pointer.</summary>
        static void DrawCross(Rect cross, bool over)
        {
            GUI.color = new Color(0, 0, 0, 0.45f);
            GUI.DrawTexture(cross, Texture2D.whiteTexture);
            GUI.color = over ? new Color(1f, 0.55f, 0.45f) : new Color(0.92f, 0.92f, 0.92f);
            GUI.Label(cross, "×", style);
        }

        /// <summary>
        /// For tests (the MCP bridge calls it by reflection): what a click on a «×» of the monitor does, without the pointer (the
        /// click's place is checked in <see cref="Prefix"/>; both «×» do the same). Answers what happened.
        /// </summary>
        public static string Press()
        {
            if (winRect == null) return "not patched (Kerbalism missing or changed)";
            if (strips != 1) return strips == 0 ? "the monitor was not drawn yet (its strips are patched at its first drawing)" : "adding the strips failed (see KSP.log)";
            var launcher = AccessTools.Field(AccessTools.TypeByName("KERBALISM.UI"), "launcher")?.GetValue(null);
            if (launcher == null) return "no Kerbalism launcher";
            var b = Button(launcher);
            if (!Pinned(b) && ((Rect)winRect.GetValue(launcher)).width <= 0) return "the monitor is not shown";
            Close(launcher, b);
            return $"closed, toolbar button {b?.toggleButton?.CurrentState}";
        }

        /// <summary>
        /// A press of any mouse button inside the panel shown only by hovering (its toolbar button or the panel itself) presses
        /// the toolbar button, as a click on it does (todo/kerbalism-monitor-click-tz.md, player's word 2026-11-27): the click
        /// on a vessel's name makes the panel the vessel's details — smaller, the pointer off it — and the hovered panel would go
        /// out; pressed, it stays until the toolbar button or a «×». Must be done when the button goes down: Kerbalism's
        /// controls take the press then too (Lib.IsClicked is on MouseDown) and run it at the frame's Repaint; the details are
        /// smaller, the next Update finds the pointer off the panel and hides it (width 0) — by the time the button comes up
        /// there is nothing left to pin. The launcher learns the press as from a click (its «pinned app»; the stock handler
        /// turns a pinned stock app off, as a real click does), as <see cref="StockAppCloser.Unpress"/> does for the other way.
        /// </summary>
        static void PinOnClick(ApplicationLauncherButton b)
        {
            if (b == null || b.toggleButton == null || Pinned(b)) return;
            try
            {
                b.SetTrue(true);
                // the stock handler sets the app pinned before it, if any, to False: that app's own «off» (maybe another mod's) runs here
                b.onLeftClickBtn?.Invoke(b.toggleButton);
            }
            catch (Exception e)
            {
                Fail("pin", e);
            }
            if (!Pinned(b))
                Fail("pin state", new InvalidOperationException("the toolbar button did not stay pressed after a click inside the panel"));
            else if (Said.Add("pin"))
                Log.Info("Kerbalism's monitor: a click inside the panel shown by hovering pressed its toolbar button (said once)");
        }

        static readonly HashSet<string> Said = new HashSet<string>();

        /// <summary>
        /// For tests (the MCP bridge calls it by reflection): what a press inside the monitor shown by hovering does, without the
        /// pointer (the press's place is checked in <see cref="Prefix"/>). Answers the toolbar button's state after.
        /// </summary>
        public static string ClickInside()
        {
            if (winRect == null) return "not patched (Kerbalism missing or changed)";
            var launcher = AccessTools.Field(AccessTools.TypeByName("KERBALISM.UI"), "launcher")?.GetValue(null);
            if (launcher == null) return "no Kerbalism launcher";
            var b = Button(launcher);
            if (Pinned(b)) return "already pressed";
            if (((Rect)winRect.GetValue(launcher)).width <= 0) return "the monitor is not shown";
            PinOnClick(b);
            return $"toolbar button {b?.toggleButton?.CurrentState}";
        }

        /// <summary>The toolbar button, if pressed, as by its second press (StockAppCloser.Unpress: the launcher forgets it as
        /// pinned too); the panel hidden at once — also one shown only by hovering, the pointer being over it.</summary>
        static void Close(object launcher, ApplicationLauncherButton b)
        {
            if (Pinned(b))
            {
                StockAppCloser.Unpress(b);
                // still pressed: the next frame's Prefix sees it pinned and Kerbalism shows the panel again — the «×» did nothing
                if (Pinned(b))
                    Fail("close", new InvalidOperationException("the toolbar button stayed pressed after the «×»: the panel shows again"));
            }
            closedByUs = true;
            var r = (Rect)winRect.GetValue(launcher);
            r.width = 0;
            winRect.SetValue(launcher, r);
        }

        static readonly HashSet<string> Failed = new HashSet<string>();

        /// <summary>A failure, said once per place (the scale, the press, the drawing): one place must not hide another.</summary>
        static void Fail(string where, Exception e)
        {
            if (!Failed.Add(where)) return;
            Log.Error($"Kerbalism monitor close button: {where} failed (said once for it): {e}");
        }
    }
}
