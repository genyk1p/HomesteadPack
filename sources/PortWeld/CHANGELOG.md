# Changelog

## 0.1.2 — 2026-11-29

- The R&D node "Meta-Materials" shows the icon "Docking port welding" in its equipment list, with what welding does (a Part
  Upgrade, nothing to buy). The tech node is set once, in that upgrade; the button reads it from there (module field
  `weldUpgrade`; `requiredTech` on the module still overrides).

## 0.1.1 — 2026-11-28

- The confirmation names resources without the grammar tag of the Russian translation («Электроэнергия», not
  «Электроэнергия^N»).

## 0.1.0 — 2026-11-28

- First version: "Weld" on every docking part without crew seats, after the tech node "Meta-Materials" (always in sandbox);
  two directly connected ports vanish, the parts behind them join flush; confirmation with what is lost; refusals with the
  reason on screen (a root port among them). Welding ported from Konstruction (GPL v3).
