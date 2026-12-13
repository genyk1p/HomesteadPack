using System;
using System.Collections.Generic;
using KSP.Localization;
using MuMech;
using SurveyedLanding.Core;

namespace SurveyedLanding
{
    /// <summary>
    /// «Land somewhere» (MechJeb's LandUntargeted) lands only in surveyed ground (the player's decision В1): a flat spot with
    /// the high-resolution altimetry and the margin around, the cheapest to reach. On a suborbital path — the nearest to where
    /// the vessel falls; from orbit — the nearest to the ground track of the next orbits (no plane change if one lies under it).
    /// </summary>
    internal static class Untargeted
    {
        internal sealed class Pick
        {
            public double Lat, Lon;
            /// <summary>From the impact point (suborbital) or from the ground track (orbit), km.</summary>
            public double Km;
            public bool Suborbital;
            /// <summary>A line more for the message (the Δv not checked), or null.</summary>
            public string Note;
        }

        /// <summary>At most this many surveyed cells nearest to the impact point / track are looked into per search.</summary>
        private const int MaxCells = 400;

        /// <summary>The spot, or null and the reason (no surveyed ground, nothing flat, too far, not enough Δv, no prediction yet).</summary>
        public static Pick Choose(Vessel vessel, MechJebCore core, out string reason)
        {
            reason = null;
            CelestialBody body = vessel.mainBody;
            if (!Survey.AnyHiRes(body))
            {
                reason = Localizer.Format("#LOC_SurveyedLanding_NoSites");
                return null;
            }
            double now = Planetarium.GetUniversalTime();
            Orbit orbit = vessel.orbit;
            bool suborbital = orbit.PeA < 0.0;
            if (!suborbital && orbit.eccentricity >= 1.0)
            {
                // A flyby: no ground track to follow (the period is infinite).
                reason = Localizer.Format("#LOC_SurveyedLanding_NoTrack");
                return null;
            }
            var refs = new List<Unit>();
            double fallSeconds = double.NaN, impactRadius = double.NaN;
            if (suborbital)
            {
                if (!Impact(vessel, core, now, out double lat, out double lon, out fallSeconds, out impactRadius, out reason))
                    return null;
                refs.Add(Unit.Of(lat, lon));
            }
            else
                Track(vessel, now, refs);

            // Suborbital: every surveyed cell (one point to measure from). Orbit: cells near the track first, then wider.
            Pick pick = null;
            bool capped = false;
            int[] radii = suborbital ? new[] { 180 } : new[] { 3, 15, 180 };
            foreach (int rows in radii)
            {
                pick = Nearest(body, refs, rows, suborbital, out bool cap);
                capped |= cap;
                if (pick != null)
                    break;
            }
            if (pick == null)
            {
                reason = capped
                    ? Localizer.Format("#LOC_SurveyedLanding_NoFlatNear", MaxCells, Fmt.Num(Settings.MaxSlope, 0))
                    : Localizer.Format("#LOC_SurveyedLanding_NoFlat", Fmt.Num(Settings.MaxSlope, 0));
                return null;
            }
            if (!suborbital)
                return pick;

            if (pick.Km > Settings.MaxDivertKm)
            {
                reason = Localizer.Format("#LOC_SurveyedLanding_TooFar", Fmt.Num(pick.Km, 0), Fmt.Num(Settings.MaxDivertKm, 0));
                return null;
            }
            // In an atmosphere the air brakes and the estimate means nothing: only the distance counts there.
            if (!body.atmosphere)
            {
                double speed = Geo.ImpactSpeed(body.gravParameter, orbit.radius, orbit.vel.magnitude, impactRadius);
                double need = (speed + Geo.DivertDv(pick.Km * 1000.0, fallSeconds)) * (1.0 + Settings.DvReserve / 100.0);
                VesselDeltaV dv = vessel.VesselDeltaV;
                // The game counts 0 also for engines it does not know (KSP Interstellar Extended's): then «not checked», said.
                bool known = dv != null && dv.IsReady && dv.TotalDeltaVActual > 0.0;
                double have = known ? dv.TotalDeltaVActual : 0.0;
                if (known && need > have)
                {
                    reason = Localizer.Format("#LOC_SurveyedLanding_NoDv", Fmt.Num(pick.Km, 1), Fmt.Num(need, 0), Fmt.Num(have, 0));
                    return null;
                }
                if (!known)
                {
                    pick.Note = Localizer.Format("#LOC_SurveyedLanding_DvUnknown", Fmt.Num(need, 0));
                    Log.Info($"{vessel.vesselName}: the game's Δv is {(dv == null ? "none" : dv.IsReady ? "0" : "not counted yet")}, " +
                             $"the divert of {pick.Km:F1} km (about {need:F0} m/s) is not checked against it");
                }
            }
            return pick;
        }

        /// <summary>Somebody's own user of MechJeb's landing prediction (it runs only while it has users).</summary>
        internal static readonly object PredictionUser = new object();
        /// <summary>The prediction modules this mod switched on, and when: switched off again after a while (Searcher).</summary>
        internal static readonly Dictionary<MechJebModuleLandingPredictions, double> PredictionsOn = new Dictionary<MechJebModuleLandingPredictions, double>();

        /// <summary>
        /// Where a suborbital vessel hits the ground, the time to it and the ground radius there. Without an atmosphere — a fall
        /// without thrust along the orbit. In an atmosphere — MechJeb's own prediction (it counts the air: the point moves by
        /// tens of km); if it has none fresh for this body yet, it is switched on and the answer is «press again».
        /// </summary>
        private static bool Impact(Vessel vessel, MechJebCore core, double now, out double lat, out double lon, out double seconds,
            out double radius, out string reason)
        {
            lat = lon = seconds = radius = double.NaN;
            reason = null;
            CelestialBody body = vessel.mainBody;
            Orbit orbit = vessel.orbit;
            if (!Fall(body, orbit, now, out lat, out lon, out seconds, out radius))
            {
                reason = Localizer.Format("#LOC_SurveyedLanding_NoImpact");
                return false;
            }
            if (!body.atmosphere)
            {
                Log.Info($"impact point of {vessel.vesselName}: a fall without air, {lat:F3}, {lon:F3} in {seconds:F0} s");
                return true;
            }

            MechJebModuleLandingAutopilot landing = core?.Landing;
            MechJebModuleLandingPredictions predictor = core?.GetComputerModule<MechJebModuleLandingPredictions>();
            ReentrySimulation.Result result = landing?.Prediction;
            bool fresh = predictor != null && predictor.Enabled && result != null && result.Outcome == ReentrySimulation.Outcome.LANDED
                         && result.Body == body && result.EndUT > now;
            if (fresh)
            {
                lat = result.EndPosition.Latitude;
                lon = result.EndPosition.Longitude;
                seconds = result.EndUT - now;
                Log.Info($"impact point of {vessel.vesselName}: MechJeb's prediction, {lat:F3}, {lon:F3} in {seconds:F0} s");
                return true;
            }
            if (predictor == null)
            {
                reason = Localizer.Format("#LOC_SurveyedLanding_NoImpact");
                return false;
            }
            predictor.Users.Add(PredictionUser);
            PredictionsOn[predictor] = UnityEngine.Time.realtimeSinceStartup;
            Log.Info($"impact point of {vessel.vesselName}: no fresh MechJeb prediction yet (outcome {result?.Outcome.ToString() ?? "none"}), switched it on");
            reason = Localizer.Format("#LOC_SurveyedLanding_PredictionWait");
            return false;
        }

        /// <summary>A fall without thrust and air along the orbit: where and when the vessel meets the ground (or the sea).</summary>
        private static bool Fall(CelestialBody body, Orbit orbit, double now, out double lat, out double lon, out double seconds, out double radius)
        {
            lat = lon = seconds = radius = double.NaN;
            double horizon = Math.Min(Math.Max(orbit.timeToPe, 0.0) + 60.0, 6.0 * 3600.0);
            double step = Math.Max(0.5, Math.Min(20.0, horizon / 2000.0));
            double prev = now;
            for (double ut = now + step; ut <= now + horizon; ut += step)
            {
                if (Below(body, orbit, now, ut))
                {
                    double lo = prev, hi = ut;
                    for (int i = 0; i < 30; i++)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (Below(body, orbit, now, mid)) hi = mid; else lo = mid;
                    }
                    Ground(body, orbit, now, hi, out lat, out lon, out radius);
                    seconds = hi - now;
                    return true;
                }
                prev = ut;
            }
            return false;
        }

        /// <summary>Is the vessel at the moment ut under the ground (or the sea) below it.</summary>
        private static bool Below(CelestialBody body, Orbit orbit, double now, double ut)
        {
            Ground(body, orbit, now, ut, out double lat, out double lon, out double groundRadius);
            return orbit.getRelativePositionAtUT(ut).magnitude <= groundRadius;
        }

        /// <summary>The point of the body under the vessel at ut (the body turned since now) and the ground radius there.</summary>
        private static void Ground(CelestialBody body, Orbit orbit, double now, double ut, out double lat, out double lon, out double groundRadius)
        {
            Vector3d world = body.position + orbit.getRelativePositionAtUT(ut).xzy;
            lat = body.GetLatitude(world);
            lon = Geo.NormLon(body.GetLongitude(world) - Turn(body, ut - now));
            double height = Terrain.Height(body, lat, lon);
            if (body.ocean)
                height = Math.Max(height, 0.0);
            groundRadius = body.Radius + height;
        }

        /// <summary>How far the body turns in the time, degrees.</summary>
        private static double Turn(CelestialBody body, double seconds) =>
            body.rotates && body.rotationPeriod > 0.0 ? seconds * 360.0 / body.rotationPeriod : 0.0;

        /// <summary>The ground track of the next orbits (<see cref="Settings.TrackOrbits"/>), 360 points per orbit.</summary>
        private static void Track(Vessel vessel, double now, List<Unit> points)
        {
            Orbit orbit = vessel.orbit;
            CelestialBody body = vessel.mainBody;
            double period = orbit.period;
            int n = (int)Math.Min(2000, Math.Max(36, Settings.TrackOrbits * 360.0));
            double span = Settings.TrackOrbits * period;
            for (int i = 0; i <= n; i++)
            {
                double ut = now + span * i / n;
                Vector3d world = body.position + orbit.getRelativePositionAtUT(ut).xzy;
                points.Add(Unit.Of(body.GetLatitude(world), Geo.NormLon(body.GetLongitude(world) - Turn(body, ut - now))));
            }
        }

        /// <summary>
        /// The flat, dry, surveyed (with the margin) spot nearest to the reference points among cells within the rows from them;
        /// null if none (capped — the search stopped at <see cref="MaxCells"/> cells). Cells nearest first, 5x5 points in each;
        /// it stops once no farther cell can hold a nearer spot.
        /// </summary>
        private static Pick Nearest(CelestialBody body, List<Unit> refs, int rows, bool suborbital, out bool capped)
        {
            capped = false;
            double[] dist = CellDistances(body, refs, rows, out double slack);
            var cells = new List<int>();
            for (int c = 0; c < dist.Length; c++)
                if (!double.IsInfinity(dist[c]))
                    cells.Add(c);
            cells.Sort((a, b) => dist[a].CompareTo(dist[b]));

            // A point of a cell is at most this much nearer than the cell's centre; slack — how much nearer the centre itself
            // may be than its counted distance (the track thinned out for the whole body).
            double halfCell = body.Radius * Geo.Rad * 0.75;
            Pick best = null;
            double bestDist = double.PositiveInfinity;
            int looked = 0;
            foreach (int c in cells)
            {
                if (dist[c] - halfCell - slack > bestDist)
                    break;
                if (looked++ >= MaxCells)
                {
                    capped = best == null;
                    break;
                }
                int ilon = c % 360, ilat = c / 360;
                double clat = Geo.CellCentreLat(ilat), clon = Geo.CellCentreLon(ilon);
                var points = new List<KeyValuePair<double, KeyValuePair<double, double>>>();
                for (int a = -2; a <= 2; a++)
                    for (int b = -2; b <= 2; b++)
                    {
                        double lat = clat + a * 0.2, lon = Geo.NormLon(clon + b * 0.2);
                        if (lat <= -89.0 || lat >= 89.0)
                            continue;
                        points.Add(new KeyValuePair<double, KeyValuePair<double, double>>(
                            MinDistance(body.Radius, Unit.Of(lat, lon), refs), new KeyValuePair<double, double>(lat, lon)));
                    }
                points.Sort((x, y) => x.Key.CompareTo(y.Key));
                foreach (var p in points)
                {
                    if (p.Key >= bestDist)
                        break;
                    double lat = p.Value.Key, lon = p.Value.Value;
                    if (Terrain.Water(body, Terrain.Height(body, lat, lon)))
                        continue;
                    if (!(Terrain.SpotSlope(body, lat, lon) <= Settings.MaxSlope))
                        continue;
                    if (!Survey.MarginSurveyed(body, lat, lon))
                        continue;
                    best = new Pick { Lat = lat, Lon = lon, Km = p.Key / 1000.0, Suborbital = suborbital };
                    bestDist = p.Key;
                    break;
                }
            }
            Log.Info($"«land somewhere» search within {rows} rows: {cells.Count} surveyed cells, looked into {Math.Min(looked, MaxCells)}, " +
                     (best != null ? $"spot {best.Km:F1} km away" : capped ? "nothing flat in the first " + MaxCells : "nothing flat"));
            return best;
        }

        private static double MinDistance(double radius, Unit point, List<Unit> refs)
        {
            double bestDot = -1.0;
            foreach (Unit r in refs)
                bestDot = Math.Max(bestDot, point.Dot(r));
            return radius * Math.Acos(Math.Max(-1.0, Math.Min(1.0, bestDot)));
        }

        /// <summary>
        /// Distance from each surveyed cell centre to the nearest reference point, m; infinity for cells without the
        /// high-resolution altimetry and for cells farther than the rows (in cells, about 1° each) from every reference point.
        /// slack — how much the counted distance may exceed the true one: half the gap between two reference points taken
        /// (thinned out for the whole body; otherwise half the gap of the track's own points, a fraction of a degree).
        /// </summary>
        private static double[] CellDistances(CelestialBody body, List<Unit> refs, int rows, out double slack)
        {
            var bestDot = new double[360 * 180];
            for (int i = 0; i < bestDot.Length; i++)
                bestDot[i] = double.NegativeInfinity;
            var covered = new bool[360 * 180];
            for (int ilat = 0; ilat < 180; ilat++)
                for (int ilon = 0; ilon < 360; ilon++)
                    covered[ilat * 360 + ilon] = Survey.HiRes(body, ilon, ilat);
            Unit[] centres = Centres();

            // The whole body against every track point would be tens of millions of products: then every n-th point (about
            // 90 of them). A cell's counted distance may then be too large by up to half the gap between two taken points —
            // the slack, which the search's early stop allows for; each spot itself is measured against every point.
            int every = rows >= 90 ? Math.Max(1, refs.Count / 90) : 1;
            slack = 0.0;
            for (int i = 0; i + every < refs.Count; i += every)
                slack = Math.Max(slack, Geo.Distance(body.Radius, refs[i], refs[i + every]) / 2.0);
            for (int i = 0; i < refs.Count; i += every)
            {
                Unit r = refs[i];
                double lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, r.Z))) / Geo.Rad;
                double lon = Math.Atan2(r.Y, r.X) / Geo.Rad;
                int row = Geo.CellLat(lat), col = Geo.CellLon(lon);
                int rowFrom = Math.Max(0, row - rows), rowTo = Math.Min(179, row + rows);
                for (int ilat = rowFrom; ilat <= rowTo; ilat++)
                {
                    // Columns as wide as the band is at its poleward edge; near a pole the whole row.
                    double edge = Math.Min(89.999, Math.Max(Math.Abs(Geo.CellCentreLat(ilat)) + 0.5, Math.Abs(lat)));
                    double cos = Math.Cos(edge * Geo.Rad);
                    bool wholeRow = rows >= 180 || cos * 180.0 <= rows;
                    int from = wholeRow ? -180 : -(int)Math.Ceiling(rows / cos);
                    int to = wholeRow ? 179 : -from;
                    for (int k = from; k <= to; k++)
                    {
                        int ilon = ((col + k) % 360 + 360) % 360;
                        int c = ilat * 360 + ilon;
                        if (!covered[c])
                            continue;
                        double dot = centres[c].Dot(r);
                        if (dot > bestDot[c])
                            bestDot[c] = dot;
                    }
                }
            }
            var dist = new double[bestDot.Length];
            for (int c = 0; c < dist.Length; c++)
                dist[c] = double.IsNegativeInfinity(bestDot[c])
                    ? double.PositiveInfinity
                    : body.Radius * Math.Acos(Math.Max(-1.0, Math.Min(1.0, bestDot[c])));
            return dist;
        }

        private static Unit[] _centres;

        /// <summary>Unit vectors of the cell centres, index lat * 360 + lon.</summary>
        private static Unit[] Centres()
        {
            if (_centres == null)
            {
                _centres = new Unit[360 * 180];
                for (int ilat = 0; ilat < 180; ilat++)
                    for (int ilon = 0; ilon < 360; ilon++)
                        _centres[ilat * 360 + ilon] = Unit.Of(Geo.CellCentreLat(ilat), Geo.CellCentreLon(ilon));
            }
            return _centres;
        }
    }
}
