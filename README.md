# Homestead pack 0.11.0 (beta)

![A probe in orbit of Duna](images/duna.jpg)

**Download:** the [latest release](https://github.com/genyk1p/HomesteadPack/releases): the pack `HomesteadPack-0.11.0.zip`, the list for CKAN
`HomesteadPack-0.11.0.ckan` and the sources. Not the green «Code» button: that is only the source. What is new: [CHANGELOG.md](CHANGELOG.md).

A career of colonies for Kerbal Space Program 1.12.5: you found bases, they mine and build for good, ships fly your routes by
themselves, and everything costs money, people and time. The planets are 2.7 times larger (JNSQ), life support, radiation and
failures are real (Kerbalism), engines go up to fusion and warp (KSP Interstellar Extended).

The pack is **Homestead**, 22 small mods of ours, our patches to other mods, and changed files of KSP Interstellar Extended.
All other mods — 70 of them — are installed by CKAN from their authors, at the versions we play with.

**This is a beta.** It is played and tested by its author on one computer. A save may break. Start a new career, keep copies of it, and
tell us what went wrong.

## What you need

- Kerbal Space Program **1.12.5** with **both** expansions, Making History and Breaking Ground. Nothing else was tested.
- Windows (tested on Windows 10). Linux and macOS were never tried.
- A copy of the game for this pack alone: it changes the balance of many mods, an existing save will not survive it.
- 4.7 GB to download (kept in CKAN's cache) and 15 GB for the copy of the game with the mods: 20 GB of free disk space. 16 GB of memory
  at the least. Video memory at 3440×1440: 9 GB with full-size textures,
  5.5 GB with half-size ones.
- [CKAN](https://github.com/KSP-CKAN/CKAN/releases) 1.36 or newer.

## Installation

1. Copy the whole folder of the game to a new place, for example `C:\KSP_Homestead`. If it had mods, then in the copy keep only `Squad`
   and `SquadExpansion` in `GameData`, and delete the folder `CKAN`: it lists the old mods as installed, and CKAN would skip them. Start the game once and quit: it must reach the main menu.
2. In CKAN add this folder as a game instance (File, Manage game instances) and choose it. Refresh the list of mods.
3. File, *Install from .ckan...*, choose `HomesteadPack-0.11.0.ckan` from the download. Do **not** tick recommended or suggested mods. From a
   command line: `ckan install --no-recommends -c HomesteadPack-0.11.0.ckan`.
4. Unpack `HomesteadPack-0.11.0.zip` into the folder of the game, so that `GameData` lies over `GameData`. Agree to replace files: they are the
   changed files listed in `HomesteadPack/KSPIE-CHANGES.md` and two fixes listed in `HomesteadPack/CREDITS.md`.
5. Start the game. The first start is long and **stops for a question**: KSP Community Fixes asks whether to keep a cache of converted
   textures. Press *Yes* (0.3 GB on the disk, faster starts); until you answer, the loading bar stands still. Then Module Manager applies
   some 65 000 patches. On a fast computer (Ryzen 5 9600X, NVMe disk) the first start takes about two minutes, the next ones one.

Do not update the mods in CKAN afterwards: the pack is made for these versions. If CKAN did replace something, unpack the archive again.

## Updating from 0.10.0

1. Copy your save (its folder in `saves`): the update converts it, and a converted save does not go back to the old version.
2. Quit the game and unpack the new `HomesteadPack-0.11.0.zip` over the old one, agree to replace files. CKAN has nothing to do: its mods are the same.
3. Start the game and load the career. Ships and bases are converted when they are loaded; what changes for them is at the top of `HomesteadPack/CHANGELOG.md`.

From 0.9.4 install the pack anew, by the steps above.

## Before the first flight

Other mods greet a new player with windows of their own. All of them can be closed, most come once:

- **B9PartSwitch, «Serious Warning»** at the main menu: press OK. Bluedog Design Bureau and KSP Interstellar Extended both set the tanks of
  some parts; it does no harm.
- **Click Through Blocker**: pick how a window gets the focus (either way works with the pack) and press *Accept*.
- **Kopernicus**, about the Terrain Detail setting: OK. It comes again whenever you change that setting.
- **Kerbal Changelog**, **Toolbar Controller**, the game's own news and tutorials: close them.
- **Scatterer**'s small window: Alt+F10 or Alt+F11 hides it.

And two things to set:

- **Settings, Graphics, Terrain Detail: `JNSQ_Default`**, not lower. Below it the space center floats some 30 m over the ground and planes
  break on the runway. Higher settings cost frames and give little.
- Start a **new career**. The window «Getting started» opens at the Space Center and checks the settings the pack is made for: press
  *Fix* on every line that is not as needed.

## Good to know

- Your ships are built by the ships department: «Launch» puts a ship in a queue, it needs money and days. Flown ships come back to the list.
- Homestead's windows are on the toolbar of the Space Center. A «?» beside a caption explains it when the mouse is over it,
  a «?» in the title of a window opens the help about that window. New here? Open the help and begin with «Where to start».
- **If you change the language of the game**, delete `ModuleManager.ConfigCache`, `ModuleManager.ConfigSHA`, `ModuleManager.Physics` and
  `ModuleManager.TechTree` in `GameData`: they keep the names of the old language, and some field trials would not count.
- Texts are in English and Russian.

## Known problems

- KSP.log holds several hundred error lines of other mods on every start (Scatterer, Waterfall, B9PartSwitch and others). They were there before the
  pack and do not harm the game.
- With KSP Interstellar Extended an empty helium engine can hold back the gas of the whole vessel: shut it down.
- A long time warp close to a planet is slow. That is how Kerbalism and the game's own limits work.
- Contracts of Sentinel telescopes and comets are off: Kopernicus breaks the first, JNSQ has no comets.

## If something is wrong

Write in the [thread of the pack](https://forum.kerbalspaceprogram.com/topic/232343-1125-beta-homestead-pack-094-a-career-of-budgets-ship-queues-and-working-colonies-jnsq-kerbalism-kspie/)
on the KSP forum. Please attach:

- `KSP.log` from the folder of the game, taken **right after** the problem, before the next start;
- what you did and what you expected, and the save if it is about a save.

## The mods of the pack

- **Homestead** — colonies, bases, routes, departments, finances, ship storage, field trials
- **AlarmWarpGuard** — time warp never runs through an alarm that should stop it
- **BatteryAging** — batteries lose capacity with age and cycles
- **ClearAlarmNames** — alarms of the stock alarm clock named by vessel and body
- **CryoCooling** — one cooling model for every cryogenic tank
- **ExperimentAlarm** — a button that sets an alarm for the end of a Kerbalism experiment
- **FlightSheet** — where this vessel can still collect the most science
- **IdleGimbalLock** — gimbals of idle engines stay neutral
- **KerbinNuclearBan** — nothing radioactive leaves Kerbin's surface
- **LauncherRating** — rates a launcher in the VAB and saves it into a library
- **MagBootsClickFix** — clicks on parts keep working after a spacewalk in magnetic boots
- **MechJebTweaks** — additions to MechJeb: landing, docking, ascent
- **MonitorFilterSave** — Kerbalism's vessel list remembers its filters
- **NearbyTransfer** — resource transfer between two vessels near each other
- **NightKSCFix** — the space center does not go black at night
- **PartTitleSearch** — part search by titles only
- **PortWeld** — weld two docked ports into one joint
- **RelayFormation** — spreads relay satellites evenly over an orbit
- **ScanChecklist** — a checklist of SCANsat scans in the editor
- **SurveyedLanding** — MechJeb lands only on surveyed ground
- **UniAdapter** — one adapter part shaped in the editor
- **WiderPAW** — wider part action windows
- **WindowCloseButtons** — a close button in the stock windows that lack one

And patches: folders `zzz_*` (balance, missing numbers, parts hidden because they repeat others) and `000_RuOverrides` (Russian texts).

## Licenses and credits

See [CREDITS.md](CREDITS.md), [KSPIE-CHANGES.md](KSPIE-CHANGES.md) and [Licenses](Licenses). The sources of our mods are in [sources](sources), the changed KSP Interstellar
Extended has a repository of its own: https://github.com/genyk1p/KSP-Interstellar-Extended. All of them together, as this version was built, are in `HomesteadPack-0.11.0-source.zip` of the release. The pack is not affiliated with the authors of the mods it stands on, nor with the
makers of Kerbal Space Program.

## AI disclosure

Homestead, our mods, the patches and these texts are written together with Claude Code (Anthropic), models Claude Opus 5.5 and 5.6: the AI wrote the
code and made the models of the buildings, after sketches drawn with ChatGPT; the author set the design, decided the rules and tested in game.
