# Changelog

## 0.3.2 — 2026-12-22
- A grey line one pixel wide hung under the alarm clock's left edge after its «Add alarm» panel was opened and folded (a stock
  flaw: the game does not turn the folded panel off, only slides it behind the window). The folded panel is not drawn now.

## 0.3.1 — 2026-12-14
- Fix: the alarm clock's bottom left «×» hung in the empty space below the window. The area of its «Add alarm» panel is always on,
  left of the window and longer than it; only what stands in the window's width counts now.

## 0.3.0 — 2026-11-27

First public release (0.1.0–0.2.1 were not published; their entries are in CHANGELOG.md). What the mod does:
- a «×» at the top right and bottom left corners of every stock toolbar app window (messages, resources, alarm clock, action
  groups, contracts, engineer's report, Δv, maneuver tool...): a press does what the second press of the toolbar button does;
- the same two «×» on Kerbalism's vessel monitor (optional; Kerbalism is found by name).

New in 0.3.0:
- Kerbalism's monitor shown only by hovering (its toolbar button or the panel): a press of any mouse button inside it presses
  the toolbar button, as a click on it does (`SetTrue` and the launcher's click handler) — a click on a vessel's name no longer
  makes the panel go out with the details; it closes by the toolbar button or a «×» as a pressed one. Done when the mouse button
  goes down, before Kerbalism's own controls act; a press on a «×» is the «×» only. Test hook `KerbalismMonitorCloser.ClickInside()`.

## 0.2.1 — 2026-11-23
- Fix (0.2.0 broke Kerbalism): the strips' patches (`Monitor.Render` / `Planner.Planner.Render` and their `Height`) were made
  at the game's start. Harmony runs the static constructor of a patched method's class, and `Planner.Planner`'s one builds
  Kerbalism's styles, which need Kerbalism's textures, loaded only later by Kerbalism's own scenario. The constructor threw, and a
  static constructor that threw never runs again: Kerbalism's scenario failed to load and a NullReferenceException came every
  frame — the whole of Kerbalism was down for the session. Now only `Launcher.On_gui` is patched at the start (as in 0.1.0); the
  strips are patched at the panel's first drawing, when Kerbalism has made its launcher. A failure there takes the strip patches
  back and the monitor gets no «×» (a line in the log); without the strips the «×» are not drawn at all.
- Stock windows, the bottom left «×»: placed at the bottom of what is seen of the window, on every scan — the action groups'
  frame is 48 high and its body hangs below it, so the «×» was at the first row; where a control of the window is in that corner
  (the messages' «delete all»; the action groups' «edit action groups») the «×» stands just left of the window's bottom corner
  (not under it: in the Space Center and the editor the toolbar row is right under the windows).
- Review: a top «×» that fails no longer stops the bottom one nor the app's other frames (each logged once on its own); the
  monitor's «×» says in the log if the toolbar button stayed pressed after it (the panel would show again).

## 0.2.0 — 2026-11-22
- A second «×» at the bottom left corner of every stock app window (same size and action as the top right one). Test hook
  `StockAppCloser.PressBottom(appType)` next to `Press(appType)`.
- Kerbalism's vessel monitor: the «×» was too small (it fitted Kerbalism's 10-unit strip above the first row) — now it is the size
  of the stock windows' «×» (16, by Kerbalism's own scale), at the top right and the bottom left corners. Room for them: an empty
  strip is added above Kerbalism's first row (its strip grows from 10 to 20) and one of 20 below its last row (Harmony on
  `Monitor.Render` / `Planner.Planner.Render`, and on their `Height`, by which `Launcher.On_gui` sizes the panel), so the «×»
  covers none of Kerbalism's rows in any scene (in flight the menu row is at the top, elsewhere the vessel list is at the top
  and the filter row at the bottom). Without any of these members — no «×» at all and a line in the log.
- Kerbalism's monitor shows the «×» also when it is shown only by hovering its toolbar button; a press hides it there too
  (the toolbar button is un-pressed only if it is pressed).

## 0.1.0 — 2026-11-22
- A «×» at the top right corner of every stock app window (`UIApp` frames: `GenericAppFrame` and its kinds, the message
  system's frame). A press is the second press of the toolbar button: `SetFalse` (the app's `Hide`) and the click's own handler
  `onLeftClickBtn`, so the launcher forgets the app as pinned (otherwise it pinned it again at the next hover-out of a toolbar
  button). The pointer is over the window at the press, and the stock code keeps a window up while it is: the app's `hover` and
  the alarm clock frame's own `hover` are cleared first; the window itself (not the app's «live» flag) is checked after, still up —
  the app's `HideApp` again and a warning in the log; the alarm clock's keyboard lock (released only by the pointer leaving) is
  released. A window shown only by hovering hides when the pointer reaches the «×», as when it leaves the window.
- The apps are searched a few times after the scene starts (searching all objects is costly), their frames twice a second; a
  half-built button is taken off so the next pass tries again.
- Kerbalism's vessel monitor (`KERBALISM.Launcher`, Harmony on `On_gui`): a «×» while pinned, in the empty strip above the first
  row, sized by Kerbalism's own scale; the click is taken before Kerbalism's controls and closes on the button coming up (closing
  removes Kerbalism's input lock: on the button going down, the editor or the map behind the panel would get the button coming
  up); the panel stays hidden after it until its toolbar button is pressed or hovered again. Failures logged once per place.
