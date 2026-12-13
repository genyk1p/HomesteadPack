# Changelog

## 0.1.0 — 2026-12-02

First public release.

- The part action window is wider: stock width × `WidthMultiplier` (1.4 by default), once per window, before it caches its size;
  the rows and the collapsible module groups inside it get the extra width too.
- One-line captions that still do not fit (event buttons such as Kerbalism experiments, toggles, field names) shrink their font
  down to `MinFontScale` (0.75) instead of being cut off with an ellipsis; wrapping captions and input fields are not touched.
- Settings in `GameData/WiderPAW/Settings.cfg`.
- A few lines about the window layout go to `KSP.log` on the first windows of a session (`[WiderPAW]`).
