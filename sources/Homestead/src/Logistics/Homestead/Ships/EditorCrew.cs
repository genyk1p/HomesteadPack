using System;
using KSP.UI;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// The parts and the crew of the ship as it stands in the editor now (todo/homestead-no-control-false-warning.md). The game
    /// keeps a list of its own — ShipConstruction.ShipManifest — and renews it not at every change: a part taken off and put back
    /// renews it only when the part in hand has seats itself, so a satellite put back on its rocket is not in it, and neither is
    /// its probe core. The game's own launch rebuilds the list before its tests (EditorLogic.launchVessel: the crew of the
    /// editor's crew tab, then the parts of the ship saved just now); the launch button of Homestead does the same here.
    /// The game's list itself is left as it is: nobody is seated or lost by a press of the button.
    /// </summary>
    internal static class EditorCrew
    {
        /// <summary>The list for <paramref name="ship"/>; a failure — the game's list as it is, with a line in KSP.log.</summary>
        public static VesselCrewManifest Now(ShipConstruct ship)
        {
            var kept = ShipConstruction.ShipManifest;
            try
            {
                // GetManifest — the crew tab's list, with what the player seated in it; null before the tab was ever filled
                var dialog = CrewAssignmentDialog.Instance;
                var crew = (dialog != null ? dialog.GetManifest() : null) ?? kept;
                var craft = ship.SaveShip();
                // the filter says whose crew is kept; without one the game keeps nobody's
                return crew != null ? crew.UpdateCrewForVessel(craft, p => true) : VesselCrewManifest.FromConfigNode(craft);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] ships: the parts and crew of «{ship?.shipName}» not read anew — the game's list is taken, it may be old: {e}");
                return kept;
            }
        }
    }
}
