# Changelog

## 0.1.0 — 2026-12-02

First public release.

- Maneuver, SOI change, apoapsis, periapsis and transfer window alarms are named by their vessel and event («vessel: SOI entry
  (Minmus)»), the details go into the notes: body, Δv, burn time, where the orbit after the maneuver leads, altitude, from and to.
- New alarms are named at once, the existing ones when the game loads; the details are refreshed every few seconds, open rows of
  the alarm list are renamed at once.
- A name or notes the player wrote are never replaced: only the stock default name, empty notes and the mod's own text (kept in
  the save) change. A text made without the live data (another scene, the node executed, the vessel not active) does not replace
  a fuller one; a fired alarm is left as it is.
- Burn time as the navball estimates it (first node of the active vessel), otherwise how long before the node the burn starts.
- English and Russian.
