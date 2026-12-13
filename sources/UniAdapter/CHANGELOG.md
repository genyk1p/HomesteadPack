# Changelog

## 0.7.0 — 2026-12-12

- **A colour and a texture for the adapter.** Two choosers in the part window, editor only:
  - **Colour:** unpainted (the light grey of 0.6, the default), white, dark grey, black, orange, gold foil, silver metal
    (the last two shine in their colour), olive.
  - **Texture** of the outer wall: none (the plain shell of 0.6, the default), smooth, corrugated, dark, foam, Saturn, Saturn
    flat, metallic, ridges over the colour. The ends and the inner wall of a textured adapter get panels of their own.
  - A colour tints a texture, «unpainted» shows it as drawn.
  - A texture keeps its density whatever the size: the nearest whole number of tiles along the wall (Saturn: one over the
    whole wall, four bands around) and around it, so there is no seam. Changing the texture re-tiles the visible mesh only:
    the collider and the drag stay.
  - Symmetry copies change together, a copy and a saved craft keep the look; Undo steps through it. In flight the choosers
    are hidden.
  - Older crafts have no look saved: unpainted, no texture — as they were. An id the file no longer has (a colour taken out
    of `Looks.cfg`) falls back to the default with a line in KSP.log.
- **`GameData/UniAdapter/Looks.cfg`** lists the colours and textures, written by hand: a node adds one, no rebuild (restart
  the game). Its header explains the keys. A bad value skips its node with a line in KSP.log, the others stay; a misspelt
  or repeated key, or an unknown `UNIADAPTER_` node, is a line there too.
- The textures are copies from Decoupler Shroud 0.9.2 (MIT; nav0t, JadeOfMaar, linuxgurugamer), with its license in
  `Textures/`; Decoupler Shroud itself is not needed.
- Nothing of the look changes mass, cost, strength, heat or drag.

## 0.6.3 — 2026-12-11

- **A merge or a subassembly could put the parts next to the adapter in the wrong place.** Change the adapter's length (or
  diameters) in the editor, save at once — the craft, or a subassembly — then merge that craft or place that subassembly:
  the adapter and the parts it had moved stood where they were before the change, inside their neighbours. KSP-Recall's
  AttachedOnEditor (installed with TweakScale) keeps each part's position and puts the part back there on a merge or a
  subassembly, and it refreshes that position only when the editor saves the ship. Now every change made in the adapter's
  window takes an editor undo state once the sliders stop for 0.3 s, as the stock variant switch does: the positions are
  fresh before the player saves, and **Undo / Redo now step through the adapter's changes** too.

## 0.6.2 — 2026-12-05

- **«Diameters by the neighbours» next to a fairing base took the fairing's width.** A 6.25 m Bluedog fairing base (SAF)
  gave 8.875 m once its fairing was built, and 6.25 m before — the part's drag cube is the whole fairing, not the ring the
  adapter stands on. Now:
  - a neighbour with a fairing (stock `ModuleProceduralFairing`, SimpleAdjustableFairings' `ModuleSimpleAdjustableFairing`)
    gives its profiles only, its drag cube is not asked: the same answer before and after the fairing is built. Only when
    the profiles cannot decide (several, none of them the size of the node towards the adapter — Bluedog's MOL and Gemini
    adapters) the stock fairing's base diameter chooses among them;
  - a part with exactly one size profile (`srf` aside, no Mk2 / Mk3 / mod-size profile beside it) keeps that profile against
    a wider drag cube, which often spans more than the mount: an engine bell, a tank sphere, an inflated heat shield, a phased
    array. The cube still wins when the part's node towards the adapter is of the cube's size, not of the profile's (a
    1.25 m tank that lists a 0.625 m profile), and when it is narrower than the profile (a 1.25 m battery that lists a 2.5 m
    one). Parts with several profiles (KSPIE's docking ports) or with no size profile choose by the cube as before.
- Over all parts loaded in the author's build (stock, Bluedog, KSPIE and others; their stack nodes and prefab drag cubes)
  this changes the answer on 63 one-profile parts and 30 fairing parts, each time to the part's own profile; nothing else.

## 0.6.1 — 2026-11-26

First public release (the earlier versions were not published; their entries are in CHANGELOG.md). What the mod does:
- one structural part, the Universal Adapter, shaped in the editor: top and bottom diameter, length, strength (own or «as the
  stiffest neighbour»), heat step; mass, cost, node size, strength and heat follow the shape, and so do the mesh, the hollow
  collider and the drag;
- the material is the lightest one open in the tech tree (two more with the Community Tech Tree);
- a part window in English and Russian with sliders, number entry and a totals line.

New in 0.6.1:
- The shell's colour as meant: light grey (0.78), not half of it. The material had no texture, and KSP's shaders take their
  default grey one then, which halved the colour (the adapter looked dark grey beside stock parts).

## Editor tab — 2026-11-18 (a config only; the plugin unchanged, still 0.6.0)
- `Patches/HomesteadTab.cfg`: with Homestead and Filter Extensions installed, the adapter is a subcategory of the Homestead tab
  of the editor sidebar, last after its six («Homestead Adapters», shown in Russian as «Homestead: переходники» by Homestead's
  translation of subcategory names). It replaces the tab «Наши моды» of the build's local `zzz_MyFilters` (player's word
  2026-11-17). Without Homestead the adapter stays in the stock tabs only.

## Build tools — 2026-11-11 (the project's model check; the mod itself unchanged, still 0.6.0)
- `tools/gen_config.py` is one of the generators of the project's model check (`tools/model_check`, `todo/model-check-tz.md`):
  `--strict` exits 3 when anything differs from the model (another non-zero exit is a failure of the script), and the
  check also compares the copies installed in the game (`--gamedata`, default the Steam KSP GameData) — "deploy the mod".
- The part config's header names the model it was generated from: `// model FROZEN <hash>` (the economy's FROZEN commit,
  `tools/wolf_economy/economy/verify_frozen.py`); comparisons skip that line, so a re-freeze alone changes nothing.
  Writing refuses while the model's numbers are not frozen; `--force` writes anyway and marks the header `UNFROZEN`.

## Build tools — 2026-11-09 (stage А7; the mod itself unchanged, still 0.6.0)
- Stage А7 of `todo/adapter-tz.md`: `tools/check_cache.py`, run by every build after the model check (`--strict`, a
  warning only) — the part in the game's final config (`ModuleManager.ConfigCache`) against `Parts/uniAdapter.cfg`:
  the mod's values and its own nodes unchanged, exactly the modules the build's mods are expected to add (KSP-Recall
  FundsKeeper, StealBackMyFunds, AttachedOnEditor; KSPIE 2 × ThermalPowerTransport), no others (TweakScale, Kerbalism),
  title / manufacturer / description / tags translated, two stack nodes of different size (Filter Extensions'
  adapter rule). Every .cfg of the mod (part, texts, patch): an installed copy missing or different from the mod's
  ("deploy"), or a cache not made from it — by the SHA-256 Module Manager records in `ModuleManager.ConfigSHA`, not by
  file times ("start the game once"). The build passes `KSPDIR` to it.
- The parts registry (`todo/parts-registry.md`) does not exist yet: the record it should give this part is written
  there.

## 0.6.0 — 2026-11-09
- Stage А6 of `todo/adapter-tz.md`: the part window (stock PAW), texts en-us and ru. Editor: sliders with number entry
  (PAW numeric mode) for the diameters, length, strength k and the node offsets (−1 not offered at an end with rule size
  0; the resulting size beside the offset), the heat step chooser (open steps only), the link checkbox with "adds N kg" /
  "without it N kg" under it, the button "diameters by the neighbours". With the checkbox on, hand k (when the neighbours
  give strength) and the offsets of ends with a neighbour are hidden. Editor and flight: a totals line — mass and cost,
  nodes and strength, heat and material (with the floor), what sets the mass, and the warnings (length pulled,
  neighbour stronger than twice the ordinary, neighbour unusually strong, heat step reset) in orange.
- Every control calls the public method the tests call; the method applies the change to the symmetry counterparts,
  so the stock window does not copy the field itself.
- "Diameters by the neighbours" (pure `AdapterMath.DiameterByNeighbour`): a neighbouring adapter gives its end's
  diameter; another part its profile nominal nearest to its drag cube's size across the axis, or that size on the
  diameter step when it is farther than half the table step from the profile (KSPIE ports: 7.5 m, not 6.25 m); logged.
  187 unit tests. Developer's addition: a profile whose rule node size equals the neighbour's node on our end is taken first (a tapered neighbour gives its near end).

## 0.5.0 — 2026-11-09
- Stage А5 of `todo/adapter-tz.md`: material by the tech tree. The material is the lightest one of the chosen heat
  step whose tech node is open (`ResearchAndDevelopment.GetTechnologyState`); a heat-resistant material is never
  lighter than the best open ordinary one (km = max of the two; the floor is saved as `materialFloor`). Chosen in the
  editor on every part start (new from the list, a copy, a loaded craft) and on `SetHeatStep`, and in flight when a
  part is built from a craft file (not yet `built`); a part that has flown keeps its material. A heat step with no
  open material falls back to the ordinary one with a log warning ("heat step … not open by the tech tree — reset").
  Sandbox — everything open; career / science before `ResearchAndDevelopment.Instance` exists — the choice waits for
  it (the stock call answers "available" for any node then).
- `SetHeatStep` is editor only now. Modes without a tech tree other than sandbox (missions) count everything as open too. 167 unit tests (the model's tree states, tier 1, sandbox КТ4 ceramic).

## 0.4.0 — 2026-11-09
- Stage А4 of `todo/adapter-tz.md`: the link checkbox "as the stiffest neighbour" (off by default). On — in the
  editor, on every attach and detach, the adapter copies from the parts on its ends: breakingForce and breakingTorque
  each the neighbours' greatest, at most twice the ordinary for its diameter (`link_strength_capped`, ПВ2 Б); the mass
  takes k = the larger of the two ÷ ordinary (a weak neighbour lowers it, the mass floor holds); each end's node size
  is the neighbour's, without limit (an end without a neighbour keeps the rule and the hand offset). A neighbouring
  adapter gives its own values without its checkbox. The copies are saved; in flight nothing is recomputed.
- Public `SetLink(bool)` for the window (А6), applied to symmetry counterparts; `linkGainKg` — how much the checkbox
  would add with the current neighbours (the window shows it before it is on). Log lines: what was copied, "neighbour
  stronger than twice the ordinary — twice the ordinary taken", "neighbour unusually strong" (mass × more than √2).
- Strength is now written as breakingForce and breakingTorque separately. 136 unit tests (link rule against the
  model's answers: "галочка", "предел", reviewer B section 3, reviewer C "кт6").

## 0.3.0 — 2026-11-08
- Stage А3 of `todo/adapter-tz.md`: geometry. Own visible mesh per part (thin wall, inward flanges at the ends where
  they fit, ends open; plain light grey KSP shader), rebuilt on load and after each change; 12 convex collider pieces
  around the circle (hollow middle; thickness across the wall at least 5 cm, 2 % of the larger diameter), made by the
  prefab's OnLoad before the game takes the icon and `part.collider`.
- Drag: two cubes rendered from the part's own mesh — "open" as it is and "closed" with temporary caps on the ends —
  mixed with weights 1 − c and c, c = share of the ends covered by the neighbours (smaller of the two ends; a free end
  gives 0). Rendered once after a change (0.3 s after the last edit in the editor) and on load; weights follow
  attaching, detaching, decoupling.
- Editor: a shape change moves the stack neighbours (stock `ModulePartVariants.UpdatePartPosition`) and the parts on
  the wall along it; the editor actions apply to the symmetry counterparts.
- Pure geometry in `src/Core/AdapterGeometry.cs` with unit tests (105 in all).

## 0.2.0 — 2026-11-08
- Stage А2 of `todo/adapter-tz.md`: the module. Persistent shape (diameters, length, strength k, node size offsets,
  heat step, material, link checkbox fields for А4, "built" mark); limits and the length pull (ПП8); node sizes, mass,
  cost, strength, heat by the model's formulas (pure functions in `src/Core`, 43 unit tests against the model's answers
  in `adapter_r2_out.csv`); mass and cost modifiers; attach nodes, breakingForce / breakingTorque, maxTemp / skinMaxTemp
  set on load (before joints) and after editor edits; `part.UpdateMass()` at the end of OnStart; editor actions as public
  methods (SetShape, SetStrength, SetNodeOffsets, SetHeatStep); KSP-Recall AttachedOnEditor told when nodes change.
- The generator writes the prefab's own setting into the module's persistent fields and checks model fields and
  persistent fields of the module separately.

## 0.1.0 — 2026-11-08
- Stage А1 of `todo/adapter-tz.md`: the part `uniAdapter` (Structural, engineering101, attachRules 1,0,1,1,0,
  rescaleFactor 1, crashTolerance 6, own ModuleCargoPart with packedVolume -1, safeguard patch against TweakScale),
  placeholder model in text COLLADA, the generator `tools/gen_config.py` (config from the economy model, check on every
  build), the module `UniAdapter` holding the model's numbers, texts en-us and ru.
