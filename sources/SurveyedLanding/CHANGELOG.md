# Changelog

## 0.1.1 — unreleased

- The tech tree tells about the window and the ban, as MechJeb tells its own windows: a «features» part (never in the VAB,
  MechJeb's AR202 model) in unmannedTech, next to MechJeb's «Ascent, Landing, Spaceplane». Its node is `FeatureTech` of
  Settings.cfg (empty — no part; none either with the ban off). An editor filter keeps it out of the VAB part list (Filter
  Extensions would list it). The window itself stays open from the start.

## 0.1.0 — unreleased

- The window «Landing site» in MechJeb's window list: SCANsat survey of the body, biomes with surveyed ground, up to 5 flat
  spots of the chosen biome, «Set» — the spot as MechJeb's landing target.
- The ban: MechJeb's «Land at target» and MechJebTweaks' «Landing (Geny)» do not start for a target without SCANsat
  high-resolution altimetry 1 km around it; MechJeb's «Land somewhere» lands at the surveyed flat spot nearest to the impact
  point or to the ground track (in an atmosphere — from MechJeb's prediction). A target moved outside surveyed ground during a
  landing is put back. Not on the home planet, not for the Translatron's abort.
