using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Radiation;
using Homestead.Weather.Core;
using UnityEngine;

namespace Homestead.Weather
{
    /// <summary>The home star's cycle and Kerbalism's storm settings of the game, read once a refresh.</summary>
    public sealed class WeatherNow
    {
        public CelestialBody Star;
        /// <summary>solar_cycle, s, and solar_cycle_offset of the star (RadiationBody); no cycle — 0.</summary>
        public double Cycle, Offset;
        public StormSettings Settings;
        /// <summary>Features.SpaceWeather: Kerbalism's storms are on.</summary>
        public bool StormsOn;
        /// <summary>The «radiation» rule of Kerbalism's profile: fatal dose and the warning and danger ones, rad (read — or the stock
        /// 50, 25, 37.5 with <see cref="ThresholdsRead"/> false).</summary>
        public double Fatal = 50, Warning = 25, Danger = 37.5;
        public bool ThresholdsRead;
    }

    /// <summary>A storm Kerbalism announced at a planet (DB.storms): in progress or coming — as its messages tell it.</summary>
    public sealed class StormAt
    {
        public string Planet;
        public bool InProgress;
        /// <summary>Its start (UT) and the duration Kerbalism shows (displayed_duration, s).</summary>
        public double Start, Duration;
    }

    /// <summary>
    /// Kerbalism's space weather for the tab «Космическая погода» (todo/space-weather-tz.md): the star's cycle and the storm settings
    /// (through <see cref="KerbalismRadiation"/>), PreferencesRadiation.shieldingEfficiency, the «radiation» rule's thresholds
    /// (Profile.rules), the storms at the planets (DB.storms: StormData storm_time, storm_state, displayed_duration, display_warning)
    /// and a vessel's «warn of storms» (VesselData.cfg_storm). Reached by reflection: without Kerbalism, with its radiation off or
    /// changed — <see cref="Available"/> is false with the reason (logged once), the tab says so and hides the rest. Nothing written.
    /// </summary>
    public static class KerbalismWeather
    {
        static bool _tried;
        static string _missing;
        static PropertyInfo _prefInstance;
        static FieldInfo _shield, _storms, _sTime, _sState, _sShown, _sWarn, _cfgStorm, _rules, _ruleName, _ruleFatal, _ruleWarn, _ruleDanger;
        static PropertyInfo _simulated;
        static MethodInfo _tryVesselData;
        static readonly HashSet<string> _said = new HashSet<string>();

        static string Find()
        {
            if (_tried) return _missing;
            _tried = true;
            try
            {
                var prefs = AccessTools.TypeByName("KERBALISM.PreferencesRadiation");
                var db = AccessTools.TypeByName("KERBALISM.DB");
                var storm = AccessTools.TypeByName("KERBALISM.StormData");
                var vd = AccessTools.TypeByName("KERBALISM.VesselData");
                var profile = AccessTools.TypeByName("KERBALISM.Profile");
                var rule = AccessTools.TypeByName("KERBALISM.Rule");
                var missing = new List<string>();
                _prefInstance = prefs == null ? null : AccessTools.Property(prefs, "Instance");
                _shield = prefs == null ? null : AccessTools.Field(prefs, "shieldingEfficiency");
                _storms = db == null ? null : AccessTools.Field(db, "storms");
                // TryGetVesselData only reads (DB.KerbalismData would make a record for a vessel Kerbalism has none of)
                _tryVesselData = db == null || vd == null ? null : AccessTools.Method(db, "TryGetVesselData", new[] { typeof(Vessel), vd.MakeByRefType() });
                if (storm != null)
                {
                    _sTime = AccessTools.Field(storm, "storm_time");
                    _sState = AccessTools.Field(storm, "storm_state");
                    _sShown = AccessTools.Field(storm, "displayed_duration");
                    _sWarn = AccessTools.Field(storm, "display_warning");
                }
                _cfgStorm = vd == null ? null : AccessTools.Field(vd, "cfg_storm");
                _simulated = vd == null ? null : AccessTools.Property(vd, "IsSimulated");
                _rules = profile == null ? null : AccessTools.Field(profile, "rules");
                if (rule != null)
                {
                    _ruleName = AccessTools.Field(rule, "name");
                    _ruleFatal = AccessTools.Field(rule, "fatal_threshold");
                    _ruleWarn = AccessTools.Field(rule, "warning_threshold");
                    _ruleDanger = AccessTools.Field(rule, "danger_threshold");
                }
                if (_prefInstance == null || _shield?.FieldType != typeof(float)) missing.Add("PreferencesRadiation.shieldingEfficiency");
                if (_storms == null || !typeof(IDictionary).IsAssignableFrom(_storms.FieldType)) missing.Add("DB.storms");
                if (_sTime?.FieldType != typeof(double) || _sState?.FieldType != typeof(uint) || _sShown?.FieldType != typeof(double)
                    || _sWarn?.FieldType != typeof(bool))
                    missing.Add("StormData");
                if (_tryVesselData?.ReturnType != typeof(bool) || _cfgStorm?.FieldType != typeof(bool) || _simulated?.PropertyType != typeof(bool))
                    missing.Add("DB.TryGetVesselData / VesselData.cfg_storm, IsSimulated");
                // the thresholds only label the doses: without them the stock numbers are shown (said once in KSP.log)
                if (missing.Count > 0)
                    return _missing = "Kerbalism's space weather not as expected: " + string.Join(", ", missing.ToArray());
            }
            catch (Exception e)
            {
                return _missing = "Kerbalism's space weather not reachable: " + KerbalismRadiation.Inner(e);
            }
            return _missing = null;
        }

        static void SayOnce(string why, bool error)
        {
            if (!_said.Add(why)) return;
            if (error) Debug.LogError("[Homestead] space weather: " + why);
            else Debug.Log("[Homestead] space weather: " + why);
        }

        /// <summary>The tab can show the weather. <paramref name="why"/> — why not (logged once): no Kerbalism or its radiation off is
        /// the player's choice (a line in the log), a changed Kerbalism is an error.</summary>
        public static bool Available(out string why)
        {
            if (!KerbalismRadiation.Available(out why)) return false;
            why = Find();
            if (why != null) SayOnce(why, true);
            return why == null;
        }

        /// <summary>Why the tab shows nothing, as the player reads it (the reason of <see cref="Available"/>).</summary>
        public enum Off { NoKerbalism, RadiationOff, NotReady, Changed }

        public static Off OffOf(string why) =>
            why == "no Kerbalism" ? Off.NoKerbalism
            : why != null && why.Contains("is off") ? Off.RadiationOff
            : why != null && why.Contains("not set up yet") ? Off.NotReady
            : Off.Changed;

        /// <summary>The home star and the settings now (Available first). Throws when Kerbalism answers otherwise than expected.</summary>
        public static WeatherNow Read()
        {
            var rs = KerbalismRadiation.Settings();
            var prefs = _prefInstance.GetValue(null, null) ?? throw new InvalidOperationException("PreferencesRadiation.Instance is null");
            var w = new WeatherNow
            {
                StormsOn = rs.SpaceWeather,
                Settings = new StormSettings
                {
                    Frequency = rs.StormFrequency, AvgHours = rs.StormDurationHours, RadiationPerHour = rs.StormRadiationPerHour,
                    ShieldingEfficiency = Convert.ToDouble(_shield.GetValue(prefs)),
                },
            };
            w.Star = HomeStar();
            if (w.Star != null)
            {
                var rb = KerbalismRadiation.Body(w.Star, new Dictionary<CelestialBody, Radiation.Core.RadBody>());
                w.Cycle = rb.SolarCycle;
                w.Offset = rb.SolarCycleOffset;
            }
            ReadThresholds(w);
            return w;
        }

        /// <summary>The star the home planet goes around (Kerbalism's sun), or the root of the system.</summary>
        static CelestialBody HomeStar()
        {
            var b = FlightGlobals.GetHomeBody();
            for (int i = 0; b != null && i < 16; i++)
            {
                if (KerbalismRadiation.IsSun(b) || b.referenceBody == null || b.referenceBody == b) return b;
                b = b.referenceBody;
            }
            return b;
        }

        static void ReadThresholds(WeatherNow w)
        {
            try
            {
                if (_rules == null || _ruleName == null || _ruleFatal?.FieldType != typeof(double) || _ruleWarn?.FieldType != typeof(double)
                    || _ruleDanger?.FieldType != typeof(double))
                    throw new InvalidOperationException("Profile.rules / Rule thresholds not found");
                foreach (var r in (IEnumerable)_rules.GetValue(null) ?? new object[0])
                {
                    if ((string)_ruleName.GetValue(r) != "radiation") continue;
                    // the rule's thresholds are in its own units (rad), compared with the dose as they are (Rule.Execute)
                    double fatal = (double)_ruleFatal.GetValue(r);
                    if (!(fatal > 0))
                    {
                        SayOnce($"the «radiation» rule's fatal_threshold is {fatal} — the doses are labelled with Kerbalism's stock 25 / 37.5 / 50 rad", true);
                        return;
                    }
                    w.Fatal = fatal;
                    w.Warning = (double)_ruleWarn.GetValue(r);
                    w.Danger = (double)_ruleDanger.GetValue(r);
                    w.ThresholdsRead = true;
                    return;
                }
                SayOnce("no «radiation» rule in Kerbalism's profile — the doses are labelled with Kerbalism's stock 25 / 37.5 / 50 rad", false);
            }
            catch (Exception e)
            {
                SayOnce("the «radiation» rule's thresholds not read — the doses are labelled with Kerbalism's stock 25 / 37.5 / 50 rad: " +
                        KerbalismRadiation.Inner(e), true);
            }
        }

        /// <summary>
        /// The storms Kerbalism has at the <paramref name="planets"/> (by name) now: in progress, or coming when Kerbalism warned of it
        /// (display_warning — else its messages keep it from the player, so does the tab). The duration is the one its messages show.
        /// </summary>
        public static List<StormAt> Storms(ICollection<string> planets)
        {
            var list = new List<StormAt>();
            // null until Kerbalism's DB loaded: «no storms» would be a guess — the tab says «not read»
            var dict = _storms.GetValue(null) as IDictionary;
            if (dict == null)
            {
                SayOnce("DB.storms is null (Kerbalism's DB not loaded?) — the storms at the planets are not shown", true);
                return null;
            }
            foreach (DictionaryEntry e in dict)
            {
                string key = e.Key as string;
                if (string.IsNullOrEmpty(key) || e.Value == null) continue;
                int at = key.IndexOf('@');
                string planet = at > 0 ? key.Substring(0, at) : key;
                if (planets != null && !planets.Contains(planet)) continue;
                uint state = (uint)_sState.GetValue(e.Value);
                if (state == 0) continue;
                if (state == 1 && !(bool)_sWarn.GetValue(e.Value)) continue;
                list.Add(new StormAt
                {
                    Planet = planet, InProgress = state == 2,
                    Start = (double)_sTime.GetValue(e.Value), Duration = (double)_sShown.GetValue(e.Value),
                });
            }
            return list;
        }

        /// <summary>
        /// The crewed vessels Kerbalism will not warn of a storm (no message, no stop of the time warp). At a planet (or its moons)
        /// Kerbalism posts the planet's storm messages when any simulated vessel there has «warn of storms» on (Storm.Body_is_relevant,
        /// PostBodyMessages); between the planets — only the vessel's own (VesselData.cfg_storm, PostVesselMessages). Read only
        /// (DB.TryGetVesselData: no record made). Empty where the game keeps no vessels (the editors).
        /// </summary>
        public static List<Vessel> Unwarned()
        {
            var crewed = new List<KeyValuePair<Vessel, string>>();
            var warnedPlanets = new HashSet<string>(StringComparer.Ordinal);
            var ownOff = new HashSet<Vessel>();
            foreach (var v in FlightGlobals.Vessels)
            {
                if (v == null || v.vesselType == VesselType.Flag || v.vesselType == VesselType.SpaceObject) continue;
                var args = new object[] { v, null };
                if (!(bool)_tryVesselData.Invoke(null, args) || args[1] == null) continue;
                bool warns = (bool)_cfgStorm.GetValue(args[1]);
                string planet = v.mainBody != null ? PlanetOf(v.mainBody) : null;
                if (warns && planet != null && (bool)_simulated.GetValue(args[1], null)) warnedPlanets.Add(planet);
                if (v.vesselType == VesselType.EVA) continue;
                int crew = v.loaded ? v.GetCrewCount() : v.protoVessel?.GetVesselCrew()?.Count ?? 0;
                if (crew == 0) continue;
                crewed.Add(new KeyValuePair<Vessel, string>(v, planet));
                if (!warns) ownOff.Add(v);
            }
            return crewed.Where(kv => kv.Value != null ? !warnedPlanets.Contains(kv.Value) : ownOff.Contains(kv.Key)).Select(kv => kv.Key).ToList();
        }

        /// <summary>The planet a body belongs to (the body itself, or the planet its moon goes around), by name; null — a star.</summary>
        public static string PlanetOf(CelestialBody b)
        {
            for (int i = 0; b != null && i < 16; i++)
            {
                var parent = b.referenceBody;
                if (parent == null || parent == b) return null;   // the root star
                if (KerbalismRadiation.IsSun(b)) return null;
                if (KerbalismRadiation.IsSun(parent) || parent.referenceBody == null || parent.referenceBody == parent) return b.name;
                b = parent;
            }
            return null;
        }
    }
}
