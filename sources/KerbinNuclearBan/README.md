# Kerbin Nuclear Ban

Nothing radioactive and no antimatter leaves Kerbin's surface, and bringing it down costs reputation.

- **No launch.** A vessel on Kerbin's surface (pad, runway, anywhere) with forbidden cargo aboard cannot fire its engines
  or RCS. A fresh vessel on the pad gets a "Launch forbidden" window with a button to recover it. This is checked on the
  vessel itself, so it covers the stock launch, Kerbal Construction Time rollouts and vessels other mods build or spawn.
  A vessel that landed with such cargo cannot take off again either. Empty tanks and reactors are fine.
- **Inventories count.** Items in containers (at any depth: a container stowed in a container), stacks of items and the
  personal inventories of the crew are cargo too.
- **Editor warning.** The VAB/SPH shows what is forbidden and where, so no build time is spent on a craft that will not fly.
- **Landing penalty** (once per vessel, for coming down from above the atmosphere): radioactive −100, antimatter −300 reputation.
- **Crash penalty** (a part with the cargo exploding in Kerbin's atmosphere or on its surface — impact, overheating,
  burning up on entry; or a vessel on rails destroyed in the atmosphere): radioactive −300; antimatter by
  the mass annihilated (1 g ≈ 43 kt TNT): up to 1 g −300, up to 100 g −600, more sets reputation to the minimum. One penalty per disaster.
- **Low-level material** (uranium ore, thorium, depleted uranium) may be launched; scattering it in a crash costs −30.
- **Sealed fuel** — fuel built into a part, not a resource (a part module's string field `sealedFuel = Resource,amount`,
  read by name; Homestead's small fission plant carries its 165 kg of fresh fuel so) may be launched; landing and crash
  penalties apply as to that resource (`sealedBlocksLaunch` in Settings.cfg).

- **For other mods.** `KerbinNuclearBan.LaunchCheck.BlockingParts(parts, crew, maxLines)` and `BlockingCraft(craftNode,
  crew, maxLines)` (public static, call them by name through reflection) say what would lock a craft's launch, or null — so a
  mod that sells or rolls out ships can refuse before taking money.

Reputation is taken exactly as configured, bypassing the game's scaling of losses at high reputation.
Everything — resource lists and penalties — is in `GameData/KerbinNuclearBan/Settings.cfg`.

Requires Harmony (000_Harmony). KSP 1.12.

## Кратко по-русски

С поверхности Кербина нельзя поднять ничего радиоактивного и антиматерию: двигатели и RCS такого корабля на Кербине
не включаются, на столе — окно «Запуск запрещён» с возвратом в ангар, в VAB — предупреждение. Посадка с таким грузом из-за пределов атмосферы —
минус репутация (−100 / −300), крушение или сгорание в атмосфере — −300; антиматерия — по массе (1 г ≈ 43 кт): до 1 г −300, до 100 г −600, больше — репутация в минимум.
Вещи в инвентарях считаются грузом: в контейнерах (и в контейнере внутри контейнера), стопки и личные вещи экипажа.
Природное сырьё (урановая руда, торий, обеднённый уран) возить можно, рассеять при крушении — −30. Запечатанное топливо детали
(поле модуля `sealedFuel`, не ресурс — малая атомная Homestead со 165 кг свежего топлива) поднимать можно, штрафы — как за этот
ресурс. Всё настраивается в `Settings.cfg`.

Written with Claude Code (Anthropic), model Claude Opus 5.5. License: MIT.
