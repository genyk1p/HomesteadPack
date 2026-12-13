# CryoCooling

One cryo cooling model for a Kerbalism + KSP Interstellar Extended + Bluedog Design Bureau game: every cryogenic tank is
cooled by electricity under one price rule, SystemHeat is taken off all parts, waste heat is KSPIE's only.
Part of the Homestead pack; not published on its own.

## What it does

**Module Manager patch** (`GameData/CryoCooling/Patches`, pass `:AFTER[zzz_CryoTanks]`):
- BDB cryo tanks on SystemHeat (`ModuleSystemHeatCryoTank`, 110 parts) become CryoTanks' `ModuleCryoTank`, run by
  Kerbalism like every other cryo tank. The Delta IV DCSS 5 m loses its second boiloff module (`ModuleBdbBoiloff`).
- Every `ModuleCryoTank` (BDB, CryoTanks, Mk4, Making History, KSPIE magnetic nozzles): cooling cost per fuel =
  1.4 × boiloff rate (%/h) EC/s per 1000 units in the tank; module cost 0; cooling off by default. Non-cryogenic
  resources (HTP, ammonia, gaseous methane) neither boil nor cost. The other fuels of CryoTanks tanks boil at rates
  derived from the same heat leak as their LH2 (`tools/cooling/cc_rates.py`).
- Radiators: SystemHeat had renamed the stock `ModuleActiveRadiator`; it is renamed back. The 19 BDB radiators become
  KSPIE radiators (`FlatFNRadiator` + WasteHeat; area = SystemHeat output at 400 K / σ·400⁴, at most 170 m²/t;
  `tools/cooling/cc_radiators.py`), without electricity.
- Converters and drills with a `ThermalEfficiency` curve run at 100 % at any temperature and make no heat;
  `ModuleCoreHeat` is removed.
- All other SystemHeat modules are removed (loops, Silly Photon Drives engines); SystemHeat's own parts are hidden.
  SystemHeat stays installed (CKAN needs it for BDB).

**Plugin** (`CryoCooling.dll`, Harmony; CryoTanks, Kerbalism and SystemHeat are found by name at run time):
- `CryoPowerGuard` on every cryo tank: when the whole vessel's charge is at or below 25 % it switches cooling off, at
  60 % or more while the battery charges it switches back on what it (or Kerbalism, for an empty battery) switched off.
  Switched off by the player stays off; the part window has "Don't switch cooling back on". Loaded vessels through
  Kerbalism's `ResourceUpdate`, unloaded ones through its background `BackgroundUpdate`. On long steps (time warp,
  background) it looks at the end of the step, so cooling does not empty the battery or flip on and off every step.
  Tanks with no cryogenic fuel (cooling costs nothing) are left alone. Messages go to Kerbalism's message list.
  Thresholds in `Settings.cfg`. KSPIE's cryostats (our KSPIE fork, step 4) are guarded the same way: their cooling
  switches are the modules' `isDisabled`; the guard comes with the fork's `Patches/CryostatBoiloff.cfg` (on `:FINAL`,
  after IFS adds the cryostats), which also switches the cryostats to the player's rule only when CryoCooling is installed.
- Tank window: on CryoTanks tanks Kerbalism runs (its `CryoTankKerbalismUpdater` on the part, not debris) the guard's "Spend" and "Boiloff" lines replace the tank's
  own `BoiloffStatus` / `CoolingStatus` (hidden after each `ModuleCryoTank.Update`), worded like the KSPIE cryostat's.
  The part window font (TextMeshPro) has no ≥ ≤ ≈ −: texts use words and ASCII signs.
- Double boiloff on load fixed: `ModuleCryoTank.DoCatchup` is skipped on parts with Kerbalism's `CryoTankKerbalismUpdater`
  on vessels Kerbalism runs (it already boiled the unloaded time); debris, which Kerbalism does not run, keeps the catch-up.
- Double boiloff in Kerbalism's background fixed (Kerbalism 3.43): `KERBALISM.CryoUtils.ConsumePartResource` took the
  boiled fuel off the tank and then again from the vessel's resource cache, spread over every tank with that fuel. The
  prefix replaces the method for every caller: only the direct take from the tank is left.
- SystemHeat's empty toolbar button in the VAB/SPH is not shown.
- Test build switch (`Settings.cfg`, `TestBuild`): with `True` saving is refused outside save folders named `mcp_*`
  (for testing before the saves are migrated). `False` since the install for good (2026-11-04).

Replaces `SystemHeatCryoFix`. Needs Kerbalism, CryoTanks, Module Manager, Harmony and KSPIE — our fork (KSPMods/KSPIE):
the radiators, and the cryostats' rule and patch (`boiloffPercentPerHour`, `CryostatBoiloff.cfg`); with upstream KSPIE
the guard leaves the cryostats alone and says so in KSP.log.

## Saves

Migrate every save made before this mod (`tools/cooling/cc_migrate.py`, with the game closed): it renames the BDB tanks'
and radiators' SystemHeat modules (otherwise the BDB tanks load with cooling off by default and the guard takes that for
the player's choice) and writes the guard and Kerbalism's updater into the snapshot of every cryo tank of every vessel,
CryoTanks / Mk4 / DLC tanks included, and the guard into every part with a KSPIE cryostat (otherwise an unloaded vessel
runs without the guard until it is loaded once). `tools/cooling/cc_restart.py <folder> --deploy CryoCooling --migrate`
closes the game, installs and migrates the whole save folder.

## Tests

`dotnet test KSPMods/CryoCooling/Tests` — the guard's decision (`src/Core`, no KSP reference).

## AI disclosure

Written with Claude Code (Anthropic), model Claude Opus 5.5: the AI generated the code; the author set the rules,
checked the design and tests in game.

## По-русски

Одна модель охлаждения криобаков на электричестве: SystemHeat снят со всех деталей, тепло — только KSPIE. Цена охлаждения
у всех баков — 1,4 × скорость кипения (%/ч) EC/с на 1000 ед. топлива в баке; по умолчанию выключено. Сторож: при заряде
корабля ≤ 25 % выключает охлаждение сам, при ≥ 60 % и зарядке — включает снова; выключенное игроком не трогает.
Исправлено двойное кипение: при загрузке корабля (`DoCatchup`) и в фоне Kerbalism (`CryoUtils.ConsumePartResource`).
Стоит в сборке с 2026-11-04 (сейвы перенесены `tools/cooling/cc_migrate.py`). Тестовый режим (`TestBuild = True` в
`Settings.cfg`) не сохраняет игру вне сейвов `mcp_*` — только для испытаний на непереносённых сейвах.
