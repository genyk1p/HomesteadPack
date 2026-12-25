# Changelog

## 0.2.0 — unreleased

- A battery whose type is chosen with a B9PartSwitch switch: the chemistry, the resource and the capacity are those of the chosen subtype (`MODULE { DATA }` of
  the subtype; `capacityFromPart = true` in this mod's module). The Interstellar stores (EC2501 to EC2503, the lithium rover adaptor battery) can be switched to plain
  electric charge that way by a patch, and age as such.
- The Interstellar stores and its three cabins with a lithium store take their capacity from the part at every start, not from the save: a new number of the config
  reaches the ships in flight, and the charge over it is lost. The same for old craft files in the editor.
- The three smaller Interstellar supercapacitors age as the big one does. The command centre dome and the centrifuge ring age on their lithium store, no longer
  on the charge buffer beside it.
- Another mod may take over the replacement (static `ModuleBatteryAging.ServiceElsewhere`): then «Replace battery» is hidden on the parts it answers for. Homestead does it: there a
  battery is a line of the ship's maintenance. `ModuleBatteryAging.Worn` tells how much of a battery is worn out.
- A fuel cell or generator that is switched off (a Kerbalism setup not chosen) no longer counts as «another source of power» for the cycles before the first shadow is measured.

## 0.1.4 — 2026-11-28

- Every part that stores electric charge ages, in any category — not only the «Electrical» ones and command modules: structural
  adaptors (Interstellar Fuel Switch rover adaptor battery, 4000), Bluedog service, equipment and station modules, labs, the
  colonies' modules. Still not aged: parts that make power (now also alternators, Interstellar's generators and beamed
  power receivers) and parts whose charge another mod resizes (Interstellar's dynamic buffers and cryostats,
  the solar panels' waste heat module, Interstellar Fuel Switch tanks, beam transmitters and beam generators).
- Interstellar Fuel Switch super lithium batteries (the rover adaptor battery and the rover adaptor tanks) age on their KilowattHour
  store as lithium-ion, like EC2502; their charge buffer is left to Interstellar.
- Interstellar's IXS command module (kspiIXSCommandModule) ages on its 8000 kWh super lithium store, no longer on its electric
  charge. Known limit: a module of it flown with 0.1.3 keeps the base capacity saved for its charge (22 400) and would apply it to
  the store; no such vessel exists in our saves.

## 0.1.3 — 2026-11-24

- The battery's life line in Russian («до -N % ёмкости») shows its minus with a hyphen: the game's font has no «−» (U+2212), it
  showed a box.

## 0.1.2 — 2026-11-15

- A part loaded into the editor gets a new battery: a craft saved from a flown vessel (or from the editor after such a vessel was loaded there) carried the worn battery — its shrunk capacity and failed cells — into every ship built from the file. The capacity goes back to the base one (a full battery stays full), the history is cleared, and the base capacity is taken again at the first start in flight.
- Another mod can keep the old batteries in the editor (static `ModuleBatteryAging.KeepWearInEditor`): Homestead does it while a ship of its store is edited.

## 0.1.1 — 2026-11-02

- Battery replacement on EVA works in a non-English game: the engineer check compared the localized profession name ("Инженер") with "Engineer"; now the trait config name.

## 0.1.0 — 2026-10-31

- First version: seven chemistries by tech era, age, shadow cycles by depth, cell failures, background aging of unloaded vessels, battery replacement on EVA.
