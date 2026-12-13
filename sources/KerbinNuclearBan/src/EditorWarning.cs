using System.Collections.Generic;
using KSP.Localization;
using KSP.UI.Screens;
using UnityEngine;

namespace KerbinNuclearBan
{
    /// <summary>
    /// VAB/SPH: a red box at the top while the craft carries cargo that will keep it on the ground,
    /// so no build time (Kerbal Construction Time) is spent on a vessel that will not be allowed to fly.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public class EditorWarning : MonoBehaviour
    {
        private Cargo _blocking = new Cargo();
        private string _text = "";
        private GUIStyle _style;
        private bool _dirty = true;

        private void Start()
        {
            Settings.Load();
            GameEvents.onEditorShipModified.Add(OnShipModified);
            GameEvents.onEditorLoad.Add(OnEditorLoad);
            // The game fires onEditorShipModified a frame after an inventory change (ModuleInventoryPart
            // .RequestUpdateEngineerReport); onModuleInventoryChanged is read too, so the warning does not rely on that.
            // Switching back from the crew tab covers a changed crew (the tab writes ShipConstruction.ShipManifest then).
            GameEvents.onModuleInventoryChanged.Add(OnInventoryChanged);
            GameEvents.onEditorScreenChange.Add(OnScreenChange);
        }

        private void OnDestroy()
        {
            GameEvents.onEditorShipModified.Remove(OnShipModified);
            GameEvents.onEditorLoad.Remove(OnEditorLoad);
            GameEvents.onModuleInventoryChanged.Remove(OnInventoryChanged);
            GameEvents.onEditorScreenChange.Remove(OnScreenChange);
        }

        // The events only mark the warning stale; it is rebuilt in the next Update. A kerbal's inventory reaches the
        // roster node that Cargo reads in the inventory module's own onModuleInventoryChanged handler, and GameEvents
        // call handlers newest first, so reading inside the event could see the node before that write.
        private void OnShipModified(ShipConstruct ship) => _dirty = true;

        private void OnEditorLoad(ShipConstruct ship, CraftBrowserDialog.LoadType type) => _dirty = true;

        private void OnInventoryChanged(ModuleInventoryPart inventory) => _dirty = true;

        private void OnScreenChange(EditorScreen screen) => _dirty = true;

        private void Update()
        {
            if (!_dirty)
                return;
            _dirty = false;
            try
            {
                Refresh(EditorLogic.fetch?.ship);
            }
            catch (System.Exception e)
            {
                // The last warning stays on screen; logged once per change, not every frame.
                Log.Error($"editor warning refresh failed: {e}");
            }
        }

        /// <summary>
        /// The crew assigned to the craft (the parts in the editor carry none). Not CrewAssignmentDialog.GetManifest(false):
        /// without a clone it seats the crew again into the live manifest ("[PartCrewManifest Error]: seat N ... was
        /// occupied already" in KSP.log, crew-modified events); the game itself never calls it that way.
        /// </summary>
        private static IEnumerable<ProtoCrewMember> Crew() => ShipConstruction.ShipManifest?.GetAllCrew(false);

        private void Refresh(ShipConstruct ship)
        {
            _blocking = ship == null ? new Cargo() : Cargo.Of(ship.parts, Crew()).Blocking();
            _text = _blocking.Any
                ? Localizer.Format("#KerbinNuclearBan_EditorTitle") + "\n" + _blocking.Describe(6) + "\n" + Localizer.Format("#KerbinNuclearBan_EditorHint")
                : "";
        }

        private void OnGUI()
        {
            if (!_blocking.Any)
                return;
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.UpperLeft,
                    wordWrap = true,
                    fontSize = 14,
                    padding = new RectOffset(10, 10, 8, 8),
                };
                _style.normal.textColor = new Color(1f, 0.45f, 0.4f);
            }
            float width = Mathf.Min(560f, Screen.width - 40f);
            float height = _style.CalcHeight(new GUIContent(_text), width);
            GUI.Box(new Rect((Screen.width - width) / 2f, 70f, width, height), _text, _style);
        }
    }
}
