using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Colonies.Core;
using Homestead.Passengers.Core;
using Homestead.Routes;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// What a passenger pair «a surface node <-> its body's orbital node» pays for the plane change (passenger_proposals_r4.txt П14,
    /// П26; порция 5-5в): the orbital node is equatorial and any orbit through the surface end is tilted at least by its latitude.
    /// The sample pays it itself — the burned fuel counts, money does not change (П26) — so this is only said: in the routes window
    /// and when a passenger sample connects at B. Home world sites: «+X м/с до экваториальной НОО» (П14, the turn beyond the
    /// band's 1°); other bodies: the cheaper of the direct and the bi-elliptic turn a leg (the apoapsis per body from the model,
    /// Economy/Passengers.cfg PASSENGER_PLANE; a body not there turns directly).
    /// The surface end's latitude: its landing pad (П10), the Space Center, a stock site of the home world; the orbital node's
    /// radius: its anchor (Б16). Any of them unknown — nothing is said.
    /// </summary>
    public static class PlaneNote
    {
        const string NodeName = "PASSENGER_PLANE";

        static Dictionary<string, double> apoM;
        /// <summary>The PASSENGER_PLANE node is missing or doubled: a base's bi-elliptic turn cannot be told from the direct one.</summary>
        static bool apoBroken;
        static string failed;

        /// <summary>The note of the pair, one line; null — not a surface and its own orbit, or less than 1 m/s, or not known.</summary>
        public static string Of(string aBody, string aBiome, string bBody, string bBiome) => Of(aBody, aBiome, bBody, bBiome, out _);

        /// <summary>As <see cref="Of(string, string, string, string)"/>; <paramref name="why"/> — why a surface-and-its-orbit pair
        /// has no line although it should (a source not known; null — it has one, or it is another pair, or under 1 m/s).</summary>
        public static string Of(string aBody, string aBiome, string bBody, string bBiome, out string why)
        {
            why = null;
            try
            {
                bool aOrbit = aBiome == SeatRules.OrbitBiome, bOrbit = bBiome == SeatRules.OrbitBiome;
                if (aOrbit == bOrbit || (aOrbit ? aBody != bBody : bBody != aBody))
                    return null;
                string bodyName = aOrbit ? bBody : aBody, siteBiome = aOrbit ? bBiome : aBiome;
                var body = FlightGlobals.GetBodyByName(bodyName);
                double? lat = Latitude(bodyName, siteBiome);
                var reg = Fleets.Registry;
                IDepot node = null;
                why = body == null ? $"no body {bodyName}"
                    : lat == null ? $"the latitude of {bodyName}:{siteBiome} not known (no landing pad, not a stock site)"
                    : reg == null ? "no depot registry"
                    : !reg.TryGetDepot(bodyName, SeatRules.OrbitBiome, out node) || node == null ? $"no orbital node of {bodyName}"
                    : !(node.AnchorRadius > 0) ? $"the orbital node of {bodyName} has no anchor yet"
                    : null;
                if (why != null)
                    return null;
                bool ru = KSP.Localization.Localizer.CurrentLanguage?.StartsWith("ru") == true;
                string latText = UI.Core.NumberFormat.Number(Math.Abs(lat.Value), 1, ru);
                if (body.isHomeWorld)
                {
                    double dv = PlaneChange.HomeSite(body.gravParameter, node.AnchorRadius, lat.Value, OrbitBand.MaxInclinationDeg);
                    return dv < 1 ? null : Loc.T("#LOC_Homestead_PAX_PLANE_HOME", UI.Core.NumberFormat.Whole(dv, ru), latText);
                }
                double apo = ApoRadius(bodyName);
                if (apoBroken)
                {
                    // the direct turn alone would overstate a base's cost: rather nothing (logged when the table was read)
                    why = "the bi-elliptic apoapses (PASSENGER_PLANE) not read";
                    return null;
                }
                var c = PlaneChange.Base(body.gravParameter, node.AnchorRadius, apo, lat.Value, Fleets.DaySeconds);
                if (c.Best < 1)
                    return null;
                return c.BiellipticBest
                    ? Loc.T("#LOC_Homestead_PAX_PLANE_BASE_BI", UI.Core.NumberFormat.Whole(c.Best, ru), latText,
                        UI.Core.NumberFormat.Number(c.ExtraDays, 2, ru))
                    : Loc.T("#LOC_Homestead_PAX_PLANE_BASE", UI.Core.NumberFormat.Whole(c.Best, ru), latText);
            }
            catch (Exception e)
            {
                why = "failed: " + e.Message;
                // asked when the routes window is rebuilt and at a passenger sample's B: rare, but the same failure each rebuild
                // is enough once — told apart by the whole text (every null reference has the same message)
                if (failed != e.ToString())
                {
                    failed = e.ToString();
                    Debug.LogError($"[Homestead] passengers: the plane change of {aBody}:{aBiome} <-> {bBody}:{bBiome} not worked out (logged once a kind): {e}");
                }
                return null;
            }
        }

        /// <summary>The latitude of a surface passenger node, degrees: its landing pad; at the Space Center — its own; a stock
        /// site of the home world (an island's runway, a desert's pad) — the game's launch site of that name; null — not known.</summary>
        static double? Latitude(string body, string biome)
        {
            // any of them: the pads of a base are within its circle
            var pad = PassengersScenario.PadsOf(body, biome).FirstOrDefault();
            if (pad != null)
                return pad.Latitude;
            if (body != FlightGlobals.GetHomeBodyName())
                return null;
            if (biome == "KSC")
            {
                var ksc = SpaceCenter.Instance;
                if (ksc != null)
                    return ksc.Latitude;
            }
            var sites = PSystemSetup.Instance?.LaunchSites;
            if (sites == null)
                return null;
            string want = Plain(biome == "KSC" ? "LaunchPad" : biome);
            foreach (var site in sites)
            {
                if (site?.spawnPoints == null || site.spawnPoints.Length == 0 || Plain(site.name) != want)
                    continue;
                return site.spawnPoints[0].latitude;
            }
            return null;
        }

        /// <summary>A site's name without case, «_» and spaces: «Desert_Launch_Site» and the landedAt «Desert_LaunchSite» match.</summary>
        static string Plain(string s) => (s ?? "").Replace("_", "").Replace(" ", "").ToLowerInvariant();

        /// <summary>The bi-elliptic apoapsis radius of the body, m; 0 — none (the direct turn only). Read once from
        /// PASSENGER_PLANE (asked only in game scenes, after the database loaded); a missing or doubled node — logged,
        /// <see cref="apoBroken"/>.</summary>
        static double ApoRadius(string body)
        {
            if (apoM == null)
            {
                apoM = new Dictionary<string, double>();
                var nodes = GameDatabase.Instance?.GetConfigNodes(NodeName);
                apoBroken = nodes == null || nodes.Length != 1;
                if (apoBroken)
                    Debug.LogError($"[Homestead] passengers: {nodes?.Length ?? 0} {NodeName} nodes (Economy/Passengers.cfg), need one: " +
                                   "the plane change of a base's leg (other than the home world's sites) is not said");
                else
                    foreach (var n in nodes[0].GetNodes("BODY"))
                    {
                        string name = n.GetValue("name");
                        if (string.IsNullOrEmpty(name) || !double.TryParse(n.GetValue("biellipticApoKm"),
                                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double km) || !(km > 0))
                        {
                            Debug.LogError($"[Homestead] passengers: {NodeName}: a BODY «{name}» with biellipticApoKm «{n.GetValue("biellipticApoKm")}» " +
                                           "(need a name and a number above 0) — skipped: that body turns directly");
                            continue;
                        }
                        apoM[name] = km * 1000;
                    }
            }
            return apoM.TryGetValue(body, out double r) ? r : 0;
        }
    }
}
