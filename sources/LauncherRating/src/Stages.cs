using System;
using System.Collections.Generic;
using System.Linq;
using LauncherRating.Core;

namespace LauncherRating
{
    /// <summary>The burns of the vessel in the editor from the stock staging simulation (VesselDeltaV, the numbers of the
    /// stock Δv window), and the home world from the game.</summary>
    static class Stages
    {
        /// <summary>The burns, first to fire first; null while the stock simulation has not counted the vessel as it is now
        /// (<paramref name="fresh"/> false: the vessel changed and the simulation has not finished since — the stock keeps the
        /// stages of the vessel before the change until it has; or it is running). An empty list — counted, no engine with fuel
        /// (the stock sets IsReady only when it found engines). Isp at sea level is counted here at the home world's pressure:
        /// the stock one is at the body chosen in its Δv window. <paramref name="skipped"/> — burns with engines dropped for
        /// numbers the simulation could not give (no thrust, no Isp, NaN: an engine whose thrust needs power in flight).</summary>
        public static List<Burn> Read(ShipConstruct ship, CelestialBody home, bool fresh, out int skipped)
        {
            skipped = 0;
            var dv = ship?.vesselDeltaV;
            if (dv == null || !fresh || dv.SimulationRunning) return null;
            var burns = new List<Burn>();
            if (!dv.IsReady || dv.OperatingStageInfo == null) return burns;
            foreach (var st in dv.OperatingStageInfo.Where(s => s != null).OrderByDescending(s => s.stage))
            {
                if (st.deltaVCalcs != null && st.deltaVCalcs.Count > 0)
                {
                    foreach (var c in st.deltaVCalcs)
                        if (c != null && !Add(burns, st.stage, c.startMass, c.endMass, c.thrustVac, c.ispVAC, c.ispASL, c.activeEngines, home))
                            skipped++;
                }
                else if (st.enginesActiveInStage != null && st.enginesActiveInStage.Count > 0 &&
                         !Add(burns, st.stage, st.startMass, st.endMass, st.thrustVac, st.ispVac, st.ispASL, st.enginesActiveInStage, home))
                    skipped++;
            }
            return burns;
        }

        /// <summary>False — a burn with engines and fuel the simulation gave no usable numbers for (no thrust or Isp, not a
        /// number). A burn without fuel used (start mass = end mass: the stock's closing step of a stage) is not one.</summary>
        static bool Add(List<Burn> burns, int stage, double m0, double m1, double thrustVac, double ispVac, double stockAsl,
            List<DeltaVEngineInfo> engines, CelestialBody home)
        {
            if (!Finite(m0) || !Finite(m1)) return false;
            if (m0 <= m1) return true;   // nothing burnt
            if (!Finite(thrustVac) || !Finite(ispVac) || thrustVac <= 0 || ispVac <= 0) return false;
            double asl = SeaLevelIsp(engines, home) ?? stockAsl;
            burns.Add(new Burn
            {
                Stage = stage,
                StartMass = m0,
                EndMass = m1,
                ThrustVac = thrustVac,
                IspVac = ispVac,
                IspAsl = Finite(asl) ? asl : ispVac,
            });
            return true;
        }

        static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>Isp of the engines together at the home world's sea level, weighted by their fuel flow (thrust ÷ Isp in
        /// vacuum: the flow does not change with the air); null when not counted (no engine data).</summary>
        static double? SeaLevelIsp(List<DeltaVEngineInfo> engines, CelestialBody home)
        {
            if (engines == null || home == null) return null;
            double flow = 0, flowIsp = 0;
            foreach (var e in engines)
            {
                var m = e?.engine;
                if (m == null || e.ispVac <= 0 || e.thrustVac <= 0 || m.atmosphereCurve == null) continue;
                double isp = m.atmosphereCurve.Evaluate((float)home.atmPressureASL);
                if (m.useAtmCurveIsp && m.atmCurveIsp != null) isp *= m.atmCurveIsp.Evaluate((float)home.atmDensityASL);
                double f = e.thrustVac / e.ispVac;
                flow += f;
                flowIsp += f * isp;
            }
            return flow > 0 ? flowIsp / flow : (double?)null;
        }

        public static CelestialBody Home() => FlightGlobals.GetHomeBody();

        public static World World(CelestialBody home) => new World
        {
            Mu = home.gravParameter,
            Radius = home.Radius,
            RotationPeriod = home.rotates ? home.rotationPeriod : 0,
        };

        static readonly HashSet<string> warned = new HashSet<string>();

        /// <summary>The settings: GameData/LauncherRating/Settings.cfg (node LAUNCHER_RATING); a value missing — the default;
        /// not a number or out of its range — the default and one line in KSP.log.</summary>
        public static Settings Settings()
        {
            var s = new Settings();
            var node = GameDatabase.Instance?.GetConfigNodes("LAUNCHER_RATING")?.FirstOrDefault();
            if (node == null)
            {
                Warn("node", "no LAUNCHER_RATING node in GameData/LauncherRating/Settings.cfg — the defaults counted");
                return s;
            }
            s.OrbitAltitude = Read(node, "orbitAltitude", s.OrbitAltitude, 1, 1e8);
            s.Losses = Read(node, "losses", s.Losses, 0, 1e5);
            s.PressureFade = Read(node, "pressureFade", s.PressureFade, 0, 1e5);
            s.MinLiftoffTwr = Read(node, "minLiftoffTwr", s.MinLiftoffTwr, 0, 100);
            s.SteepTwr = Read(node, "steepTwr", s.SteepTwr, 0, 100);
            return s;
        }

        static double Read(ConfigNode node, string key, double fallback, double min, double max)
        {
            string text = node.GetValue(key);
            if (text == null) return fallback;
            if (double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
                && v >= min && v <= max)
                return v;
            Warn(key, $"Settings.cfg: {key} = «{text}» is not a number from {min} to {max} — {fallback} counted");
            return fallback;
        }

        static void Warn(string key, string text)
        {
            if (warned.Add(key)) Log.Warning(text);
        }
    }
}
