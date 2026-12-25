# Changelog

## 0.2.1 — unreleased

- A long tooltip stays on the screen: near an edge it moves to where there is room for it.

## 0.2.0 — 2026-12-12

- **First public release.** A window in the VAB rates the vessel in the editor, taken whole as a launcher without payload:
  the tonnes it puts on a 100 km circular orbit of the home world, Δv and TWR per stage with that payload, lift-off TWR, a
  steep-ascent warning for a weak upper stage. «Save launcher» moves the root to the top of the stack (for the stock Merge)
  and saves it into `Ships/VAB/rocket` as `Launcher_<N>t` (`_v2`, `_v3`…) with a rating line in its description. Tuned on
  JNSQ; on a stock-sized Kerbin the rating is conservative — see README, «How it counts». Versions 0.1.x below were not
  published.
- An API for other mods (`LauncherRating.Api`, `ApiVersion` 1; see README, «For other mods»): the rating of the vessel in the
  editor without given payload parts, checks of other mods before «Save launcher» (a refusal greys the button with the mod's
  text), an event after a launcher is saved, writing a launcher from a craft node in any scene (the root moved to the top of
  the stack, references to the cut parts dropped, the name and the rating line as the window writes them), the tonnes of a
  rating line, the folder.
- Nothing changes for a player without such a mod.

## 0.1.1 — 2026-12-05

- Save launcher moves the root to the top part of the stack first (the stock Root tool's move), and writes the root first
  in the craft: a launcher rooted at a tank in its middle could not be merged under a payload — Merge holds a craft by its root.
  Refuses to save with a part in hand or a vessel that is not one piece after the move; says by which part Merge will
  hold the launcher when the game does not take the top part as a root.

## 0.1.0 — 2026-11-30

- First version: the VAB window — the payload the vessel (taken whole, as a launcher) puts on a 100 km circular orbit of the
  home world, Δv and TWR per stage with it, a steep-ascent warning for a weak upper stage; Save launcher into
  `Ships/VAB/rocket` under `Launcher_<N>t` / `Ракетоноситель_<N>т` with versions, a rating line in the description.
  Refuses a vehicle that does not reach the orbit even empty, or that plainly carries a payload.
