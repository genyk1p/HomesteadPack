# Changelog of the Homestead pack

The pack has a version of its own; the versions of the mods inside are in `CREDITS.md`.

## 0.11.0 — 2026-12-25

- **Updating a career begun with 0.10.0: copy the save first,** then unpack the new archive over the old one; the mods in CKAN are the same. Ships and bases are converted when you load them, and a converted
  save does not go back to 0.10.0. What a ship in flight may lose: the charge of an Interstellar energy store over its new capacity; a fifth of a full tank of hydrazine; all the hydrazine of an FL-C1000 tank (Making
  History) if you have not researched «Adv. Fuel Systems» — use it up or research the node before you update.
- **Batteries weigh what batteries weigh:** the stock batteries, the MRS radial one and the rover adaptor battery are 1.7 to 3.8 times lighter (Z-4K: 58 kg, not 200);
  their charge and price are the same. Ships in flight get lighter too, when you next load them. The Z-100 is the lightest for its charge, but lives 1.5 Kerbin years and
  125 full cycles. A rocket of a series with such a battery counts as a new design once.
- **Homestead 0.9.33:** a colony's shipyard builds these batteries at their new mass, so they take 1.7 to 3.8 times less materials there. The Lithium Air Battery is counted
  as a battery, not as a metal frame: away from Kerbin it is built only with the precision department, mostly of SpecializedParts, and goes in a parcel in one piece.

- **KSP Interstellar Extended (the pack's build):** its energy stores hold what real ones of their mass would. Big Lithium Battery 400 kWh (was 625), Lithium Air Battery
  198 kWh and 0.6 t (was 750 kWh and 1 t), rover adaptor battery 32 kWh (was 100), super capacitors 6 to 8 times less; the store built into the IXS command module is 128 kWh and
  3.7 MJ (was 8000 and 800), the command centre dome 48 and 1.3 (was 1000 and 1000), the centrifuge ring 320 kWh (was 4000). **Ships in flight get the new capacity when
  loaded, and the charge over it is lost.** A tokamak that was stopped starts again only if the ship stores as many megajoules as its heating takes megawatts (20 to 89, the
  antimatter catalysed core 356) or another reactor gives them: five SC-2500 where one was enough. The IXS command module alone no longer starts the IXS reactors. The lithium
  stores cost what they are worth: 56 200, 13 400 and 4 490 funds.
- The same stores have a switch in the editor: «as in KSPIE» (for its engines and machines, works while you fly the ship) or «plain electric charge» (for crew, instruments
  and the night, works in the background too). The Big Lithium Battery works under Kerbalism again.
- **Two new batteries,** a radial one and a 2.5 m disc, with a cell type of your choice: nickel-cadmium, nickel-hydrogen, lithium-ion, lithium-air, solid state. Later types open
  with later nodes; a new part takes the best open one but lithium-air, which lives 60 cycles. If parts must be bought after research, each type is bought once, for nothing;
  with «Part Upgrades» switched off in the career the later types never open.
- **BatteryAging 0.2.0 and Homestead 0.9.34:** a worn battery is no longer replaced for nothing on a spacewalk. It is a line of the ship's maintenance: an engineer, one repair kit
  and materials — a tenth of the battery's mass, more if it is more worn (mostly SpecializedParts). A crewless ship has to be docked or grabbed first. A battery heavier than 155 kg
  needs a workshop or a shipyard. On Kerbin nothing changes.
- **Homestead 0.9.34:** stations that work on alumina, borate or spodumene can be accepted into a colony: the colony's vein of Minerals pays for what they dig. A station with a charged
  Interstellar battery aboard is accepted too: the battery's own slow discharge used to end the measurement with «lives by its reserve».
- **Homestead 0.9.36:** a ship taken out of a route no longer breaks down at once. Its parts used to keep the failure dates of the day its sample flight was scored, so after a year
  or two in the route all of them were overdue; now they are as old as they were that day. Its Interstellar reactors no longer come back choked with the waste of all that time.
- **Homestead 0.9.36:** a hopper connected at a base on the ground disconnects when the ship takes off or drives out of the base. It used to go on filling the tanks from the base in
  flight. A hopper running on a ship that docks to a heavier one stops too: it used to pour for nothing.
- **Homestead 0.9.37:** a route's way is counted from the departure, not from the moment you press «Connect»: cargo parcels and passengers going back no longer wait for the ship's stay at
  the far base, and their launch window is the real one. A long refuelling at the far base in the sample flight no longer slows the route for good. Ships already on routes keep
  their old numbers until you fly a new sample.
- **Homestead 0.9.38:** cargo of routes takes as long as the ship flies: a new order reserves the resource at once and arrives after the sample's way, and after the wait for a launch
  window when the ship needs one — about 5 days to the Mun, months to Duna. The window tells the date before you order; the part still on the way can be taken back at any time, and
  you can now remove a part of the cargo, not only all of it. Parcels wait for the window too. Cargo already flowing stays. A difficulty setting turns it off.
- **Homestead 0.9.39:** maintenance of route ships follows their real wear. A route takes MaterialKits for what the ship wore out in its sample flight: engines by ignitions and burn
  time, the rest by the calendar, a part that did not come back in full. A route with an end on Kerbin's surface pays money instead, like a repeat flight from the ship list: 10 % of the
  ship's price, or its wear if that is more. The sample's summary and the routes window show it. Deliveries from Kerbin and
  passenger tickets cost more. Ships already in routes keep their numbers until a new sample.
- **Homestead 0.9.40:** new part, the Fuel Port (0.1 t): at an orbital base, or standing at a base on the ground anywhere but on Kerbin, it fills the ship's tanks from the
  base's free stream. It works while you are away and does not break a sample flight. A hopper is still the part for a station that uses its cargo all the time.
- **Homestead 0.9.41:** a colony shipyard can build ships with the Fuel Port away from Kerbin. A parcel with an advanced module no longer goes by a cargo route to a base on the ground
  that has no landing pad: build the pad first. Parcels already on their way arrive.
- **Homestead 0.9.42: roads between the bases of a body.** A new module, the Freight Yard (node Advanced Logistics), hauls cargo between bases without ships: by trucks over a road or, on small moons
  too, by a ropeway. Plan the way on the map in the new tab «Roads» of the colonies window: the path is found over the real ground, a brigade of the base builds it from your MaterialKits
  (a ropeway takes Metals too). Resources, parcels from the warehouse and reactor waste go over it, with no landing pad at the other end. The first road of a body pays off from about 3 t a day
  over 200 km; a busy one takes one lane more. A difficulty setting turns them off.
- **Homestead 0.9.43:** kerbals learn away from Kerbin. A new module, the academy (Colonization node, 8 t), gives a base four places for pupils: residents and guests learn from a kerbal
  of the same profession who lives or stays there, up to three stars. No money: the course holds a part of the base's output and gives it back at the end. The tab «Training» of the
  colonies window shows whom to teach, what it takes and what the base gets. Not for Kerbin and its orbit, where the Space Center teaches. A difficulty setting turns it off.
- **Homestead 0.9.43:** a guest of a colony can settle there: the button «Settle» in the window «Residents». Guests go over ready roads and ropeways to another base of the network, or
  home to the Space Center, at once and for nothing.
- **Homestead 0.9.43:** the end of a training course stops the time warp, at the Space Center too (a switch of its own among the autopauses). A kerbal who comes home by a passenger flight
  or by road gets the experience of the trip at once, not after the next recovery of a ship. A course at the Space Center no longer ends early after «Revert to VAB».
- **Homestead 0.9.44: Kerbin buys rare goods for good.** A base on Kerbin's surface can sign a standing contract — so much helium-3, platinum metals or protein crystals a day, for ever, for funds
  every month. The more you bring, the less a kilogram pays, and the whole pay still grows; there is no way back. Late game: the modules open with Colonization and Advanced Colonization. New
  recipes: protein crystals (laboratory, orbital bases only) and meteoric metal from the craters of the Mun, Moho and Duna — platinum metals for the contract and 9 t of Metals a day for the
  base. SCANsat and the «Prospecting» tab show the new resource, in bases surveyed before too. The window «Kerbin's contracts» is on the «Routes» tab of the colonies window. A difficulty
  setting turns them off.
- **Homestead 0.9.44:** «Build a module on the spot» no longer takes money for a module that could never work at that base: a repository in orbit, a helium-3 drill on Duna.
- **KSP Interstellar Extended (the pack's build): Jool has as much helium-3 as Jupiter,** not sixty times more: atmospheric scoops gather far less of it there. Scoops work again at Lindor and at
  other gas giants that take Jupiter's air as their model: their air had lost helium-3 and most rare gases.
- **Homestead 0.9.45: roads and ropeways are seen on the ground.** Near a ship you see the gate of the road at the edge of the base, the rolled strip, markers with a light every half a
  kilometre, portals and bridges, and from afar trucks on their way. A ropeway has masts set by the ground, tension stations and cars that bend the rope under their weight; it comes
  straight out of the freight yard if nothing stands in the way. Freight yards of both kinds, the academy and both drills of meteoric metal have buildings of their own, so every module of
  a base has one now. A base on the way without a yard shows its recharging post. The Fuel Port is no longer a cable reel, the crates of the academy and the freight yard have their own signs.
- **The MRS 2.5 m excavator drill** no longer mines asteroids and comets: with an engineer it took up to 2300 t of ore a day for almost no power. On the ground it works as before. Ships with
  it load as they are.
- **Homestead 0.9.46: milestones for relay networks.** Each body with a surface has three: a link to Kerbin from any place at least half of the time, nearly always, and nearly always even
  if any one satellite is lost. They are counted by themselves, a year ahead on the orbits your satellites have, and give reputation once. A link counts only if data gets through, not just
  control. The new «Comms» tab of the Homestead window shows a map of the body, the worst place, what each satellite does and what to change: height, antenna, spacing. Networks you already
  have count at the first load. Works without SCANsat; a difficulty setting turns it off.
- **Homestead 0.9.46:** a long «?» hint of the Homestead windows no longer runs off the top of the screen.
- **Homestead 0.9.47: help in the game.** A guide «Where to start» leads from an empty space center to a base that works by itself, in eight steps; the game marks what you have done, in a career already begun too.
  Twenty-two pages explain money, ships, bases, transport and goals in plain words, and seven more tell how this pack is different from the usual game: food and air, radiation, breakdowns, engine ignitions, reactor heat, batteries, and the small helper windows.
  Press «?» in the title of any Homestead window to read about it, or «Help» in the menu of a base part. The guide is also in «Getting started» and in Finances, «Settings».
- **Homestead 0.9.48: landing places at your bases.** Landing pads are hard, level ground now: a ship stands on the plates and not in the soil under them, the altimeter and MechJeb see their surface, and a rover drives
  up the bank of soil around them. A base may have several pads. A pad kit offers another level place when the ground under it is too steep or people live too near. A construction crew can build a pad of concrete.
  A mark costs nothing and keeps a place for a ship. The tab «Sites» of the window «Colonies» begins with the list «Where to land»: every base and surveyed site of the planet, which places are free, and «Landing target»
  for each. Before a depot is set up where no pad would fit, the game asks. Concrete sets for 6 days instead of 3, under buildings too. Pads you have already become hard when nobody stands on them.
  Going back to an older version of the pack: use a copy of your save.
- **KSP Interstellar Extended (the pack's build): the big gas scoop collects honestly.** In orbit it used to give a thousand times too much, for nothing, even while you were away. Now the thin air brakes the ship,
  and the new button «Collect gas» in the menu of the dish asks for an engine of low thrust (VASIMR, ATTILA, plasma) to push all the time. The game tries your ship for ten seconds: it weighs the braking, the power and
  the fuel. Then the ship keeps its orbit and collects by itself, at any time warp and while you fly another one: some 57 t of nitrogen and oxygen a day at 107 km over Kerbin, for 38 MW or more. It stops with a letter when the
  power, the fuel or the engine is gone. In the air and on the ground the scoop and the other parts collect as before. A difficulty setting, «KSP Interstellar», brings back collecting without an engine.
  A new help page: «The gas scoop». The dish no longer explodes on the launch pad. Argon from the air goes into liquid argon tanks, like the other gases.
- **KSP Interstellar Extended:** after docking or undocking, an engine switched on from its own menu gets its electricity at once; it used to get none until the ship was loaded again.
- **Homestead 0.9.49:** a ship with a gas scoop can be accepted into an orbital base. The base counts what a real scoop of that weight would give, a few tonnes a day, and the tab «Acceptance» shows it before the measurement: with
  the base's energy, with your reactor's, or with both. A field trial of the scoop opens it, 200 science. Before you set up a base in orbit, the depot tells how high it may be to take such a ship.
  The trial of air separation is passed only in the air or on the ground.
- **Hydrazine is monopropellant now** (KSP Interstellar Extended and Interstellar Fuel Switch of the pack, Homestead 0.9.50). They are one substance, and the game had both. Hydrazine is gone from the tanks,
  engines, factories, hoppers and supplies; the engines keep their thrust and use the same mass of fuel. **Your ships and bases are converted when you load them:**
  - a tank of hydrazine becomes a tank of monopropellant. It holds a fifth less mass, so a full one loses that fifth; one filled to four fifths or less loses nothing;
    The empty tank of a stock liquid fuel part weighs more with it than with hydrazine (FL-T800: 0.26 t), that of most Interstellar tanks less;
  - a base's hydrazine — factories, hoppers, supplies, routes and their ships, hauls by road, ships being fuelled — is counted as monopropellant. A sample flight on hydrazine that you have begun has to be started again;
  - H.A.L.B.E.R.D., both Rutherfords and the Z-pinch engine burn monopropellant from the whole ship, the tanks of your RCS too. Close the tanks you want to keep;
  - a rocket of a series with an Interstellar docking port counts as a new design once.
  The hydrazine factory of a base makes monopropellant from ammonia. The small service module SM-500 comes with 1600 units of monopropellant. The arcjet RCS thrusters start with monopropellant as their fuel.
- **Homestead 0.9.51: a concrete landing pad has its own look,** and you see it grow: stakes at the corners, the bank of soil that rises with the work, forms with steel bars, wet concrete. The markings and the lamps
  appear when the concrete has set. The marks of landing places are striped stakes now, with a lamp on top that shines at night. Six pages of the in-game help have a picture.
- **FlightSheet 0.4.4, LauncherRating 0.2.1, NearbyTransfer 0.1.3, RelayFormation 0.3.1, ScanChecklist 0.1.2:** a long hint of their windows no longer runs off the screen.
- **Interstellar Fuel Switch, the CDT and CT tanks:** the technology meant for metastable helium closed water or the AluLOx mix, and the helium was open from the start. Now each has its own.

## 0.10.0 — 2026-12-22

- **New mod MagBootsClickFix 0.1.0:** after a spacewalk in the magnetic boots (G3MagnetBoots) a right click on a part often opened no window, in flight and in the
  VAB, and the editor's tools took no part, until the game was restarted: the boots left an invisible ball 20 m wide where they were used. Now it is there only for the moment
  the boots need it. They hold to a hull as before.
- **KSP Interstellar Extended (the pack's build):** an ISRU refinery makes as much of its product as it gets of its power. The power slider used to
  count two or three times: at 50 % the refinery took half the power and made a quarter or an eighth of the product. Now it is a half. A refinery in
  flight with the slider under 100 % will make more, and take more of its raw materials, with no action of yours; at 100 % nothing changes. Hydrazine from
  hydrogen peroxide and ammonia goes by the size of the refinery, like every other process: twice slower in the big ones, ten times in the hexagon (it was nearly
  free there).
- **WindowCloseButtons 0.3.2:** the grey line one pixel wide under the alarm clock's window, seen after its «Add alarm» panel was opened and folded, is gone.
- **Homestead 0.9.32:** 34 parts of the mod have looks of their own instead of plain barrels and boxes: a base module on its way is a folded building in a transport frame
  with a sign of what is inside, the crane has legs on wheels, the operator's cab has a window, the brigade's module a door, lit windows and tools in its niches, the kits show
  what they carry. Size, mass, price and attachment points are the same, ships already built and flying change only their look. A kerbal who leaves the brigade's module, the
  robotic one or the operator's cab takes hold of a rail by the door, as at the stock pods: he used to drop from the doorstep and fall over. The mod's download grows by about
  45 MB.
- **Homestead 0.9.31:** power lines are seen: lattice masts with two wires go from base to base and to your solar fields, with a transformer station at each end. You see them
  by a base and anywhere along the way, near your ship. The fields of solar stations away from a base are seen as well: rows of panels with ways between them round an empty middle where a ship
  may stand; tracking panels follow the star, fixed ones look to the equator. Only the look, off by the same setting.
- **Homestead 0.9.30:** what stands round the buildings of a base is seen too. The depot: a deck with a roof, goods on shelves, the dispatcher's cabin and a mast with
  your flag, north of the middle of the base; the middle is a yard to land in, and if a ship stands where the depot is, the depot moves to another side of the yard. The landing pad
  of a base lies on the ground, bends with it, and is lit at night. Floodlights stand between the buildings, up to 12 a base; in the dark the four nearest to your ship really light the
  ground. Only the look, off by the same setting. The legs under solar panels and radiators are longer, for steeper slopes.
- **Homestead 0.9.29:** a camp without concrete is seen on the ground too, and so is everything that needs no slab: drills (the small and the large one look apart), the helium-3 harvester,
  solar stations, the plants that take gases from the air, the passenger terminals. Such a building stands on a frame or a deck with legs, each leg as long as the ground under it asks; two pipes and
  a cable on low stands join these buildings to the depot or to the nearest one on concrete, where they go into the ground. The other cells a solar station or a reactor holds have their
  panels and radiators; tracking panels and the harvester's dish follow the star. Seen at bases on Kerbin as well. Only the look, off by the same setting; a base of 25 buildings costs no
  frames we could measure. Buildings on a slab reach 3 m into the ground now, so nothing hangs on a slope up to about 20°.
- **Homestead 0.9.28:** every module of a base that stands on a concrete slab is seen as a building, 27 models in all: three kinds of housing, life support, the
  workshop, the club, the greenhouse and the dome, the laboratory, the plants and the shops, the industry departments, the shipyard, the repositories, the power
  stations from the small reactor to the tokamak. Their size follows the mass of the module, the big ones are wider than the slab; in some there are lit rooms behind clear
  windows. With the buildings of 0.9.29 the mod's download grows by about 160 MB.
- **Homestead 0.9.26:** bases are seen on the ground. Near a base away from Kerbin the habitation modules on their slabs stand as real buildings, the door to the depot,
  the windows and lamps lit at night; the slabs are of concrete and lie on the ground (they could hang up to 2 m over it). Only the look: no physics, nothing in the save; off in the difficulty settings («Base buildings on the ground»).
- **MechJebTweaks 0.2.2:** with another mod's tech tree its windows no longer wait for a stock node nobody can research: they open with the node of MechJeb's own
  window of the kind. With the tree of this pack nothing changes.
- **MechJeb 2** 2.15.4.0 -> 2.15.4.1, **TweakScale Companion (the "UberPaket")** 2026.3.21.1 -> 2026.3.21.4,
  **Module Manager** 4.3.0 -> 4.4.0 (the authors' updates; nothing changes in play).
- **Homestead 0.9.25:** accepting a real ship into a colony. A ship with a running reactor on the ground joins only from outside the reactor's danger zone: the window says how far
  the nearest building with people is and how far it must be (while the bases' radiation is on). The energy of a ship's plants is the larger of the recipes' and the
  measured one, so a plant that feeds another one aboard is paid for too. The window reminds you that an accepted ship stays in the colony for good.
- **Homestead 0.9.24:** real ships join colonies. Fly a ship with a KSPIE reactor to a colony, open the tab «Acceptance» of the colonies window and declare its
  power: the mod measures the ship for a day under time warp (about a minute of yours), puts its tanks back as they were and shows what the colony would give
  and get. «Accept» makes the ship a part of the colony for good: you pay the price of a colony module of that power less the price of your ship, its crew
  become residents. A ship with a chemical plant or a drill joins the same way, by what the measurement shows. «Trial measurement» only shows what a ship can
  do, with no colony needed. Can be switched off in the difficulty settings («Ship acceptance»).
- **Homestead 0.9.23:** cargo containers cost one price per tonne of capacity at every size, 490 funds (the bigger boxes were up to 8.6 times dearer a
  tonne). Containers already bought keep what was paid for them; a flown one brings back 25 % of the new price. A one-way route started before keeps the
  trip price its rocket was queued at. The price in the corner of the VAB is right at once after «Load» of a ship with a launcher of a series in it (it was
  shown without the series' discount till the first change of the ship; the sum charged was right).
- **Homestead 0.9.22:** the colonies window has a tab «Prospecting» (in flight and in the tracking station): every biome of a found body with the veins
  a base there would get. Before a survey they are ranges by SCANsat's resource map — wide by the low-resolution one, narrow by the high-resolution one,
  never the truth in the middle and the same every time you look; a surveyed biome, or one with a base, shows the exact vein. Kerbin, or a game without
  SCANsat, shows the narrow range without a scan. Can be switched off in the difficulty settings («Vein prospecting»).
- **RelayFormation 0.3.0:** several planes of one orbit — the field «Planes», the angle between their nodes and the shift of the places
  between neighbouring planes; each relay goes to the nearest plane or the one you pick in its line. A maneuver at which the relay seems
  to be behind a body from Kerbin (no link to turn to the burn) is marked in its line and in its alarm.
- **Homestead 0.9.21:** at Vall and Aden, moons inside their planet's radiation belt only a part of their orbit, the brigade's window «Crew's dose and
  stress» gives a second number of days till the dangerous dose: the same stay at a bad stretch of the moon's orbit, all the time inside the belt.
- **Homestead 0.9.20:** a route's ship may carry a hopper: on the sample trip it refuels at the far colony from that colony's
  streams, and each colony then pays the fuel of its own leg. The transport computer only asks you to disconnect the hopper first.
- **Homestead 0.9.19:** in the VAB a container's menu lists the experience of each kind of item stored in it — how many lie there, how many
  of them have flown, the work multiplier and what they add to the price — not only the sum.
- **Homestead 0.9.5:** a ship standing at a colony can be serviced there. The yard renews whole parts, critical failures too, for money and materials; the
  workshops of the colony service engines and smaller systems without money. A maintenance module carried on a ship is a workshop on board: it services the
  ship's engines anywhere, with materials, repair kits and 10 kW.
- **Homestead 0.9.14:** settlements. Bases no farther than 20 km apart count as one, and the more kerbals live there, the better they must live: from the 6th resident a club, a medic,
  household goods and normal housing, from the 21st cabins and a garden dome. If something is short, new residents do not settle, nothing is switched off. A new part, Recreation
  Module: a club or a garden dome. The window «Residents» and the colony planner in the VAB show what is missing. The rule can be switched off in the difficulty settings.
- **KSP Interstellar Extended (the pack's build):** antimatter tanks need power while the ship is not loaded too: the ship's generators, solar panels
  and battery feed them; without power the time warp stops and you are told before the tank's reserve is spent, and when the reserve runs out the
  ship is destroyed. Kerbalism's planner in the VAB shows the tanks' power.
- **Homestead 0.9.18:** the colonies window (the Homestead toolbar button) is drawn in the style of the other Homestead windows: it scales with the
  interface, keeps its place and tab in each scene, wraps long lines and says in a tooltip why a button is grey; nothing is drawn over the game's
  other windows any more. The tabs and what they do are the same. Cancelling a route asks in the game's own dialog.
- **Homestead 0.9.16:** the hiring panel of the Astronaut Complex is drawn in the Homestead style inside the complex's own window: it no longer
  stands over other windows, it scales with the interface, the professions show their description on hover; the sliders became «-» and «+».
- **Homestead 0.9.15:** the Space Center's window «Passenger flights» is drawn in the style of the other Homestead windows: it scales with the
  interface, the kerbals of a flight are ticked in a list, and «Launch» says why it is grey.
- **KSP Interstellar Extended (the pack's build):** the field trial of spent fuel reprocessing can be passed now; its output was never counted before.
- **Homestead 0.9.14:** a ship that only brings a crew connects to a base whose camp is already over its mass limit.
- **Homestead 0.9.13:** a second kind of route: when the sample trip was flown without refuelling on the way, the origin colony may pay the fuel of both legs, and the far one
  needs no fuel at all. You are asked when the trip is scored.
- **Homestead 0.9.12:** power lines between the colonies of one body. A new part, Power Line Kit, is unloaded on a colony's warehouse; a construction crew lays lines of 500 kW
  and you set how much power goes over them and which way. Solar fields: mark a sunny place away from the base, lay a line to it and have the crew put solar stations there.
- **Homestead 0.9.11:** the launch button no longer warns «No control» about a ship whose probe core was taken off and put back with its part, and warns about a ship that has lost
  its only one.
- **WindowCloseButtons 0.3.1:** the lower close button of the alarm clock stands in the corner of its window again, not in the empty space below it.
- **Homestead 0.9.10:** a solar station can be taken down by a construction crew (the warehouse tab of a colony) and moved: half of it is left, two halves make a whole
  station. The colony needs as much free power as the station gives.
- **Homestead 0.9.9:** solar stations and reactors take as much room on the plan of a base as their panels and radiators need; nothing else is built there. Modules that stand
  already are not moved. Concrete slabs lie across the slope and need less concrete on sloping ground.
- **Homestead 0.9.8:** the construction department builds on Kerbin's surface without a ship: the window «Building on Kerbin» in the Space Center (its button is in the
  finance window, tab «Departments»). It founds a depot at the Space Center, at a flat site of a biome or at your own coordinates, and puts up colony modules there. The
  price is the same as in the VAB, the work shares the queue with the building upgrades, a cancel gives the money back. A depot on Kerbin's surface no longer needs a SCANsat map.
- **Homestead 0.9.7:** residents can leave a colony: the window «Residents» of a colony. Away from Kerbin the kerbal stays there as a guest and flies home, from a colony
  on Kerbin the kerbal is back in the Astronaut Complex at once. Colonies on Kerbin's surface take kerbals without a ship.
- **Homestead 0.9.7:** kerbals close to retirement no longer settle: 35 % of the service term must be left, or more than 10 years once Aevumin is available.
- **Homestead 0.9.6:** kerbals living in colonies are paid: 500 f a month with no stars, 1 000 f a star, charged on payday with the other colony lines. A ship
  whose crew would settle connects only within the allowed monthly obligations. The finance summary and the colony planner in the VAB show how much more the
  colonies may take, the reputation inflow they need and when the account would run out.
- **Homestead 0.9.5:** connecting a module asks first when it would take a ship of several parts into the colony.
- **RelayFormation 0.2.0:** the window opens with other tech trees too: if a tree leaves the node Advanced Unmanned Tech empty, any node with a probe core that
  has a full SAS will do. With the stock alarm clock switched off by another mod the alarms go to Kerbal Alarm Clock.

## 0.9.4 — 2026-12-13

The first public beta.
