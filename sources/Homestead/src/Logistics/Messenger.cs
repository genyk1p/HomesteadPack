using KSP.Localization;

namespace Homestead
{
    public static class Messenger
    {
        public static string INVALID_DEPOT_PART_ATTACHMENT_MESSAGE = "#LOC_Homestead_INVALID_DEPOT_PART_ATTACHMENT_MESSAGE"; // "Depots must be detached from other Homestead parts before deployment.";
        public static string INVALID_HOPPER_PART_ATTACHMENT_MESSAGE = "#LOC_Homestead_INVALID_HOPPER_PART_ATTACHMENT_MESSAGE"; // "Hoppers must be detached from other Homestead parts before deployment.";
        public static string INVALID_SITUATION_MESSAGE = "#LOC_Homestead_INVALID_SITUATION_MESSAGE"; // "Your vessel must be landed or orbiting in order to connect to a depot.";
        /// <summary>
        /// Б16, after a refusal or a lost connection: why (by the suffix of <paramref name="biome"/> — «Orbit:Out of band» and
        /// the others; "" — the vessel is not orbiting <paramref name="bodyName"/> any more) and the node's band at that body
        /// («The band of the node at the Mun: 21.4–38.6 km, inclination up to 1°.») or, with no anchor yet, the founding
        /// conditions. Starts with a space.
        /// </summary>
        public static string OrbitRefusal(string bodyName, string biome)
        {
            try
            {
                biome = biome ?? "";
                string reason =
                    biome.EndsWith(Homestead.Colonies.Core.OrbitBand.OutOfBand) ? "#LOC_Homestead_ORBIT_REASON_OUT_OF_BAND"
                    : biome.EndsWith(Homestead.Colonies.Core.OrbitBand.NotEquatorial) ? "#LOC_Homestead_ORBIT_REASON_NOT_EQUATORIAL"
                    : biome.EndsWith(Homestead.Colonies.Core.OrbitBand.BandTooHigh) ? "#LOC_Homestead_ORBIT_REASON_BAND_TOO_HIGH"
                    : biome.EndsWith(Homestead.Colonies.Core.OrbitBand.Unknown) ? "#LOC_Homestead_ORBIT_REASON_UNKNOWN"
                    : biome.StartsWith("Orbit:Too") ? "#LOC_Homestead_ORBIT_REASON_HIGH"
                    : biome.Length == 0 || !biome.StartsWith("Orbit") ? "#LOC_Homestead_ORBIT_REASON_OTHER_BODY"
                    : null;
                string text = reason == null ? "" : " " + Localizer.Format(reason);
                var body = FlightGlobals.GetBodyByName(bodyName ?? "");
                var reg = Homestead.Routes.Fleets.Registry;
                if (body == null || reg == null)
                    return text;
                if (!reg.TryGetDepot(body.name, "Orbit", out var depot) || depot == null || depot.AnchorRadius <= 0)
                    return text + " " + Localizer.Format("#LOC_Homestead_ORBIT_BAND_FOUND");
                return text + " " + Localizer.Format("#LOC_Homestead_ORBIT_BAND", Title(body), Km(body, Homestead.Colonies.Core.OrbitBand.Low(depot.AnchorRadius)),
                    Km(body, Homestead.Colonies.Core.OrbitBand.High(depot.AnchorRadius)));
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogError("[Homestead] node band text failed: " + e);
                return "";
            }
        }

        public static string OrbitRefusal(Vessel vessel, string biome) => OrbitRefusal(vessel?.mainBody?.name, biome);

        /// <summary>Б16: «The node at the Mun takes its band from this orbit: a–b km, inclination up to 1°.»</summary>
        public static string OrbitBandAnchored(CelestialBody body, double anchorR) =>
            Localizer.Format("#LOC_Homestead_ORBIT_BAND_ANCHORED", Title(body), Km(body, Homestead.Colonies.Core.OrbitBand.Low(anchorR)),
                Km(body, Homestead.Colonies.Core.OrbitBand.High(anchorR)));

        static string Title(CelestialBody body) => Localizer.Format("<<1>>", body.displayName);

        static string Km(CelestialBody body, double r) =>
            Homestead.UI.Core.NumberFormat.Number((r - body.Radius) / 1000, 1,
                Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru"));

        public static string INVALID_ORBIT_SITUATION_MESSAGE = "#LOC_Homestead_INVALID_ORBIT_SITUATION_MESSAGE"; // "Your vessel must be in a low orbit with eccentricity below 0.1 to connect to a orbital depot.";
        public static string MISSING_DEPOT_MESSAGE = "#LOC_Homestead_MISSING_DEPOT_MESSAGE"; // "You must establish a depot in this biome first!";
        public static string MISSING_RESOURCE_MESSAGE = "#LOC_Homestead_MISSING_RESOURCE_MESSAGE"; // "Depot needs an additional ({0}) {1}.";
        public static string SUCCESSFUL_DEPLOYMENT_MESSAGE = "#LOC_Homestead_SUCCESSFUL_DEPLOYMENT_MESSAGE"; // "Your infrastructure has expanded on {0}!";

        public static readonly string RECIPE_PARSE_FAILURE_MESSAGE = "[Homestead] Error parsing recipe ingredients. Check part config.";
        public static readonly string UNKNOWN_RESOURCE_MESSAGE = "'{0}' is an unknown resource. Homestead can handle unknown resources but there may also be a typo in the part config.";

        public static readonly float SCREEN_MESSAGE_DURATION = 5f;

        static Messenger()
        {
            if (Localizer.TryGetStringByTag("#LOC_Homestead_INVALID_DEPOT_PART_ATTACHMENT_MESSAGE", out string invalidDepotMessage))
            {
                INVALID_DEPOT_PART_ATTACHMENT_MESSAGE = invalidDepotMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_INVALID_HOPPER_PART_ATTACHMENT_MESSAGE", out string invalidHopperMessage))
            {
                INVALID_HOPPER_PART_ATTACHMENT_MESSAGE = invalidHopperMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_INVALID_SITUATION_MESSAGE", out string invalidSituationMessage))
            {
                INVALID_SITUATION_MESSAGE = invalidSituationMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_INVALID_ORBIT_SITUATION_MESSAGE", out string invalidOrbitSituationMessage))
            {
                INVALID_ORBIT_SITUATION_MESSAGE = invalidOrbitSituationMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_MISSING_DEPOT_MESSAGE", out string missingDepotMessage))
            {
                MISSING_DEPOT_MESSAGE = missingDepotMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_MISSING_RESOURCE_MESSAGE", out string missingResourceMessage))
            {
                MISSING_RESOURCE_MESSAGE = missingResourceMessage;
            }
            if (Localizer.TryGetStringByTag("#LOC_Homestead_SUCCESSFUL_DEPLOYMENT_MESSAGE", out string successfulDeploymentMessage))
            {
                SUCCESSFUL_DEPLOYMENT_MESSAGE = successfulDeploymentMessage;
            }
        }

        public static void DisplayMessage(string message)
        {
            ScreenMessages.PostScreenMessage(message, SCREEN_MESSAGE_DURATION, ScreenMessageStyle.UPPER_CENTER);
        }
    }
}
