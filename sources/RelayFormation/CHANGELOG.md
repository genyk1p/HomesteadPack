# Changelog

## 0.3.1 — unreleased

- A long tooltip stays on the screen: near an edge it moves to where there is room for it.

## 0.3.0 — unreleased

- Several planes (stage 2 of the author's plan): the field «Planes» with the angle between their nodes (empty — 180° / planes
  for a polar formation, 360° / planes for others) and the shift of the places between neighbouring planes (empty — half of
  the gap in a full plane). All planes have one altitude and one inclination; each relay goes to the plane nearest to its
  orbit, or to the one chosen by the button in its line; each plane has its own ring of places. A relay farther from its
  plane than the inclination tolerance is left out with «too far from plane N». Anchors stand in their planes; the first one
  sets the rings of the others, and an anchor of another plane off its ring makes the formation impossible (both named).
  One plane works exactly as before.
- The link at the burn (Mike S): when from the alarm to the end of a maneuver the relay seems to be behind a body from the
  home world (by the orbits, CommNet's occlusion), the relay's line and the alarm say so. Only a warning; links through other
  relays and antenna range are not counted; no warning without «require signal for control» or with a crew aboard.
- The column «Plane» of the plan (the angle to turn) is called «Turn» now; the plan has a column of the plane number.

## 0.2.0 — 2026-12-13

- Other tech trees (reported by Mike S, Gradual Progression Tech Tree): when a tree leaves the node Advanced Unmanned Tech
  without parts or drops it, the window opens with any node that has a probe core with a full SAS, and the line «Not
  available yet» names the cheapest of them. No such probes in the tree — the window is open. The stock tree is as before.
- Alarms with the stock alarm clock switched off by another mod (reported by Mike S, StockAlarmClockDisabler): the window
  sets them in Kerbal Alarm Clock, tied to the relay, stopping the time warp, and replaces its old ones there too. With
  neither clock the window says so in plain words, before and after writing.
- The message after writing no longer promises «an alarm before each» when alarms were not set.

## 0.1.0 — 2026-12-06

- First version: the window «Relay formation» in flight, the map and the Tracking Station — the relays of a body with a
  mark «in the formation» each; one circular orbit (altitude, inclination), one period (drift a year), equal gaps; for
  each relay a plane turn, two burns to the altitude, phasing in k revolutions; anchors (no engine, fuel, power or Δv),
  errors (too far from the inclination, two anchors of different periods or planes); Δv needed and on board, also for
  vessels not loaded; maneuver nodes for every relay (loaded or not) and a stock alarm before each burn; count again.
  Opens with the node Advanced Unmanned Tech. Times: the first burn an hour after the count at the soonest, burns of different
  relays at least 20 minutes apart (a taken time waits for the next pass of the burn's point of the orbit).
