using System;
using System.Collections.Generic;
using KSP.Localization;
using MuMech;
using SCANsat;
using SurveyedLanding.Core;

namespace SurveyedLanding
{
    /// <summary>
    /// SCANsat's survey of a body, cell by cell (1° grid). Surveyed ground for a landing is a cell with the high-resolution
    /// altimetry; for a choice by biome the cell needs the biome scan too. The home body counts as surveyed everywhere
    /// (the player's decision В2: no ban on Kerbin).
    /// </summary>
    internal static class Survey
    {
        private static int _hiRes = -1, _loRes, _biome;

        /// <summary>
        /// SCANsat's scan types are known and its data is there. If not (SCANsat changed or its scenario is missing), the mod
        /// does nothing (a warning in KSP.log once): a changed foreign mod must not stop every landing.
        /// </summary>
        public static bool Ready
        {
            get
            {
                if (_hiRes < 0)
                {
                    try
                    {
                        _hiRes = SCANUtil.GetSCANtype("AltimetryHiRes");
                        _loRes = SCANUtil.GetSCANtype("AltimetryLoRes");
                        _biome = SCANUtil.GetSCANtype("Biome");
                    }
                    catch (Exception e)
                    {
                        _hiRes = 0;
                        Log.Warning($"SCANsat has no AltimetryHiRes / AltimetryLoRes / Biome scan types, the mod does nothing: {e.Message}");
                    }
                }
                if (_hiRes <= 0)
                    return false;
                if (SCANcontroller.controller == null)
                {
                    // While a scene loads (a vessel switch too) the scenario is not there yet for a moment: not worth a warning.
                    if (FlightGlobals.ready && UnityEngine.Time.timeSinceLevelLoad > 10f)
                        Log.WarningOnce("controller", "SCANsat's scenario (SCANcontroller) is not loaded: no survey data, the ban does nothing");
                    return false;
                }
                return true;
            }
        }

        public static bool IsHome(CelestialBody body) => body != null && body == FlightGlobals.GetHomeBody();

        /// <summary>SCANsat's coverage of the body, %: high-resolution altimetry and biomes; NaN if SCANsat failed.</summary>
        public static double HiResPercent(CelestialBody body) => Percent(body, _hiRes);
        public static double BiomePercent(CelestialBody body) => Percent(body, _biome);

        private static double Percent(CelestialBody body, int type)
        {
            if (!Ready)
                return double.NaN;
            try { return SCANUtil.GetCoverage(type, body); }
            catch (Exception e)
            {
                Log.ErrorOnce("coverage", $"SCANsat coverage of {body.bodyName} failed: {e}");
                return double.NaN;
            }
        }

        public static bool HiRes(CelestialBody body, int ilon, int ilat) => IsHome(body) || SCANUtil.isCovered(ilon, ilat, body, _hiRes);
        public static bool Biome(CelestialBody body, int ilon, int ilat) => IsHome(body) || SCANUtil.isCovered(ilon, ilat, body, _biome);

        /// <summary>Every cell within <see cref="Settings.MarginKm"/> of the point has the high-resolution altimetry.</summary>
        public static bool MarginSurveyed(CelestialBody body, double lat, double lon)
        {
            if (IsHome(body))
                return true;
            foreach (KeyValuePair<int, int> cell in Geo.CellsAround(body.Radius, lat, lon, Settings.MarginKm * 1000.0))
                if (!SCANUtil.isCovered(cell.Key, cell.Value, body, _hiRes))
                    return false;
            return true;
        }

        /// <summary>
        /// Why an autopilot must not land at the point: what SCANsat survey it lacks. Null when it may: surveyed, the home body,
        /// the ban off in Settings.cfg, or SCANsat unusable.
        /// </summary>
        public static string Problem(CelestialBody body, double lat, double lon)
        {
            if (!Settings.Enabled || body == null || IsHome(body) || !Ready)
                return null;
            int ilon = Geo.CellLon(lon), ilat = Geo.CellLat(lat);
            if (!SCANUtil.isCovered(ilon, ilat, body, _hiRes))
                return Localizer.Format(SCANUtil.isCovered(ilon, ilat, body, _loRes) ? "#LOC_SurveyedLanding_TargetLoRes" : "#LOC_SurveyedLanding_TargetNoScan");
            if (!MarginSurveyed(body, lat, lon))
                return Localizer.Format("#LOC_SurveyedLanding_TargetMargin", Fmt.Num(Settings.MarginKm, 1));
            return null;
        }

        /// <summary>
        /// The problem of the place the autopilot flies to (null — none). The body is always the vessel's.
        /// - MechJeb's landing (geny false) flies to targetLatitude / targetLongitude on the vessel's body every step, whatever
        ///   targetBody says (a target set at Kerbin and flown to the Mun lands at those numbers on the Mun), also with a target
        ///   vessel: MechJeb copies a landed vessel's place into the numbers; an orbiting one it does not fly to.
        /// - «Landing (Geny)» of MechJebTweaks (geny true) flies to a target vessel on the same body where it is now, not to
        ///   MechJeb's copy (LandingPrediction.ReadTarget); a target vessel on another body is no target for it at all.
        /// onlyIfTarget — no position target, no problem (the window's warning); the ban checks the numbers anyway: MechJeb's
        /// LandAtPositionTarget flies to them with or without a target.
        /// </summary>
        public static string TargetProblem(MechJebCore core, bool onlyIfTarget, bool geny)
        {
            Vessel vessel = core?.vessel;
            MechJebModuleTargetController target = core?.Target;
            if (vessel == null || target == null)
                return null;
            if (onlyIfTarget && !target.PositionTargetExists)
                return null;
            CelestialBody body = vessel.mainBody;
            if (geny && target.Target is Vessel other && other != vessel)
                return other.mainBody == body ? Problem(body, other.latitude, other.longitude) : null;
            return Problem(body, target.targetLatitude, target.targetLongitude);
        }

        /// <summary>Where <see cref="TargetProblem"/> looks: the same point (to put back a surveyed one later).</summary>
        public static void TargetPlace(MechJebCore core, bool geny, out double lat, out double lon)
        {
            MechJebModuleTargetController target = core.Target;
            if (geny && target.Target is Vessel other && other != core.vessel && other.mainBody == core.vessel.mainBody)
            {
                lat = other.latitude;
                lon = other.longitude;
                return;
            }
            lat = target.targetLatitude;
            lon = target.targetLongitude;
        }

        /// <summary>The body has at least one cell with the high-resolution altimetry (the home body always).</summary>
        public static bool AnyHiRes(CelestialBody body)
        {
            if (IsHome(body))
                return true;
            for (int ilon = 0; ilon < 360; ilon++)
                for (int ilat = 0; ilat < 180; ilat++)
                    if (SCANUtil.isCovered(ilon, ilat, body, _hiRes))
                        return true;
            return false;
        }
    }
}
