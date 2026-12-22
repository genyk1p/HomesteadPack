# Relay Formation

Spreads the relay satellites of one body over one orbit: one period, one plane, equal gaps. You drop the relays roughly
where they belong, open the window, mark which of them form the ring, press **Count** — the window plans the maneuvers of
each one, checks its Δv, and writes the maneuver nodes and an alarm before each burn. You fly the burns yourself
(MechJeb or by hand), then **Count again**: those in their places are «in formation», the rest get small corrections.

The window is in flight, in the map view and in the Tracking Station (toolbar button: a ring with four dots).

Video: two rockets with four relays each, two rings over Kerbin — https://youtu.be/uusJE2W4BGY (spoken in Russian,
English audio by YouTube's automatic dubbing).

Forum topic: https://forum.kerbalspaceprogram.com/topic/232301-112x-relay-formation-010-spread-relay-satellites-into-an-even-ring-one-period-one-plane-equal-gaps/

## What it plans

- **The formation's orbit**: circular; its altitude is a field (empty — the mean semi-major axis of the marked relays, so
  they move the least), its inclination too (90° — polar by default). The node of the plane is chosen where the relays
  turn least in sum.
- **One period** above all: the formation's drift a year (a field, 5° by default, the game's calendar) sets how equal the
  periods must be. Without it a ring always falls apart.
- **Equal gaps**, 360° / N; the order along the orbit is kept, the whole ring is turned to where it costs least.
- **For each relay**: a plane turn at the node with the formation's plane, two burns to the formation's altitude (from
  the apsis that costs less), the phase shift by a phasing orbit of k revolutions (a field, 3 by default: more
  revolutions — less Δv, a longer wait), and the burn out of it. The burn onto the formation's altitude also starts the
  phasing; a burn of nothing is not written.
- **Left out**: a relay you unmark (it does not move and does not get in the way — several old relays of a body do not
  make a ring impossible); a relay not in orbit; a relay whose inclination is off the formation's by more than a share (a
  field, 10 % — 9° from polar): «too far — cannot be brought».
- **Anchors**: a relay with no engine, no fuel, no power for its engine, or not enough Δv for its plan does not move; the
  plane, the altitude and the phases are taken from it, the others stand around it. Two anchors of different periods or
  planes — «no formation because of X and Y, leave one out». Two anchors of one period that are not a whole number of
  gaps apart — the rest are spread as evenly as can be, and the window says what gaps came out.
- **Δv**: needed and on board for each relay; on board — the engine or RCS with the most of it on the propellant in the
  tanks (rocket equation); for a vessel not loaded — from the save. An engine on electric charge: a note when no
  generator is seen, or the batteries do not last the longest burn at full thrust.
- **Several planes** (since 0.3.0): the field «Planes» — one altitude and one inclination, the planes' nodes an angle apart
  (a field; empty — 180° / planes for a polar formation, since polar planes 180° apart are one plane, 360° / planes for
  others), and the places of each next plane shifted ahead (a field; empty — half of the gap in a full plane). Turning a
  plane is expensive, so the window does not spread the planes: put the relays roughly where you want them, it brings them
  in. Each relay goes to the nearest plane, or to the one you choose with the button in its line; one farther from its
  plane than the inclination tolerance is left out («too far from plane N»). Each plane has its own ring of places; a plane
  with fewer relays has wider gaps (a warning says so). Anchors stand in their planes: the first one sets the rings of all
  planes, and an anchor of another plane that is off its ring makes the formation impossible (both named).
- **The link at the burn** (since 0.3.0): when from the alarm to the end of a burn the relay seems to be behind a body from
  the home world — the straight line crossed by a body, with CommNet's occlusion — the relay's line and the alarm say so: a
  probe without a link may not turn to the burn. Only a warning; links through other relays and the range of antennas are
  not counted. No warning when «require signal for control» is off or there is a crew aboard.
- **Times**: the first burn starts an hour after the count at the soonest; burns of different relays never overlap — at
  least 20 minutes from the end of one to the start of the next, time to switch the vessel. A burn whose time is taken
  waits for the next pass of its point of the orbit (the next node, apsis, one more revolution of the transfer or phasing
  orbit); the places stay, the phase shift is counted for the time it gets.

Limits: for a vessel not loaded the engines are read from the part as it is in the catalogue: a variant switched with
B9PartSwitch (another propellant or Isp) is not seen until the vessel is loaded. Burns are impulses: a burn long beside the
orbit's period (a weak engine, a low orbit) lands less exactly — count again after it.

## Writing

**Write the maneuvers** counts the plan again for this moment and writes:

- maneuver nodes into each relay's flight plan — a loaded vessel through its solver, a vessel not loaded into the flight
  plan the game keeps for it (the nodes appear when you switch to it);
- an alarm before each burn («<relay>: formation, maneuver 2 of 4», with the Δv and the burn time), linked to the relay,
  stopping the time warp. It goes to the stock alarm clock; when another mod switched that one off
  (StockAlarmClockDisabler) — to [Kerbal Alarm Clock](https://forum.kerbalspaceprogram.com/topic/230939-112x-kerbal-alarm-clock-updated/),
  if it is installed. With neither, the window says that no alarms are set; the nodes are written all the same.

Nodes and alarms the window wrote before for the relays of the body are replaced. Nodes not written by the window are
not touched without asking: delete them and write, or leave those relays and write the rest.

The formation written is **kept** for the body (in the save): «Count again» leads the relays to the same orbit and the same
places — those in place stay, those that did not fly yet or flew off get burns to their places, and a relay that flew its
plan is not given a new one because the mean altitude moved. A new formation is made when the marks or the altitude and
inclination fields change, or by the button **New formation**.

## When it is available

Career and science games: the tech node **Advanced Unmanned Tech** (`advUnmanned`, the first node where the usual probe
cores hold a full SAS — «maneuver», «target»). In another tech tree that leaves this node without parts (Gradual
Progression Tech Tree hides it) or has no such node: any node with a probe core that holds a full SAS; the window names the
cheapest one. Career: also the Mission Control level of maneuver nodes and the Tracking Station
level of patched conics. Until then the window says what is missing and its buttons are grey. Sandbox — always.

## Installation

- **CKAN:** search for "Relay Formation" (once it is indexed).
- **By hand:** download the zip from [Releases](https://github.com/genyk1p/RelayFormation/releases) and copy
  `GameData/RelayFormation` into the game's `GameData` folder.

Safe to add to an existing save. Removing it leaves the maneuver nodes and alarms it wrote (they are stock ones); the
window's fields and the kept formations are lost.

## Similar mods

- Resonant Orbit Calculator — the resonant orbit to drop relays from a carrier.
- StationKeeping Restationed — an exact period for one vessel from the Tracking Station.
- Orbital Keeper — keeps an orbit against decay.
- kOS scripts — phasing maneuvers of one satellite.

None of them takes a group, spreads all of it and checks the fuel of each.

## Requirements

KSP 1.12, nothing else. Kerbal Alarm Clock is optional: it is used only when the stock alarm clock is switched off.

## Building

```
dotnet build src -c Release
dotnet test tests/RelayFormation.Tests
```

The build references the game's own assemblies; the KSP install path defaults to the Steam location, override it with the
`KSPDIR` environment variable or `-p:KSPDIR=...`. The DLL lands in `GameData/RelayFormation/Plugins`. The tests check the
orbit math and the planner without the game.

## License

GPL v3 (the window kit comes from Homestead, same author, GPL v3). Author: Geny. The link to Kerbal Alarm Clock follows its
author's `KACWrapper.cs` (David Tregoning, MIT) — see `GameData/RelayFormation/CREDITS.txt`.

## AI disclosure

Written together with Claude Code (Anthropic), model Claude Opus 5.5: the AI wrote the code, the author set the idea and
tested in game.

---

## Кратко по-русски

«Строй ретрансляторов» разводит спутники связи одного тела по одной орбите: один период, одна плоскость, равные
промежутки. Ретрансляторы сбрасываются примерно на место, в окне (полёт, карта, станция слежения) отмечаются те, что
идут в строй, — «Посчитать»: окно планирует манёвры каждого (поворот плоскости, переход на высоту строя, фазирование),
проверяет Δv, ставит узлы манёвра и будильник перед каждым манёвром (стоковый; если стоковые часы выключены другим модом —
в Kerbal Alarm Clock). Выполняете сами (MechJeb или вручную), потом
«Посчитать ещё раз». Снятый с отметки ретранслятор не мешает; отклонение наклона больше допуска (10 %, для полярной
9°) — ошибка; ретранслятор без двигателя, топлива, электричества или Δv стоит якорем, остальные встают вокруг него.
С версии 0.3.0 — несколько плоскостей одной орбиты (поле «Плоскостей», угол между узлами и сдвиг мест между плоскостями;
плоскость ретранслятора — ближайшая или выбранная кнопкой в его строке) и предупреждение, если в момент манёвра
ретранслятор, похоже, за телом от Кербина и без прямой связи. Открывается узлом «Улучшенные беспилотники», а в чужом дереве технологий, где этот узел пуст, — любым узлом с зондом, у
которого полный SAS; в карьере нужны ещё узлы манёвра (Центр управления) и траектории
(Станция слежения).
