# Flight Sheet

Kerbalism science planner for the vessel you fly: where at the current body this vessel can still collect the most science — which orbit, which landing biome — and how long it takes. The «Set target» button gives MechJeb a flat landing spot in the chosen biome.

Toolbar button in flight and map view. Everything is counted when the window opens, on **Refresh**, and when the vessel, its body or its type changes.

## What the window shows

- **Experiments on board** — Kerbalism experiments of the vessel's parts, stock instant experiments, and for a crewed vessel the experiments of a kerbal on EVA. Science left at this body and its maximum. Data already on any vessel's drives counts as collected (Kerbalism's own bookkeeping), so nothing is proposed twice.
- **Cannot run on this vessel** — experiments ruled out by the vessel itself, with the reason: broken, no crew of the needed trait, out of samples, Kerbalism "requires" (crew count, living volume, building levels, parts), wrong body, an eccentric orbit needed.
- **Orbits, top 3** — circular orbits split by what Kerbalism sees there: low or high space, inner/outer radiation belt, magnetosphere (Kerbalism's own belt shapes), and where an experiment's altitude limit is (Kerbalism «requires» AltitudeMin/Max: the resource scanner's 50–200 km). For each: altitude range with an example, inclination (polar when biome experiments are there, any when it does not matter, or the range an experiment requires), science, data and sample needed vs free space on board, and per experiment the expected time to 90 % and to all of the science.
  Orbit times are estimates (the hint of the «Orbits» header): the share of time over each biome and in each belt over a long flight (ground track sampled over the body's rotation). A small biome is rarely under the orbit and stretches the "all" time.
- **Landing, top 3 biomes** — only for vessels of type **Lander** and only when SCANsat has at least 90 % of the body's biomes (setting). Only scanned cells count. Times on the ground are exact: data left / data rate.
- **Set target** — picks the flattest dry spot in the scanned part of the biome (slope over 25 m and 100 m, away from the biome edge) and sets it as MechJeb's landing target. Each next press gives another spot at least 5 km from the ones given before.

Not planned: flying in an atmosphere, splashed down, storms (they come when they come), eccentric orbits, SCANsat scanner science. Kerbalism conditions the planner does not model (temperature, radiation level, speeds...) are shown as notes under the experiment.

## In Kerbalism's vessel panel

Kerbalism's vessel panel (the monitor's INFO page, the telemetry window) gets a section **«Orbit science»** after
«Transmission», for any vessel it shows — also unloaded ones, in the space centre and the tracking station:

- **left on this orbit** — the science the vessel still collects without a burn, and the time to 90 %;
- **change orbit** — yes (with the new science), no or unknown; **where to** — a circular orbit at the height nearest the
  current one inside the band with the science (bands cut at the experiments' altitude limits, as in the window); of the inclinations tried (the current one, 0°, 90°, 180°, the experiments'
  limits) the one with the most new science, the cheapest of equal ones; **transfer Δv** — needed (with the reserve) of the
  vessel's; **why not** — no new science (or less than `MinGain`), no engines or fuel, not enough Δv, the vessel's Δv unknown
  (switch to the vessel once: the game's count is kept in the save; engines the game does not count, as KSP Interstellar
  Extended's, stay unknown).

New science is the science of subjects the current orbit does not give. The hint of a row tells the whole plan. Only for a
vessel on a closed orbit above the atmosphere, not at the Sun, with an experiment that works in space. Counted a little each
frame; counted again when the body, the orbit, the parts or the science left change, and once a minute; a change of the
vessel's Δv only re-weighs the advice.

## The window

Drawn like the windows of Homestead (the same window kit, copied into `src/UI`, so Homestead is not needed): it follows the
game's UI scale, each part has one main figure (the science left on the current orbit, on the best orbit, in the best biome),
experiments are tables, colour only marks what needs fixing (no room for data or samples, not enough sample, SCANsat scan too
low, a counting error). A part with «+» opens with a click. Folded parts and the position: `GameData/FlightSheet/PluginData/Windows.cfg`.

## Settings

`GameData/FlightSheet/Settings.cfg`: biome scan threshold, how many orbits/biomes, ground track sampling, landing spot search;
the section in Kerbalism's panel (`KerbalismPanel`), the least new science worth a move (`MinGain`), the Δv reserve (`DvReserve`, %).

## Requirements

KSP 1.12, Kerbalism 3.43 (with a science profile), SCANsat v21.1+, MechJeb 2.15.3+, Harmony 2 (`000_Harmony`), Module Manager not needed. KSP does not load the plugin without them.

## License

GPL v3 (the plugin calls MechJeb directly). Author: Geny.

## AI disclosure

Written together with Claude Code (Anthropic), model Claude Opus 5.5: the AI wrote the code, the author set the idea, reviewed the design and tested in game.

---

## Кратко по-русски

**Полётный лист** — окно (кнопка на панели в полёте и на карте): что этот корабль ещё может снять у текущего тела и где.

- Эксперименты на борту и сколько науки по ним осталось у тела; данные, уже лежащие на накопителях любых кораблей, считаются снятыми. Отдельно — эксперименты, которые на этом корабле работать не могут, и почему.
- Три лучшие орбиты: высота (низкий/высокий космос, пояса радиации, магнитосфера, пределы высоты приборов — например, сканер ресурсов на 50–200 км), наклонение, наука, место под данные и образцы, время по каждому эксперименту до 90 % и до конца. Время на орбите — оценка по доле времени над биомами за долгий полёт.
- Три лучших биома для посадки — только для типа «Спускаемый аппарат» и только если SCANsat разведал биомы тела не меньше чем на 90 %. Кнопка **Set** ставит в MechJeb цель посадки на ровном месте в разведанной части биома; повторное нажатие — другое место.

- В панели корабля Kerbalism (страница «ИНФО» монитора, окно телеметрии) у любого корабля на орбите — раздел **«Наука на орбите»**: сколько осталось на этой орбите, стоит ли её сменить («да, +N» / «нет» / «неизвестно»), куда, Δv перехода против Δv корабля и почему нет. Подсказка строки — весь план. Работает и в КЦК, и в станции слежения.

Нужны Kerbalism, SCANsat, MechJeb и Harmony. Мод написан в соавторстве с Claude Code (Anthropic, модель Claude Opus 5.5).
