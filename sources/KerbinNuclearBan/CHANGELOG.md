# Changelog

## 0.5.2 — 2026-12-08

- For other mods, called by name: `KerbinNuclearBan.LaunchCheck.BlockingSnapshot(part, quantity, maxLines)` — what keeps a part's
  snapshot (a PART node as an inventory slot keeps it, with its items at any depth; a stack of `quantity` copies) on Kerbin,
  and `Cargo.Of(ConfigNode, quantity)` behind it.
  Homestead asks it before a place of its Kerbin warehouse leaves as a parcel by a route.

## 0.5.1 — 2026-11-24

- The message of the reputation lost on landing shows its minus: «Репутация -N» with a hyphen — the game's font has no «−»
  (U+2212), it showed a box.

## 0.5.0 — 2026-11-23

- A kerbal's personal inventory alone, for other mods' virtual flights (called by name, no reference needed):
  `KerbinNuclearBan.LaunchCheck.BlockingKerbal(kerbal, maxLines)` — what keeps it from leaving Kerbin, and
  `LandingKerbal(kerbal, maxLines)` — what a landing on Kerbin is punished for (a landing penalty above 0); lines for a
  window, or null. Homestead's passenger routes ask it before a flight from or to Kerbin's surface: a passenger carries
  his inventory, and a virtual flight has no vessel for the lock on the pad or the landing penalty to see.

## 0.4.0 — 2026-11-13

- A check for other mods, called by name (no reference needed): `KerbinNuclearBan.LaunchCheck.BlockingParts(parts, crew,
  maxLines)` for the editor's ship and `BlockingCraft(craftNode, crew, maxLines)` for a saved craft give the cargo that would
  lock the launch, as lines for a window, or null. The same rule as the lock on the pad (items at any depth, the crew's
  personal inventories, sealed fuel). Homestead's ship department asks it before it takes money for a ship that would stay
  on the pad (queueing, maintenance, rollout, launch).
- The assembly's KSPAssembly version was left at 0.2.0 in 0.3.0; it follows the mod's version again.

## 0.3.0 — 2026-11-13

- Sealed fuel: a part module may declare fuel built into the part, not a resource (a string field `sealedFuel =
  Resource,amount`, read by name, no reference to the mod that has it). It counts as that resource for the landing and crash
  penalties and in the cargo lists, but does not lock a launch from Kerbin (`sealedBlocksLaunch = False` in Settings.cfg).
  For Homestead's small fission plant: bought in the VAB sealed with its 165 kg of fresh fuel, it may leave Kerbin to be
  deployed into a colony elsewhere.
- `ActivatedMetal` (Homestead, activated steel of a D-T tokamak) is listed as radioactive. It lives only in colony depots and
  routes for now, which this mod does not see: the entry counts only if the resource is ever in a part's tank.

## 0.2.0 — 2026-11-10

- Inventory items count as cargo: an item stowed in any inventory (a cargo container, a pod's own slots), an item inside an item
  (a container stowed in a container, at any depth), a stack of items (N times the resources), and the personal inventory of
  every kerbal aboard. Before, only the parts' own tanks were read, so uranium or antimatter in a container left Kerbin.
  Covers the launch lock, the landing and crash penalties (loaded and unloaded vessels) and the editor warning, which now also
  reads the crew assigned to the craft and refreshes when an item is put in or taken out.
- Fix: the game events were never subscribed (a static handler made `EventData.Add` throw in `Loader.Start`), so a vessel
  destroyed on rails in Kerbin's atmosphere cost nothing. Now it costs the crash penalty in any scene (also while the player is
  in the space center or the tracking station), including a vessel still loaded but on rails and a hyperbolic entry.
- Fix: parts exploding while the flight scene is torn down (seen when a vessel is launched from flight over one standing on
  the pad) no longer count as a crash.
- The landing penalty is for coming down from above Kerbin's atmosphere: a vessel that has stood on Kerbin and has not left the
  atmosphere since does not pay it (a kerbal stepping out of a hatch or an external seat, or taking an item on a ladder and
  letting go; a plane from the runway). A vessel split off another one (EVA, decoupling, undocking, a part dropped in EVA
  construction) takes over its state, so a piece of a locked vessel stays locked. On touchdown the cargo is read again, so a
  tank that blew up on landing pays the crash penalty only, not the landing one too.
- No "Launch forbidden" window for a kerbal on EVA.
- An unreadable item no longer unlocks a vessel: the last scan result is kept and the error logged once.
- Russian crash text: "на земле" instead of "на его поверхности" (the game's grammar engine turned it into "на него").

## 0.1.0 — 2026-10-31

- First version: no launch of radioactive cargo or antimatter from Kerbin, editor warning, reputation penalties for landing and crashes, low-level category, settings in Settings.cfg.
