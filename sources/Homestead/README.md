# Homestead

A continuation of a colony and logistics package for Kerbal Space Program 1.12: colony systems, the depot and route network and its parts. Code, configs, models and textures are all in this package; the original one is not needed.

Based on the code of Robert Palmer (RoverDude), GPL v3. Not affiliated with the original authors.

Status: beta (0.9.51). It is made to be played inside a pack of other mods with a new career; see the pack's README.

## What is different

### Real ships join a colony (since 0.9.24)

The tab «Acceptance» of the colonies window, in flight: a real ship with a KSPIE reactor, or with a plant aboard, becomes a part of the
colony it stands at. It is measured for a day first. The mod takes the ship on rails by the lowest time warp and then up to ×1000
(lower where the batteries or a tank would not last a step), puts every tank of a colony resource at 20 % for an hour of trial and at
5 % for ten minutes of warm-up and a counted day, pours in what the ship's processes take, and puts every tank back as it was —
whatever ends the measurement: its end, «Cancel», the time warp stopped, another ship, another scene, a game saved in the middle and
loaded. What the crew eats, drinks and breathes is the ship's own and goes off its own tanks; the reactor's own tanks are not touched.

- **Who did what** is read from Kerbalism's brokers in its own resource step (a Harmony postfix, by name): the rules of the crew and the
  life support processes listed in `GameData/Homestead/Acceptance.cfg` are the crew, everything else is the station.
- **The day counts** while the batteries never run empty and end no lower than they began, the waste heat does not rise, the reactors
  run, nothing pushes the ship, its parts, crew, orbit (on the ground — place) and valves stay the same, no resource the colony does not
  give falls, the crew's supplies last, nobody gets a dangerous dose and no storm comes. Kerbalism's messages about other crews stop the
  time as ever; a lost link and ships without a crew do not.
- **A power station**: the player declares its power; the mod takes that much from KSPIE's bus in every step (a module
  `InterstellarPowerSupply` added for the measurement). The most one may declare is the ship's dry mass over the kg a kW of the model's
  station of the same reaction. The fuel, the waste, the upkeep and the people are the recipe's in the share of the power.
- **A plant**: the flows as measured, in whole steps of the colony, no more than the ship's mass holds by the recipe of its process; the
  energy is the recipe's or the measured one (KSPIE's refineries, Kerbalism's processes, the stock converters, the liquefying tanks), the
  larger: a plant whose product another one aboard drank is paid for by it; from the declared power first. A process of no recipe, or of one closed by a field
  trial, is refused.
- **What the model has no vein of** (0.9.34; Alumina, Borate, Spodumene of KSPIE's drill): the vein of Minerals pays for it, by what the plants aboard ate of it (dug less what is
  left in the tanks), so many t a t by the product made of it (`RAW` in `Economy/Acceptance.cfg`, `JoinRules.MineralsFor`); no stream of Minerals comes of it. A battery of
  KSPIE loses charge by itself, past its tank's arrow (`FNRadioactiveDecay`): that loss is not «lives by its reserve»
  (`KspieSide.Fades`). The arrow does not stop its generator either: closed or open, such a tank is watched the same way, by what it lost over the whole count.
- **Hydrazine is MonoPropellant** (0.9.50; `Homestead/Saves`): one substance, one resource. Both plants stay (`REFINERY_HYDRAZINE` keeps its key and makes MonoPropellant of ammonia). A save of an
  older version turns over once, before a scenario reads its node (`ConfigSaveNode.Convert`, by a copy — whole or not at all): depots, modules, hoppers, routes and their ships, reserves, supplies; the
  hauls by road; the ships of yards; the refuelling at ports; bookings. Steps × 0.251 down to a whole one (`ReplacedResource`), what the fleets lack of a step after it is reserved at once
  (`TopUpFuel`). A sample flight on Hydrazine breaks. A hopper remembers the name of its cargo beside the number of USITools (`HopperLoadout`); one its depot has no record of pours nothing and
  gives nothing back. The tanks themselves are the fork's work (`IFS_RESOURCE_REPLACEMENT`).
- **A gas scoop** (0.9.49; the mode «Collect gas» of KSPIE's big dish, `ScoopOrbitKeeping` of the pack's fork, read by name — `KspieSide.Scoop`): one recipe a body, `SCOOP_<BODY>`,
  the measure of a real scoop with its tanks, coolers and radiators (`Economy/Acceptance.cfg`). The ship's mass holds so much of it as it weighs, whatever the ship collects. The energy is the
  measure's: from the node, from the ship's own reactor (its real mass is taken off the ship's), or from both — the tab shows what each way gives and costs before the measurement, and declares
  the least power itself (`JoinRules.ScoopPower`, `ScoopOption`). Only the gases the ship has tanks for are given. For the measurement full tanks do not make the scoop wait (`ScoopMeasure`);
  a scoop that stops ends it with its own reason. Refused: a scoop switched off, stopped or waiting for a docked ship; one that collects without an engine; an older KSPIE; Nara.
- **A reactor on the ground** (0.9.25) joins only from where every building with people on a plan — the base's and its neighbours' — is out
  of its danger zone, the one the reactor's recipe has on a plan (with the zones in force; asked once, nothing is kept).
- **The node** holds what the ship will take for the time of the measurement. «Accept» joins it for good: the price of the model's modules
  of that size less the ship's own dry price is paid at once, the crew become residents, the inventories go to the warehouse.
- A **trial measurement** asks no colony and changes nothing.

The numbers and the tables «reactor, process — recipe» are the economy model's: `Economy/Acceptance.cfg`. Switch: «Ship acceptance»
(Homestead: colonies). Without Kerbalism there is no acceptance.

### Kerbin's contracts (since 0.9.44)

A base **on Kerbin's surface** signs a standing contract for a rare good: so many grams a day leave its stream for ever, and funds come for them every payday. Three goods: helium-3 (a drill of
the regolith), platinum metals (the new «meteoric metal» of the craters of the Mun, Moho and Duna) and protein crystals (a laboratory in any orbit).

- **The pay:** shelf × kg ÷ (kg + shelf ÷ first price), one curve for all the bases and every place of mining: the more is brought in all, the less a kilogram pays, and the whole pay still
  grows. A contract only grows: it cannot be lowered, cancelled or moved, and the route that brings the good cannot be taken off.
- **The money:** the payday covers the colonies' lines with it first, the rest is income of the day. It raises the limit of obligations by the same share as the payout, and has its own row in the
  summary and in the report. Not a contract of the stock game: no reputation, no term.
- **The window «Kerbin's contracts»** (colonies window, tab «Routes»; space center, tracking station, flight): what all contracts pay, what ONE MORE module of each good would bring on top of
  everything mined already, how much may be signed (not at a loss: the last stage must pay for its way), what comes and what lies elsewhere, what to keep for a fusion plant. The same number stands
  in the planner of the editor and in «Build a module on the spot».
- **Meteoric metal** is on the map of resources (SCANsat, tab «Prospecting»). Biomes surveyed before the update get their vein at the load (`Prospect/LateVeins.cs`).
- **A recipe «only in orbit»** (`OrbitOnly`), and a refusal before the money: «Build a module on the spot» asks the body and the place of the recipe as the deployment does.
- **Numbers** — `Economy/Contracts.cfg` and `ResourceMaps/MeteoricMetal.cfg` (`tools/gen_contracts.py`), the recipes — `tools/gen_economy.py`. Rules without the game — `Exports/Core/`
  (tests: `Homestead.Tests/Exports`); the record — `KERBIN_CONTRACT` in the registry of the depots.
- **Switch:** «Kerbin's contracts» (Homestead: finances). Off: nothing is paid for that time and nothing can be signed; the streams stay taken.

### Training at bases (since 0.9.43)

Kerbals learn away from Kerbin. An **academy** (a module of a colony, 8 t, 4 places) gives its base places for pupils; not on Kerbin and not in its orbit, the Space Center teaches there. The
tab «Training» of the colonies window (space center, flight, tracking station) picks the place and shows the courses going and whom to teach.

- **Who:** a resident or a guest of the base learns from a resident or a guest of the same profession. Star 1 needs a teacher of 2 stars, star 2 — 3, star 3 — 5 (the real stars, flights
  and training together); one course of a profession at a time.
- **What it takes:** no money. The course holds a part of the base's free output (MaterialKits; from star 2 also Machinery, Chemicals or fuel by the profession; star 3 — Robotics or
  Electronics) and one place, and gives all of it back at the end. A guest learns twice as fast as a resident, who keeps working.
- **Result:** the training's experience adds to that of the flights. A resident's new star gives the base crew points at once, and the wage of the star; the wages promised by the courses count
  in the colonies' threshold from the first day.
- **Tied to the base:** the pupil and the teacher do not leave it while the course goes (no ticket, no boarding, no ship of the yard); «Break off» frees them, the star begun is lost.
- **A guest settles** with a button of the window «Residents»: he keeps his bed, the base gets his points. The same questions as for a ship's crew: the term, the money, the needs of the settlement.
- **By road:** a guest goes over the ready roads and ropeways to any base of the network, or home to the Space Center, at once and for nothing.
- **Numbers** — `Economy/Training.cfg` and the recipe of the part, generated from the economy model. Rules without the game — `Training/Core/` (tests: `Homestead.Tests/Training`);
  the record — `TrainingScenario.Bases.cs`: a COURSE with the base as its zone.
- **Switch:** «Training at bases» (Homestead: colonies). Off: no new academies and courses, those going go to their end.
- The end of a course is an event of the autopauses (its own switch), at the Space Center too.

### Roads and ropeways between bases (since 0.9.42)

Bases of one body haul cargo to each other without ships. A **freight yard** (a module of a colony, two variants: trucks — roads, a ropeway
station — ropeways) gives its base ton-kilometres a day; the yards of all the bases joined by ways haul for all of them. A way is planned in
the tab «Roads» of the colonies window (flight and tracking station): a map of the body by the real heights of its ground — no pictures of
the game are read, and what SCANsat has not surveyed is grey — with the bases, the ways, the ship routes and the power lines. Pick two bases
and the kind; the path is searched over the ground (slopes, water, short tunnels and bridges; up to three points of the player's), then the
window shows its length, materials, days and shifts, and a brigade of a base builds it like any other work of its queue. A way half built
stays half built and can be finished later. A ready way takes one lane more for the same work and materials.

- **Where:** a road needs 0.09 g at least, below 0.22 g its yard hauls less in the same ratio; a ropeway works on any body with ground. The
  longest way between two bases is 500 km; a base in the middle where ways meet needs a yard or 3 kW for a recharging post.
- **How much:** a lane carries 40 t a day each way (15 over 250 km), a ropeway 100; the cargo goes 150 or 250 km a day. The yards are
  charged for the busier side of each way: what goes back the other way is free up to that.
- **What:** resources, in the window «Transfers» beside the ship routes; parcels from the warehouse, several one after another, with no
  landing pad at the other end; the waste of a reactor to the repository of another base.
- **Numbers** — `Economy/Roads.cfg` and the recipes of the part, generated from the economy model. Rules without the game —
  `Roads/Core/` (tests: `Homestead.Tests/Roads`); the record — `RoadsScenario`: pieces, works, hauls.
- **Switch:** «Roads between bases» (Homestead: colonies). Off: nothing new is built or hauled, what is hauled already goes on and can be taken off, parcels
  on their way arrive.

- **Seen on the ground** (since 0.9.45), near a vessel only and with no colliders (`Roads/SiteWays.cs`, `SiteRoad.cs`, `SiteRopeway.cs`; the rules — `Roads/Core/WayLine.cs`, `RopeRules.cs`,
  `MastRules.End`; the models — ROAD and ROPEWAY of `Buildings.cfg`). A road: a gate past the last building on its way, a marker every 500 m within 1.5 km, the strip itself within 300 m, laid on
  the drawn ground point by point, portals of tunnels, bridges. Trucks go by it only farther than 500 m from the camera (they come back at 600); nearer only the ones parked in the yard are seen.
  A ropeway: masts set by the ground, not at equal steps — no span over 600 m, the empty rope 10 m over the ground at least, a loaded car, which bends the rope by 30 m in the middle of the
  longest span, clear of it; 40 m high where they can, up to 130 —, a tension station every 5 km and at the turns, cars. It begins at the front of a rope yard, which turns to it, if nothing
  stands in the way, else at a station of its own. Ways that go out of a base side by side stand apart, and off the power line. A way being built is seen as far as it stands. A base with a
  recharging post has the post in the depot's yard, its lamp lit in the dark. How many trucks and cars go, says the flow; how often one comes by is for the eye.

### Vein prospecting (since 0.9.22)

The colonies window has the tab «Prospecting» in flight and in the tracking station: every biome of a found body (not a star, not a
gas giant) with what is known of its veins. Before a survey a biome's vein depends on where the survey stands, so the truth of a
biome is its spread — the veins a survey would measure at the centre of every 1° cell of the biome (counted once a game session,
a few milliseconds a frame while the tab shows the body; «counting…» meanwhile). SCANsat's resource scan shows a range around that
spread: wide by the low-resolution map (the M700), narrow by the high-resolution one, inside the wide one. The ends are drawn by
chance, apart from each other, but fixed by the game's seed, the body, the biome, the resource and the level — the same range every
time, never the truth in the middle; a biome with none shows «0 – a little». A surveyed biome, or one with a base, shows its vein
exactly. The home world, a game without SCANsat or with the scan admission off — the narrow range without a scan. The veins of the
whole body (air, regolith gases) — a line of their own, exact. The shares of the ranges — `GameData/Homestead/Prospect.cfg`; the
setting «Vein prospecting» (Homestead: colonies) switches the tab off.

### A hopper keeps to its depot

A connected hopper loses the depot, and stops, when its vessel leaves it: a node's band (Б16), and since 0.9.36 the ground of a base or a
biome too — 100 m up, or driven out of the base's circle, at two looks a second apart (Colonies/Core/HopperPlace). Before, a ship that took
off kept filling its tanks from the base until it was loaded again. Docked to a heavier vessel it stops as well (its own vessel is gone,
the share given back; it used to go on pouring for nothing).

### A hopper on a route's ship (since 0.9.20)

A ship with a transport computer may carry a hopper: on the sample trip it refuels at the far colony from that colony's streams —
refuelling on the way, so each colony pays the fuel of its own leg. The transport computer refuses its steps (connect at the origin,
connect at the destination, score the round trip) only while the hopper is connected: disconnect it first — the ship leaves for its
fleet when scored, and the hopper would keep holding the colony's stream. A hopper filling the tanks at the origin after the ship
connected there is not refuelling on the way. In the fleet the hopper is dry mass like any part.

### The colonies window on the game's interface (since 0.9.18)

The colonies window (the Homestead toolbar button) is drawn the way the finance window is: it follows the game's UI scale, keeps
its place and tab for each scene, and a grey button says why in its tooltip. Its tabs are the same as before: depots, veins,
routes (with the window of a route's transfers), the planner in the editor, training at the space center, sites in flight,
milestones, passengers, the warehouse and the yard. The space center's passenger flights window (0.9.15) and the hiring panel
of the Astronaut Complex (0.9.16) moved the same way; the old IMGUI window is gone, and the question before a route is
cancelled is the game's own dialog.

### Thick walls, the module with drones and the crane operator's cab (since 0.9.3)
Needs Kerbalism's radiation: a wall acts on the dose Kerbalism counts.
- **A wall** round any crew cabin, over Kerbalism's Shielding, chosen in the VAB in the part's window («Radiation protection»): a thickness
  from 0 (none, the default) to 60 g/cm² of polyethylene, of polyethylene, water, aluminium or steel — another material stands as thick
  as it takes for the same protection. It has its real mass (a shell round the cabin's volume and surface: 40 g/cm² on a Hitchhiker is
  7.6 t) and price (2 333 a tonne); the part looks thicker, its drag grows. It does not change in flight. TweakScale: the wall of the
  scaled cabin.
- **What it does:** 40 g/cm² let 4 % of a belt's radiation through and 0.2 % of a storm's; cosmic rays pass, and the ship's own reactors.
  Kerbalism counts one radiation for a ship, so a cabin without a wall shares the walls of the others (by the capacity of Shielding),
  and a kerbal in an outside seat lowers them for all. Kerbalism's planner in the VAB does not see walls.
- **While an ordinary construction crew works** its kerbals are outside: no wall of its ship acts then, its own cabin's and any other's.
  They act on the way and while the crew waits.
- **Robotic Construction Module:** the same brigade (5 CP, 20 kW, 10 kg of MaterialKits a day, 25 kN) whose crew runs drones from a closed
  cabin: its wall, 40 g/cm² by default, acts at work too. Crew points: mechanic, technician, engineer, quartermaster 1 each, pilot 3. A
  workplace of 2 m³ a seat, not a home. The ship can be flown from it. Node `artificialIntelligence`.
- **Crane Operator's Cab:** one seat behind a closed wall for the crane's ship.
- «Connect» refuses a ship with either, as with the crew module.
- **«Crew's dose and stress»**, a window from the menu of either construction module, in the VAB and in flight: for a node of yours, the days
  of work (its queue) and of the way, the dose of the worst kerbal of the whole trip by its parts (the belts of Kerbin and of the place's
  planet, the flight, an hour on the low orbit, the work), how many crews it takes at once or in turns with 30 days of rest as guests of
  the node (and whether it has the places), the least wall of the robotic module, the stress of the work and the cabins the ship of
  the way needs. The economical orbit is the default way; an active shield switched on counts.
  Where a moon is inside its planet's belt only a part of its orbit (Vall, Aden) the days till the dangerous dose have a second number
  (since 0.9.21): the same stay at a bad stretch of the orbit, all the time inside the belt. The level of a place keeps the mean.
- The setting «Thick walls of cabins» (on) hides the choice on other mods' cabins; walls that stand keep their mass and effect.
- The module `HomesteadWall` is put on the cabins by `Patches/HabitatWall.cfg`; saved in a part: `sigma`, `material`, `wallMass`, `wallCost`.

### Berms and reactor zones (since 0.9.2, off by default)
The setting «Radiation at bases» (difficulty settings, Homestead: colonies). It works together with base construction and bases with
coordinates, and needs Kerbalism's radiation. Each base and orbital node keeps the radiation level of its place, counted once.
- Where there are solar storms, a planet's emission or a belt, a building with people (it gives Habitation, or its recipe takes crew
  points; not a power station) has a fourth step after its module: a berm. A brigade covers it with regolith of the place, 0.1 CP·day
  a tonne: about 53 t on the Mun's equator, 163 t on Vall. Or with water, half the mass: no brigade, it comes by the node's free stream
  or is poured from the tanks of vessels there. An orbital node takes water, or Dirt brought there.
- Till its berm is done a building set by a brigade takes its inputs and gives nothing; a terminal serves nobody.
- A camp lives at once, uncovered. Its berms go first into the queue when the first brigade connects. Meanwhile the 30 days of rest
  of the guests of the node stand.
- No building with people stands within the zone of a reactor, its own base's or a neighbour's: 350 m of fission, 520 m of a fission
  fragment reactor, 1 070 m of a D-T tokamak, 250 m of D-He3 and the aneutronic ones. The plan of the base paints the zones; a
  reactor is placed by itself at the edge of the base, beside the other reactors, the rest round the depot (the player may move the
  squares of a batch).
- Nothing works backwards: what stood before needs no berm; with the setting off every waiting building is let go.
- The records: `berm`, `bermAsked` and `HELD` of a `NODE_MODULE`, `JOB` of kind `berm`, `restHeldUT` of a `GUEST`.

### Aevumin (since 0.9.1, off by default)
The same setting turns on Aevumin, the medicine life away from Kerbin needs. The idea is from the novels of Max Kidruk; the mod is not
connected with the author or his publisher.
- A dose is a gram, 20 funds. No part holds it: it lives in the streams of depots, in routes and in the supply from Kerbin (counted in
  doses there). It is sold once the tech node `advScienceTech` is researched.
- A life support module takes 10 doses a day for good, by every way a module joins a depot (connecting, deploying as a camp, the work
  of a brigade). Before the node is researched it does not join.
- A kerbal on the payroll costs a dose a day, charged on payday («Aevumin» in the report). The days he was a guest of a node or a
  passenger on the way are not charged: the life support of the node gives his dose.
- The rest of a kerbal's service becomes ten times longer, once.
- The Science Module has a second recipe, Aevumin (biosynthesis): 50 doses a day, not on Kerbin's surface.
- Nothing works backwards: what stood before the setting keeps its recipe; with the setting off again, a module that eats Aevumin goes on.

### Passenger routes are one model with the cargo routes (since 0.8.66)
- A passenger route opens by a sample round trip with passengers aboard, its ship joins a passenger fleet, the fleet accrues paid
  flights, and «Launch» sends the guests of a node (from the Space Center — free kerbals of the Astronaut Complex) by a virtual
  flight: see «Passenger terminals and landing pads», «Guests of a node», «The sample of a passenger route», «Flights of passenger
  routes» and «Departures from the Space Center, launch windows, inventories» below.
- The old passenger path is gone (since 0.8.66, ECONOMY.md Б19): crew cargo containers, terminal vessels (the 10m terminal and the
  3.75 m one), the space center terminal of 30 quartermaster points, the crew transfer window, routes priced in TransportCredits
  with «economy / luxury», a vessel bound to its leg. A save loads without them: their parts are no longer in the game, old crew
  routes and terminals of the save are kept in it as they were, but nothing runs them: what they booked in depots stays booked,
  kerbals on their flights stay missing (a warning in KSP.log). The flight recorder keeps only the route module.
- The «Passengers» tab of the Homestead window (since 0.8.67, in flight, the space center and the tracking station; ECONOMY.md Б20):
  the nodes with a terminal, guests, a passenger route or a flight on the way (in flight the active vessel's node first). For the
  node picked:
  - its terminal: kerbals a flight F, in flight now of Q;
  - its beds and life support: free of all, residents, guests, booked by flights (on the way here, or from here to the Space
    Center), the rest (route crews, modules);
  - its guests: since when, «the health resets in N days» (30 days in a row at the node), the dose and stress kept against
    the danger threshold; in flight «Board the vessel» (the active vessel at the node's terminal, a free seat);
  - the crew of the active vessel standing at it: «Leave as a guest» (grey with the reason: no terminal, not at it; no free bed — refused on the press); none at
    the Space Center: its kerbals live in the Astronaut Complex;
  - the passenger routes from it: whether a flight can leave now; picked — who waits (the node's guests, at the Space Center
    free crew kerbals of the Astronaut Complex) to tick and «Launch»;
  - the flights on the way to and from it.
- The «Passenger flights» window of the space center scene shows the same for the Space Center.
- In the Astronaut Complex a kerbal on assignment says what he does instead of the wage (since 0.8.67, П41): «guest: Mun:Orbit»,
  «in flight: Kerbin:Orbit -> Mun:Orbit», «crew of the route A <-> B».
- The crew transfer window of the original pack and its `WOLFUI` assembly are gone (since 0.8.67): nothing used them any more.
- The plane change of a passenger pair «a surface node <-> its body's orbital node» (since 0.8.68, П14, П26): the node is
  equatorial, so a leg turns its plane by the surface end's latitude. The routes window and the message when a passenger sample
  connects at B say how much: a home world site (an island's runway, a desert's pad) «+X m/s up to the equatorial low orbit node»
  (the turn beyond the band's 1°); a base elsewhere «+X m/s a leg», bi-elliptically with the leg N days longer when that is
  cheaper (the apoapsis per body from the model, `Economy/Passengers.cfg` PASSENGER_PLANE). The sample pays it itself by the fuel
  it burns; money does not change. The latitude is the landing pad's, the Space Center's or the stock site's.
- The flight recorder's menu shows the class of the sample so far in its line, and while it records — what breaks it: docking, a
  claw, a resource transfer from another vessel, a part from another vessel (since 0.8.68; a crew transfer only takes a
  passenger out of the sample).
- Tickets to a final node (since 0.8.69, П46–П51; bought in the «Passengers» tab and the space center's flights window since
  0.8.70 — «Buy a ticket»: who, where to, the paths found, «Buy»; the node's tickets with «Cancel»; a broken one's note with «New
  path» and «Dismiss»; a guest's ticket and «on by ticket to X» in the flights en route): kerbals waiting at a node (its guests, or
  at the space center free crew of the Astronaut Complex) get a path over the network of passenger routes, the earliest arrival
  first, with the reference price of a seat (the routes' virtual launch fees a seat; the ticket itself costs nothing — the
  route pays). Each leg leaves in the slot its way's paid flights and launch window allow; tickets bought before keep theirs, and a
  «Launch» of one leg does not take a flight they need. Buying books a bed and life support at every transfer and at the end, from
  what is free; at the space center the kerbals are on assignment until they leave («waits for a flight -> X in N days» in the
  Astronaut Complex). The mod sends them by itself in any scene, after a warp each at its own time; a departure that cannot go
  in its slot moves to the next. A ticket breaks when the player cancels it or a route of its path stops flying (cancelled,
  intensity 0): the kerbal stays where he waits or where he flies to, the rest is released. A kerbal who sits in a vessel,
  retires, dies or leaves the roster takes his ticket and its bookings with him. The space center is never a transfer.
- The radiation level of a place (since 0.8.71; with Kerbalism's radiation): a copy of Kerbalism's own formula (belts,
  magnetopauses, the star and the planets' emission, the atmosphere) averaged over the solar cycle, the orbits of the bodies and the
  day — background, storms, belts, the planet's emission; the class «quiet», «open» or «belt» and the regolith berm a building
  would need. A base gets it once when it is founded, an orbital node when it gets its anchor (the worst height of its band); kept
  in the save and never counted again. The «Sites» tab shows the radiation of each flat site found («belt: berm 0.69 m»). It
  is the ground for the berms and the passengers' storms.
- The storms of a passenger sample (since 0.8.72; with Kerbalism's radiation): on the way to B the mod counts, at Kerbalism's own
  step (loaded or not), the storm dose the passengers got and the dose the mean of the solar cycle would give at those distances
  (outside every magnetosphere, by sunlight, by what the habitat lets through — the habitat's pass during the real storms if there
  were any). At B each passenger's dose «in order» is Kerbalism's dose with the storms got replaced by the mean, by his own
  variance: a sample flown in a quiet phase of the Sun is no luckier than one flown in a stormy phase. The recorder's menu shows
  «storms: got X, the cycle's mean Y rad»; a dose fault says to keep the tanks between the habitat and the Sun.
- Solar stations by place (since 0.8.74): the two solar containers (fixed panels 5 t, sun tracking 6 t + 1 Maintenance) weigh
  and cost the same everywhere, their power is the place's. A base counts the light of its place once after it is founded: the
  horizon of the relief (a ray every 1°, the ground every 150 m out to where the body's highest mountain could still be seen,
  from the ground + a 50 m mast) and the Sun run over the full cycle of the body's year and its solar days with the real
  declination (the inclination of the orbit around the Sun works as an axial tilt), plus the parent planet's shadow over a moon.
  The balance takes the dark share of the cycle, the store the longest dark strip (lithium-ion or hydrogen, the lighter; on low
  orbits lithium-ion only to 30 %); light k by the distance from the star and, on bodies with air, by the Sun's height, capped
  at 2.5. An orbital node gets the shadow of its turn when anchored, a surface depot without a base (the space center) at the
  first solar station connected there. The horizon takes a few seconds over frames; until it is done a station asks to wait.
  The VAB planner shows the station's power at the selected depot and the light of its place.
  Since 0.8.90 the air is the game's own formula (CelestialBody.GetSolarAtmosphericEffects — as Kerbalism's real panels), at the
  density of the ground under the place, averaged over the light; the fixed panels weigh their cosine by it (the low Sun is weak
  twice). Kerbin's equator: fixed 60 kW, tracking 79 (was 83); Duna, Laythe and every other body with air by the same formula,
  airless places and orbits unchanged. The light of a place under air counted by an older version is counted again in the first
  scene (a base — queued, the space center — at its next station); the stations that joined keep their power, the depot keeps
  what each new one gave (SOLAR_STATION) and the kW the old light gave (sol_prev_*) — for a later «pack». KSP.log checks the own
  formula against the game's once a body.
- The waste of nuclear stations (since 0.8.75): a station whose recipe leaves waste — spent fuel of fission, actinides of molten
  salt, pebble bed, gas core and fission fragment, activated metal of the D-T tokamak — joins a depot only when the waste has
  somewhere to go. Two new parts take it: the Waste Repository (high-level waste: 240 g of spent fuel or 60 g of actinides a day by
  heat, packed in metal and clay; or a tokamak's activated metal, 20 kg a day under concrete; on a body's surface only, not on
  Kerbin; the player sets its intake, 10–100 %, the packaging follows) and the Spent Fuel Reprocessing (300 g a day: 80 % comes
  back as enriched uranium, 20 % actinides go on like any waste). Their free intake is a stream of the depot (RepositoryHLW,
  RepositoryMetal, ReprocessingSNF), as Power is. A station takes it into the node's reprocessing or repository by itself; when the
  node has no room, a direct route out of it to a node with room takes the waste — the player confirms that the route becomes
  permanent (its waste cannot be taken off, so the route cannot be cancelled), or picks one of several; no way — the station does
  not join. A route's waste counts in whole kg of its capacity. Concrete is a resource of the depots now (two refinery recipes).
- The parts of the base construction, its first step (since 0.8.76): Concrete is a resource of the game (2.4 kg a unit, bought in
  the VAB with a ship), the Concrete Bunker holds 10 t (2.5 m) or 30 t (3.75 m), and the Harvesting Hopper's Concrete option fills
  a bunker from a depot (4 or 10 t a day, as the other options of its size). The Module Cargo Frame (2.5 / 3.75 / 6.25 m) is an inventory of four
  places for packed modules of a colony and other cargo; its limit is a step chosen in the VAB (8–16, 20–50, 60–200 t), the tare is
  10 % of the limit, the height and price follow the step. A module of a colony counts by the mass of its recipe, another item by
  its mass with resources, a frame inside a frame by its tare and load; the window of the frame shows its load, and a ship with an
  overloaded frame is neither queued nor rolled out. A module of a colony is a cargo item of the stock inventory, its volume by its
  lightest recipe (mass × 3 600 L). The warehouse, the brigade and the work of the construction come with the next versions.
- The camp of a base (since 0.8.77): the switch «Base construction» (difficulty settings, page «Homestead: construction»; on by
  default for a new game since 0.8.96, after the crane and the distributor came — a save begun before the switch keeps it off, as it
  played). On, only a camp deploys at once: modules of
  camp types (habitation, life support, the workshop's Maintenance, the two solar stations, the small fission plant, the harvesters
  but those of He-3 and xenon; Economy/Construction.cfg from the model) up to the camp ceiling of the base, 50 t; on Kerbin's
  surface no ceiling. A depot counts the camp modules that joined it, the switch on or off, and the counter only grows (a depot of
  an older save starts at 0). A vessel carrying a part of the construction (a brigade module since 0.8.82; a crane, a
  distributor — their parts come later) neither joins a depot nor founds one nor lays a pad: the vessel would vanish with it (an item of its inventories goes to
  the warehouse since 0.8.78). The VAB planner shows the camp lines for the chosen depot.
- The warehouse of a node (since 0.8.78): every depot and orbital node keeps places — snapshots of cargo parts with their
  resources and own items, unlimited. When a vessel joins a depot, founds one or lays a pad, each slot of its inventories goes to
  the warehouse first (the switch on or off), with the «flown» mark of the vessel. The warehouse does not take, and the vessel
  does not go: a part with science data inside (unload it first); a resource that boils off, decays or needs power (cryogenic
  fuels, tritium, antimatter — read from the parts' configs); an advanced module (no camp type) at a surface base without a
  landing pad; a piece heavier than what lifts it — the largest of the vessel's kerbals, 0.588 kN each (the stock construction
  limit), and a construction crew connected to the node, 25 kN (since 0.8.85), on orbit and on Kerbin's ground no limit (a crane
  comes later). The vessel's own parts (an empty frame, a bunker)
  vanish with it. The VAB planner shows, for the chosen depot and the assigned crew, what the warehouse would take or refuse.
- The «Warehouse» tab of the Homestead window (since 0.8.79; flight, space center, tracking station): the nodes whose warehouse
  holds anything and the active vessel's node; for a node — its places (mass, weight there, flown or not, the vessel they came
  from, what a container holds) with «Load» (into the first inventory of the active vessel with a free slot, room for the volume
  and mass, and a frame's own limit; the weight within the lift; the place's «flown» mark goes into the part) and «Destroy»
  (asked first, nothing comes back); and the active vessel's inventory slots with «Unload» (the same checks as before joining). Only
  the active vessel in the node's circle (on orbit — in its band); a grey button says why.
- Containers on a warehouse (since 0.8.80): a storage part of the active vessel with an inventory (since 0.8.87 only a part of
  the «Cargo» category or a frame of modules — not a cabin or a capsule), with nothing attached to it and not
  the root, goes to the warehouse whole with everything it holds — «Unload whole» (refused for kerbals aboard, science data — the
  stock kind and the part's Kerbalism drive —, a decaying resource, the pad's lock and weight; the part leaves the vessel). KSP
  1.12 keeps no part with an inventory as cargo (the game drops ModuleCargoPart of such a part as it loads), so a container never
  goes back into an inventory slot; its items do: «Load» (into the active vessel, the weight of the item) and «Take out» (a place
  of its own on the same warehouse); «Put an item in» moves an item of the vessel's inventories into the container (the warehouse's
  own checks of the item, the container's free slot, volume and mass counted the stock way, a frame's limit). The container's
  saved mass and cost follow its items.
- Deploy as a camp (since 0.8.81): a packed module of a colony — a place of the warehouse, or an item in an inventory of the
  active vessel at the node (not unloaded: no weight limit, the frame stays aboard) — joins the node's depot at once, without a
  brigade or a crane: «Deploy» under its row, or several with «To batch» and «Deploy the batch» (their inputs and outputs count
  together). The same talk with the depot as «Connect»: the recipe chosen in the editor, its trial and tech node, its bodies,
  Kerbin's surface, one per biome, a solar station's light (counting starts at the press, with the vessel at the node), a
  terminal's pad, the waste's way (a route the player picks), the depot's sums; with «Base construction» on only camp types within
  what is left of the camp ceiling (the counter grows). No crew joins. The place leaves the warehouse, the item its slot. A module
  holding items in its own inventory is refused.
- The construction crew module (since 0.8.82; outside the «Base construction» switch): a part of 7 seats (9.5 t full, its
  numbers the model's; a hatch of its own; Kerbalism's habitat 16.8 m³). The crew on its seats must cover mechanic 2,
  technician 2, engineer 1, quartermaster 1, pilot 1 points (a kerbal without stars gives 1, with stars 2 a star, to his own
  profession only): seven kerbals without stars, five with a star. «Connect the crew» at the node the vessel stands at (on the
  surface in the base's circle, on orbit in the node's band) gives the node 5 CP; power 20 kW and MaterialKits 10 kg a day — the
  node's (booked in its depot until the crew disconnects) or the vessel's own, chosen in the part's window before connecting.
  It disconnects by its button, when the vessel is away from the node 10 s on end, when the crew on its seats no longer covers
  the professions, or when the module is gone (recovered, destroyed). On the vessel's own power or kits (since 0.8.83) a working
  crew takes 20 EC a second and its MaterialKits through Kerbalism, loaded or in the background: a step counts only if the
  vessel still had them at the next step, and the step after a failed one goes without a request (the battery charges) — the
  part's window then says what a step needs; Kerbalism's planner in the VAB shows the rates. A crew with no work takes
  nothing. Since 0.8.87 its CP go to the node's work queue (below); with no work that takes them a crew waits for work.
  Since 0.8.85 a connected crew lifts 25 kN for the node's warehouse (unloading, loading, a vessel joining the node), also with
  no work or power; the warehouse tab, the refusals and the VAB planner (by the last save) say so. The Depots tab of the Homestead
  window shows, under a node's residents, its crews: how many, the CP at work, the lift, and for each its state (working,
  waiting for work, for its vessel's power or kits, away) with its power and kits.
- The work queue of a node (since 0.8.87): «Unpack» under a module's place in the Warehouse tab, or «Unpack the batch», checks
  the batch as «Deploy» does (recipes, trial, bodies, one per biome, light, terminal, waste, the depot's sums of the whole batch
  together) without the camp's ceiling, and moves its places off the warehouse into a work at the end of the queue. One CP
  account a node: every connected crew's CP go to the first work that can go, the rest to the next. A work begins when it is the
  first that can go and a crew stands at the node: the depot then holds the batch's inputs over what the batch gives itself; none
  there — it waits and the next one may begin. It needs 1 CP·day a tonne (a crew of 5 CP unpacks a 6 t module in 1.2 days, in
  the background too); then the held inputs are given back and the batch joins the depot at once, its output with it. A module
  heavier than the crew lifts waits for a crane (cranes come later); a work with no CP stands and keeps what it holds.
  «Cancel» puts its places back on the warehouse, gives back what it holds, and its CP·days are lost; «Up» moves it before the
  one above. «Pick a batch» under a module whose sums do not close adds the warehouse's modules that give most of what the depot
  lacks; «All modules to the batch» puts every module of the warehouse in it. The queue shows above the batch: each work, its
  tonnes unpacked, and its state (in progress and the days left, waits for a crew, for its turn, for inputs, for a crane).
- Packing (since 0.8.88): a module of a colony attached to a loaded vessel at the node (any vessel there, the crew's too) shows
  in the Warehouse tab with «Pack» (into a free slot of a module frame on a vessel at the node) and «To warehouse» (into a module
  frame on the node's warehouse). The checks are the stock EVA construction's: not the vessel's root, nothing attached to it, its
  modules let it go, no kerbal in it; a frame with room for it must be there. It is a work of the same queue — 1 CP·day a tonne,
  heavier than the crew lifts waits for a crane — and holds nothing of the depot. At its end the part leaves its vessel into the
  frame (with its vessel's «flown» mark); the vessel not loaded or away — the work waits; the module gone — the work goes.
- Power lines and fields of solar stations (since 0.9.12; `Construction/PowerLines.cs`, `LineKits.cs`, `JobsLine.cs`, `JobsField.cs`, `Solar/SolarFields.cs`; the window
  «Power lines» of the warehouse tab). The part Power Line Kit holds cable and converters (the sliders of the VAB); the kits of one warehouse add up. A construction crew lays
  a line of 500 kW to another colony of the same body: no losses, no upkeep; the player sets how much goes over it and which way, the giving colony holds it for good. A line
  over 20 km has a thicker cable (`Economy/PowerLine.cfg`, up to 300 km). Rolled up, a line gives half its cable back and the converters. A field is a circle of 200 m with no
  depot, marked at any point clear of bases and fields: a line joins it to its colony, a crew puts solar stations of the warehouse there, they give the power of the field's
  own light — as modules of the colony, no more than the lines carry.
- A solar station taken down (since 0.9.10; `Construction/JobsStrip.cs`, `Construction/Halves.cs`): «Take down» of the warehouse tab queues a work of the node's construction crews —
  the station's mass in CP·days. As much power as the station gives must be free at the node; the work holds it till its end, so nothing is left without power. Done, the station
  leaves the depot and a half of it (half the mass and price) falls on the warehouse. A half joins no depot; it is loaded, sent or destroyed like any place. Two halves of one
  recipe on one warehouse become a whole station by themselves. No money comes of it.
- The ground of big modules on the plan of a base (since 0.9.9; `Construction/Core/AreaRules.cs`, numbers — `Economy/Construction.cfg`): a reactor holds the cells of its radiators'
  field round its own (a small fission plant 5, a 2.5 MW one 24, a tokamak 471), a solar station — its area by the body (Kerbin 10 fixed and 18 tracking, Mun 4 and 6, Minmus 9
  and 22, Duna 12 and 21; at a pole one, a mast). The field is the nearest free cells, no slab under them; nothing else is set there, a vessel in it pauses the work. Modules
  that stood before keep their one cell. A slab lies across the slope, its long side along the contour (the least concrete), by the mean slope under the cell; slabs cast or
  queued before stay as they were.
- Concrete slabs (since 0.8.91; with «Base construction» on, on the ground off Kerbin): «Unpack» gives every module of the batch
  its square — a 10 m cell of the base's plan round its centre (the depot's 30 × 30 m and the pad are not), the nearest free one.
  A building (habitation, life support, workshops, plants, reactors, repositories, the lab...; not solar stations and harvesters)
  stands on a concrete slab: an empty slab of the plan is taken first, else the flattest of the free cells near the depot gets a
  new one — its concrete by the ground under its 4 × 8 m foot (25 points: 0.15 m and the fill up to the highest point, 2.4 t/m³;
  11.5 t on flat ground, 22 t on a slope of 2°). The concrete's source is picked in the Warehouse tab: «from tanks» (the vessels
  at the base — taken at once), «by the stream» (the node's free concrete: a slab books it all and gathers its tonnes, then gives
  it back; one slab after another), «tanks and stream». A slab is a work of the queue before the works not begun (0.2 CP·day a
  tonne once its concrete is in), then it sets 6 days (3 before 0.9.48); the batch begins only on set slabs. A vessel in a square pauses the work,
  the batch stands up only with its squares free; the plan keeps the slabs and the modules on them. Cancelling a slab loses its
  concrete and sends its batch back to the warehouse; cancelling a batch leaves its slabs to be cast for a later one.
- The base plan window (since 0.8.92): «Base plan» in the Warehouse tab shows the base's circle from above, a 10 m cell a dot —
  the ground by its slab's concrete (flat green to brown at a slope of 5°), the modules, empty slabs, the squares of the queue, the
  vessels, the depot and the pad; nearer / farther (21 to 161 cells), to the depot, the four ways, a click on a cell takes the view
  there, the cell under the pointer is told below. «On the plan» under a module (or «The batch on the plan») opens it with the
  batch's squares as «Unpack» would set them: pick a square in the list, click a cell — the square takes the nearest one it may
  stand on; the concrete is counted again; «Queue» queues the batch on these squares. Modules that join at once (a camp, «Connect»)
  stand on the free cells round the depot by themselves.
- Vessels in squares (since 0.8.93): a vessel on the ground holds the cells of its size — loaded, by its parts; unloaded, by the
  box of its parts recorded while it was loaded (a disc of 5 m round its place till then). A vessel with no kerbal aboard, or
  debris, pausing a work gets «Carry off» under that work: the brigades carry it — its tonnes in CP·days, heavier than they lift
  only with a crane — to the nearest place within 300 m where every cell it holds is free and outside the works, its height above
  the ground kept (no physics on the way). A vessel with a crew, or the active one, is moved by the player.
- A base seen on the ground (slabs since 0.8.93, buildings since 0.9.26): in flight within 3 km of a base each slab of its plan shows as a
  concrete block of 4 × 8 m, darker while it is cast, level at its highest point, and on it stands the building of the module that joined
  there, its door to the depot, its windows lit when the star is lower than 3° over the horizon (dark again over 5°). Only a look: no
  collider, no physics, nothing in the save; nothing under the sea. The block stands on the ground as the game draws it (felt by rays) — it
  is up to 2 m off the game's own formula, by which the concrete is counted. Which recipe is shown by which model —
  `GameData/Homestead/Buildings.cfg`: a new building is its files under `Models/Buildings` and a line there, no code; a module with no model
  yet stays a bare slab. Since 0.9.28 every kind of module that stands on a slab has its model (27 models); a big one is wider than its slab and
  keeps within its own cell of the plan. The models and pictures are ours (Blender and Python scripts). Off in the difficulty settings: «Base buildings on the ground».
- What stands on no slab is seen too (since 0.9.29; 37 models, every recipe has one): the modules of a camp, drills, solar stations, the
  plants that take gases from the air, passenger terminals — at bases on Kerbin as well. Such a building stands level on the common frame, or
  on a deck of its own, over the highest point of the ground under it, its legs reach the ground each where it stands. The other cells
  a station or a reactor holds show its panels and radiators (500 of them at most, the small fields whole first); parts named `..._turn`
  follow the star round the vertical, fixed panels look to the equator. Two pipes and a cable join these buildings (`Core/CampNet.cs`): each goes the shortest
  way along the borders of cells to what is laid already, or to a corner of the depot's square or of a cell with a slab, where the line
  goes into the ground. Frames, legs and pipes of a base are one mesh (`Construction/SiteFrames.cs`), put together anew when its
  buildings or the drawn ground under them change. Where the ground is drawn under the sea nothing is shown. The sockets of the legs, the ports of the pipes and the
  fields are in `Buildings.cfg`; small and large drills have the same recipes and are told apart by the mass in the module's record.
- Round the buildings (since 0.9.30; `Construction/SiteAround.cs`, the rules — `Core/AroundRules.cs`): the depot of a base with the player's flag, in
  the cell north of the middle — the middle is the yard where ships land; a vessel that stands in its cell, a landing pad or the sea sends
  it to another cell of the depot's square, it does not come back by itself. The landing pads — «Landing places» below. Floodlight towers: four in the depot's square, then at corners between buildings, 12 a
  base at most; in the dark all their lamps glow and the four nearest to the vessel give real light. A tower is not shown under a vessel that
  stands on its place. The models — DEPOT, PAD, CONCRETE_PAD, MARK, TOWER of `Buildings.cfg`.
- Power lines and the fields of solar stations away from a base (since 0.9.31). A line (`Construction/SiteLines.cs`, the rules — `Core/MastRules.cs`): one row of
  masts with two wires a pair of places, however many lines lie between them, the shortest way over the ground, a mast every 50 m at most; only within 1.5 km along it
  of the point nearest to the vessel, so a line of three thousand kilometres costs no more than a short one. At a base it ends with a station on legs past the last building on
  its way. Nothing is shown within 3 km of the Space Center's own node, and no mast stands in the sea. A field has no plan: the cells its stations are shown in are made up
  (`Core/FieldRules.cs`) — rows with ways between them round an empty middle, the stations look to the equator; during a flight none of them moves, after a load the rows close
  up. A cell of a field with a vessel standing in it is not shown. The models of a line — LINE of `Buildings.cfg`; a field has none of its own.
- Parts on ships (since 0.9.32): 34 of them have looks of their own, twelve models in `Models/Craft` — a module on its way is a folded building in a transport frame with
  the sign of what is inside (one model, a picture a part), the yard and the department are round ones; the crane, the cab, the two brigades, the kits of the depot, the
  pad, the line and the cable, the round containers and the concrete bunker. Size, nodes, collider, mass and price are what they were. They are drawn outside the mod; the sizes
  the scaled ones are counted from — `CRAFT` of `tools/gen_construction.py`, `gen_containers.py`.
- The gantry crane (since 0.8.94): a part whose lift is set in the VAB, 25 to 1000 kN; its mass is 1 t + 0.03 t a kN and its
  price follows. At a base on the ground (not on an orbit, not on Kerbin — no weight limit there) «Deploy the crane» queues a
  work of the brigades, the crane's tonnes in CP·days, before the works not begun; «Fold the crane» — the same work, last. A
  deployed crane lifts while its vessel is at the base with a mechanic aboard (on any seat; on a brigade's seat only if the
  brigade keeps its points without him); its vessel away, it stands and lifts nothing; gone with its part (recovered,
  destroyed). The Depots tab lists a base's cranes under its brigades. What it lifts: any place of the warehouse within its lift,
  at once (unloading and loading; cranes do not add up — the strongest one counts); a work heavier than the brigades lift
  (unpacking, packing, carrying off) takes the weakest free crane that lifts its load alone when its turn comes and keeps it to
  its end — one heavy work a crane, the other heavy ones wait; its crane away or without an operator, the work pauses.
- The cable distributor (since 0.8.95): a third power of a brigade, chosen in its part's window next to the node's and the
  vessel's own — «a distributor». A «Cable Distributor» part on any vessel on the ground of the same body gives the EC of its own
  vessel, up to 100 kW a part, to the brigades within 2 km of it that chose it: a brigade takes the nearest one with room when it
  connects (refused if there is none) and again each second; none — it waits («waits for a distributor's EC» and why) and stays
  connected. The EC goes only through a counter of the scenario, loaded vessels too: each Kerbalism step the distributor asks its
  vessel for the demand of the brigades it feeds, and the step counts at the start of the next one only if EC is left (as a
  brigade's own power under warp); a brigade's step draws its power out of the counter and earns by the share it got; what the
  counter holds above what the brigades draw before its next step is lost (no battery for later). It never powers the node.

### Residents of a node (since 0.7.2)
- A node keeps the names of the kerbals settled into it: name, trait, stars and crew points show under the depot in the Depots tab. The kerbal leaves the game's roster as before, but the node keeps the whole roster entry (logs, experience), Kerbalism's health data and the service term of the finance module — for a later unsettling.
- Reputation: the economy model's reward (`settle_rep_per_name` of `Finance/Model.cfg`, now 1) for each crew kerbal settled into a node off the home world, once per name (it is kept with the name), exactly and never above the cap; nothing on the home world (orbit included) or for tourists. The old reward per crew point is gone.

### Settlements and the steps of their needs (since 0.9.14)
- Bases of one body no farther than 20 km from each other are one settlement (a chain counts: A—B and B—C near make one of three); its residents
  are counted together. An orbital node is a settlement of its own. Not on Kerbin's surface: there a resident needs only a bed.
- The first 5 residents need a bed and life support. Residents 6 to 20 need normal housing, 0.06 kg of ColonySupplies a day, a medic's point for
  15 and a club for 20. From the 21st on: comfortable housing, 0.18 kg, a medic's point for 8, a club for 10 and a garden dome (it takes a
  biologist) for 20. Every next resident adds the needs of his own step; a better place serves a lower step.
- When something is short, new residents do not settle («Connect» says what and how much); nothing is switched off, and modules without a crew
  connect. Goods, medics' points and the places of clubs and domes are held in the streams of the settlement's depots, the kerbal's own first.
  A resident leaving frees his share and is never held by these needs.
- The club and the dome are two recipes of the part Recreation Module (`Homestead_Recreation375`, node `colonization`, the dome's recipe —
  `advColonization`). The window «Residents» shows the settlement's needs — what there is, what is needed now and with one more resident —, the
  colony planner in the VAB the same for the crew assigned. Guests are not counted.
- Housing that joined before its modules were recorded (0.8.136) counts as normal. Setting «Steps of needs of a settlement» (Homestead:
  colonies, on). Numbers: `Economy/Living.cfg` (`tools/gen_economy.py`); saved in a depot: node `NEEDS`.

### Own name in game
- Part titles, descriptions, right-click menus, windows, messages and difficulty settings use Homestead or just the thing's name (depot, hopper, route, terminal); every part has a Russian title. The toolbar button has its own icon. Part makers are "Homestead ... Division".
- Since 0.8.21 every colony text is in Russian too: buttons of the part menus (depot, hopper, route, recipe), screen messages, the module lines of the part tooltip, the filters of the colony windows, the seats of the crew transfer window; the colony professions (Colonist, Miner, Technician and the others) have their own titles and descriptions in both languages. 54 keys left from removed parts and functions are gone, and the texts no longer use the dash and arrow signs the game font does not have. Since 0.8.97 the old colony windows too: the tabs (Depots, Harvestable Resources, Routes, Planner), the column headers, the route list, the transfer window and the route-cancel dialog; the labels and buttons of the filter row take the width of their text, so the longer Russian words are no longer wrapped or cut.
- Since 0.4.0 the internal names follow: parts `Homestead_*` (in saves and craft files `Homestead.*`), part modules, scenarios and the difficulty settings class `Homestead_*`, config node `HOMESTEAD_CONFIGURATION`, localization keys `#LOC_Homestead_*`, log prefix `[Homestead]`. A save or craft from 0.3.0 or older loses its Homestead vessels, depots and settings unless carried over first, with the game closed: `python tools/rename_save.py --backup <folder for originals> <save folder>`. (The `WOLFUI` assembly of the crew transfer window kept its name until both went in 0.8.67.)

### Help (since 0.9.47; `Help/`)
- The window «Help»: a guide «Where to start» of eight steps and twenty pages about the mod, in plain words, Russian and English. The «?» in the title of every window opens the page about it (of its open tab: the table is
  `Help/Core/HelpPlaces.cs`), the button «Help» of a part's menu — the page about the part (`Patches/Help.cfg`), «Where to start» of the start window and of Finances, «Settings» — the guide.
- The mod marks the steps of the guide done by itself, at every scene load and while the guide is open (`HelpScenario.cs`); a step once done stays done in the save. No rewards, no messages. A career begun before gets
  everything it has done at once.
- The pages are text files, `GameData/Homestead/Help/{ru,en-us}/*.txt`, in a light markup (`Help/Core/HelpText.cs`): `# title`, `## subheading`, `- item`, `[[page|link]]`, `![[picture]]` (`Help/pics/picture.png`; no
  file — no line), `{number}` — taken from the mod's own configs (`HelpNumbers.cs`), `@step` / `@page` of the guide. `_contents.txt` is the list. Another mod or a pack adds its own section with a folder
  `GameData/<any>/HomesteadHelp/{ru,en-us}/` of the same make.
- `tools/check_help.py` checks the names of windows, tabs, buttons and parts in the pages against the localization, in both languages; the unit tests — that every window and tab has its page, every number its source.

### Finances (since 0.5.0, in progress)
- Replaces the mod Bureaucracy (the modpack's finance rules): a payday every 30 days of the home planet with income from reputation, building upkeep, wages and the sums of three departments (ships, science, construction) that grow their staff over time; reputation decays 2 % a month; the account may go below zero.
- SCANsat survey milestones (since 0.8.49; `Milestones/`): two per body with a surface — «map» (high-resolution altimetry and biomes) and «resources» (high-resolution resources) — taken by themselves at the model's coverage of each scan (`scan_milestone_coverage` of `Finance/Model.cfg`), reputation = points per recoveryValue × the body's recoveryValue, once, with the stock curve; whatever the finance switch. The SCANsat contract pack is removed (`Milestones/NoScanSatContracts.cfg`). Tab «Milestones» of the Homestead window (space center, flight, tracking station): every body known, coverage, state, points.
- Milestones of relay networks (since 0.9.46; `Milestones/`, todo/comm-milestones-tz.md): three levels per body with a surface — a link to Kerbin from any place of the surface at least half of the time, 95 % of it, and 95 % of it without any one satellite — taken by themselves, reputation = points per recoveryValue × the body's recoveryValue for each, once, with the stock curve. Counted a year ahead on the orbits as they are (`Core/CommCover.cs`: 250 places and both poles × 1000 moments, the game's own occlusion and ranges), a hop of the way counts with a signal of at least 0.9 — below it Kerbalism passes hardly any data; the body needs a working relay of its own. The game's network is read after a scene loads and once a day (`CommSnapshot.cs`), the bodies are counted 1 ms a frame, not above ×1000, and again only when the network has changed or after 30 days (`CommWatch.cs`, `Core/CommPrint.cs`). Kerbin counts only without its ground stations. Tab «Comms» of the Homestead window: a map of the body coloured by the share of the time, the worst place, the levels, why the next one is not held and what to do (`Core/CommStudy.cs`), every satellite with its state. Needs CommNet, not SCANsat and not the finance switch; difficulty setting «Link milestones». Numbers: `comm_*` of `Finance/Model.cfg`. Tests count against the economy's own program (`tools/gen_comm_fixture.py`).
- Building upgrades go into the construction department's queue (the upgrade button of a building's menu), science from flights into the science department's queue, contract money becomes reputation. A failed contract's penalty (since 0.8.47) is what the failure would cost in money in stock — the failure money less the advance it already holds; before, the advance was counted into it twice.
- Model numbers come from `GameData/Homestead/Finance/Model.cfg`, generated by `tools/gen_finance.py`; switch: difficulty settings, Homestead, Finances. Third-party parts: `GameData/Homestead/Finance/NOTICE.txt`.
- Launch fee per takeoff from Kerbin (rollout deposit, paid on payday; since 0.5.1, moved from BureaucracyFix); Astronaut Complex labels: wage and time to retirement.
  Since 0.8.109 a vessel recovered (sold or put into the list) before a confirmed takeoff counted its rollout deposit gets
  the deposit back whole: before its payday out of the month's launch fees, after it onto the account; a message on screen,
  the journal line «launch fee given back».
- Finance window (since 0.6.0, own toolbar button): summary (how long the money lasts, the line for rockets, reputation, the colonies' threshold and debt), departments (sums with forecast and severance, science and construction queues), month report, journal of every income and expense, history charts, settings. New interface: uGUI built by code (`src/Logistics/Homestead/UI`), the game's UI scale, colours, font sizes and gaps in one style file.
- **The construction department builds on Kerbin's surface without a ship** (since 0.9.8; `HomeSites/Sites.cs`, window `HomeSites/SitesWindow.cs`, opened in the Space Center by
  the finance window, tab «Departments», and by the warehouse tab of a depot on Kerbin). It founds a depot at a point — the Space Center, a flat site found in a biome, or
  coordinates — and puts up any module that may stand on Kerbin's surface at a depot there. The price is the VAB's, with the experience of the part, taken when the job is
  queued and given back whole by a cancel; the work is the mass, from the same pool as the building upgrades and in the same queue (`Finance/Core/BuildingQueue.cs`,
  `SiteJob`). With «Base construction» on, a module that stands on a slab gets one: the concrete at the VAB's price, its work, 6 days to set while the department does the
  next job. The depot gets the veins of its biome at once and no reward. A module the depot's sums do not close for is built and waits; modules that feed each other stand
  together. What stands counts for the experience of its part as a flown one does. A base on Kerbin needs no SCANsat coverage, founded by a ship too.
- **Residents leave a node, and settle into one on Kerbin without a ship** (since 0.9.7; `Colonies/Unsettling.cs`, window `Colonies/ResidentsWindow.cs`, button «Residents» of a node
  in the colonies window). Leaves only who has no crew points a module uses: away from Kerbin's surface he becomes a guest on the same bed and life support, from a node of
  Kerbin's surface he is in the Astronaut Complex at once (with room there). The reputation of his settling goes back, the service term stood while he lived off Kerbin,
  his health is a guest's. On Kerbin's surface a kerbal of the Space Center settles by a button; there a resident takes life support only if the node has it free, else his
  Aevumin is the Space Center's. Anyone settles with 35 % of the service term left, or more than 10 years once Aevumin works (`settle_min_*` of `Finance/Model.cfg`).
  A recipe may have a note of its own in its details: the key `#LOC_Homestead_RECIPE_NOTE_<RecipeKey>`.
- **Wages of those who live in the nodes** (since 0.9.6; `Finance/FinanceScenario.Wages.cs`): 500 f a month a crew point (no stars — 1 point, L stars — 2L), tourists none. The
  colony line `depot_wages`: runs up with time from the day of settling (booked on payday and at the module's switch), paid after everything, into the colonies' debt too;
  a save from before it pays from its first look. Connecting a ship with a crew asks the threshold of the colonies' obligations first (В3, В4: the account not below zero).
  The summary and the planner in the VAB show the colonies' money (В5, `Finance/Core/ColonyForecast.cs`): the lasting lines, what may be taken on top, the inflow of
  reputation they need, and the month the account goes below zero if the inflow stops or stays.
- Colonies' money lines: an interface for WOLF code (charge a line, ask the threshold before a new obligation, lines that run
  with time); since 0.8.57 the routes' launch fees charge them (see «The money of a route» below).
- Ships on Kerbin (since 0.6.2, replacing Kerbal Construction Time; work in progress): the launch button and the launch-site buttons of the VAB and SPH put the ship into the ship department's queue (the game's part, size and mass checks; the price is taken at once, with the payday forecast); the ship department builds it by its work: the dry mass plus ship_work_per_part of Finance/Model.cfg (now 1 t) for each part; items in containers by mass only; an edit counts its new hull parts, an item moved onto the hull among them, rolls it out and reconditions the pad in its points; the ships window (a click on the launch pad or runway in the Space Center, or the finance window) lists the queue and the ready ships: roll out, launch with the crew chosen at the launch, scrap, cancel. A revert to the editor puts the ship back on its site. Recovery by copies (since 0.6.3): every part and stored item keeps what was paid for it at queueing and whether it has flown (a confirmed liftoff marks it); a recovery or a scrap brings back what was paid for copies that have not flown and 25 % of today's price × the distance factor for flown ones, resources of copies that have not flown not above what they cost; the recovery window lists these numbers. A flown ship back into the list (since 0.6.4): the flight's recover button asks «recover» or «to the VAB / SPH list» (no money for the ship); before it flies again it needs maintenance — its price and work by the wear of its parts' failure nodes, done in the ship department's queue, after which every node is as new (a broken one mended). Builders to space (since 0.6.5): the ship or construction department gives 15 points of its real output for a brigade of seven zero-level kerbals in the Astronaut Complex (2 mechanics, 2 technicians, an engineer, a quartermaster, a pilot); its sum falls by the same share, the severance (240 000 f) is the price; the button is grey while the output, the Complex's room or the money are short. Kerbal Construction Time is no longer needed (since 0.6.6 the modpack goes without it).
- Hiring several kerbals at once (since 0.8.25): each is paid for and none costs more than the cap «Hire costs at most»; without the own price of a profession each is priced by the game in turn, as if hired one by one.
- Editing a ship of the store (since 0.8.24): «Edit» opens a ready ship in the VAB or the hangar. Parts that stay keep their history (paid, flown, wear), new ones are bought at the build price, removed ones go for scrap at 25 %; «Build the edit» shows the outcome part by part and takes the difference (the scrap above it comes back when the edit is done). The work of the edit is a line of the ship department's queue. An edited ship counts as flown for money; it needs maintenance only if it needed it before. Since 0.8.26 the Kerbalism setups the editor puts into empty slots on its own (a pod built before a setup was researched) count as a change of variant and are paid for; «Replace with new» alone is an edit too.
- Departments without the lower bound of growth (since 0.8.32, the economy model's round «ramp»): a new game starts with 1 000 f a month in each department (`dept_start_sum` of `Finance/Model.cfg`) and its output at once at the maximum of that sum; the first month is part of the start, nothing is charged; a career that has launched gets nothing. Growth covers 10.9 % of the remaining way a month (half in 6 months) with no floor; a department counts as grown at 90 % of its maximum (`ramp_done_of_max`). The cut line «the old output comes back in N months» counts to the old output, not beyond 90 %, and says «at once» when there is nothing to wait for; the idle threshold under a department depends on its output now (9.7 months at the maximum, 4.5 right after a raise from zero).
- Fixes of 0.8.33–0.8.34 (player's reports, career kerbalizm2): a stored or serviced ship's Kerbalism experiments get a full sample again (goo, materials bay); every launch of the editor goes through the queue from the first frame (a Harmony prefix on EditorLogic.launchVessel, not the button taken over after 2 s); a new ship and the maintenance put in a new battery of BatteryAging (an edit keeps the old copies' ones); a flown ship goes into the store standing above the editor's floor (one stored before 0.8.34 is lifted when its edit opens; since 0.8.51 the ship is measured by its colliders, as the game puts a ship on the launch site, launch clamps left out — the renderers counted the engines' Waterfall plumes, and a ship with Bluedog's F-1 stood ~110 m up, above the VAB's roof; the stored craft's size for the launch site's size test is the same box; every edit opens with the ship's lowest point 2 m over the floor, the camera on it and the editor's undo starting there; since 0.8.52 «no changes» of an edit is recognised with KSP-Recall's AttachedOnEditor too — its copies of the parts' world positions, a little different at each save, are left out of the comparison); the game's exploration contracts pay their reputation once (the contract, not its parameters too); Astronaut Complex level 1 holds 4 kerbals; the time warp comes down before an event N times faster than the game's alarm clock (setting «Homestead: autopauses», 3 by default, 1 the old pace).
- Fix of 0.8.39: a launch from the ship list first recovers whatever stands on its launch site, in the Space Center or the editor, as the VAB's own launch does — its crew goes back to the roster and its money comes back by copies; before, the flight scene cleared the site itself and that crew went missing, then dead.
- The crew of a launch from the ship list (since 0.8.36): each seat (numbered across the ship) has a button with who sits there that
  opens a drop-down list — «empty», then the available kerbals and tourists by profession and name with their level; picking one who
  sits in another seat swaps the two. The drop-down (`UI/HsDropdown`) is a common part of the windows.
  Since 0.8.48 the ship keeps the seating of the VAB's crew tab (per seat, empty seats too; an edit's crew tab replaces it unless
  it is just the editor's default crew): the window opens with it; a kept kerbal who is not free now (flying, dead or retired,
  missing, fired, not in the roster) leaves his seat empty with a line why. Ships queued before keep the old first filling.
- Kerbalism in part tooltips (since 0.8.37): a part with modes (Kerbalism's Configure: fuel cell, ISRU, greenhouse) lists under its
  modes what each takes and gives a second (or an hour, below 0.01/s) — the numbers of its «Configure» window; appended after
  Kerbalism rebuilds these parts' infos on the first save load (`PartInfo/ConfigureRates`). Kerbalism's file manager is 620 wide
  (was 465: Russian names wrapped); every slot count Kerbalism writes is in the plural of the language («0 слотов», «2 слота»; ru and
  en only, another language keeps Kerbalism's text;
  `KerbalismUi/FileManagerFix`, Harmony postfixes, Kerbalism not changed).
- Queues of the «Departments» tab (since 0.8.40): the construction queue has «Cancel» (the line leaves, the work done on it is
  lost, no money moves; with work done, first a question with the number; a built upgrade waiting for its level is not cancelled);
  the ship queue is a table like it (the job, left / total t, «Up», «Cancel» by the rules of the ships window). A striped row
  ending in buttons no longer sticks out past the buttons of its neighbours (`HsRow.FlushRight`). The rates of Kerbalism modes in
  part tooltips are a block per mode: the title, «in:» and «out:» on lines of their own, a resource a line, indented.
  Parts of our other mods come into the Homestead tab of the editor as a subcategory each (UniAdapter: «Homestead Adapters»).
- Ignitions per flight (since 0.8.40, the economy model's round «ign»): the build's engine patch makes rated_ignitions of
  Kerbalism engine failures the passport of one flight and adds `life_ignitions`, the bench life. The maintenance wear of an engine
  counts its ignitions over that life (with «quality», Kerbalism's effective count of it); without the field, over the passport as
  before. An engine's «Reliability» info says what the passport means now (per flight, the bench life, throttle to 0 is an
  ignition, engines that ignite once a flight and landers), appended once a session like the rates of the modes
  (`PartInfo/IgnitionHint`). Since 0.8.86 an engine whose variants (B9PartSwitch) have different passports — Able 1 and Ablestar
  50, the Agena, the J-2 — lists each variant's passport, and the groups that depend on it come once per passport under the
  titles of its variants (the info is built once, from the default variant).
  Cancelling the last work of a queue (a building upgrade, a ship job) gives the department-idle event as the work ending does.
- Burn time per flight (since 0.8.50, the economy model's round «engmono»): the engine patch makes rated_operation_duration the
  burn time of one flight and adds `life_operation_duration`, the bench life; the maintenance wear counts the burn time over that
  life (with «quality», Kerbalism's effective duration; no field — over the passport as before; 0 — no wear by time). The
  engine's «Reliability» info gets a «Burn time» group with the numbers of the first save loaded (KEF's burn failure chance):
  no risk up to 0.4 R ÷ chance, about N % failed by R, certain at 1.4 R ÷ chance, the «left» of the part window, idle and
  pauses count, «quality», clusters, the bench life (`PartInfo/Core/DurationHintText`); none when engine failures are off. Since
  0.8.89 an engine with «quality» gets two «left» lines, without and with it: with «quality» KEF's counter starts at R × its scale
  and the risk below Rq − 0.4 Rq ÷ chance (the Skipper at 0.75: from 1 104, risk below 515; without it from 276, below 129). A
  fuel cell mode taking oxygen gets its use at full power, the pod's oxygen time and, for monopropellant + O2, the water valve
  (`PartInfo/Core/FuelCellHintText`; only modes taking oxygen and a fuel and giving electric charge). KSP.log names engines with a
  burn time passport and no bench life, and the maintenance warns once a part when it counts over the per-flight passport.
- Engine variants (since 0.8.100, `PartInfo/EngineVariants`): an engine whose B9PartSwitch variants change it (thrust, Isp,
  propellants — Bluedog mostly, 73 parts) gets a block «Engine variants» right after its «Engine» panel in the VAB/SPH and R&D
  tooltips: each variant with its Isp at 1 atm and in vacuum and its vacuum thrust (its propellants when they differ), the
  default (the one a new part gets — B9PartSwitch's own choice among the open variants, so it moves as they open) first, the
  others muted; variants still locked by their upgrade — one line with their
  count (sandbox — all). The numbers are read from the part's config (the engine with the variant's DATA over it). The panel
  «Engine» is the engine as the config has it (B9PartSwitch switches placed parts only); when that is not the default's — the
  Bluedog RS-68 is placed as SSR-68A, 889.7 kN, its panel shows 842.5 kN, the variant SSR-68 — the block's head says whose numbers the
  panel shows. Rewritten when a node is researched, an upgrade bought, a scene loaded, the R&D opened. B9PartSwitch is found by
  name; without it — one line in KSP.log. For checks: `EngineVariants.McpInfo(partName)`.
- Multiline texts (since 0.8.41): the «?» hints, the start window's «what changed», the recover dialog, the info of colony
  recipes and hoppers are laid out — an item on its own line, a group's header in bold, a blank line between groups, an item
  indented under its group with a wrapped line kept under the start of its text. In the localisation an item's line starts with
  two spaces (four — the second level); `UI/Core/TextLayout` makes them TextMeshPro indents. The hoppers' info is in the game's language («Needs», «Provides», a day).
- Reactor licenses (since 0.8.42, field trials Т6): the power recipe of a KSPIE reactor (ten of them) is closed until that
  reactor passes its trial in flight — a vessel with the reactor on a fuel mode of the license, away from Kerbin's surface and
  air, at the station's power (95 %; at a minimum throttle the generators' output counts too) runs the license's Kerbalism
  experiment, and the share of its data that came home is the trial's progress; the science comes in steps of 1 % to the
  science department, at 100 % the recipe opens. One testing vessel a license (by the reactor part); it goes on loaded and
  unloaded (the fork's background of fusion and MHD reactors, Т6-0). The trials window has a tab «Licenses»: the share home,
  the reactor and fuels, the condition, the data with its forecast, the testing vessel and why the time stands on each vessel
  seen (with the experiment's own trouble: no link, a full drive), «Release from the trial». A save that deployed such a recipe
  before gets the license by the journal. Configs: `Trials/Trials.cfg` (LICENSE), `Trials/Experiments.cfg` (generated).
- Field trials' processes from the model (since 0.8.43): the generator takes the processes that pass a group from the model's
  column `processes` («kind:name[@Resource]»), not from its own list. A process with «@Resource» counts that resource: the KSPIE
  alternative of Sabatier (Sabatier Process — Methane gas) passes its group
  with the same kg. The trials window names the resources counted and says it of such a process.
- Reactions of the trials (since 0.8.44, field trials Т3): the chemical plant offers three Kerbalism processes the model adds —
  solid fuel production, fertilizer from gypsum, alloy smelting — at 1 % of the colony module's recipe; Kerbalism's supply
  containers (B9 switch) can hold Chemicals, Metals, Polymers, RareMetals, Gypsum, Fertilizer and Alloys. Their trial groups
  are introduced only while those processes are in Kerbalism's profile. Since 0.8.45 the metallic hydrogen forge (mhAnvil1) has a
  second module making DiatomicMetastableHelium from LqdHelium at the colony module's power and MW·h a tonne. Generated:
  `Trials/Reactions.cfg`.
- Part subcategories of the editor in the player's language (since 0.8.38): the shown name of every subcategory of Filter Extensions
  and the mods (221: FE's own, our tabs, Bluedog, KSPIE, Homestead; and FE's «All parts in <tab>») comes from `Localization/*-fe-names.cfg` (`tools/gen_fe_names.py`
  writes it from the installed GameData; run it after such a mod changes); a Harmony prefix on the game's
  `PartCategorizer.AddCustomSubcategoryFilter` changes only the shown name, FE keeps matching its own names.
- The income of the economy model's round «money» (since 0.8.35): the base of a payday (income at reputation 0) is `base_income` of `Finance/Model.cfg` (25 000) after the first `base_income_start_paydays` (12) paydays of a game, which get `base_income_start` (50 000); the number of a payday comes from its time. «Money lasts» of the summary sees the end of that grace and chooses the main line; the column «Queue» of the departments counts with the department growing; a new sum shows the queue and how long the money lasts with it; the colonies' threshold counts without the grace.
- Career events (since 0.8.31): `Homestead.Diagnostics.CareerEvents` passes on what moves money — the payday, department sums, the ships of the list, the science and building queues, hires and retirements — to an outside debug log of a career (the personal tool CareerLog, not part of the modpack). Without a listener nothing is built or written; a failure there never reaches the game. Since 0.8.39 also: every part carries the id of the ship of the list it was rolled out as and whether it has taken off since (`Homestead_PartRecord.shipId`, `liftoff`; money and rules do not read them) — the log's launch, takeoff, recovery, storing and maintenance lines name the ship and why it needs its maintenance; the departments count the work their queues took and the work lost with nothing to do (saved, for the daily line); the crew's items at a launch and the autopause messages are passed on too.
- Money of ships, refinements (since 0.7.1): a flown ship's rollout tops its tanks up to the level of its first queueing at
  today's prices; resources of flown copies are never refunded above what was paid for them (a «to the list» carries that
  ceiling); items in the crew's pockets are bought once — they stay with the kerbal, a recovery pays nothing for them, an
  item taken out of the pockets in the VAB/SPH is sold as a part recovered at the Space Center. Also: no strategies at the
  Administration; Kerbalism's own reputation penalties off while the finance module is on (a loss costs −25 %, tourists too);
  maintenance counts the wear of KSPIE fusion ignitors and telescopes.
- Experience of parts (since 0.7.0): the first copy of a part costs about twice its price in the VAB — its work share (from the
  economy model's part tables, `Finance/LaborShare.cfg`) is paid ×2 — and the markup falls as pieces of it fly: work ×
  (1 + e^(−n/8)). The counter grows once per copy at a confirmed liftoff (parts, items in containers, items in the crew's pockets);
  a copy in another size or variant counts its share of a piece; a colony module counts per recipe. The part's menu in the VAB shows
  the pieces and the markup — a container also a line per kind of its items, nested ones too (since 0.9.19): how many lie there,
  their counter, multiplier and markup; the price at queueing keeps it (an item's markup lives with the item); a revert takes the
  counter back.
- Repair in flight (since 0.6.5, Kerbalism's failure nodes): only a broken, not critical node whose resource is not used up; the crew the node asks (an engineer for «true»), repair kits by the stock rule from the EVA kerbal's pack and the ship's inventories; the wear stays and the next failure is drawn again from what is left. Maintenance (a node not broken, a critical one, a worn-out one) is on Kerbin or at a yard; since 0.8.144 the simpler nodes also in flight (below). Kerbalism's «require repair kits» off is named at a load by the start window's check (since 0.7.3).
- **Maintenance of a ship in flight** (since 0.8.144, todo/eng-tz.md Э9е, Э9ж, Э9з, Э9и; `Service/`; switch: difficulty settings, page «Homestead: autopauses», Maintenance of ships): the button «Service the ship» of a part with a node of the place «kit», for a kerbal outside within 3.5 m (it hangs on `Homestead_PartRecord`, which every part has already: old ships get it without a change of the save). Its window lists the ship's nodes serviced in flight — docked and grabbed vessels are one ship —, the same parts worn alike in one line, and what the marked ones take: repair kits as tools (1, 2, 3 by the step of the work; from the kerbal's pack and the ship's inventories) and seven materials by what the part is built of (the yard's table), at the larger of 10 % and the node's wear; no money. Checked whole, then taken, then the nodes are as new (`LiveNode.Reset`; a breakdown not critical goes with it, a critical one is for a yard or Kerbin). Who: the step's engineer outside, a mechanic and a technician on board.
  - The table of nodes — `Service/Nodes.cfg`, written by `tools/gen_service.py` from the model (`kits_r2_parts_out.csv` with `tools/parts_registry/maintenance.csv` over it): node, step, place (kit, shop, yard), a sample part where the node is an accessory of a heavy part. The mass a node is a share of is the table's (the part's config mass, × TweakScale), not the game's, which changes with the seats' kerbals and Kerbalism's setups.
  - The materials' tanks — `Service/Materials.cfg`: Kerbalism's supply containers get a tank of each material and the mixed one (`HsServiceMix`, the proportion of a usual session; Alloys is `HsAlloys` of the field trials). `Service/RepairKit.cfg`: 50 repair kits in a slot (a stack stored before keeps its 4).
  - In the editor «Maintenance materials» (a supply container, a pod, a probe core): what one maintenance takes against what the ship carries, and «Fill» of those containers for N of them (`Core/FillPlan.cs`; a hopper's cargo is not touched).
  - **Batteries** (since 0.9.34, todo/battery-tz.md Т-Б4б; only with our mod BatteryAging 0.2.0 or newer): the battery of a part is a node of its own, simple work, one kit, in all
    places of the maintenance. Its mass: a part that is a battery — its own, with its size and the cells chosen; a battery inside a part — the block `BATTERIES` of
    `Service/Nodes.cfg`, × the part's size (142 parts, hidden ones too: `gen_service.py` counts them from the game's final config by the model's formula). Up to 155 kg a kerbal outside changes
    it, a heavier one — a workshop or a yard: the place is of the copy (`LiveNode.Place`), not of the table. Materials: the larger of 10 % and the wear (`ModuleBatteryAging.Worn`: aging and
    failed cells) × that mass, of what the Z-4K is built of. Marked by itself from 10 % on. The other nodes of the part cost as before; a yard renews the battery with the
    part and counts it only where it is the part's one node. BatteryAging's own free «Replace battery» is hidden on these parts (`ServiceElsewhere`). On Kerbin nothing changes.
- **Maintenance of a ship at a node and in a workshop on board** (since 0.9.5, todo/eng-tz.md Э9г, Э9д; the same switch and the same window, `Service/ServiceModes.cs`):
  - **The node's yard**: the button «Maintenance by the node's yard» of a pod of a loaded ship standing at the node. Whole parts, critical failures
    too: money — the share worn (at least 10 %) × the work in the part's price × the experience; the materials gather from the node's free
    streams; the crews' CP in the node's queue (`Construction/JobsService.cs`). The ship within the yard's limit.
  - **The node's workshops** (the module that gives Maintenance): nodes a yard is not needed for, no money. The node's free Maintenance is booked for the
    work and sets its rate (1 t a day for the 20 of one module). Materials from the streams, what they do not give in time — from the ship's tanks;
    the repair kits from its inventories. A cancel gives back the unused part of the tanks' materials and puts the kits on the node's warehouse.
  - **The workshop on board**: the same module not connected to a node, on any ship (`Homestead_ModuleWorkshop`): the nodes that need a workshop, 1 t a
    day, 10 kW, the crew aboard, while the ship is loaded, in time warp too.
  - A node is in one work at a time; a ship that leaves the node or docks loses its work there. Connecting a module that takes a ship of several
    parts into the colony asks first.
  - MCP: `ServiceWindow.McpOpen(part) / McpMark / McpDo / McpState`, `MaterialsWindow.McpOpen / McpFill / McpState`. The career log gets `flight_service`.
- Science instrument failures (since 0.8.114, with the build's patch folder `zzz_ScienceFailures`, which puts Kerbalism failure nodes on the
  science instruments and on probe cores' slot sensors; without it nothing happens): a broken instrument switches off the modules its node
  lists along with it, its experiments break, a SCANsat scanner stops and does not start again until repaired (identical scanners of the
  vessel keep scanning — SCANsat keeps them as one record); the same for a vessel not in focus; the redundancy bonus of a vessel not in
  focus counts the instruments' labels (Kerbalism reads them from the save, where they are not written); the tooltip names the kind
  («Thermometers») or the part. Kerbalism and SCANsat are found by name.
- Month report: severance and raises of «Set» during the month are shown with the next payday's report.
- Start window (since 0.7.3): opens by itself at the first Space Center of a new career (a career that has launched before does not get it), again from the finance window, tab «Settings». It checks the settings the modpack is made for — finance module on, kerbal inventories persist, Kerbalism «require repair kits» on, USI converter swap cost 0, bases only in a SCANsat-scanned biome (95 %), the starting funds of the model until anything is bought or launched — each with «Fix» (sets it and saves the game); recommends, if you like, harder communications (signal for control, antenna range 0.39, tracking stations 1.55, plasma blackout) and reentry heating 120 % with «Set»; tells in short what is different (departments, payday, launch fee with the model's numbers, contracts, building upgrades, the ships window). At every load a setting it needs that is wrong is named in one message.
- Difficulty settings (since 0.8.14): two pages, «Homestead» (finances, Astronaut Complex hiring, field trials) and «Homestead: colonies» (bases, resource abundance), all texts translated; since 0.8.18 a third, «Homestead: autopauses». At most three groups a page: the stock settings window cuts a section of more groups into pages «Name (1)», «Name (2)» that all show at once, past the window's bottom.
- Autopauses (since 0.8.18): the time warp stops when a ship is built or serviced, a rollout is done, a building's upgrade is built, on payday, when the science department brings R&D enough science for a tech node it was not enough for, when a paid department runs out of work, some days before a payday that would cut the departments' sums or take the account below zero (3 by default), when a kerbal retires, when a field trial is passed. Every event has its switch (page «Homestead: autopauses» of the difficulty settings, and the finance window's tab «Settings»); its message always comes, in the middle of the screen and into the messages log; events of one moment come as one stop and one message. Ahead of an event the warp comes down as the stock alarm clock brings it down, so even ×100 000 stops at the event's very moment. Since 0.8.84 the setting «faster by N» is also the pace of the mod AlarmWarpGuard (0.2.0+) before the game's alarms that stop the warp, when it is installed: it calls `WarpLimit.MaxIndex` and reads `Autopauses.WarpFaster` by reflection (keep their names and signatures); the tooltip of the setting says so.
- Science tab and the Administration building (since 0.8.19): the finance window's tab «Science» lists the whole science queue with a scroll — every topic with what is left of all that came and the date it is studied at the science department's sum of now (the same forecast the autopauses use), above it when the whole queue is studied; the tab «Departments» keeps one line of it and a button to the tab. Entering the Administration building in the Space Center opens the finance window (the stock window there is empty: strategies are off); the building's menu and its upgrade work as before; with the finance module off — the stock window.
- «?» hints (since 0.8.20): a quiet «?» after a caption — in the finance window the headers of «Departments», the line under each department, the construction queue's column, the rows of «Summary» and «Rockets», the columns of «Science»; the two lists of the ships window; the columns of the field trials window — and its explanation while the mouse is over the caption, in English and Russian. Since 0.8.22 also: why each setting of the start window is needed, the grey line of the messages log, the passenger flights window of the space center and the price in the Astronaut Complex hiring (IMGUI windows get the same hints as a tooltip); the hiring area is translated, its professions show their description; in the part menus the experience line reads «Production experience: N flown…» and the flight recorder's price lines name the professions («Points: Quartermaster»). Since 0.8.25 the hints that name a number of the model (the months of the averages, the colonies' share) take it from the model. The build checks that every localization key has both languages.
- Screen messages log (since 0.8.13, own toolbar button in every scene with the toolbar): every message of the middle of the screen in this game session — Kerbalism's and the game's — newest first, with its vessel, how long ago and how many times. «Hide» keeps that kind of message of that vessel off the screen (a message without a vessel: of all vessels); a hidden Kerbalism warning does not stop the time warp either. Hidden kinds are kept per saved game in `GameData/Homestead/PluginData/MessageFilter.cfg`; tab «Hidden» lists them with «Show again». Works without Kerbalism (the game's messages only). Since 0.8.113 tab «Space weather» (with Kerbalism): the Sun's activity now (the number of Kerbalism's body window), rising or falling, the next peak and minimum of the cycle and its length; what a storm is now at the home planet — a check every 5–6 average storms and its chance, the duration, the strength and the dose of one storm unshielded and with a habitat's full shielding, next to Kerbalism's thresholds (a lethal dose in red); the forecast a whole cycle ahead by quarters of a year (the mean activity with the fast wave averaged out, «quiet» below 40 %); the storms Kerbalism announced at the planets with your vessels; the crewed vessels whose Kerbalism storm warnings are off. Chances and means only — Kerbalism draws the storms at random, nothing guesses its draw.

### Colony economy from the model (since 0.7.4, in progress)
- Configs written by `tools/gen_economy.py` from the economy model's tables, never by hand (`GameData/Homestead/Economy/`):
  prices of the 23 resources whose price the model sets (`Prices.cfg`, `:FINAL`); the steps of the resources and the vein points
  (`Units.cfg`); the recipes of every part (`Recipes.cfg`; the part files hold none); the options of the hoppers (`Hoppers.cfg`);
  the payload of the cargo containers (`Containers.cfg`); the recipe names (`Localization/Economy/`). Its check compares every
  price and density in the game with the model.
- **The model's units (since 0.8.0).** A whole number of a depot is one step of the resource a day: one unit of the game's
  resource, except the absurdly big ones (EnrichedUranium 1/10 000 of a unit...); Power 1 = 1 kW; a resident needs 1 LifeSupport
  and 1 Habitation and gives his crew points. Before 0.8.0 depots counted 1/100 of the old WOLF unit: colonies of older saves are
  not converted. Recipes are the model's (74 of them; the ones whose resource, vein or rule comes with a later stage are listed in
  `Recipes.cfg` with the stage — atmospheric veins, helium-3 from regolith, concrete, the small nuclear plant, beam receivers...);
  the power recipes open with their tech node; on Kerbin's surface only the two solar stations and the aneutronic p-B11,
  He3-He3 and p-Li6 work (since 0.8.73) — the other reactors refuse a depot there, the VAB planner names them. Hoppers: four kinds, 4 t a day (2.5 m) or 10 t a day (3.75 m) of a resource in
  whole steps, the fuel hoppers also LiquidFuel + Oxidizer 9 : 11; the player takes a share. Routes carry kg (a container carries
  its own mass: 1, 3, 7, 15 t), the cargo weighs its steps; a route costs nothing until the counter of burnt fuel comes (block Б).
- **Big and round cargo containers** (since 0.8.46): boxes of 6.25 m (29 t) and 10 m (120 t) — at the 5 m box's density of cargo;
  every container costs 490 funds a tonne of what it carries (since 0.9.23); round ones of 1.25–10 m carry what the box of their size carries, weigh 2 % more and cost 2 % more, take
  2 600 K (not a heat shield). A round one has three lengths in the editor (B9 switch: 100, 66, 33 %): payload, mass, cost, nodes
  and drag (in flight) follow the length; the length is saved with the part, so a vessel not loaded keeps the length it was built
  with. With Community Tech Tree up to 6.25 m they open with advLogistics, the 10 m ones with exoticFuelStorage (without it —
  advScienceTech, as the part files say). Part files: `tools/gen_containers.py` (it checks the
  price and mass of the four smaller boxes too); their payload: `Containers.cfg` (`gen_economy.py`).
- **The old windows on code of its own** (since 0.8.147, replaced by the game's interface in 0.9.18): the drop-down lists, the window
  of a route's transfers and the question before a sample is dropped were drawn by Homestead's own IMGUI classes; the classes
  borrowed by the original package from other authors are gone. The list opens over the window's contents, scrolls by the wheel and shows the picked row; the
  places of the filter of the routes tab («from», «to») work now. Field trials know the KSPIE converters in any language of the game, not only in Russian.
- **Own models** (since 0.8.146; since 0.9.32 the parts but the square containers have new ones, see «Parts on ships»): the square containers, the eight
  hoppers and the two route recorders, with their textures — all drawn by `tools/gen_models.py`, which writes the game's `.mu` files
  and checks their outer size, collider and the hoppers' end pieces against what the parts had before: names, nodes, mass, price and
  size are the same, ships and bases of older saves stand as they stood. Hoppers by their band: fuel red, raw yellow, supplies
  green, goods orange.
- **Sample round trip of a cargo route** (since 0.8.53, block Б, portion 4-1): the flight recorder's buttons go A -> B -> A.
  «Connect to origin depot» starts the sample, «Connect to destination depot» at B starts the way back, «Score the round trip» at
  A again checks it and opens the route. On the way the recorder counts, every physics frame and per leg, what leaves the tanks
  (not counted: electric charge, intake air, massless resources, the crew's life support — the inputs and outputs of Kerbalism's
  rules; what comes in — refuelling, a drill, ISRU — is not paid), the engines' Δv, the signs of the ship's class (left the
  planet's sphere of influence, entered an atmosphere faster than 1.5 km/s, landed on wheels — not landing legs — in an atmosphere
  after a flight, never higher than 100 m over the ground), the bodies it visited and the full fee of every takeoff from Kerbin
  (dropped wings add the VAB difference). Docking (not a kerbal sitting down in a command seat), a transfer from another vessel
  (NearbyTransfer), a part attached by EVA construction that the vessel did not leave A with, or a failure of the recording
  (KSP.log) breaks the sample. A copy launched again from the store or a craft file does not carry its vessel's sample (the
  part's launch id), the editor drops it. Scored only at the same depot, with at least 95 % of the dry mass of the same parts back
  (a part counts at most its mass at A), a container on board all the way, no propellant made of electric charge (KSPIE's
  VacuumPlasma) and every propellant known to the model; a window shows the summary. Since 0.8.55 a scored ship joins the fleet
  of its route (below).
- **The cycle of a route's ship** (since 0.8.54, portion 4-2а; `Economy/Routes.cfg`, written by `gen_economy.py` from
  balance.toml [service]): service between flights = the class's base days + 0.02 days a tonne of dry mass; a launch window
  when the bodies of A and B are in different branches (lifted to the children of their common ancestor: Mun–Minmus,
  Kerbin–Duna, Kerbin orbit–Laythe), then the cycle — flight + service — is rounded up to whole synodic periods; what the ship
  carries each way (its containers once a cycle) and its MaterialKits a flight (until 0.9.39 the class's share of the dry mass, since — by its wear, below). The summary
  of a scored sample shows them; the fleet runs on them.
- **The fleet of a route** (since 0.8.55, portion 4-2б): a scored ship leaves the game for its route — the game saves and goes
  to the Space Center, where the vessel is removed (as the tracking station's «Terminate») and the summary is shown. Its route
  keeps it: depots, class, dry mass, containers, the fuel each leg burned (only what the model pays), service, cycle, and a
  snapshot of the vessel with empty tanks (resources with mass) and no science. A pair of depots has one fleet; the routes A -> B
  and B -> A both carry its capacity (the old routes keep theirs). Intensity — a share of one flight a cycle of every ship, 0 for
  a new fleet: capacity each way = share × containers ÷ cycle; the depots reserve for ever the fuel of each leg where it is
  fuelled, MaterialKits and the quartermaster at home (⌈Σ flights a day × service⌉ points, twice that without crew), summed over
  all fleets and rounded up once. More intensity — if the depots have it; less — if the cargo still fits; a ship joining a fleet
  that flies needs its share reserved too, otherwise scoring is refused and the sample kept. A ship with crew cannot join yet.
  Since 0.8.56 a ship can be taken out of its fleet if the rest still carries the cargo of both routes: its vessel comes back
  with empty tanks on the orbit where it was scored (its own ids, new ones only where something has them now), the depots release
  its share. A route pair is cancelled only with no cargo either way: every ship comes back, both routes go with their old
  capacity. Since 0.8.145 a ship of a surface depot comes back too: from the home world's ground — into the list of ships (its craft
  is made when its sample is scored; without one it stands on the ground), elsewhere — onto the ground where it was scored, or beside
  it, up to 500 m, if a base or a vessel stands there now (`Routes/SurfaceReturn.cs`).
  Since 0.9.36 it comes back with its parts of the same calendar age as on the day it was scored (ГМ19, Routes/Core/NodeTimes): its snapshot
  keeps the time stamps of that day, and Kerbalism broke every node overdue by then at the first load. The stamps are moved by the time in
  the route (from «Score the round trip», `scoredUT`), with those by which other modules make up for time not loaded. Not zeroed: scoring
  a ship and taking it out at once would be a free maintenance.
- **From the departure to the arrival** (since 0.9.37; todo/freight-tz.md Ф1, ГМ2, ГМ15а): a leg of the sample counts from when the ship last was at
  its depot (on the base's ground or in the node's band; for a pair with a launch window — or last stood on the body it leaves, or went round it
  without thrust for six hours: a window is waited for in an orbit too) to when it came to the other depot and stayed; not from button to button.
  The flight is the way out, the stay at B as a ship of the route would have it — what it stood, but at most half a day (`stayMaxDays`,
  Economy/Routes.cfg), or with a window up to the day its own window back first opens — and the way back; waiting at A for a bed, for fuel or
  for the scoring is no part of it. The phase of the launch window is that of the departure. The recorder is `Routes/Core/SampleFlight`
  (Departure, Place), the flight `RouteCycle.FlightDays`, the ship's window `Routes/ShipWindow` (the passengers' flights ask there too; parcels
  take the way from it). Ships scored before, and samples begun before, count as they did.
- **A parcel of an advanced module needs a landing pad** (since 0.9.41; Р37): `Parcels.SendRefusal` refuses a new parcel by a cargo route with a module of a colony of no
  camp type, or one inside, to a surface base off Kerbin without a pad — as the unloading always did. Parcels on their way and places in warehouses stay.
- **Fuel port** (since 0.9.40; todo/freight-tz.md Ф4, ГМ21–ГМ27): a surface-attached part of 0.1 t that fills a visiting ship once from the free stream of the base
  it is at — a node's band, or a base's circle on the ground; never on Kerbin's surface. `Ports/PortFills`: the reserve is a guest's and always comes back —
  poured, stopped, the ship left (two looks a second apart, `HopperPlace.Left`), the part gone (`Brigades.GoneKey`), the ship scored into its route
  (`Fleets.Leave`), the depot gone (kept to give back). It runs by the game's clock wherever the player is; what is poured (`PortTank.Tank`'s Got) and not in
  the tanks yet (`Applied`) goes in when the ship is loaded. Not on a warp above 1000: Kerbalism takes a resource that comes past its books there for an error and stops
  the warp, so it waits. The order goes by the port's flightID (docking changes the vessel's id); one order a ship, two docked ships keep theirs. Tanks: open ones
  of what the hoppers carry, no waste, no solid fuel, no cabin nitrogen. In a route's sample it is refuelling on the way: the legs are paid by their depots, the
  stay at B does not count over its limit. No refuelling while the ship is measured, and no measurement while it is refuelled. `Yard/TankOrders` (the reserves,
  «Auto», the clock) and `Yard/FuelTable` (the window's table) are the yard's roster's and the port's alike. The model is a stand-in (our cable reel, 0.6 of its size).
- **Maintenance by wear** (since 0.9.39; todo/freight-tz.md Ф3, ГМ13–ГМ20): the spare parts of a flight are what the ship wore in its sample, not a share of
  its dry mass. `Core/SampleWear` adds up the shares of life its nodes lose (engines: ignitions or burn time, whichever is more; batteries, beam
  generators, fusion ignitors, telescopes) at looks every 10 s (`WearReader`, the same code as the maintenance window); a share that falls — serviced or
  mended anywhere — goes on from zero, so a maintenance on the way hides nothing. Nodes of the calendar take 10 % every half of their mean time between
  failures; a critical failure in the sample is the whole node; a part that did not come back is paid whole (launch clamps are not the ship).
  `Core/RouteService`: kg of MaterialKits from the home depot; the service lasts the class's days, but not less than the work at a workshop's pace. With an
  end on Kerbin's surface it is money instead, as a repeat flight from the list: of every part's price 10 % or its wear if more (a battery's wear is not of the
  price) — `FleetShip.ServiceFunds`, the colony line `route_service` beside `route_fees`, both on one clock. Materials a maintenance takes from the tanks in the
  sample are not burned fuel (`SampleFlight.Excuse`). Ships scored before keep their numbers until a new sample.
- **Cargo on its way** (since 0.9.38; todo/freight-tz.md Ф2, ГМ1–ГМ12): what is given to a route leaves depot A's free stream at once and joins depot B's
  after the way of the ship's sample, and after the wait for its launch window if it needs one. Several ships: the cargo lies on them by their arrival,
  the soonest first, and an order comes with the last one it reaches (`Routes/CargoCarriers`, `Core/CargoOrders`); the date is written into the order
  and does not change. Orders of one resource within an hour are one. The route's own list stays the whole cargo — come and on the way — so the
  capacity, the taking out of a ship and the cancelling count as before; nobody at B sees what has not come (recipes, works, the planner — it says it
  apart). Taking off begins with what is on the way, the last first, and may be a part («how much» in the transfers window). The waste of stations and
  the capacity from before the fleets have no way: at once. `Routes/CargoArrivals` brings it in flight, at the Space Center and in the tracking
  station, first in ConstructionScenario's frame, with a message. Parcels wait for the window too (their leg = wait + way). Setting «Route cargo takes as
  long as the ship flies», on by default; off — at once, what is on the way too. In the save: ORDER nodes of a ROUTE; a save opened with an older
  version loses them, and with them the flow B was to get. An older save: all of its cargo has come.
- **The routes window** (since 0.8.56, portion 4-2г; «Fleets» in the colonies window's routes tab; Space Center, tracking station,
  flight): every pair of depots — what it carries a day each way and the intensity, the cargo given each way, the intensity field,
  what the depots give the fleet a day, its ships (class, containers, cycle, service, home) with «Take out», and «Cancel route».
  Grey buttons say why.
- **The money of a route** (since 0.8.57, portion 4-3а): a ship whose sample took off from Kerbin's surface brings its virtual
  launch fee (the fees of those takeoffs) into the fleet; the fleet costs Σ flights a day × fee — it runs up with time (every change
  of the fleet and every payday book it first) and is charged on payday as the colony line «route launch fees», after everything,
  below zero too (the colonies' debt). What has run up stays when the route is cancelled, a ship taken out or the intensity set
  to 0. The fees are among the colonies' obligations of the finance window («Taken»): a ship joining a flying fleet and a rise of
  the intensity are refused when the account is below zero or the obligations would go above the threshold. While the finances
  are off the fleets cost nothing (the switch books at its moment: what ran while on is charged, the time off is not).
- **The supply from Kerbin** (since 0.8.98, portion 7-6а; ECONOMY.md В7, shipyard Y-14, Y-17): a depot on Kerbin's surface buys a
  resource as a stream at the game's price — «Supply» in the colonies window's routes tab (Space Center, tracking station, flight)
  opens a window with every such depot: its supplies (tonnes a day, funds a month, a field in kg a day, «Set», «Remove») and a row to
  order one more. The list — 47 resources: fuels, the gases, food, water, oxygen, ore, MaterialKits, solid fuel, the six materials
  of the shipyard and everything else a route carries — is written by `tools/gen_economy.py` from the model (`Economy/Supply.cfg`);
  radioactive resources, He-3 and the fantastic fuels are not sold. The stream comes into the depot in whole steps a day; it
  costs unitCost × steps a day, running up with time (every change and every payday book it first) and charged on payday as the
  colony line «supply from Kerbin». A new or bigger supply is a new obligation (refused below zero or above the threshold); a
  smaller one or none only while the depot's consumers still get what they take. A depot in orbit orders none.
- **The shipyard's module** (since 0.8.99, portion 7-6б; shipyard Y-0, Y-1, Y-4): the part «Shipyard Module» (6 t; MaterialKits
  2 kg a day, an engineer and a mechanic, 20 kW) gives an orbital node 60 t of a ship's dry mass limit (the abstract stream
  ShipyardMass, never carried by a route). It deploys only at an orbital node with its anchor — refused on any surface, whatever
  module's button joins it; until 0.8.121 only at Kerbin's (since then any body's, see the departments below). Hidden in the VAB
  until the yard could build and launch (shown since 0.8.112; in a career where its tech node is researched already it must be
  bought in the R&D like any part added to a researched node); the yard's rules without the game —
  the limit, a ship's readiness, «Auto», the tank classes, the crew list, the spawn point — are in `Yard/Core` with tests.
- **What a ship is built of on the yard** (since 0.8.101, portion 7-6в-1; shipyard Y-5, РС5, РС12, РС51): `Economy/YardParts.cfg`,
  written by `tools/gen_economy.py` from the model's part tables — per part its mass and the tonnes of the seven materials
  (Alloys, MaterialKits, Synthetics, Machinery, Robotics, Electronics, SpecializedParts), the EnrichedUranium of the 42 nuclear
  parts. A ship's materials are these shares of each part's dry mass (a scaled part by its own mass), a part outside the tables
  all MaterialKits; their price is the game's — the model's materials_cost, which the yard's work leaves out. `--strict` checks
  every part of the file is the game's with the table's mass. The placing of a ship (the next portion) counts with it.
- **What a ship costs on the yard** (since 0.8.102, portion 7-6в-2а; shipyard Y-5, РС4, РС5, РС36): a craft file is refused for
  a part the game has not, a hidden part, a part not bought in the career's tree, launch clamps; then counted from the file as
  the VAB saved it — a part's dry mass is its prefab's and the file's module mass (a ship loaded outside the editor would have
  its B9PartSwitch tanks at their config mass), its dry price the file's without the markup of experience. That markup the
  part record now saves with the craft (`markup`); a file saved with the record before 0.8.102 has to be saved again in the VAB.
  The order's money is the VAB's work of each copy (work share × dry price × multiplier of experience now) plus Shielding and
  Ablator — the materials come from the node's streams; the limit is the node's modules × 60 t on one ship.
- **Orders of the yard** (since 0.8.103, portion 7-6в-2б; shipyard Y-3, Y-5, РС5, РС8, РС13): placing a craft at a node's yard
  takes its price at once (refused while it would take the account with the colonies' debt below zero — the VAB queue's rule;
  journal article «Colony yard»), keeps the craft's snapshot with what each copy paid in its record, its dry mass, work and
  materials; a cancel gives back 100 % of what it paid. Orders live in the save (YardScenario; an order that does not read is
  kept as it is). The streams' bookings and the work of the queue come with the next portion; there is no window yet.
- **A ship built on the yard** (since 0.8.104, portion 7-6в-3; shipyard Y-2, Y-6, Y-13, РС7, РС8, РС9, РС11, РС37, РС38): a placed
  order reserves for each material a flow of the node's stream (steps a day; «Auto» by default — the bottleneck all its free
  flow, the others 10 % faster, `autoMargin` of `YardParts.cfg` from balance.toml; refused while a material has no free stream
  at all — what is missing and where it comes from) and gathers it by the clock; a reserve ends by itself once its material is
  in, and may change at any moment (more only of what is free). The ship is a work «yard» at the end of the node's queue, one
  account of CP with the other works: it takes CP while its work done is below the whole × the smallest share of a material
  gathered — the rest goes on to the next work; no brigade, the node's limit below the ship (a module lost) or the switch off —
  it stands, keeping its work. Done with all its materials in — the order is built (the roster comes next). A cancel (also from
  the queue's tab) gives back the money and the reserves; the materials and the CP are lost. The switch «Colony yard» (page
  «Homestead: construction», career): off — no new orders, the yard's works stand, nothing is cancelled.
- **The roster of the yard** (since 0.8.110, portion 7-6г-1; shipyard Y-8, Y-12, РС13–РС17, РС22, РС23, РС25, РС30–РС32, РС47): a
  built ship stands in its node's roster — a record, no vessel (the message «built» names the routes still carrying to the node
  and what they cost a month: their fee goes by the cargo assigned). Its tanks of what a hopper carries, SolidFuel and the
  cabin's Nitrogen (from the node's LqdNitrogen, by mass) are refuelled from the node's streams: a pour up to the tanks'
  capacity at a reserve of the stream the player sets, counted by the clock; the reserve ends by itself at the target, «Auto»
  the same as the materials'; a stop keeps what was filled; a message when the refuelling is over. No money: the stream is
  paid. The crew list takes the node's guests without a ticket, no more than the seats. Warnings: empty tanks, no life support
  aboard, the reactor empty (uranium is not refuelled), no crew and no probe. «Scrap» gives back 100 % of what the order paid;
  the materials and what was filled are lost. A container (one cargo part with slots, no seats, no control) never comes to the
  roster: built, it falls on the node's warehouse with its items (tanks emptied as РС22 says), counted as flown and for
  experience; its money does not come back any more.
- **The yard window** (since 0.8.111, portion 7-6г-2; shipyard Y-5, Y-7, РС14, РС17, РС23, РС32, РС38): the tab «Yard» of the
  colonies window lists the nodes with a yard module or orders and opens the window «Colony yard» (space center, tracking
  station, flight). For the node picked: the limit of a ship's dry mass (modules × 60 t); «Place a ship» — the game's craft
  browser, then a question with the dry mass, parts, work, price, materials and, for a container, that its money will not come
  back; the queue — each ship's work and state, its materials gathered and needed with a flow field (kg or g a day) and the term
  at the number typed, «Up», «Down», «Auto» (fills the fields only), «Set the flows» (only the fields changed), «Cancel» with a
  question; the roster — each ship's dry mass and refund, its tanks (filled, capacity, a pour field — empty: up to full — and a
  flow field), «Auto», «Refuel», «Stop», «Crew» (the node's guests), the warnings, «Scrap» with a question; a container that did
  not go onto the warehouse — «Scrap» only.
- **The launch from the yard** (since 0.8.112, portion 7-6д; shipyard Y-9, Y-10, Y-11, РС20–РС29, РС34): «Launch» of a ship in
  the roster (the window, with a question) makes its vessel on the circular equatorial orbit of the node's anchor, at the point
  of the circle farthest from the vessels crossing the node's band within two turns (at least 2.5 km — it stands unloaded);
  no point that far — refused. Its listed guests sit in it (cockpits first), their booking goes, their health comes back as at
  any leaving of the node (reset after 30 days of rest), Kerbalism does not take them as rescued; a guest gone or holding a
  ticket refuses the launch by name. Tanks: electricity full, shielding, ablator and the cabin air as in the file, what was
  refuelled spread over the tanks by capacity, the rest empty; the parts at 15 °C. Every copy is marked flown and counted for
  experience now (a later takeoff from Kerbin counts nothing); no launch fee. The order leaves the roster, its refuelling
  reserves end. All or nothing: a failure leaves the order, the crew (guests with their bookings) and the experience as they
  were, and «Scrap» still gives the money back. The parts are put root first, each after its parent, whatever the file's order
  (a craft whose root is not its first part loaded no vessel); a file whose parts are not one tree is refused when placed.
  Since 0.8.113 a ship with a crew listed and an empty tank of food, water or oxygen gets a warning naming them: launched from
  the yard, kerbals get no Kerbalism rescue supplies — without oxygen they suffocate in minutes.
- **The crew of a route** (since 0.8.58, portion 4-3б): a ship with crew can be scored (crew only: a tourist or a rescued
  kerbal aboard refuses it). Its kerbals go with it «on assignment» (in the roster, Available but inactive, as a teacher of the
  academy — neither the VAB's crew tab nor the ships window takes them; their Kerbalism health is kept with the ship and put back
  when they sit in it again, Kerbalism would reset it); the flight that brought them closes
  as a recovery does (FlightTracker: the long-flight bonus and the longer term) and the route's time is no flight. Their life support
  is depot A's: one LifeSupport a kerbal a day while the ship is in the fleet, also at intensity 0. A kerbal on a route who retires
  is replaced by a new one of his profession, level 0. When the ship comes back (taken out, route cancelled) the crew sits in its
  seats, with its food, water, oxygen and cabin air as they were (the tanks empty). Kerbalism's radiation shielding is never
  emptied by the snapshot (any ship). The routes window lists the crew of each ship.
- **No launch windows** (since 0.8.59, portion 4-4; ECONOMY.md Б4, Б5): for a pair of depots that needs a window (Mun–Minmus,
  Kerbin–Duna) the scoring solves Lambert's problem for both legs on every day of departure (phases every 2°, circular coplanar
  orbits, impulsive burns, the ends down to the depots: a moon's depot through its planet, a surface depot with the model's
  ascent or landing — the numbers of `Economy/Routes.cfg` NOWINDOW), at the time each leg of the sample took. k = the sample's
  measured Δv ÷ the ideal Δv of its own day (at least 1 if it was in the sphere of influence of a third body: a flyby is tied to
  that body's phase). If the ship's own Δv (full tanks of what its engines burned, full cargo, the exhaust speed its engines had)
  covers k × the Δv 90 % of the days fit under on both legs, it leaves any day: its cycle is not rounded up to windows and each
  leg pays the fuel of the mean day (the rocket equation with the same losses; a flyby's gain stays with the sample). Otherwise —
  the window as before. A leg is not judged (the window stays, the summary says why) with too few days of transfer, no transfer on
  the sample's own day, no thrust or tanks, or when it burned more than 1.3 × what its recorded thrust takes (thrust went
  unrecorded: a burn before 0.8.59, fuel cells on the same resource). The recorder counts an engine only while it really burns:
  off rails ignited, not flamed out and its propellant leaving the tanks this frame (a stopped engine keeps its last thrust); on
  rails only KSPIE's engines burn (warp nozzles, electric and fusion controllers) — their Δv is the propellant that left at their
  Isp. The scoring summary and the routes window say which.
- **The band of an orbital node** (since 0.8.60, portion 4-5; ECONOMY.md Б16): an orbital depot is founded only on a low orbit
  with eccentricity up to 0.01 and inclination up to 1° (prograde); the radius of that orbit is its anchor. Samples, hoppers,
  the node's modules and kerbals connect to it only from the band — the whole orbit within ±2 % of the anchor's radius, the
  inclination up to 1° — through the biome check every module makes (out of it the biome reads «Orbit:Out of band»); a hopper
  out of the band (or away from the node's body) loses its depot, a terminal out of it is not connected at load. A node of an
  older save gets its anchor at the first connection from a suitable orbit (the player is told the band); until then the
  founding conditions stand in. No band reaches above low space: a node is not founded where its band's top would. A refusal
  names the reason and the band in km.
- **Passenger terminals and landing pads** (since 0.8.61, portion 5-1 of passenger routes; ECONOMY.md Б15): the passenger
  terminal is a WOLF module of its node (part «Passenger Terminal», three recipes from the economy model: small F 4 / Q 8,
  medium 8 / 24, large 16 / 64 — kerbals a flight / kerbals in flight from the node; power and the pilot's and medic's points
  from the depot); a node's terminals add up. A ground terminal stands only at a landing pad — a 20 × 20 m pad laid at the node
  from the «Landing Pad Kit» (12 t) or cast by a brigade («Landing places» below) — or, on Kerbin, at a
  stock launch pad or runway; an orbital node needs none. A difficulty setting says where a vessel is «at the terminal»: on the
  pad itself or within 2.5 km of it (the default). A vessel carrying a pad kit does not go into a node any other way (the kit would vanish).
- **How high to found the orbital base** (since 0.9.49): a body has one, for good, and a ship with a gas scoop joins it only from its own low orbit. In orbit of a body with air the depot's menu says
  how high such a base may be, in the warning colour when the ship is not there, and «Establish Depot» asks with that number (`SCOOP_BASE` in `Economy/Acceptance.cfg`, `ScoopAdvice`). It forbids nothing.
- **Landing places** (since 0.9.48): a base may have any number of them — pads of a kit, pads of concrete, marks. The list «Where to land» at the top of the tab «Sites» of the
  colonies window shows every base and surveyed site of the body in flight, each place free or taken, how far the people are, and «Landing target» (a waypoint and MechJeb's
  target); of a base it picks a free pad, a mark, the depot's yard or a level place near.
  - A pad is hard, level ground (`Construction/SitePads.cs`): one convex collider on the terrain's layer — a square of 20 × 20 m and ramps 1 : 4 down into the ground, their corners
    round —, made within 3 km of the active vessel, before vessels there are loaded, and kept in place against the floating origin. Its height is written in the save once, by
    rays over the terrain as it is drawn (`PadGround.cs`, the shape — `Core/PadRules.cs`); if the terrain detail of the game is changed, it is felt again. A vessel that stands on the
    ground in the square is never put inside a pad. If the body does not come out, a plain box is tried, then the player is told to land beside it.
  - A kit lies where the ground drops 0.7 m at most under the square; else, or nearer than 100 m to the people, another place in the base's circle is offered, up to a drop of 2.5 m.
    Founding a depot where the circle has no such place asks first. The pad cannot be taken off.
  - A concrete pad is ordered on the base plan in flight: the soil under it (0.1 CP·day a tonne), then 192 t of concrete by the stream, off the tanks, or both, in as many goes as
    needed; slabs of buildings take the stream first. It sets for 6 days and is ready once a vessel of yours has been near it (`Construction/JobsPad.cs`).
    While it is built it is seen (0.9.51; `SitePadWorks.cs`): four stakes, the soil that rises with the work, the forms with the rebar, the wet concrete until it has set. Only a look: the hard
    body comes when the concrete is cast.
  - A mark is free and only a record, four stakes on the ground, their lamps lit in the dark. Buildings with people that the mod places itself keep 100 m from the places of a base while there is room; what
    is built on a mark takes it off.
  - Pads of older saves become hard when nobody is in their square; on ground too steep for that they stay as they were. To go back to an older version, use a copy of the save:
    it would call a setting pad ready and lose the marks.
- **Guests of a node** (since 0.8.62, portion 5-2; ECONOMY.md Б13): a crew kerbal may leave a vessel standing at a node's
  terminal for the node's roster — the node needs a terminal and a free bed and life support (1 Habitation + 1 LifeSupport are
  booked for as long as he stays). Outside a vessel he is «on assignment» like a teacher of the academy: the game neither seats
  him in the editor (nor Crew Manifest) nor makes him missing; his real flight is closed (bonus and term, as a recovery). His
  Kerbalism health is kept and comes back when he boards a vessel at the terminal again — reset as at home after 30 days in a
  row in that node's roster. A guest who retires or is fired frees his bed. For now this is called by code; the window comes
  with the passenger windows (portion 5-5).
- **The sample of a passenger route** (since 0.8.63, portion 5-3; ECONOMY.md Б10, Б11): a vessel with a flight recorder, no
  cargo containers and crew aboard asks at «Connect to origin depot» who is the route's crew (pilots marked at first); the
  other crew kerbals are the sample's passengers, by name — the route's seats are their number, the same both ways. Seats
  only between a body's surface and its own orbital node, or between the orbital nodes of two bodies; both ends need a
  passenger terminal and the vessel at it. At the destination the passengers must be aboard and in order: every Kerbalism
  rule below its danger threshold, no breakdown counted on the way (one counts when the stress was at or above the warning
  threshold — a Harmony postfix on Kerbalism's breakdown, loaded vessel or not), nobody gone on EVA or moved to another vessel
  since the origin. At the origin again everyone aboard but the route's crew leaves for the node's roster as a guest (at the
  Space Center — back to the Astronaut Complex); no bed — the scoring waits. The ship joins the pair's passenger fleet: a
  route of its own, apart from the pair's cargo route, listed in the routes window with its seats a month.
- **Flights of passenger routes** (since 0.8.64, portion 5-4; ECONOMY.md Б12): a passenger fleet accrues paid flights each way at
  its intensity (a cycle of a ship carries both ways) — from 0 when it opens, at most one a ship; «Launch» of a leg in the routes
  window spends one of its way and sends the guests
  waiting at that node (first come first, at most min(seats, F of both terminals), within Q of the departure terminals). Each
  takes a bed and life support at the arrival node from the departure. The flight takes the sample's leg, at least a day; the
  kerbals stay «on assignment», Kerbalism does not count them (their kept health goes with them) and no flight bonus accrues.
  They arrive as guests of the arrival node (its 30 days of rest start then) — at the Space Center, home in the Astronaut
  Complex. Legs that wait for a launch window, departures from the Space Center and the inventory check come next.
- **Departures from the Space Center, launch windows, inventories** (since 0.8.65, portion 5-4б; ECONOMY.md Б12):
  - «Launch» from the Space Center opens a list of the free crew kerbals of the Astronaut Complex with ticks (at most what a
    flight takes); those ticked leave. They hold no bed at the Space Center (only the arrival node's is booked); the health
    they have at home goes with them.
  - A leg that waits for a launch window leaves only in it: at the scoring of a sample, each leg gets the arc of phases of the
    window's two bodies around its sample's own phase on which the ship's own Δv covers the transfer in the sample's time
    (k × the ideal Δv, as «without windows» judges a day). The routes window says «the window is open for N more days» or
    «the window in N days, for M days»; a ship scored before 0.8.65 has only its sample's own day.
  - A flight from or to Kerbin's surface checks each passenger's personal inventory with KerbinNuclearBan (0.5.0+, called by
    name): nothing that blocks a launch leaves Kerbin, nothing a landing is punished for comes down. A guest in the queue who
    carries such a thing is passed over; the others fly.
  - The old free «Launch» from the Space Center is gone (since 0.8.66 the passenger flights window is rewritten for the
    passenger routes, see above).
- **Veins are one per biome** (since 0.8.0): a survey measures a biome's veins in steps a day (a vein point is 0.1 t a day, at
  most 100 t; xenon 0.0001 of it), and every later base of the same real biome shares them — what one base harvests, the others do
  not have. No starting streams any more (upstream gave every depot power from nothing). Prototypes, Biomass, TransportCredits are
  gone; the bioreactor and the transport module can no longer be researched (parts on bases keep working).
- **A biome survey takes time and power** (since 0.8.116; `Surveys/`, the surface scanner's «Survey biome»): the press checks
  what the old one-press survey checked and starts it; it runs 120 game hours drawing 0.1 EC/s (the part's `surveyHours`,
  `surveyEcRate`), stands without EC, can be stopped and resumed while the vessel stays in place, and is broken off when the vessel
  leaves it (50 m on the surface; in orbit, an orbit no depot may be in). With Kerbalism it runs under warp and in the background
  (`ResourceUpdate`, `BackgroundUpdate`, the VAB planner); at the end the checks run again and the base, veins, rewards and messages
  come as before — once; a vessel not in focus also writes its result to the game's messages.
- **The biome survey's science is a Kerbalism file** (since 0.8.135, todo/survey-timed-tz.md п. 8; `Surveys/SurveyScience.cs`,
  `SurveyArchive.cs`, `Core/SurveyFileRules.cs`): the survey is the Kerbalism experiment «Обзор биома» (`HomesteadBiomeSurvey`,
  `Surveys/SurveyExperiment.cfg` from the model by `tools/gen_finance.py`; surface and water by biome, low orbit one per body, no
  stars) — at its end, besides the base and the veins, it writes the subject's file (11 MB at first, what is left on a repeat) on the
  scanner's private drive (2 files; no room — another drive of the vessel; none — the player is told). The file goes by the antenna
  or home with the vessel, then into the science department's queue. Kerbin's surface writes none. A press in a surveyed biome
  repeats for the file only while the subject has science left counting the files in flight; refused when the files on a living
  vessel hold it or the private drive has no room. The survey itself pays no reward now (the founding — funds, reputation and 50
  science). A vessel with an untransmitted survey file does not leave the game into a depot (its modules' «Connect», a depot's
  founding) or a fleet (a route's sample ship); the scanner's window says it carries one. The archive lists the
  survey (Harmony on its filters) with the scanner's info on the right. Without Kerbalism — no file, the rest as before.
- **The discovery of celestial bodies** (since 0.8.137, todo/discovery-tz.md; `Discovery/`, numbers — `tools/gen_discovery.py`):
  asleep while Research Bodies is installed (its parts and patches are `:NEEDS[!ResearchBodies]`). 36 bodies are known from the start
  (what the Earth knew by 1957); the 22 bodies of Aramis (Polaris, Strange New Worlds) are hidden: the stock's level of knowledge
  Presence (no name, orbit, target), no icon on the map, stock contracts naming them withdrawn, not in the tab «Milestones». A telescope
  (TB-75M, KSPIE's infrared one — `Homestead_DiscoveryTelescope`, «Start observing», with Kerbalism's power in the background too)
  watches the star from an orbit clear of the air, its optics not broken, with a reaction wheel or RCS; a planet is found when the
  star's wobble shows (`Core/DiscoveryRules.DetectDays`) and its data — Kerbalism files of `HomesteadDiscoveryTelescope`, the
  subject is the target body — are written at the instrument's science a month. A vessel with a command module near a hidden body
  observes it close up (`HomesteadDiscoveryNear`, 45 days a body, one observation a star for all vessels). A body opens when its
  whole data have come home (by the state of Kerbalism's subjects); the science goes into the department's queue, where a body not
  known yet is not named. A game met for the first time keeps open what Research Bodies had opened and what the player has reached. The
  switch — difficulty settings, the auto-stops' page. The TB-75M part (model and texture CC BY-NC-SA 4.0, Parts/TB75M) is Research
  Bodies', under its name, so that the ships with it load without that mod. The count of Research Bodies' telescope contracts (0.8.115,
  `HomesteadTelescope.dll`) is gone since 0.8.138. MCP: `DiscoveryScenario.McpState / McpBody / McpOpen / McpWatched / McpDeliver`.
- **Launchers with a series** (since 0.8.139, todo/serial-tz.md stages 1–2; `Ships/Series/`): a launcher saved by LauncherRating's «Save launcher» into `Ships/VAB/rocket` is a launcher of the series (`SERIES` in the finance scenario: key — the fingerprint of its copies, k — copies built, its anchor, its copies); «Merge» of it marks the copies (`Homestead_PartRecord.launcher`, `launcherInst`), «Load» marks them without a number; an edit saved by the button keeps k × max(0, 1 − 2s) of its anchor. A copy of a launcher in a ship: its work × S(k) = 0,75 + 0,25 × exp(−k ÷ 8) in the price and the build time; the queue cuts the ship into pieces (a second copy by Alt or symmetry gets a new number, a changed one none) and refuses a ship that is only a launcher; each copy of a launcher flown at a confirmed liftoff +1 to k. A launcher may not hold cabins, probes, seats, instruments, habitats, drills, antennas, Homestead modules or containers (the check in LauncherRating's window). Since 0.8.143 (СР18, СР19): the new copies of a launcher in an edit of a stored ship (merged, or replaced by «Заменить новой») take their edit work × S(k) as well, the edit's window shows the line of the launcher and the cut; the VAB window «Строить» of a rocket without any launcher of the folder says so (no series; a cargo rocket of a one-way route gets its launcher by itself). MCP: `FinanceScenario.McpSeries`, `SeriesRegistry.McpMarks / McpFiles`.
- **The ship department's reserve and the one-way route** (since 0.8.140, todo/serial-tz.md stages 3–4; `Finance/Core/Reserve.cs`, `Finance/FinanceScenario.Reserve.cs`, `Routes/Core/OneWay.cs`, `Routes/ScenarioPersister.OneWay.cs`, `Ships/Series/RouteRockets.cs`, `Modules/Homestead_TransporterModule.OneWay.cs`): a cargo rocket queued in the VAB gets a draft (`ROUTE_DRAFTS` of the finance scenario): its launcher — everything but the containers, what holds on them away from the engines and the cargo bay they stand in — rated by LauncherRating without them, matched against the series. Connected at the Space Center's depot it offers «образец одноразового маршрута»: checked against its draft (the copies' fingerprint, the ship of the list), flown to a node on a low orbit of Kerbin and scored there — the launcher of the series +1 (or a new file of the rocket folder written by LauncherRating, k 1), a one-way fleet A -> B (`ONE_WAY_ROUTES`, no way back, no snapshot, nothing reserved at the depots), the vessel leaves. Its intensity is set in trips a month; every trip costs the rocket by the series and the parts' experience, its fuel and launch fee (the colony line `disposable_N`), grows the launcher's k and the parts' counters, and takes the ship department's reserve R = trips a day × the trip's work: taken from the paid output before the queue (the duty shift always the queue's), the ship sum not below F = sum × R ÷ paid output (the button, the lack of money, the transfer of a brigade). Without the finance module or LauncherRating 0.2.0 no one-way route is registered (checked in game without LauncherRating, with 0.1.1 and with the finance module off, 0.8.141: the draft says why, the depot starts the round trip or refuses the one-way choice; the route already flying goes on, its launcher's k grows). MCP: `FinanceScenario.McpReserve / McpRouteDraft`, `ScenarioPersister.McpOneWay / McpSetTrips`, `Homestead_TransporterModule.McpConnectOneWay`.
- **The debt's valve: modules taken apart while the colonies owe** (since 0.8.136, todo/departments-tz.md D-6, ОВ14; `Valve/`): every
  module joining a depot («Connect», the warehouse's batch or a brigade's work) leaves a record there (`NODE_MODULE` in the save's
  `DEPOT`: its recipe as the depot took it, its share of the batch's waste here and on the routes, the one-per-biome mark, the
  terminal's F and Q, the solar station's kW, its square on the base's plan). While the colonies' debt (what the finance window shows) is
  above zero, the window «Modules of the node» takes a module apart, one at a time: refused when a stream would fall below
  zero without it — here or where its waste goes — with who takes it, or while tickets and flights need the terminal. Nothing comes
  back; the slab stays; the question before names the works that will stand (a department or the yard's limit gone). Opened by
  «Modules» of a depot (the colonies window) and, in debt, «Take modules apart» of the finances' summary. Modules that joined before
  0.8.136 have no record and are not listed. Since 0.8.142 (ОВ15) a set of the node's modules goes at once, checked as one (what they
  give each other is freed with them): each row has a mark and «Take marked apart» takes the marked set; a module held only by modules
  of its node feeding on it (a nuclear plant and the maintenance taking its power) names them and gets «Together» instead of «Take
  apart» (`ValveRules.Partners`: the fewest of them). MCP: `DebtValve.McpList` (with «together with»), `DebtValve.DismantleIds`,
  `ValveWindow.McpShow` / `McpTake` / `McpMark` / `McpTakeMarked` / `McpState`.
- **Kerbalism recipes that undo each other no longer hang the game** (since 0.8.117; `KerbalismFixes/`, a prefix on Kerbalism's
  `ResourceRecipe.ExecuteRecipes`, found by name): KSPIE's «Kwh to Ec» and «Ec to Kwh» processes (the iHAL scanner probe, the
  computer core, the CDT core) with a full battery and a KilowattHour store short by a hair moved that hair to and fro for billions
  of rounds in one Kerbalism step — under warp the game never came back. After round 32 the loop watches: 256 rounds in a row that
  move nothing, with no creep of the levels and no trend in the time each recipe takes (a lossy or gainy pair grows or shrinks
  round by round — Kerbalism ends those itself), are a repeat, and the loop jumps to where the first recipe runs out; the last
  rounds run as in Kerbalism, so the resources end where its own loop would leave them. Each vessel where it happened is named
  once in `KSP.log` («Kerbalism recipes: on …»); a step still running at 100 000 rounds is told there too.
- **A module of a colony built on the spot** (since 0.8.120; `Departments/`, `Construction/JobsModule.cs`; no window yet — it comes
  with the department's part, D-8): a work «module» of a node's queue away from Kerbin's surface. Placing pays the module's work
  (`Economy/Departments.cfg` `work`, from the model's `departments_modules_out.csv`) × the experience multiplier of its part and
  recipe, reserves the node's streams for its materials (`MATERIALS`, the small fission plant also its 15 units of uranium) as the
  colony's yard does, and refuses before anything is taken when the body lacks a department the pair needs (H, N, P — the streams
  `DeptHeavy`, `DeptNuclear`, `DeptPrecision` of any node of the body; none needed at Kerbin's low orbit). In the queue it takes CP
  up to its mass × the smallest share of a material gathered, and stands while its body lacks a department or the switch «Industrial
  departments» (page «Homestead: construction») is off away from Kerbin. Done, the module falls packed on the node's warehouse with
  its recipe, the recipe's mass and what was paid, flown, its piece counted for experience; a cancel gives 100 % back. Thin methods
  for the window and MCP: `Homestead.Departments.ModuleBuilds` (`Place`, `SetFlow`, `SetAuto`, `Cancel`).
- **The colony's yard away from Kerbin** (since 0.8.121, D-7): the yard's module deploys at the orbital node of any body; a ship
  is placed there only when its body has every department the craft needs — each part and each item in its containers by its
  record of `Economy/Departments.cfg` (a part above 5 t of its own dry mass needs heavy industry too, a module of a colony by its
  recipe); a part the list has not is built on Kerbin and its low orbit only (the refusal names it). The order keeps what it
  needed (`dept` in the save): its work stands while the body lacks one. With «Industrial departments» off the yard works at
  Kerbin's low orbit only, as before. MCP: `YardOrders.McpDepartments(craft, body)` — each copy's letters.
- **The industrial department** (since 0.8.122, D-0): the part `Homestead_Department`, three recipes — heavy industry, precision,
  nuclear (`Economy/Recipes.cfg` from the model's rows «Department»; mass, price, inputs the model's). Deployed at a node, it gives
  the node the abstract stream of its department (DeptHeavy, DeptPrecision, DeptNuclear, 1): the body has that department while
  a node of it receives the stream. No route carries it (the transfers window does not offer it, `Route.AddResource` refuses
  it). Each recipe opens with its own tech node (heavy industry advColonization, precision specializedElectrics, nuclear
  nuclearFuelSystems), the part with the yard (colonization in the Community Tech Tree); outside TweakScale; cargo of the
  inventory by its lightest recipe (8 t × 3 600 L). Built on the spot only where a department of its kind already is (ОТ43): the
  first of each kind comes from Kerbin.
- **The window «Постройка модуля на месте»** (since 0.8.123, D-8, `Departments/ModuleBuildWindow.cs`): «Построить модуль» of the
  Warehouse tab at any node but Kerbin's surface. The body's departments; the node's builds — gathered, a reserve field and the
  term of each material, «Авто», «Задать потоки», «Отменить»; the pairs part + recipe open in the tree — the departments each
  needs (red when the body lacks one, «Построить» grey with why), the mass, the price. «Построить» asks first: the materials with
  the node's free stream, the «Авто» reserve and its term, the price and the experience, the account after and the payday's
  forecast (as the VAB's). Every check is `ModuleBuilds.Check`, the one `Place` makes. MCP: `ModuleBuildWindow.McpShow`,
  `McpPress`, `McpState`.
- **Departments in the yard's question and in a module's tooltip** (since 0.8.123, D-8, ОТ36): the yard's «Поставить корабль»
  lists what the ship needs away from Kerbin by department — whether the body has it, the parts needing it (the three with most
  copies) and the parts needing none (`DepartmentTable.Summary`, `YardOrders.DepartmentLines`); a body lacking one — the refusal
  and a hint (bring the department, or build at Kerbin's low orbit), no «Поставить». A module's tooltip in the VAB says for each
  recipe which department it needs away from Kerbin (`DepartmentList.InfoLine`).
- **An overloaded frame is not placed on the yard** (since 0.8.124, D-9): the yard's placing and its question refuse a craft
  whose module cargo frame carries more than its step's limit — the same check and text as the launch's doors
  (`YardOrders.FrameRefusal`, `FrameCargo.OfCraft`).
- **The indivisible piece of a part** (since 0.8.125, todo/pieces-tz.md П1–П3): `Pieces/pieces.cfg`, written by
  `tools/gen_economy.py` with `Economy/Departments.cfg` from the model's table — per part «whole» or «panel» and its piece, per
  module recipe its piece; read once (`Construction/PieceList.cs`, rules `Construction/Core/PieceRules.cs` with tests). Every
  part's tooltip in the VAB, SPH and R&D has the panel «Неразборный кусок» (`PartInfo/PieceInfo.cs`, no PartModule): the
  whole part — with a resource the game does not transfer, its piece with it; panels of at most 1 t; no record — whole; a module —
  each recipe's; a cargo container — the largest piece it takes and the modules whose piece is larger. The recipe changer's menu
  in the editor shows the chosen recipe's piece. The warehouse counts its places' pieces since 0.8.126 (below); parcels (П6) and
  the crane (П8) will use them.
- **The indivisible piece of a place on a warehouse** (since 0.8.126, todo/pieces-tz.md П4): K — the heaviest piece of the place's
  parts (the root and every item of its inventories, at any depth; a module — its recipe's piece; a part without a record — whole
  with all it holds) and whose it is (`Construction/PlacePieces.cs`, `PieceRules.OfPlace` with tests), counted when the warehouse
  takes the place, on every change of its snapshot and on every load (the list may have changed), written with the place
  (`piece_t`, `piece_of`, `piece_recipe`, `piece_no_record`). The tab «Склад» shows it under each place with the smallest route
  container that takes it. Parcels (П6) will count it anew when they go.
- **Unpacking and packing lift a module by its piece** (since 0.8.127, todo/pieces-tz.md П8, ПК15): «Распаковать» lifts each
  module by its place's K, «Упаковать» by the piece of the module's snapshot (kept with the work, `piece_t`), not by the whole
  module (`PieceRules.LiftT`: never more than the whole; no list of pieces — the whole); a crane is needed only when the piece
  is heavier than the brigades lift. The work's CP·days stay by mass; unloading and loading a vessel lift the whole place (Р32) —
  their refusal by weight says that a module attached to a vessel is packed by its piece.
- **The plan of a parcel in pieces** (since 0.8.128, todo/pieces-tz.md П5–П6, first portion): `Construction/Core/ParcelMath.cs`
  with tests — a place goes by a cargo route's fleet only in containers not smaller than its K (the row 1 / 3 / 7 / 15 / 29 /
  120 t): C(s) of each size at the route's intensity, the parcels on the way and the route's flows, f = the free capacity of every
  size up to its own (at most M ÷ leg), T = max(leg; M ÷ f), «no container», «larger than the row», «capacity taken till …»; the
  check by the row and what to recall (ПК10, ПК13). `Construction/Parcels.cs` plans a place by a real fleet (MCP `McpPlan`);
  sending, the parcel on its way, its arrival and the windows come next.
- **Parcels on their way** (since 0.8.129, todo/pieces-tz.md П6): «Отправить» moves a place of a warehouse into a parcel (a
  `PARCEL` node of the construction scenario: the route, K, M, f, departure and arrival, the place itself) — refused with the
  reason (no fleet, no container, larger than the row, capacity taken till a date, down to Kerbin's surface; from Kerbin's
  surface its cargo is checked by KerbinNuclearBan 0.5.2+ `LaunchCheck.BlockingSnapshot`, without it nothing leaves); the
  parcel arrives by UT on the destination warehouse whole (from the space center's warehouse with experience, D-5а);
  «Отозвать» puts it back. For now through MCP only (`Parcels.McpSend` / `McpRecall` / `McpParcels`); the windows and the
  route's checks (a ship taken out, the intensity lowered, the route cancelled) come next.
- **The parcels window** (since 0.8.130, todo/pieces-tz.md П7): «Отправить» on a place of the Warehouse tab (when a cargo
  fleet leaves its node) opens «Посылки» — the place's mass, K and the smallest container, then every depot the node's cargo
  fleets reach with the term, the arrival and «Отправить», grey with the same refusal the sending makes (a module on Kerbin's
  surface that may not leave or finds no container — «build it on a low orbit and send it from there»); below, the parcels on
  their way from and to the node, the days left and «Отозвать» (asked first). «Посылки» on the tab opens it at the node; a node
  waiting for a parcel is listed. MCP: `ParcelWindow.McpShow` / `McpShowNode` / `McpSend` / `McpRecall` / `McpState`.
- **Parcels and the fleet's changes** (since 0.8.131, todo/pieces-tz.md ПК10, ПК13): taking a ship out of a cargo fleet or
  lowering its intensity is refused when it makes the parcels on their way worse by the row of containers — a size shorter of
  capacity at the intensity, or a parcel left without a container of its size (`ParcelMath.Deficit` / `Worse`; a route whose
  flows grew since its parcels left is kept from getting worse too). The refusal names the parcels to recall so that the rest
  holds, by K from the larger. Cancelling a cargo route (Б7) withdraws its ships, then sends its parcels back to the warehouses
  they left (a cancel refused at its first ship changes nothing); so does a cargo route that closes. `ScenarioPersister`
  `ParcelsState` / `ParcelsWorse` / `RouteClosed`, set by the construction scenario.
- **Capacity for pieces in the routes window, «take the heavy module out»** (since 0.8.132, todo/pieces-tz.md П7): a cargo
  fleet's block shows a row for every size of the container row up to its largest container — the capacity of containers of
  that size and larger a day at the intensity and what the parcels and the cargo take of it each way (above the capacity in
  red), with the parcels on the way. In the parcels window a place whose K is an item of its inventory that pulls it into
  larger containers than the rest needs gets the hint to take it out («Вынуть») with the terms whole and apart, when apart is
  sooner (`PieceRules.Split`, `Parcels.SplitHint`, `Parcels.Sizes`).
- **The route's cargo and the parcels on its way** (since 0.8.134, todo/pieces-tz.md ТК15): a new flow of a cargo route (or a
  larger one) takes only what the parcels on their way leave of the smallest container size, C(s₀) − D(s₀)
  (`ParcelMath.FreeForFlows`); more is refused «the capacity is taken by parcels till <the nearest arrival>» with the ways out —
  wait, recall a parcel, add a ship. The parcels are never recalled for it; less cargo is never checked. The capacity of a route
  opened before fleets (`LegacyPayload`, old saves) is not containers: the cargo takes it first, only the rest lies on the row
  (`Parcels.FleetFlowsT`, in every count of the parcels). The waste of stations plans by the same free capacity and, held by the
  parcels, says so; the transfers window shows it as the free payload; in the VAB the parcels are read from the last save. MCP:
  `Fleets.McpCargo` returns the refusal's text.
- **A part's piece with a resource it ships without** (since 0.8.134, the economy's answer 5 to П4): Kerbalism's Shielding of a
  cabin (the «Мокрый цех») is in the piece by presence, as on the warehouse — the VAB tooltip gives the piece without it and a
  line «с <resource> — K′» with it full.
- Maps of the ores the depots need (since 0.7.4): MetallicOre, Substrate, Minerals, Dirt, Gypsum, RareMetals, ExoticMinerals, XenonGas
  (`ResourceMaps/`, unchanged from MKS, GPL v3); Uraninite is a depot vein; RareMetals and ExoticMinerals are mined on Kerbin too.
- Rewards of depots (since 0.7.5) from the model's table (`Finance/Model.cfg`, written by `tools/gen_finance.py`), once per real
  biome of the place (a base's name does not count; the orbit of a body is one biome): the first depot of a biome off the home world
  gives funds, reputation (exactly, up to the cap) and half the science, the first survey of the biome the other half; the home
  world's surface gives nothing, its orbit only the science; the second and next depots of a biome nothing. A route to the home world
  no longer pays. The reward settings are gone from the difficulty settings. No depot at a star. Scouts are no longer offered for
  hire (the trait stays). No hopper on the home world's surface (its resources are bought in the VAB); in its orbit hoppers work.

### Fixes
- Multi-mode engines (RAPIER in its rocket mode) and parts with several engine modules wear in every mode: Kerbalism's engine
  failures counted ignitions and burn time only while the first engine module burned (since 0.7.5).
- A kerbal settled into a node is not counted as lost (no −25 % reputation); what other mods take for these «deaths» comes back exactly.
- The reputation inflow of the first year is averaged over 12 months (the colonies' equilibrium line).

Passenger routes are balanced for KSP Interstellar Extended. With stock engines long passenger routes are practically impossible.

## Requirements
- The original package is not needed: Homestead replaces its plugins (`KolonyTools.dll`, `USI_WOLF.dll`, `WOLFUI.dll`) and has models of its own.
- Recommended: KSP Interstellar Extended.
- **LauncherRating 0.2.0 or newer** (same author) for launchers with a series and the one-way route: without it (or with 0.1.x) new launchers are not taken in and no one-way route is registered; the series of launchers already known and the one-way routes already flying go on.

## Building
`tools\build.ps1 -Mod Homestead` from the KSPMods folder; the DLLs go to `GameData/Homestead/Plugins`.

## License
GPL v3, see `GPLV3.txt` and the original `License.txt`. The models and textures in `GameData/Homestead/Models` are Homestead's own, GPL v3, drawn for it: by its scripts (`tools/gen_models.py`, `gen_construction.py`) and, the buildings and the parts on ships, in the author's own Blender scripts. The models and textures of the original package are All Rights Reserved and are not used since 0.8.146.

## AI disclosure
Homestead is written together with Claude Code (Anthropic), model Claude Opus 5.5: the AI wrote the code, the author set the design, checked the architecture and tests in game.

---

# Homestead (RU)

Продолжение пакета колоний и логистики для KSP 1.12. Модели и текстуры деталей — свои (с 0.8.146), исходный пакет не нужен.

Основан на коде Robert Palmer (RoverDude), GPL v3. С оригинальными авторами не связан.

Главное отличие — пассажирские маршруты прокладываются живым полётом: самописец запоминает экипаж у терминала отправления, места маршрута — те, кто долетел работоспособным; стоимость списывается из обоих депо по экипажу, времени и массе. Корабль закрепляется за своим плечом (туда и обратно). Терминал 10 м можно развернуть в депо КЦК, тогда рейсы с КЦК и на КЦК идут через окно «Пассажирские рейсы» в космоцентре.

Имя оригинального проекта в игре не показывается: названия и описания деталей, меню деталей, окна, сообщения и настройки сложности — Homestead или просто имя вещи (депо, хоппер, маршрут, терминал); у всех деталей русские названия, у кнопки на панели свой значок. С 0.4.0 и внутренние имена: детали `Homestead_*`, модули, сценарии и настройки `Homestead_*`, ключи словаря `#LOC_Homestead_*`. Сейв или корабль 0.3.0 и старше переносится скриптом `tools/rename_save.py` (игра закрыта), иначе корабли, депо и настройки Homestead в нём пропадут.

Пассажирские маршруты сбалансированы под KSP Interstellar Extended. Со стоковыми двигателями дальние маршруты практически невозможны.

Написан в соавторстве с Claude Code (Anthropic), модель Claude Opus 5.5: код писал ИИ, автор задавал идею, проверял архитектуру и тестировал в игре.
