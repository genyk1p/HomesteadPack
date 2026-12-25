# Battery Aging

Batteries lose capacity with age, charge cycles and sudden cell failures, by the chemistry of their era.
Covers every part that stores electric charge: batteries, the built-in batteries of probe cores and command modules, and
(since 0.1.4) any other part with a charge store — structural adaptors, service and station modules, labs. Not covered: parts
that make power (generators, fuel cells, solar panels, alternators, Interstellar's reactors and beamed power receivers) and parts
whose charge another mod resizes (Interstellar's dynamic buffers and cryostats, Interstellar Fuel Switch tanks, beam transmitters).
Super lithium batteries of Interstellar Fuel Switch and Interstellar's cabins age on their KilowattHour store, as lithium-ion.
Years are years of the home planet: a year of JNSQ's Kerbin is 182.5 Earth days.

| Tech node cost | Chemistry | Shelf life | Full cycles | Cell failures |
|---|---|---|---|---|
| 0+ | silver-zinc (Sputnik, Vostok, Apollo) | 1.5 years, then dies fast | 125 | every ~3 years, -25 % |
| 90+ | nickel-cadmium | 10 years | 1 300 | ~15 years, -12.5 % |
| 300+ | nickel-hydrogen (Hubble, ISS) | 20 years | 5 000 | ~30 years, -10 % |
| 550+ | lithium-ion | 15 years | 2 500 | ~30 years, -10 % |
| 1200+ | solid-state lithium | 30 years | 10 000 | ~50 years, -5 % |
| IFS EC2503 | lithium-air | 3 years | 60 | ~10 years |
| IFS EC2501, its three smaller kin | supercapacitor | 15 years | 1 000 000 | ~50 years |

- **Cycles** are worked out from the orbit: a vessel with solar panels discharges in every shadow (one cycle per orbit,
  per solar day when landed). The depth is the battery drain in shadow (measured from Kerbalism while in shadow)
  times the shadow length over the vessel's storage. A cycle of depth d wears d^k / full cycles: shallow cycles
  barely count, deep ones a lot. The same at any time warp and for unloaded vessels.
- **Other power** (RTG, reactor, fuel cell) is in the measured drain: if it carries the load in shadow, the batteries
  do not cycle. Until a shadow has been measured, a vessel with such a source is assumed not to cycle, one without
  it at 25 % depth.
- **End of life** (damage 1) is -20 % capacity; past it the battery keeps fading.
- **Unloaded vessels** age every 6 game hours (Kerbalism then runs with the reduced capacity).
- **Engineer on EVA**: "Replace battery" restores it. With Homestead's ship maintenance on, the button is hidden and the battery is a line of that maintenance
  (`ModuleBatteryAging.ServiceElsewhere`).
- **Switchable batteries** (since 0.2.0): with `capacityFromPart = true` the module takes the capacity from the part at every start in flight. A B9PartSwitch subtype may set
  `chemistry` and `resourceName` through its `MODULE { IDENTIFIER { name = ModuleBatteryAging } DATA { ... } }`.
- Vessels already in a save start aging the first time they are loaded.
- **In the editor** every part is new: a craft saved from a flown vessel gets new batteries when it is loaded (another mod
  may keep the old ones through `ModuleBatteryAging.KeepWearInEditor`, as Homestead does while it edits a stored ship).

Numbers are in `GameData/BatteryAging/Settings.cfg`. Requires Kerbalism. KSP 1.12.

Written with Claude Code (Anthropic), models Claude Opus 5.5 and 5.6. License: MIT.
