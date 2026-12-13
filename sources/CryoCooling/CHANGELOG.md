# Changelog

## 0.1.1 — unreleased

- The descriptions of the three Saturn radiators of Bluedog are localization keys, English and Russian: an English game showed
  them in Russian.

## 0.1.0 — unreleased (in the build since 2026-11-04)

- Installed for good 2026-11-04: `Settings.cfg` `TestBuild = False` (saving no longer limited to `mcp_*`), after the
  saves were migrated (`tools/cooling/cc_migrate.py`: kerbalizm, mcp_test, geny_ai). Replaces SystemHeatCryoFix.

- Module Manager patch: BDB cryo tanks from SystemHeat to CryoTanks' ModuleCryoTank; one cooling price rule
  (1.4 × boiloff rate) for every ModuleCryoTank, cooling off by default; non-cryogenic resources without boiloff;
  CryoTanks' other fuels at rates from the same heat leak as LH2; BDB radiators as KSPIE radiators; stock radiators
  back to ModuleActiveRadiator; converters and drills without stock heat; SystemHeat modules removed, its parts hidden.
- CryoPowerGuard: cooling off at ≤ 25 % vessel charge, back on at ≥ 60 % while charging, loaded and in Kerbalism's
  background; tanks switched off by Kerbalism for an empty battery come back too; switched off by the player stays off.
- DoCatchup skipped on parts with CryoTankKerbalismUpdater on vessels Kerbalism runs (double boiloff on load); debris,
  which Kerbalism does not run, keeps its catch-up.
- Kerbalism's CryoUtils.ConsumePartResource replaced: an unloaded vessel's uncooled tank boiled twice its rate, the
  second half taken from every tank with the fuel, cooled ones included.
- Guard on long steps: switching cooling off or back on looks at the end of the step (rest of the vessel's measured
  rate; the last unclipped one when the battery is full); tanks without cryogenic fuel are ignored; one message and log
  line per vessel per 10 s.
- The guard also switches KSPIE's cryostats on the player's rule (KSPIE fork, step 4); the fork's patch puts the guard
  on cryostat parts, the save migration writes it into their snapshots.
- SystemHeat toolbar button hidden in the editor.
- Tank window (cooling step 5): on CryoTanks tanks Kerbalism runs (its updater on the part, not debris) the guard shows "Spend" (EC/s, or what cooling would cost while it
  is off) and "Boiloff" (what the tank would boil without cooling / what it boils), the same words as the KSPIE
  cryostat's window; the tank's own lines, which Kerbalism rewrites every step in its own words, are hidden (Harmony
  postfix on ModuleCryoTank.Update). Texts without ≥ ≤ ≈ − — the part window font has no such glyphs (they showed as
  boxes, the guard's "back on at ≥ N EC" line included).
- Test build: no saves outside mcp_* save folders.
