# Scan Checklist

A checklist of SCANsat scans in the editor (VAB and SPH), so a mapping probe does not leave without a scanner it needs.

Pick a body: the window lists SCANsat's coverage of it by each scan type, and at every scan the body is not covered to
100 % by, a mark:

- **green tick** — the vessel carries a scanner of this scan;
- **red cross** — it does not, though a part with this scan is unlocked (the hint lists those parts with their altitudes:
  from, to, best);
- **no mark** — the scan is done (100 %, exactly: 99.9 % is not done), or no scanner of it is unlocked yet.

Scans: altimetry low and high res, visual low and high res, biomes, anomalies, anomaly details, resources low and high res
(SCANsat's `SCANtype`). A scanner is any part module `SCANsat` or `ModuleSCANresourceScanner` (SCANsat's module of the stock
M700 and M4435) whose `sensorType` has the scan's bit — parts of other mods count by themselves. «Unlocked» is what the
editor's parts list offers: not hidden, node researched and part bought (or an experimental part of a contract); in a sandbox
every part that is not hidden.

The body list runs from the star outwards, each planet followed by its moons; bodies not discovered yet (Homestead's discovery, Research Bodies) are
not in it. Arrows step through it, a click on the name opens it.

## Where the numbers come from

SCANsat keeps its maps only in the space centre, in flight and in the tracking station, not in the editor. The mod reads
every body's coverage (and Research Bodies) when you go into the editor; nothing scans while you build, so the numbers stay
true there. The note under the table says so. After «Revert to VAB / SPH» the numbers of your last visit to the editor
stay (SCANsat still holds what the reverted flight scanned).
If something could not be read, the window says so (no data, no marks) and KSP.log says why.

## The window

Drawn like the windows of Homestead (the window kit is copied in `src/UI`, Homestead is not needed). Toolbar button in the VAB
and SPH. Until you drag it, the window sits under Kerbal Engineer Redux's editor window; then where you left it. Open or
closed, the place and the body are kept in `GameData/ScanChecklist/PluginData/Windows.cfg`.

## Requirements

KSP 1.12. SCANsat 21.1 (without it the window says so), Research Bodies and Kerbal Engineer Redux are optional. All three are
read by name at run time: the plugin has no hard dependency.

## License

GPL v3 (the window kit and the Research Bodies reading come from Homestead, same author, GPL v3). Author: Geny.

## AI disclosure

Written together with Claude Code (Anthropic), model Claude Opus 5.5: the AI wrote the code, the author set the idea and
tested in game.
