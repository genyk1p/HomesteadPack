using System.Linq;
using Homestead.Passengers.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// Б15 (П10): the kit of prefabricated plates of one landing pad, 20 × 20 m. «Разложить площадку» at a ground node lays the pad
    /// with its centre where the kit stands and the kit's vessel goes into the node, as a WOLF module does (no streams, no crew). A
    /// ground terminal is deployed only at a node with a pad (Terminals.Refusal). One pad a node until the spaceport (п. 6) has
    /// its own round.
    /// </summary>
    public class Homestead_PadKitModule : PartModule
    {
        const string PAW_GROUP = "homestead-padkit";

        [KSPEvent(guiActive = true, guiActiveEditor = false, guiName = "#LOC_Homestead_PAX_PAD_DEPLOY",
            groupName = PAW_GROUP, groupDisplayName = "#LOC_Homestead_PAX_PAD_GROUP")]
        public void DeployPadEvent()
        {
            var why = Refusal(out var body, out var biome);
            if (why != null)
            {
                Messenger.DisplayMessage(why);
                return;
            }
            // Р6 г, Н6 (stage 7): the inventories aboard go to the node's warehouse — a place it would not take refuses
            var unload = Construction.Unloading.Plan(vessel, biome, layingPad: true);
            if (unload.Refusal != null)
            {
                Messenger.DisplayMessage(unload.Refusal);
                return;
            }
            var pad = new Pad
            {
                Body = body, Biome = biome, Latitude = vessel.latitude, Longitude = vessel.longitude,
                DeployedUT = Planetarium.GetUniversalTime(),
            };
            if (!PassengersScenario.AddPad(pad))
            {
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED"));
                return;
            }
            Debug.Log($"[Homestead] passengers: pad laid at {body}:{biome} ({pad.Latitude:F6}, {pad.Longitude:F6}) by {vessel.vesselName}");
            var name = vessel.vesselName;
            var stored = Construction.Unloading.Commit(unload);
            Poof.GoPoof(vessel);
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_PAX_PAD_LAID", $"{body}:{biome}", name));
            if (stored != null)
                Messenger.DisplayMessage(stored);
        }

        /// <summary>Why the pad cannot be laid here, or null; <paramref name="body"/>:<paramref name="biome"/> — the node.</summary>
        string Refusal(out string body, out string biome)
        {
            body = vessel.mainBody.name;
            biome = null;
            if (!PassengersScenario.IsLoaded)
                return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
            // Р6 в, Н3 (stage 7): the kit's vessel vanishes when the pad is laid — not with a part of the construction aboard (the
            // inventories go through the warehouse in DeployPadEvent, Р6 г)
            var vanish = Construction.CampSites.WouldVanish(vessel);
            if (vanish != null)
                return vanish;
            if (vessel.situation != Vessel.Situations.LANDED && vessel.situation != Vessel.Situations.PRELAUNCH)
                return Localizer.Format("#LOC_Homestead_PAX_PAD_NOT_LANDED");
            if (vessel.mainBody.isHomeWorld && !string.IsNullOrEmpty(vessel.landedAt))
                return Localizer.Format("#LOC_Homestead_PAX_PAD_STOCK_SITE");
            biome = Homestead_AbstractPartModule.GetVesselBiome(vessel);
            var registry = FindObjectOfType<Homestead_ScenarioModule>()?.Registry;
            if (registry == null || string.IsNullOrEmpty(biome) || !registry.HasEstablishedDepot(body, biome))
                return Messenger.MISSING_DEPOT_MESSAGE;
            if (PassengersScenario.PadOf(body, biome) != null)
                return Localizer.Format("#LOC_Homestead_PAX_PAD_ALREADY", $"{body}:{biome}");
            // the whole vessel goes into the node: not with crew (they would be erased) or other WOLF modules and hoppers (they
            // would vanish without joining)
            if (vessel.GetCrewCount() > 0)
                return Localizer.Format("#LOC_Homestead_PAX_PAD_CREW");
            if (vessel.FindPartModulesImplementing<Homestead_AbstractPartModule>().Any()
                || vessel.FindPartModulesImplementing<Homestead_HopperModule>().Any()
                || vessel.FindPartModulesImplementing<Homestead_PadKitModule>().Count > 1)
                return Localizer.Format("#LOC_Homestead_PAX_PAD_OTHER_PARTS");
            return null;
        }

        /// <summary>A pad kit on <paramref name="vessel"/>: the refusal of the other ways a vessel goes into a node (a module joining
        /// a depot, a depot founded, the old terminal deployed at the space center) — the kit would vanish with it; null — none.</summary>
        public static string Aboard(Vessel vessel) =>
            vessel != null && vessel.FindPartModulesImplementing<Homestead_PadKitModule>().Count > 0
                ? Localizer.Format("#LOC_Homestead_PAX_PAD_ABOARD")
                : null;

        public override string GetInfo() => UI.HsText.Format("#LOC_Homestead_PAX_PAD_INFO");
    }
}
