using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Passengers.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// Б15: a passenger terminal is a WOLF module — its recipe (Power, pilot and medic points, Economy/Passengers.cfg) joins the
    /// depot like any converter's, and its F and Q are recorded for the node. Homestead_ConverterModule.ConnectToDepot asks
    /// <see cref="OnVessel"/> and <see cref="Refusal"/> before the depot negotiates, and <see cref="Register"/> after the vessel
    /// went into the depot.
    /// </summary>
    public static class Terminals
    {
        /// <summary>The terminals among the vessel's modules: their chosen recipe is a terminal's (TerminalSeats, TerminalInFlight).
        /// <paramref name="broken"/> — a terminal part whose recipe is not a terminal's (Economy/Passengers.cfg not applied, a
        /// hand-made option): it must not join, it would go into the node for nothing (logged).</summary>
        public static List<Homestead_RecipeOption> OnVessel(Vessel vessel, out string broken)
        {
            broken = null;
            var list = new List<Homestead_RecipeOption>();
            if (vessel == null)
                return list;
            foreach (var changer in vessel.FindPartModulesImplementing<Homestead_RecipeOptionController>())
            {
                var o = changer.SelectedOption;
                if (o != null && o.IsTerminal)
                    list.Add(o);
                else if (changer.part.FindModuleImplementing<Homestead_PassengerTerminalModule>() != null)
                {
                    Debug.LogError($"[Homestead] passengers: {changer.part.partInfo?.name} of {vessel.vesselName}: the recipe " +
                                   $"«{o?.RecipeKey ?? "none"}» is not a terminal's (Economy/Passengers.cfg not applied?) — not deployed");
                    broken = Localizer.Format("#LOC_Homestead_PAX_TERMINAL_BROKEN", changer.part.partInfo?.title);
                }
            }
            return list;
        }

        /// <summary>Why the terminals on the vessel cannot join the node <paramref name="body"/>:<paramref name="biome"/>, or null.
        /// П10, П11: a ground terminal needs the node's pad; on Kerbin a stock launch pad or runway does instead — the vessel
        /// stands at a stock site (its landedAt — that site's depot). An orbital node needs nothing more: the band is the biome
        /// check every module makes (Б16). <paramref name="vessel"/> null — a terminal deployed from a warehouse with no vessel at
        /// the node (Construction/CampDeploy, Р7): the node's pad only.</summary>
        public static string Refusal(Vessel vessel, string body, string biome)
        {
            if (!PassengersScenario.IsLoaded)
                return Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
            if (biome == "Orbit")
                return null;
            if (vessel != null && vessel.mainBody.isHomeWorld && !string.IsNullOrEmpty(vessel.landedAt))
                return null;
            string noPad = PassengersScenario.NoPadReason(body, biome);
            return noPad == null ? null : Localizer.Format("#LOC_Homestead_PAX_TERMINAL_NEEDS_PAD", $"{body}:{biome}", noPad);
        }

        /// <summary>The terminals joined the node: recorded with their F and Q. Called after Poof: a vessel still in the game
        /// (Poof failed before it went — the player may press again) records nothing, or the node's F and Q would count twice.
        /// The terminal is in the depot for good, so a record that cannot be written is an error for the log and the player.
        /// <paramref name="vessel"/> null — terminals deployed from a warehouse or an inventory (Construction/CampDeploy, Р7): no
        /// vessel went, nothing to check.</summary>
        public static void Register(Vessel vessel, string body, string biome, List<(string key, int seats, int inFlight)> terminals)
        {
            if (terminals == null || terminals.Count == 0)
                return;
            if (vessel != null && vessel.state != Vessel.State.DEAD && FlightGlobals.Vessels.Contains(vessel))
            {
                Debug.LogError($"[Homestead] passengers: {vessel.vesselName} is still in the game after joining {body}:{biome} — " +
                               $"its terminals ({string.Join(", ", terminals.Select(t => t.key).ToArray())}) not recorded");
                return;
            }
            double now = Planetarium.GetUniversalTime();
            foreach (var t in terminals)
            {
                var record = new NodeTerminal { Body = body, Biome = biome, Key = t.key, Seats = t.seats, InFlight = t.inFlight, DeployedUT = now };
                if (!PassengersScenario.AddTerminal(record))
                {
                    Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_PAX_TERMINAL_LOST", t.key, $"{body}:{biome}"));
                    continue;
                }
                Debug.Log($"[Homestead] passengers: terminal {t.key} joined {body}:{biome}: F {t.seats}, Q {t.inFlight}");
            }
            PassengersScenario.Totals(body, biome, out var f, out var q);
            Debug.Log($"[Homestead] passengers: node {body}:{biome} has F {f}, Q {q}");
            Messenger.DisplayMessage(UI.HsText.Format("#LOC_Homestead_PAX_TERMINAL_JOINED", $"{body}:{biome}", f, q));
        }
    }

    /// <summary>
    /// П12, П25, П43, П44: is a vessel «at the terminal» of its node — the check of a sample landing at a ground node, of a kerbal
    /// entering the node's roster or leaving it for a vessel, of a passenger spaceplane's landing.
    /// </summary>
    public static class TerminalLanding
    {
        /// <summary>The vessel against the node it stands in (<paramref name="body"/>:<paramref name="biome"/> — its depot «biome»).
        /// <paramref name="why"/> — the refusal for the player (null when Ok).</summary>
        public static Landing Check(Vessel vessel, string body, string biome, out string why)
        {
            why = null;
            if (!PassengersScenario.IsLoaded)
            {
                why = Localizer.Format("#LOC_Homestead_PAX_NOT_LOADED");
                return Landing.NoPad;
            }
            if (biome == "Orbit")
                return Landing.Ok;   // the band of the orbital node: already in the biome (Б16)
            bool onPad = PassengerOptions.OnPadOnly;
            var landed = vessel.situation == Vessel.Situations.LANDED || vessel.situation == Vessel.Situations.SPLASHED
                         || vessel.situation == Vessel.Situations.PRELAUNCH;
            if (!landed)
            {
                why = Localizer.Format("#LOC_Homestead_PAX_LANDING_NOT_LANDED");
                return Landing.NotLanded;
            }
            Landing result;
            double distance = double.NaN;
            if (vessel.mainBody.isHomeWorld && !string.IsNullOrEmpty(vessel.landedAt))
                result = TerminalRules.AtStockSite(onPad, vessel.landedAt);
            else
                result = TerminalRules.AtPad(onPad, PassengersScenario.ReadyPads(body, biome), vessel.latitude, vessel.longitude,
                    vessel.mainBody.Radius, out distance);
            switch (result)
            {
                case Landing.NoPad:
                    why = Localizer.Format("#LOC_Homestead_PAX_LANDING_NO_PAD", $"{body}:{biome}", PassengersScenario.NoPadReason(body, biome) ?? "");
                    break;
                case Landing.OffPad:
                    why = Localizer.Format("#LOC_Homestead_PAX_LANDING_OFF_PAD", Meters(distance));
                    break;
                case Landing.TooFar:
                    why = Localizer.Format("#LOC_Homestead_PAX_LANDING_TOO_FAR", Meters(distance));
                    break;
                case Landing.OffStockPad:
                    why = Localizer.Format("#LOC_Homestead_PAX_LANDING_OFF_STOCK_PAD");
                    break;
            }
            return result;
        }

        static string Meters(double m)
        {
            var ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            return double.IsNaN(m) ? "—" : m >= 1000
                ? UI.Core.NumberFormat.Number(m / 1000, 2, ru) + (ru ? " км" : " km")
                : UI.Core.NumberFormat.Whole(Math.Round(m), ru) + (ru ? " м" : " m");
        }

        /// <summary>MCP (tests): the active vessel against the node it stands in — «Ok» or the result and the reason.</summary>
        public static string McpCheck()
        {
            var v = FlightGlobals.ActiveVessel;
            if (v == null)
                return "no active vessel";
            var biome = Homestead_AbstractPartModule.GetVesselBiome(v);
            var r = Check(v, v.mainBody.name, biome, out var why);
            var pad = TerminalRules.Nearest(PassengersScenario.PadsOf(v.mainBody.name, biome), v.latitude, v.longitude, v.mainBody.Radius);
            string offset = "";
            if (pad != null)
            {
                TerminalRules.Offset(pad.Latitude, pad.Longitude, v.latitude, v.longitude, v.mainBody.Radius, out var n, out var e);
                offset = $"; from the pad north {n:F1} m, east {e:F1} m";
            }
            return $"{v.mainBody.name}:{biome} landedAt «{v.landedAt}» onPad {PassengerOptions.OnPadOnly}: {r}{(why != null ? " — " + why : "")}{offset}";
        }
    }

    /// <summary>П13: «Цель посадки» — a waypoint on a landing place (Construction/LandingPlaces picks it) and, if MechJeb is installed, its landing target. One such
    /// waypoint at a time: the stock custom waypoints are saved with the game and made anew at every load, so the earlier ones
    /// are found by their name (<see cref="WaypointPrefix"/>), not kept.</summary>
    public static class PadTarget
    {
        const string WaypointPrefix = "Homestead: ";

        /// <summary>Sets the target on a place of the node for <paramref name="vessel"/>; the text for the player: <paramref name="what"/> it is, where, and
        /// what was not set.</summary>
        public static string Set(Vessel vessel, string bodyName, string biome, double lat, double lon, string what)
        {
            var body = FlightGlobals.GetBodyByName(bodyName);
            if (body == null)
                return Localizer.Format("#LOC_Homestead_PAX_TARGET_NO_BODY", bodyName);
            string waypoint = null;
            try
            {
                if (ScenarioCustomWaypoints.Instance == null)
                    throw new InvalidOperationException("ScenarioCustomWaypoints is not loaded");
                var old = FinePrint.WaypointManager.Instance()?.Waypoints
                    .Where(w => w != null && w.isCustom && w.name != null && w.name.StartsWith(WaypointPrefix, StringComparison.Ordinal))
                    .ToList() ?? new List<FinePrint.Waypoint>();
                foreach (var w in old)
                    ScenarioCustomWaypoints.RemoveWaypoint(w);
                var wp = new FinePrint.Waypoint
                {
                    name = WaypointPrefix + biome,
                    celestialName = body.name,
                    latitude = lat,
                    longitude = lon,
                    altitude = 0,
                    navigationId = Guid.NewGuid(),
                };
                ScenarioCustomWaypoints.AddWaypoint(wp);
                waypoint = wp.name;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: the waypoint of {bodyName}:{biome} failed: {e}");
            }
            var mechJeb = Bases.MechJebBridge.SetLandingTarget(vessel, body, lat, lon);
            Debug.Log($"[Homestead] passengers: landing target {bodyName}:{biome} ({lat:F5}, {lon:F5}), " +
                      $"waypoint {(waypoint ?? "failed")}, MechJeb {(mechJeb == null ? "set" : "not set")}");
            var text = what + " " + Localizer.Format(mechJeb == null ? "#LOC_Homestead_PAX_TARGET_SET" : "#LOC_Homestead_PAX_TARGET_POINT", lat.ToString("F4"), lon.ToString("F4"));
            if (waypoint == null)
                text += "\n" + Localizer.Format("#LOC_Homestead_PAX_TARGET_NO_WAYPOINT");
            if (mechJeb != null)
                text += "\n" + mechJeb;
            return text;
        }
    }
}
