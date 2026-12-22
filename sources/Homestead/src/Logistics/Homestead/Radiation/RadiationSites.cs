using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Colonies.Core;
using Homestead.Radiation.Core;
using UnityEngine;

namespace Homestead.Radiation
{
    /// <summary>
    /// The level of a place in the game (этап 8.2, И3; РД1, РД28): a base gets it when it is founded (its point, the founding
    /// vessel's altitude), an orbital node when it gets its anchor (Б16; the worst height of its band ±2 %). Counted once and kept —
    /// never counted again; a place of an older version (no level) or counted without Kerbalism's radiation (rad_ok = False) is
    /// counted once at the first scene with Kerbalism (<see cref="CatchUp"/>). Counted always, the switch «Радиация на базах» or not.
    /// </summary>
    public static class RadiationSites
    {
        /// <summary>Moments a place is averaged over (Core/SiteLevel): ~0,1 s in the game once a founding (a far planet on an eccentric orbit somewhat more: the mean storm at more distances).</summary>
        public const int Samples = 20000;
        /// <summary>Moments of a candidate site in the «Площадки» tab (a quick look before founding).</summary>
        public const int PreviewSamples = 3000;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>No level: Kerbalism's radiation is not there (И2) — all 0, rad_ok = False, counted again later.</summary>
        static SiteRadiation NotCounted() => new SiteRadiation { Ok = false, Class = RadClass.Quiet, Ut = Planetarium.GetUniversalTime() };

        /// <summary>The level of a point on a body's surface (a base, a candidate site). Null — the count failed (logged).</summary>
        public static SiteRadiation ForSurface(CelestialBody body, double latitude, double longitude, double altitude, int samples)
        {
            if (!KerbalismRadiation.Available(out _))
                return NotCounted();
            try
            {
                var cache = new Dictionary<CelestialBody, RadBody>();
                var site = new SiteSpec
                {
                    Body = KerbalismRadiation.Body(body, cache),
                    LatitudeDeg = latitude,
                    Altitude = altitude,
                    Gamma = KerbalismRadiation.Gamma(body, Math.Max(0, altitude)),
                    LockedLongitudeDeg = LockedLongitude(body, latitude, longitude),
                };
                string seed = string.Format(Inv, "{0}|{1:F4}|{2:F4}", body.bodyName, latitude, longitude);
                return Count(site, seed, samples);
            }
            catch (Exception e)
            {
                KerbalismRadiation.CountFailed($"the level of {body?.bodyName} ({latitude:F3}, {longitude:F3})", e);
                return null;
            }
        }

        /// <summary>The level of an orbital node with this anchor (orbit radius, m): the worst of the low edge, the anchor and the
        /// high edge of its band (OrbitBand ±2 %). Null — the count failed (logged).</summary>
        public static SiteRadiation ForNode(CelestialBody body, double anchorRadius)
        {
            if (!KerbalismRadiation.Available(out _))
                return NotCounted();
            try
            {
                var cache = new Dictionary<CelestialBody, RadBody>();
                var rb = KerbalismRadiation.Body(body, cache);
                var levels = new List<SiteRadiation>();
                foreach (double r in new[] { OrbitBand.Low(anchorRadius), anchorRadius, OrbitBand.High(anchorRadius) })
                {
                    var site = new SiteSpec { Body = rb, Orbit = true, Altitude = r - body.Radius, Gamma = 1 };
                    levels.Add(Count(site, string.Format(Inv, "{0}|orbit|{1:F0}", body.bodyName, r), Samples));
                }
                return SiteLevel.Worst(levels);
            }
            catch (Exception e)
            {
                KerbalismRadiation.CountFailed($"the level of the node of {body?.bodyName} (anchor {anchorRadius:F0} m)", e);
                return null;
            }
        }

        /// <summary>The level of a low equatorial orbit at <paramref name="radius"/> (m from the body's centre): the hour on the way down to a
        /// base (the brigade's window). Null — the count failed (logged).</summary>
        public static SiteRadiation ForLowOrbit(CelestialBody body, double radius)
        {
            if (!KerbalismRadiation.Available(out _))
                return null;
            try
            {
                var site = new SiteSpec
                {
                    Body = KerbalismRadiation.Body(body, new Dictionary<CelestialBody, RadBody>()), Orbit = true, Altitude = radius - body.Radius, Gamma = 1,
                };
                return Count(site, string.Format(Inv, "{0}|low|{1:F0}", body.bodyName, radius), PreviewSamples);
            }
            catch (Exception e)
            {
                KerbalismRadiation.CountFailed($"the level of the low orbit of {body?.bodyName}", e);
                return null;
            }
        }

        static SiteRadiation Count(SiteSpec site, string seed, int samples)
        {
            var settings = KerbalismRadiation.Settings();
            var rnd = new System.Random(SiteLevel.Seed(seed));
            var r = SiteLevel.Average(site, samples, (a, b) => a + (b - a) * rnd.NextDouble(), settings);
            r.Ut = Planetarium.GetUniversalTime();
            // the save keeps only finite numbers ≥ 0 (Load refuses others): a level that is not so is a failed count, not kept
            foreach (double x in new[] { r.Background, r.Storm, r.Belt, r.Planet, r.Total, r.SigmaRegolith, r.SigmaWater })
                if (double.IsNaN(x) || double.IsInfinity(x) || x < 0)
                    throw new InvalidOperationException("a level out of range: " + r);
            return r;
        }

        /// <summary>A tidally locked moon of a planet: the point's longitude from the point under the planet, ° (it does not change);
        /// null for a turning body.</summary>
        static double? LockedLongitude(CelestialBody body, double latitude, double longitude)
        {
            var parent = body.referenceBody;
            if (!body.tidallyLocked || parent == null || parent == body || KerbalismRadiation.IsSun(parent))
                return null;
            Vector3d axis = body.RotationAxis.normalized;
            Vector3d n = (body.GetWorldSurfacePosition(latitude, longitude, 0) - body.position).normalized;
            Vector3d d = parent.position - body.position;
            Vector3d dp = (d - axis * Vector3d.Dot(d, axis)).normalized;
            Vector3d np = n - axis * Vector3d.Dot(n, axis);
            Vector3d e3 = Vector3d.Cross(axis, dp).normalized;
            return Math.Atan2(Vector3d.Dot(np, e3), Vector3d.Dot(np, dp)) * 180 / Math.PI;
        }

        /// <summary>A base just founded (BaseLocator.Commit): its level at the founding vessel's altitude.</summary>
        public static void OnFounded(BaseSite site, Vessel vessel)
        {
            var body = FlightGlobals.GetBodyByName(site.Body);
            if (body == null)
            {
                Debug.LogError($"[Homestead] radiation: base {site.Body}:{site.Name} — no body «{site.Body}», no level");
                return;
            }
            double altitude = vessel != null ? vessel.altitude : body.TerrainAltitude(site.Latitude, site.Longitude, true);
            site.Radiation = ForSurface(body, site.Latitude, site.Longitude, altitude, Samples);
            Debug.Log($"[Homestead] radiation: base {site.Body}:{site.Name} at {altitude:F0} m — {site.Radiation?.ToString() ?? "not counted"}");
        }

        /// <summary>An orbital node just anchored (founded, or an old node's first suitable connection): its level by the band.</summary>
        public static void OnAnchored(IDepot depot, CelestialBody body)
        {
            if (!(depot is Depot d) || body == null || d.AnchorRadius <= 0)
                return;
            d.Radiation = ForNode(body, d.AnchorRadius);
            Debug.Log($"[Homestead] radiation: node {d.Body}:{d.Biome}, anchor {d.AnchorRadius:F0} m — {d.Radiation?.ToString() ?? "not counted"}");
        }

        /// <summary>
        /// Once a scene (the first frame after the scenarios loaded): bases and anchored nodes without a level, or counted without
        /// Kerbalism's radiation, get it now (И3: «старая база — один раз при первой загрузке сцены с телами и Kerbalism»). A place
        /// that has a level is never counted again; only a belt place of an older version gets once its share of the time inside the
        /// belt (<see cref="NoShare"/>).
        /// </summary>
        public static void CatchUp(IRegistryCollection registry)
        {
            if (FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0)
                return;
            bool available = KerbalismRadiation.Available(out _);
            int counted = 0, failed = 0, shares = 0, sharesFailed = 0;
            foreach (var site in BasesScenario.Catalog.Bases)
            {
                string place = "base " + site.Body + ":" + site.Name;
                bool share = available && NoShare(site.Radiation);
                if (share && _mismatch.Contains(place))
                    continue;
                if (site.Radiation != null && (site.Radiation.Ok || !available) && !share)
                    continue;
                var body = FlightGlobals.GetBodyByName(site.Body);
                if (body == null)
                {
                    SkipOnce(place);
                    continue;
                }
                double altitude = body.TerrainAltitude(site.Latitude, site.Longitude, true);
                if (share)
                {
                    if (TakeShare(site.Radiation, ForSurface(body, site.Latitude, site.Longitude, altitude, Samples), place))
                        shares++;
                    else sharesFailed++;
                    continue;
                }
                site.Radiation = ForSurface(body, site.Latitude, site.Longitude, altitude, Samples);
                if (site.Radiation?.Ok == true) counted++; else failed++;
                Debug.Log($"[Homestead] radiation: base {site.Body}:{site.Name} (before levels) — {site.Radiation?.ToString() ?? "not counted"}");
            }
            if (registry != null)
                foreach (var depot in registry.GetDepots().OfType<Depot>())
                {
                    string place = "node " + depot.Body + ":" + depot.Biome;
                    bool share = available && NoShare(depot.Radiation);
                    if (share && _mismatch.Contains(place))
                        continue;
                    if (depot.AnchorRadius <= 0 || (depot.Radiation != null && (depot.Radiation.Ok || !available) && !share))
                        continue;
                    var body = FlightGlobals.GetBodyByName(depot.Body);
                    if (body == null)
                    {
                        SkipOnce(place);
                        continue;
                    }
                    if (share)
                    {
                        if (TakeShare(depot.Radiation, ForNode(body, depot.AnchorRadius), place))
                            shares++;
                        else sharesFailed++;
                        continue;
                    }
                    OnAnchored(depot, body);
                    if (depot.Radiation?.Ok == true) counted++; else failed++;
                }
            if (counted > 0 || failed > 0)
                Debug.Log($"[Homestead] radiation: {counted} place(s) of the save counted, {failed} not (bases and anchored nodes without a level; " +
                          "those not counted are tried again at the next scene)");
            if (shares > 0 || sharesFailed > 0)
                Debug.Log($"[Homestead] radiation: {shares} belt place(s) of an older version got the share of the time inside the belt (their levels stay), " +
                          $"{sharesFailed} not (tried again at the next scene, unless counted again they are not the kept level)");
        }

        /// <summary>A belt place of an older version (before 0.9.21): its share of the time inside the belt was not kept (the brigade's
        /// window needs it, SiteRadiation.AllInBelt) — counted once more; the level itself is never counted again.</summary>
        static bool NoShare(SiteRadiation r) => r != null && r.Ok && r.Class == RadClass.Belt && double.IsNaN(r.BeltShare);

        /// <summary>Takes only the share of <paramref name="again"/> (the same place counted once more); false — not counted (logged by
        /// the count; tried again at the next scene), or the count is not the kept one any more (another class, belts off by more than
        /// 5 %: Kerbalism's belts changed since — the share would not fit the kept belts; the share stays unknown, the window gives
        /// one number, not tried again this session).</summary>
        static bool TakeShare(SiteRadiation kept, SiteRadiation again, string place)
        {
            if (_mismatch.Contains(place) || again == null || !again.Ok || double.IsNaN(again.BeltShare))
                return false;
            if (again.Class != kept.Class || Math.Abs(again.Belt / kept.Belt - 1) > 0.05)
            {
                _mismatch.Add(place);
                Debug.LogWarning(string.Format(Inv, "[Homestead] radiation: {0} — counted again it is not the kept level (now {1}, kept {2}): " +
                                 "its share of the time inside the belt stays unknown, the brigade's window gives one number", place, again, kept));
                return false;
            }
            kept.BeltShare = again.BeltShare;
            Debug.Log(string.Format(Inv, "[Homestead] radiation: {0} — share of the time inside the belt {1:F3} (counted again: belts {2:G4} rad/h, kept {3:G4})",
                                    place, again.BeltShare, again.Belt, kept.Belt));
            return true;
        }

        static readonly HashSet<string> _skipped = new HashSet<string>();
        /// <summary>Places whose count again did not match the kept level (TakeShare): not counted again this session.</summary>
        static readonly HashSet<string> _mismatch = new HashSet<string>();

        static void SkipOnce(string place)
        {
            if (_skipped.Add(place))
                Debug.LogWarning($"[Homestead] radiation: {place} — its body is not in the game, no level (logged once)");
        }

        // ------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Radiation.RadiationSites)

        /// <summary>MCP: the level of a point on a body (not kept anywhere).</summary>
        public static string McpSurface(string body, double latitude, double longitude, double altitude)
        {
            var b = FlightGlobals.GetBodyByName(body);
            if (b == null)
                return "no body " + body;
            var started = Time.realtimeSinceStartup;
            var r = ForSurface(b, latitude, longitude, altitude, Samples);
            return Describe(r) + $"; locked lon {LockedLongitude(b, latitude, longitude)?.ToString("F1") ?? "—"}; {Time.realtimeSinceStartup - started:F2} s";
        }

        /// <summary>MCP: the level of a node of a body with this anchor radius (not kept anywhere).</summary>
        public static string McpNode(string body, double anchorRadius)
        {
            var b = FlightGlobals.GetBodyByName(body);
            if (b == null)
                return "no body " + body;
            var started = Time.realtimeSinceStartup;
            return Describe(ForNode(b, anchorRadius)) + $"; {Time.realtimeSinceStartup - started:F2} s";
        }

        static string Describe(SiteRadiation r) => r == null ? "failed (see KSP.log)" :
            r + string.Format(Inv, "; shares: magnetosphere {0:F3}, belt {1:F3}, sunlit {2:F3}", r.MagnetosphereShare, r.BeltShare, r.SunlitShare);

        /// <summary>MCP: the kept levels of every base and anchored node.</summary>
        public static string McpList()
        {
            var sb = new StringBuilder();
            foreach (var site in BasesScenario.Catalog.Bases)
                sb.AppendLine($"base {site.Body}:{site.Name}: {site.Radiation?.ToString() ?? "no level"}");
            var reg = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>()?.Registry;
            if (reg != null)
                foreach (var d in reg.GetDepots().OfType<Depot>().Where(x => x.AnchorRadius > 0))
                    sb.AppendLine($"node {d.Body}:{d.Biome} anchor {d.AnchorRadius:F0}: {d.Radiation?.ToString() ?? "no level"}");
            return sb.Length == 0 ? "no bases, no anchored nodes" : sb.ToString();
        }

        /// <summary>
        /// MCP (И10 (1)): the copy's radiation at a vessel now, from the live bodies (positions, turn, the solar cycle, the
        /// atmosphere), against Kerbalism's own EnvRadiation of the vessel. Storms and emitters are Kerbalism's only — check without them.
        /// </summary>
        public static string McpInstant(string vesselName)
        {
            if (!KerbalismRadiation.Available(out string why))
                return why;
            var v = FlightGlobals.Vessels.FirstOrDefault(x => x.vesselName == vesselName) ?? FlightGlobals.ActiveVessel;
            if (v == null)
                return "no vessel";
            var parts = LiveRadiation.Parts(v, v.GetWorldPos3D(), out var settings);
            double gamma = KerbalismRadiation.Gamma(v.mainBody, v.altitude);
            double copy = Math.Max(parts.Sum * gamma, settings.NominalPerHour);
            double kerbalism = KerbalismRadiation.VesselRadiation(v);
            return string.Format(Inv, "{0} at {1} {2:F0} m: copy {3:G6} rad/h (extern {4:G4}, helio {5:G4}, sun {6:G4}, inner {7:G4}, outer {8:G4}, " +
                                      "pause {9:G4}, emit {10:G4}, gamma {11:G4}, magnetosphere {12}, belt {13}); Kerbalism {14:G6} ({15:+0.00;-0.00} %); {16}",
                v.vesselName, v.mainBody.bodyName, v.altitude, copy, parts.Extern, parts.Helio, parts.Sun, parts.Inner, parts.Outer,
                parts.Pause, parts.Emit, gamma, parts.Magnetosphere, parts.Belt, kerbalism, (copy / kerbalism - 1) * 100,
                KerbalismRadiation.VesselNumbers(v));
        }
    }
}
