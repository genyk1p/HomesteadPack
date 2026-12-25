# Changelog

## 0.4.4 — unreleased

- A long tooltip stays on the screen: near an edge it moves to where there is room for it.

## 0.4.3 — unreleased

- With Surveyed Landing's ban on (its own settings, read from the game database), landing spots only in ground with SCANsat
  high-resolution altimetry, also its `MarginKm` around the spot: «Set target» no longer gives a target the autopilot
  refuses. The biomes stay in the plan; a biome without such ground has a grey «Set target» saying why. The home planet,
  no Surveyed Landing or its ban off — as before.

## 0.4.2 — unreleased

- The panel's hint «needs Δv ≈ …» says «about» (ru «около»): the game's font has no «≈», it showed a box.
- Review of 0.4.1: the same orbit is no longer listed twice, nor an orbit that gives only a part of another of the same band.
  Only neighbouring pieces with the same plans were joined, so a band cut at two limits could give the same plan below and above
  the middle piece (an experiment of low space below and above the scanner's 50–200 km over a body whose low space goes higher
  than 200 km), or a piece giving a part of its neighbour (low-space science alone under 50 km, under «it + the scanner» at
  50–200), each a row of its own, pushing another band's orbit out of the three. Now a range whose science another range of the
  band gives too gets no row (of two equal ones the lower stays); a second-best inclination of a range is weighed against the
  other ranges' rows and their kept second-best rows the same way (BEEP alone at 0° from under and over the scanner's 50 km).
- A narrow piece is cut off too (pieces narrower than 100 m only stay with their neighbour): before, a piece narrower than two
  margins was joined to its neighbour, and the neighbour's height nearest the orbit (a margin from its edge) could fall into it,
  on the wrong side of the limit — the scanner's 200 km under a band edge at 204 km gave the advice 201.75 km, where the scanner
  gives nothing (no JNSQ body does this with the scanner now; belt edges could).

- The advice's inclination is a degree inside an experiment's inclination limits (81° for the resource scanner's 80–100°, not
  80°): the advice is a burn the player flies, and 79.8° after it gave nothing (seen in game over Ike, from 0°).
- The window's list: an orbit at any inclination stays beside one at a given inclination that gives all it gives and more (over
  Ike «above 200 km, any» beside «polar, 105–200 km», which gives it and the scanner): any inclination is the cheaper move.

## 0.4.1 — unreleased

- Orbits are counted also between the experiments' altitude limits (Kerbalism «requires» AltitudeMin/Max,
  AtmosphereAltMin/Max): a band of altitudes (low or high space, a belt, the magnetosphere) is cut where a limit is inside it,
  each piece counted at its own height. Before, a band was counted at one height only — the window's list at the band's
  example height, the advice in Kerbalism's panel at its height nearest the current orbit, — and an experiment that works in a
  part of the band only was lost on one side and found on the other: over the Mun the resource scanner (polar orbit, 50–200
  km) was in the panel's advice (+24 at 198 km) and not in the window's list (the low band, from 12 km, was counted at 49).
  Now the window lists «low orbit, polar, 50–200 km» too, and the advice tries each piece at its height nearest the orbit.
  Neighbouring pieces with the same plans are one orbit in the list (counted at the example height of the whole); a piece
  narrower than an orbit can be held in is not cut off (changed in 0.4.2). The window's Δv of a listed orbit is the cheapest option of the advice
  inside its altitude range.
- «Inclination any» only when every inclination tried gives the same plan: an orbit only one inclination gives science on (the
  resource scanner wants 80–100°) shows that inclination («polar»), not «any».

## 0.4.0 — unreleased

- Section «Orbit science» in Kerbalism's vessel panel (the monitor's INFO page and the telemetry window), for any vessel the
  panel shows — the active one, another one in flight, in the space centre, in the tracking station: the science left on its
  orbit and the time to 90 %, whether to change the orbit (yes, +N / no / unknown), where to (a circular orbit at the band's
  height nearest the current one; of the inclinations tried — the current one, 0°, 90°, 180° and the experiments' limits — the
  one with the most new science, the cheapest of equal ones), the transfer Δv against the vessel's,
  and why not (no new science, no engines or fuel, not enough Δv, the vessel's Δv unknown). The hint tells the plan in full:
  the new science by experiment, the move, «even better» when a richer orbit is out of reach, and what to take before the
  move. Only for a vessel on a closed orbit above the atmosphere of a body that is not the Sun, with an experiment that works
  in space. In flight a click on the advice of the active vessel opens the flight sheet window.
- A Harmony postfix after Kerbalism's `Telemetry.Render_science` (Kerbalism is not changed; method not found — one line in
  KSP.log, no section). Counted per vessel and spread over frames (steps go on while a frame has had less than 3 ms of them; a
  step — one plan — is not split), counted again when the orbit, the body, the parts or the science left change, and once a
  minute anyway; a change of the vessel's Δv only re-weighs the advice. «counting…» only before the first count.
- Experiments of an unloaded vessel are read from its saved Kerbalism modules, each matched to the part's prefab the way
  Kerbalism's background does; their state (selected, broken, samples left, prepared, under a fairing) from the save.
- Setting `KerbalismPanel = false` turns the section off. Ground tracks of a body are kept up to 24 inclinations.
- Needs Harmony (`000_Harmony`).

## 0.3.0 — unreleased

- Δv of the move to each listed orbit (column «Δv, m/s», on a closed orbit only), with the reserve (`DvReserve`, 10 %), and
  whether the vessel has it: «not enough» in Ember with the word. The target is the band's height nearest the current orbit,
  circular, at the orbit's inclination (any — the current one). The vessel's Δv is the game's own count in vacuum.
- The Δv of a move: two impulses (Hohmann) with the plane turned in the first, in the second or apart where the speed is lowest,
  and for a turn of 60° and more «raise the apoapsis, turn there, come down» inside the sphere of influence — the least.
  A turn at an apsis of an ellipse is the turn of the heading at that latitude (more than the change of inclination off the
  line of nodes, impossible for a plane that does not pass it). The target height is held a margin inside the band (on the
  edge the situation is the next band's). The window names the move: «to a circular 203 km, inclination 90°».
  Pure functions with tests (`src/Core`, `tests/FlightSheet.Tests`, 16).
- The game's Δv count of the active vessel is asked again once a second until it is ready; a stock 0 with an engine of KSP
  Interstellar Extended on board is «unknown» (the stock count does not see those engines).
- The planner keeps the science of each plan by subject: the science another orbit adds is that of the subjects the current one
  does not give (for the advice in Kerbalism's panel, next).
- Settings `MinGain`, `DvReserve`, `KerbalismPanel`. The vessel's Δv is kept in the save with the time it was counted
  (vessel module `FlightSheetShipDv`; a save without the mod loads as before).

## 0.2.0 — unreleased

- The window is drawn like the windows of Homestead (the same window kit, copied into `src/UI`): it follows the game's UI scale,
  so the `FontSize` setting is gone (KSP's own scale is used now); one palette, numbers with the language's decimal mark.
- Each part has one main figure: the science left on the current orbit, on the best orbit, in the best biome.
- Experiments and plans are tables: the name, the science, the time to 90 % and to the end; notes on their own lines under them.
- Colour only for what needs fixing: not enough room for data or samples, not enough sample, SCANsat scan below the threshold,
  a counting error.
- «Set target» (was «Set») is grey when the vessel has no MechJeb or the biome has no landing spot, and says why.
- The note about orbit times is the hint of the «Orbits» header. Folded parts and the window's position are kept in
  `GameData/FlightSheet/PluginData/Windows.cfg`.

## 0.1.0 — unreleased

- First version: toolbar window in flight and map view.
- Experiments on board (Kerbalism, stock instant ones, a kerbal's EVA experiments on crewed vessels) with the science left at the current body; the ones that cannot run on this vessel, with the reason.
- Top 3 orbits: altitude range (low/high space, radiation belts, magnetosphere), inclination, science left, per experiment the expected time to 90 % and to all of it.
- Window text size is a setting (FontSize, default 18): KSP's own font is tiny on big screens.
- Top 3 landing biomes for vessels of type Lander, when SCANsat has at least 90 % of the body's biomes; the Set button gives MechJeb a flat landing spot in the biome, each next press another one.
