# Monitor Filter Save

Kerbalism's vessel list (the monitor window) has vessel type filters at the bottom: probes, rovers, landers, stations, debris and so on. Kerbalism keeps them only in memory, so every game start brings back the default (only debris hidden). This mod remembers them.

- Once a second it reads the filters; when they change, it writes them to `GameData/MonitorFilterSave/PluginData/filters.cfg`.
- After a game start it puts the saved filters back as soon as Kerbalism's window exists.
- One setting for the whole install, not per save. The search text is not saved.
- Kerbalism is not patched for this: the mod reads its private fields (`UI.launcher`, `Launcher.monitor`, `Monitor.filter_types`). If a Kerbalism update renames them, the mod writes a warning to `KSP.log` and does nothing.

### Delete a vessel (since 0.2.0)

- The «Config» tab of Kerbalism's vessel panel (the monitor and the vessel window) gets a section «VESSEL» with the row «delete vessel from the game». A click asks to confirm: the vessel, where it is, who is aboard and what happens to them (missing for good, or back to the roster after the game's respawn time when «missing crews respawn» is on).
- «Delete» removes the vessel as the tracking station's «Terminate» does: the same events, the crew missing, the game saved (outside flight). No money back.
- Not for the vessel you fly, and not for a vessel loaded next to it in flight (delete it from the Space Center or the tracking station).
- A Harmony postfix after Kerbalism's `VesselConfig.Config`; if Kerbalism changes it, one warning in `KSP.log` and no section.

### Go to a vessel from the list (since 0.3.0)

- A click on the vessel type icon at the left of a row in the vessel list asks at once «Do you really want to go to the vessel …?» — Kerbalism's own question from the selected vessel's details, with its buttons: in flight «Go», «Target», «Stay», elsewhere «Go», «Stay». Before, it took two clicks: the name, then the icon in the details.
- The name still selects the vessel (its details); the icon of the vessel you fly selects it too (there is nowhere to go).
- A Harmony postfix after Kerbalism's `Monitor.Render_vessel` gives the icon of the row just added another tooltip and click; if Kerbalism changes it, one warning in `KSP.log` and the icon works as in Kerbalism.

Requirements: KSP 1.12, Kerbalism 3.43 (built against it), HarmonyKSP.

License: MIT. Author: Geny.

## AI disclosure

Written together with Claude Code (Anthropic), model Claude Opus 5.5: the AI wrote the code, the author set the idea, reviewed the design and tested in game.

---

## Кратко по-русски

Список кораблей Kerbalism запоминает фильтры по типам кораблей (зонды, роверы, мусор…) между запусками игры. Выбор пишется в `GameData/MonitorFilterSave/PluginData/filters.cfg`, после запуска возвращается сам. Одна настройка на всю игру, строка поиска не сохраняется.

С 0.2.0 во вкладке «КОНФИГ» панели корабля Kerbalism есть раздел «КОРАБЛЬ» с кнопкой «удалить корабль из игры» и окном подтверждения (как «Прекратить миссию» в станции слежения). С 0.3.0 клик по значку корабля в списке сразу спрашивает «Перейти к кораблю?» (те же кнопки, что у значка в сведениях о корабле). Нужен HarmonyKSP.

Мод написан в соавторстве с Claude Code (Anthropic, модель Claude Opus 5.5).
