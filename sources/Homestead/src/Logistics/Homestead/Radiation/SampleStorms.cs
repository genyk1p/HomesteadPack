using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Passengers;
using Homestead.Radiation.Core;
using UnityEngine;

namespace Homestead.Radiation
{
    /// <summary>
    /// The storms of passenger samples (этап 8.4, И7; РД10, правка Б11): a Harmony postfix on Kerbalism's Profile.Execute(Vessel,
    /// VesselData, VesselResources, double) — the very step at which Kerbalism adds the dose, on a loaded vessel and in the background.
    /// For a vessel whose recorder carries passengers to B (PassengersScenario.Storms has its tally — set at A, taken at B) each step
    /// adds to <see cref="StormTally"/>: the storm got and the mean storm expected. At B the passengers' dose is corrected by it
    /// (Homestead_TransporterModule.CheckPassengersAtB). Without Kerbalism nothing is patched (no storms either).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class SampleStorms : MonoBehaviour
    {
        void Start()
        {
            try
            {
                var profile = AccessTools.TypeByName("KERBALISM.Profile");
                var vd = AccessTools.TypeByName("KERBALISM.VesselData");
                var resources = AccessTools.TypeByName("KERBALISM.VesselResources");
                if (profile == null || vd == null || resources == null)
                {
                    Debug.Log("[Homestead] passengers: no Kerbalism — the storms of passenger samples are not counted");
                    return;
                }
                var execute = AccessTools.Method(profile, "Execute", new[] { typeof(Vessel), vd, resources, typeof(double) });
                if (execute == null)
                {
                    Debug.LogWarning("[Homestead] passengers: Kerbalism's Profile.Execute(Vessel, VesselData, VesselResources, double) not found — " +
                                     "the storms of passenger samples are not counted (their dose is checked as Kerbalism has it)");
                    return;
                }
                new Harmony("Homestead.Radiation.SampleStorms").Patch(execute, postfix: new HarmonyMethod(typeof(SampleStorms), nameof(Postfix)));
                Patched = true;
                Debug.Log("[Homestead] passengers: the storms of passenger samples are counted (Kerbalism's Profile.Execute)");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] passengers: Kerbalism's Profile.Execute not patched — the storms of passenger samples are not counted: {e}");
            }
        }

        /// <summary>Kerbalism's step is patched: a sample's storms can be counted (else no tally is set at A — the dose at B is as
        /// Kerbalism has it).</summary>
        public static bool Patched { get; private set; }

        static void Postfix(Vessel v, object vd, double elapsed_s)
        {
            var scenario = PassengersScenario.Instance;
            if (scenario == null || scenario.Storms.Count == 0 || v == null || !scenario.Storms.TryGetValue(v.id, out var tally) || tally.Failed)
                return;
            try
            {
                Step(v, vd, elapsed_s, tally);
            }
            catch (Exception e)
            {
                // a tally with a step missing would correct the dose wrongly at B: it fails, B checks the dose as Kerbalism has it
                tally.Failed = true;
                Debug.LogError($"[Homestead] passengers: the storms of the sample of {v.vesselName} not counted — at B its passengers' dose " +
                               $"is checked as Kerbalism has it: {KerbalismRadiation.Inner(e)}");
            }
        }

        // ------------------------------------------------------------ Kerbalism's VesselData (by name, found once)

        static Type _vdType;
        static PropertyInfo _evaluated, _storm, _magnetosphere, _stormRate, _sunlight, _shielding, _habitat;
        static MethodInfo _averageHabitat;
        /// <summary>VesselData was not as expected: every tally fails at once, without looking again each step.</summary>
        static string _broken;

        static void Find(object vd)
        {
            if (_broken != null)
                throw new MissingMemberException(_broken);
            var t = vd.GetType();
            if (t == _vdType)
                return;
            _vdType = t;
            _evaluated = AccessTools.Property(t, "Evaluated");
            _storm = AccessTools.Property(t, "EnvStorm");
            _magnetosphere = AccessTools.Property(t, "EnvMagnetosphere");
            _stormRate = AccessTools.Property(t, "EnvStormRadiation");
            _sunlight = AccessTools.Property(t, "EnvSunlightFactor");
            _shielding = AccessTools.Property(t, "Shielding");
            _habitat = AccessTools.Property(t, "EnvHabitatInfo");
            _averageHabitat = _habitat == null ? null : AccessTools.Method(_habitat.PropertyType, "AverageHabitatRadiation", new[] { typeof(double) });
            if (_storm == null || _magnetosphere == null || _stormRate == null || _sunlight == null || _shielding == null || _averageHabitat == null)
            {
                _vdType = null;
                _broken = "Kerbalism's VesselData: EnvStorm, EnvMagnetosphere, EnvStormRadiation, EnvSunlightFactor, Shielding, " +
                          "EnvHabitatInfo.AverageHabitatRadiation(double) not as expected";
                throw new MissingMemberException(_broken);
            }
        }

        static void Step(Vessel v, object vd, double dt, StormTally tally)
        {
            if (vd == null || !(dt > 0))
                return;
            Find(vd);
            if (_evaluated != null && !(bool)_evaluated.GetValue(vd, null))
                return;
            bool storm = (bool)_storm.GetValue(vd, null), magnetosphere = (bool)_magnetosphere.GetValue(vd, null);
            double stormRate = (double)_stormRate.GetValue(vd, null), sunlight = (double)_sunlight.GetValue(vd, null);
            double shielding = (double)_shielding.GetValue(vd, null);
            double pass = (double)_averageHabitat.Invoke(_habitat.GetValue(vd, null), new object[] { 1.0 });
            double ts = pass * (1 - shielding) * WallShips.Acting(v).Storm;   // И7: the vessel's walls take the storm down too (И20)
            // no mean to expect (Kerbalism's radiation not readable): counting the storm got alone would erase it from the dose — fail
            double mean = magnetosphere ? 0 : MeanStormRate(v);
            if (double.IsNaN(mean))
                throw new InvalidOperationException("no mean storm: Kerbalism's radiation settings not readable (see the radiation line in KSP.log)");
            tally.Step(dt, storm, magnetosphere, storm ? stormRate : 0, mean, sunlight, ts);
        }

        // ------------------------------------------------------------ the mean storm at the vessel's distance from its star

        static RadSettings _settings;
        static float _settingsAt = -1000;
        static readonly Dictionary<string, double> _means = new Dictionary<string, double>();
        static readonly Dictionary<CelestialBody, CelestialBody> _stars = new Dictionary<CelestialBody, CelestialBody>();
        static readonly Dictionary<CelestialBody, bool> _cycles = new Dictionary<CelestialBody, bool>();

        /// <summary>The mean storm on a sunlit place at the vessel's distance from its star, rad/s (Core/StormMean; once per
        /// hundredth of an AU, Kerbalism's settings read again each minute); NaN — Kerbalism's radiation not readable.</summary>
        static double MeanStormRate(Vessel v)
        {
            if (_settings == null || Time.realtimeSinceStartup - _settingsAt > 60)
            {
                _settings = KerbalismRadiation.Available(out _) ? KerbalismRadiation.Settings() : null;
                _settingsAt = Time.realtimeSinceStartup;   // only after a read that did not throw
                _means.Clear();
            }
            if (_settings == null)
                return double.NaN;
            var star = Star(v.mainBody);
            if (star == null)
                return 0;
            if (!_cycles.TryGetValue(star, out bool cycle))
                _cycles[star] = cycle = KerbalismRadiation.Body(star, new Dictionary<CelestialBody, RadBody>()).SolarCycle > 0;
            double d = (v.GetWorldPos3D() - star.position).magnitude;
            string key = star.bodyName + "|" + Math.Round(d / _settings.Au, 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!_means.TryGetValue(key, out double mean))
                _means[key] = mean = StormMean.At(d, cycle, _settings) / 3600;
            return mean;
        }

        static CelestialBody Star(CelestialBody body)
        {
            if (body == null)
                return null;
            if (_stars.TryGetValue(body, out var star))
                return star;
            var b = body;
            for (int guard = 0; b != null && guard < 16; guard++)
            {
                if (KerbalismRadiation.IsSun(b) || b.referenceBody == null || b.referenceBody == b)
                    break;
                b = b.referenceBody;
            }
            return _stars[body] = b;
        }

        /// <summary>A vessel split (a decoupler, an undocking): if the part with the sample went to the new vessel, its tally goes
        /// with it (the tally is by vessel; docking breaks a sample by itself).</summary>
        public static void OnSplit(Vessel from, Vessel to)
        {
            var scenario = PassengersScenario.Instance;
            if (scenario == null || from == null || to == null || !scenario.Storms.TryGetValue(from.id, out var tally))
                return;
            if (!OnTheWay(to) || OnTheWay(from))
                return;
            scenario.Storms.Remove(from.id);
            scenario.Storms[to.id] = tally;
            Debug.Log($"[Homestead] passengers: the storms of the sample went with it from {from.vesselName} to {to.vesselName}");
        }

        /// <summary>The vessel carries a sample's passengers on its way to B (its recorder's sample «Out» with passengers; read from
        /// the modules of a loaded vessel or from the saved module of an unloaded one). Null — no.</summary>
        public static bool OnTheWay(Vessel v)
        {
            if (v == null)
                return false;
            if (v.loaded)
                return v.FindPartModulesImplementing<Homestead_TransporterModule>()
                    .Any(m => m != null && m.RecordsSample && m.Sample.Phase == Routes.Core.SamplePhase.Out && m.Pax.Any);
            var pv = v.protoVessel;
            if (pv == null)
                return false;
            foreach (var part in pv.protoPartSnapshots)
                foreach (var module in part.modules)
                {
                    if (module.moduleName != "Homestead_TransporterModule")
                        continue;
                    var sample = module.moduleValues?.GetNode("SAMPLE");
                    if (sample != null && sample.GetValue("phase") == Routes.Core.SamplePhase.Out.ToString()
                        && !string.IsNullOrEmpty(sample.GetValue("paxPassengers")))
                        return true;
                }
            return false;
        }

        // ------------------------------------------------------------ MCP (tests)

        /// <summary>MCP: the tallies of the samples now, «vessel: tally».</summary>
        public static string McpTallies()
        {
            var s = PassengersScenario.Instance;
            if (s == null)
                return "no scenario";
            if (s.Storms.Count == 0)
                return "none";
            var rows = new List<string>();
            foreach (var kv in s.Storms)
                rows.Add($"{FlightGlobals.FindVessel(kv.Key)?.vesselName ?? kv.Key.ToString("N")}: {kv.Value}");
            return string.Join("; ", rows.ToArray());
        }
    }
}
