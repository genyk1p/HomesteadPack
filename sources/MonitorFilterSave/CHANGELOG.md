# Changelog

## 0.3.0 — 2026-11-27

- The vessel type icon at the left of a row in Kerbalism's vessel list asks at once «go to the vessel?» — the same question and buttons as the icon in a selected vessel's details (in flight «go / target / stay», elsewhere «go / stay»), tooltip «go to vessel!». The active vessel's icon still selects it; the name selects as before. A Harmony postfix after `Monitor.Render_vessel` changes the tooltip and click of the row it has just added. Test hook `VesselJump.ClickIcon(name)`.

## 0.2.0 — unreleased

- «Delete vessel» in the «Config» tab of Kerbalism's vessel panel, with a confirmation window (the vessel, its situation, the crew and their fate); removes it as the tracking station's «Terminate» does. Needs HarmonyKSP.

## 0.1.0 — unreleased

- Kerbalism's vessel list keeps its vessel type filters between game sessions (`PluginData/filters.cfg`).
