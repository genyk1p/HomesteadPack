# Port Weld

Weld two connected docking ports of a vessel into one rigid joint: both ports vanish, the parts behind them join directly and
flush. A station or a base built from docked modules becomes one solid vessel with fewer parts.

- **Any docking part** gets a "Weld" button (a Module Manager patch adds it to every part with a docking node), except parts
  with crew seats — a weld would destroy the cabin.
- **When:** after the tech node "Meta-Materials" in career and science games; always in sandbox. The node shows the icon
  "Docking port welding" in its equipment list (a Part Upgrade, `Patches/Upgrade.cfg`); the button reads the node from that
  upgrade, so the icon and the button always open together. The button needs no purchase. With "Part Upgrades" off there is
  no icon, the button still opens with the node.
- **What can be welded:** two docking ports connected directly — docked in flight or joined in the VAB. Type and size do not
  matter: if the game docked them, they weld.
- **The button** is in the part menu of each port of the pair, and for a kerbal on EVA within 10 m.
- **Confirmation** first: the weld cannot be undone; the window lists what goes with the ports — resources in them, science
  data on their drives, equipment (control, reaction wheels, antennas, lights, instruments...), items in their inventories.
- **Refused, with the reason on screen:** time warp; a port that is the vessel's root part (the game keeps the vessel on its
  root part and does not remove it in flight — choose another root in the VAB); a port with other parts on it besides its pair
  and the part behind it; a physicsless part behind a port; a strut, fuel line or second docking that ties the moved side to
  the rest of the vessel.

The side of the child port (the part behind it with everything on it) is moved onto the other side; nothing else moves.

## Requirements

- KSP 1.12.x
- Module Manager

## Credits and license

The welding is ported from **Konstruction** ("Compress Parts" of its weldable docking port, `ModuleWeldablePort` and
`NodeUtilities`) — (c) 2016 Robert Palmer, GPL v3, https://github.com/UmbraSpaceIndustries/Konstruction. Taken from its source
code; no models or textures of Konstruction are used. Port Weld is licensed under the **GPL v3** as well (`LICENSE`).
Changed against the original: the gap is closed by the attach points (ports with one attach node work), the surface attach
node is relinked, the joint is made by the game's own method, the confirmation and the reasons are new.

Author: Geny.

## AI disclosure

This mod was written together with Claude Code (Anthropic), model Claude Opus 5.5: the AI generated the code, the author set the
idea, checked the design and tested it in the game.

---

# Port Weld (кратко по-русски)

Сварка двух соединённых стыковочных узлов: оба узла исчезают, детали за ними соединяются напрямую и вплотную. Станция или база из
состыкованных модулей становится одним жёстким кораблём, деталей меньше.

- Кнопка «Сварить» — у каждой детали со стыковочным узлом, кроме деталей с местами для экипажа.
- Доступна после узла «Метаматериалы» (карьера, «Наука»), в «Песочнице» — сразу. В R&D у узла — значок «Сварка стыковочных узлов»
  в списке оборудования (покупать не нужно); кнопка берёт узел из него же.
- Условие одно: два стыковочных узла соединены напрямую (состыкованы в полёте или соединены в VAB); тип и размер не важны.
- Кнопка — в меню каждого узла пары, и кербалу в выходе ближе 10 м.
- Сначала окно подтверждения: сварка необратима, что пропадёт вместе с узлами (ресурсы, данные опытов, оборудование, вещи).
- Отказ с причиной на экране: ускорение времени; узел — корневая деталь корабля (игра держит корабль на ней и в полёте её не
  убирает — корень выбирают в VAB); на узле есть ещё детали; деталь за узлом без своей физики; распорка, труба или второй стык
  связывают сдвигаемую часть с остальным кораблём.

Логика сварки — из исходников Konstruction (Robert Palmer, GPL v3), поэтому мод тоже GPL v3. Написан в соавторстве с Claude Code
(Anthropic, модель Claude Opus 5.5).
