# Launcher Rating

Rates a launch vehicle in the VAB: how many tonnes it puts on a 100 km circular orbit of the home world, and saves it into
the `rocket` folder of the VAB crafts under a name that says so — `Launcher_92t`, then `Launcher_92t_v2`… (in a Russian game
`Ракетоноситель_92т`).

Forum topic: https://forum.kerbalspaceprogram.com/topic/232338-112x-launcher-rating-020-rate-a-launch-vehicle-in-the-vab-by-the-tonnes-it-lifts-to-orbit-save-it-as-a-ready-launcher/

The vessel in the editor is taken **whole, as a launcher without payload**: stages are not sorted out, building a launcher
and not a launcher with a payload on it is up to you. The window shows:

- the payload in whole tonnes (rounded down);
- each stage with that payload on top: Δv and thrust-to-weight at ignition;
- lift-off thrust-to-weight with the payload, and the Δv the orbit needs;
- a warning when an upper stage ignites below TWR 0.9: such a launcher needs a steep ascent (in MechJeb clear «Automatic
  Altitude Turn», turn end altitude about 100 km, target apoapsis about 130 km) — with the automatic turn MechJeb lays it flat
  low in the air and the weak stage falls back, and with a 100 km target it comes to apoapsis too slow to circularize;
- the name it will be saved under, and the **Save launcher** button.

Saving works like the stock Save button (the craft, its thumbnail, the load window's record), only into
`saves/<save>/Ships/VAB/rocket/` (made when missing). The vessel in the editor takes the name, and its description gets a
line `Lifts 92 t to a 100 km circular orbit (rated: year 13, day 248)` (the game's date) — in place of such a line written before, your own
text is kept. The version counts only names of the game's language: a launcher saved in Russian is not renamed. The folder
you save to with the stock button stays as it was.

Before saving, the root goes to the top part of the launcher's stack (since 0.1.1): the stock **Merge** picks a craft up by
its root and attaches it by that part's free node, so a launcher rooted at a tank in its middle (both its nodes taken)
attaches nowhere. The move is the stock Root tool's own; the note under the button says it was made (undo takes it back),
and the root is written first in the craft (the stock tool leaves the old root first there). Not saved while a part is in
your hand, or when the vessel is not one piece after the move; when the game does not take the top part as a root, the
launcher is saved as it is and the note says by which part «Merge» will hold it.

## Refusals

Only sure ones, otherwise the launcher is rated and saved as it is:

- it does not reach the orbit even without payload, its lift-off TWR is below 1.2 even then, or it lifts less than a tonne;
- a payload is plainly on it: above the stack decoupler that fires last (on the side away from the engines that burn before
  it) there is a pod, a probe core or a crew seat. A free decoupler on top, a fairing, or an upper stage of tanks and an
  engine is fine. So save a launcher with its payload decoupler on top: without it, an upper stage with a probe core above
  the last decoupler reads as a payload.

The window also says when the stock Δv calculation is off in the game settings (the stages come from it), and when the stock
calculation gave a burn with engines no thrust or Isp (it is left out of the rating, said in the window). While the stock
calculation counts the vessel anew after a change, the window waits («Counting the stages…») and does not save.

## How it counts

Stages come from the stock Δv simulation of the vessel (the numbers of the stock Δv window; boosters burning with the core
are its business). A payload P sits on top and every stage carries it: a burn gives `Isp·g0·ln((m0 + P) / (m1 + P))`. Isp lies
between sea level and vacuum by the air pressure, which here falls e times every 400 m/s of Δv spent (sea level Isp counted
at the home world's pressure, not at the body chosen in the stock Δv window). The payload is the largest P with

- Δv not less than the ideal Δv of the orbit — a Hohmann ellipse from the surface less the world's turn, from the game's
  radius, gravity and day (3 846 m/s on JNSQ Kerbin) — plus **1 220 m/s of ascent losses**;
- lift-off thrust-to-weight not less than 1.2.

The losses are fitted to a test flight of 2026-11-30 on JNSQ: a 758 t launcher (4 solid boosters, a core with five RD-180,
an upper stage with a Rhino) with 107.3 t on top came about 270 m/s short of a 100 km orbit, flown by MechJeb with a steep
ascent; it is rated at 92 t. The numbers are in `GameData/LauncherRating/Settings.cfg` (orbit altitude, losses, the pressure
fade, the TWR limits): more test flights may tune them.

**Tuned on JNSQ.** On a stock-sized Kerbin the ideal Δv is about 2 430 m/s and a good ascent to 100 km takes some
3 400–3 450 m/s, so the losses there are nearer 1 000 m/s. With 1 220 the rating is conservative on stock: it asks about
200 m/s more than needed and names a smaller payload, so it errs to the safe side. Set `losses`
in `Settings.cfg` for your system (a value near 1 000 should suit stock; not checked by a test flight).

## Installation

- **CKAN:** search for "Launcher Rating" (once it is indexed).
- **By hand:** download the zip from [Releases](https://github.com/genyk1p/LauncherRating/releases) and copy
  `GameData/LauncherRating` into the game's `GameData` folder.

Safe to add to an existing save. Removing it leaves the launchers it saved (they are stock craft files, the rating line in
their description is plain text).

## Similar mods

- Orbital Payload Calculator — a full payload calculator: any body, any target orbit and latitude, its own ascent-loss
  simulation, engine roles and asparagus staging. Use it to design a rocket for a given orbit.
- Kerbal Engineer Redux, MechJeb, the stock Δv window — Δv and TWR per stage, no payload.

Launcher Rating answers one fixed question — the tonnes to a 100 km circular orbit of the home world — and keeps the vehicle
as a ready launcher: named by that number, its root at the top for the stock Merge, in its own folder, so that a payload can
be put on a known launcher later.

## Building

```
dotnet build src -c Release
dotnet test tests/LauncherRating.Tests
```

The build references the game's own assemblies; the KSP install path defaults to the Steam location, override it with the
`KSPDIR` environment variable or `-p:KSPDIR=...`. The DLL lands in `GameData/LauncherRating/Plugins`. The tests check the
rating, the stack top and the craft root without the game.

## For other mods

`LauncherRating.Api` (since 0.2.0; read `ApiVersion`, now 1 — the field is missing in 0.1.x). The signatures carry only types of
the game and .NET, so another mod can bind them by name through reflection without referencing this assembly
(`Delegate.CreateDelegate` on the exact signature). Exceptions of other mods' checks and listeners are logged, never thrown at
the player.

- `int RateCarried(ShipConstruct ship, ICollection<Part> carried)` — the tonnes the vessel in the editor lifts when the parts
  `carried` are its payload (their mass taken out of every burn); −1 — refused, `string LastWhy()` says why in the game's
  language (the stock Δv calculation off, the stages not counted yet — ask a second later, a carried part dropped before the
  last burn, or the window's own refusals).
- `void AddSaveCheck(string owner, Func<ShipConstruct, string> check)` — run by the window before it lets a vessel be saved as a
  launcher; a text refuses («owner: text», the button greyed). One check per owner.
- `event Action<string, ShipConstruct, int> LauncherSaved` — after «Save launcher» wrote the file: its path, the vessel, the
  tonnes.
- `string WriteLauncher(ConfigNode craft, uint topPersistentId, int tonnes, string extraLine)` — writes a craft node (with the
  payload's parts taken out) into `Ships/VAB/rocket` as a launcher in any scene: the root moved to the part `topPersistentId`,
  references to missing parts dropped, the template name, the description `extraLine` + the rating line. The path, or null and
  `LastWhy()`.
- `int TonnesOf(string description)` — the tonnes of a rating line (−1 — none); `string Folder()` — `Ships/VAB/rocket` of the
  game loaded now.

## Requirements

KSP 1.12, nothing else: only the stock game is read.

## License

GPL v3 (the window kit comes from Homestead, same author, GPL v3). Author: Geny.

## AI disclosure

Written together with Claude Code (Anthropic), model Claude Opus 5.5: the AI wrote the code, the author set the idea and
tested in game.
