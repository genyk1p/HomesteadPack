# Surveyed Landing

Landing only where the ground is known: flat spots of a biome in SCANsat-surveyed ground for MechJeb's landing target,
and no autopilot landing in unsurveyed ground.

## The window «Landing site»

In MechJeb's window list (beside MechJeb's Landing Guidance), for the body the vessel is at:

- **SCANsat survey** of the body: high-resolution altimetry and biomes, %. No cell with high-resolution altimetry — the window
  says which scan is missing and offers nothing else.
- **Biomes with surveyed ground** (cells with high-resolution altimetry and the biome scan): how much of the biome is surveyed
  and how many spots were found. The spots are searched a few milliseconds each frame, the chosen biome first.
- **Up to 5 spots of the chosen biome**, at least 5 km apart, best first: latitude and longitude as MechJeb's Landing Guidance
  takes them (degrees, minutes, seconds), height, slope (the worse over 25 and 100 m), roughness (the worst slope within
  300 m — room for a miss), distance to the biome's edge, day or night there now, the angle off the current orbit's plane
  (smaller — a cheaper turn).
- **Set** — the spot becomes MechJeb's landing target (seen by MechJeb's landing autopilot and by «Landing (Geny)» of
  MechJebTweaks).
- A warning when MechJeb's current target is outside surveyed ground.

The count starts again when SCANsat's coverage of the body grows by half a percent (by any bit after half a minute), or on
**Count again**.

## The ban

Surveyed ground for a landing is a SCANsat cell (1°) with **high-resolution altimetry** (`AltimetryHiRes`), and every cell
within **1 km** of the target must have it (a miss lands in known ground too). Low-resolution altimetry is not enough.

- **MechJeb «Land at target»** and **MechJebTweaks «Landing (Geny)»** do not start for a target outside surveyed ground; the
  message on screen says which scan is missing. MechJeb itself is not changed: Harmony prefixes on its landing autopilot.
  The target is the place on the vessel's current body (MechJeb lands at the target's coordinates there).
- **During a landing** the target can still be moved (Landing Guidance's fields, «Pick on map», SCANsat's map): moved outside
  surveyed ground, it is put back to the last surveyed one within half a second (the autopilot is not stopped — stopped over
  the ground the vessel would fall).
- **MechJeb «Land somewhere»** lands at a surveyed flat spot (slope up to 10°) instead of wherever it falls: the one nearest to
  where the vessel comes down (suborbital), or nearest to the ground track of the next two orbits (from orbit, no plane
  change if a spot lies under the track). The spot becomes MechJeb's target and is shown on screen. No surveyed ground — the
  autopilot does not start. On a suborbital path a spot farther than 20 km from the impact point, or (without an atmosphere)
  needing more Δv than the vessel has, is not taken: the message says how far the nearest one is. In an atmosphere the impact
  point is MechJeb's own prediction (with the air): the first press switches it on, press again a few seconds later. If the
  game does not know the vessel's Δv (engines it does not count), the message says the fuel was not checked.
- **The Translatron's ABORT** lands straight down as before: it has already cut the thrust over the ground.
- **The home planet** (Kerbin) is surveyed everywhere: no ban, «Land somewhere» as MechJeb does it.
- If this SCANsat has no such scan types, the mod does nothing (a warning in KSP.log).

All numbers are in `GameData/SurveyedLanding/Settings.cfg`; `Enabled = false` turns the ban off (the window stays).

The tech tree tells about the window and the ban, as MechJeb tells its own windows: a «features» part (never in the VAB) in
the node `FeatureTech` (unmannedTech, next to MechJeb's landing; empty, or the ban off, — no part). The window itself is not
tied to a node.

Flight Sheet (0.4.3+) takes its landing spots from the same surveyed ground, so its «Set target» never gives a target the ban
refuses.

## Requirements

KSP 1.12, SCANsat v21.1+, MechJeb 2.15.3+, Harmony 2 (`000_Harmony`). KSP does not load the plugin without them.
MechJebTweaks is optional.

## License

GPL v3 (the plugin calls MechJeb directly). Author: Geny.

## AI disclosure

Written together with Claude Code (Anthropic), model Claude Opus 5.5: the AI wrote the code, the author set the idea and the
rules and tests in game.

---

## Кратко по-русски

**Место посадки** — окно в списке MechJeb: разведка SCANsat у текущего тела, биомы с разведанной землёй, до 5 ровных мест
выбранного биома (координаты в градусах, минутах, секундах, как их вводят в «Помощник посадки»; высота, уклон, неровность
вокруг, до края биома, день или ночь, угол от плоскости орбиты) и кнопка **Set** — место целью посадки MechJeb.

Запрет: разведанная земля — клетка SCANsat со съёмкой высоты высокого разрешения, и такая же съёмка на 1 км вокруг цели.
«Посадка в цели» MechJeb и «Посадка (Geny)» MechJebTweaks в неразведанную цель не включаются, на экране сказано, какой
съёмки не хватает. «Посадка где-нибудь» сама выбирает разведанное ровное место (ближе к точке падения или к трассе орбиты) и
садится в него как в цель; ничего не разведано — не включается. Цель, сдвинутая во время посадки в неразведанное, сама
возвращается на прежнюю разведанную. На Кербине — без запрета; аварийная посадка Translatron — как была. Настройки —
`Settings.cfg`. В дереве технологий (узел `FeatureTech`, по умолчанию unmannedTech) — «деталь-возможность» с описанием окна и
запрета, как у окон MechJeb; само окно открыто с начала игры.

Нужны SCANsat, MechJeb и Harmony. Мод написан в соавторстве с Claude Code (Anthropic, модель Claude Opus 5.5).
