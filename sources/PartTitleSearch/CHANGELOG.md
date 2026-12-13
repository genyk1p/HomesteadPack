# Changelog

## 0.1.1 — 2026-12-02

First public release.

- VAB/SPH part search by part titles only: every word of the query must be a piece of one title of the part
  (case-insensitive, ё = е); descriptions, tags and manufacturer do not count.
- The title the game shows always counts; for about 1 700 parts in `titles.tsv` (stock 1.12.5 with both expansions
  and the mods of the author's build) the English and the Russian titles count too.
- Parts with `category = none` that are listed in the table are searched too (some mods put their parts in their own
  editor tabs that way); a part not in the table with `category = none` stays out, as in stock (kerbals, the flag).

## 0.1.0 — 2026-11-09

- First version (not released): search by English and Russian titles; `category = none` stays hidden, as in stock.
