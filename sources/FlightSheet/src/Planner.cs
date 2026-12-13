using System;
using System.Collections.Generic;
using System.Linq;
using KERBALISM;
using KSP.Localization;

namespace FlightSheet
{
    /// <summary>One experiment in a plan: what it can still give there and how long it takes.</summary>
    internal sealed class PlanLine
    {
        public ShipExperiment Exp;
        public double Science;
        /// <summary>Data (MB) or sample (MB of sample) still to collect for that science.</summary>
        public double Data;
        /// <summary>Seconds to 90 % and to all of the science in this plan (expected, long run); 0 for instant experiments.</summary>
        public double T90, TAll;
        /// <summary>Number of subjects (biomes, belts...) the science comes from.</summary>
        public int Subjects;
        /// <summary>The sample on board is not enough for all of it: science is cut to what the sample allows.</summary>
        public bool SampleShort;
    }

    internal sealed class Plan
    {
        // Orbit plans
        public Band Band;
        /// <summary>The vessel's own orbit (Pe, Ap in m above the surface) instead of a proposed one.</summary>
        public bool Current;
        public double Pe, Ap;
        public double Inclination;
        public bool AnyInclination;

        // Landing plans
        public int Biome = -1;
        public string BiomeTitle;
        public bool North;

        public double Science;
        public double T90, TAll;
        public double Data, Sample;
        public readonly List<PlanLine> Lines = new List<PlanLine>();
        /// <summary>Science of the plan by subject (sample cut included): what another orbit adds is the science of the
        /// subjects this one does not have.</summary>
        public readonly Dictionary<SubjectData, double> Subjects = new Dictionary<SubjectData, double>();

        /// <summary>Science of the subjects <paramref name="other"/> (the current orbit) does not give.</summary>
        public double NewAgainst(Plan other)
        {
            double sum = 0.0;
            foreach (KeyValuePair<SubjectData, double> pair in Subjects)
                if (other == null || !other.Subjects.ContainsKey(pair.Key))
                    sum += pair.Value;
            return sum;
        }
    }

    /// <summary>A circular orbit to move to (the Δv advice): its plan at that height and inclination, the new science
    /// against the current orbit and the Δv of the move without the reserve.</summary>
    internal sealed class OrbitOption
    {
        public Plan Plan;
        public Band Band;
        public double Altitude, Inclination;
        public double NewScience, Dv;
    }

    /// <summary>
    /// Kerbalism picks a subject the way <c>VesselSituations.GetExperimentSituation</c> does: the first situation of the
    /// vessel the experiment knows, then (virtual biomes) the first virtual biome of the vessel the experiment knows,
    /// else the biome under the vessel. The planner replays it over places the vessel would pass.
    /// </summary>
    internal static class Planner
    {
        private struct Place
        {
            public int Biome;
            public bool North, Inner, Outer, Magneto, High;
            /// <summary>Between which altitude limits of the experiments; Alt is one altitude of the group.</summary>
            public int Step;
            public double Alt;

            public long Key => ((long)(Biome + 1) << 24) | ((long)Step << 8) | (North ? 1L : 0L) | (Inner ? 2L : 0L) | (Outer ? 4L : 0L)
                | (Magneto ? 8L : 0L) | (High ? 16L : 0L);
        }

        private static readonly Dictionary<long, SubjectData> SubjectCache = new Dictionary<long, SubjectData>();
        private static readonly Dictionary<ExperimentInfo, int> ExpIds = new Dictionary<ExperimentInfo, int>();

        public static void ClearCache()
        {
            SubjectCache.Clear();
            ExpIds.Clear();
        }

        // ------------------------------------------------------------------ orbits

        public static List<Plan> Orbits(BodyModel model, List<ShipExperiment> exps)
        {
            var result = new List<Plan>();
            if (exps.Count == 0 || model.HighMax <= model.LowMin)
                return result;

            var inclinations = new List<double> { 0.0, 90.0 };
            foreach (ShipExperiment exp in exps)
                if (exp.Where.HasIncLimit)
                {
                    double mid = 0.5 * (exp.Where.IncMin + Math.Min(exp.Where.IncMax, 180.0));
                    bool known = false;
                    foreach (double i in inclinations)
                        known |= i >= exp.Where.IncMin && i <= exp.Where.IncMax;
                    if (!known)
                        inclinations.Add(Math.Round(mid));
                }

            // The best inclination of every altitude range first (different altitudes are different choices), then the
            // second best inclinations if there are fewer ranges than places in the list. A range is a band, or a piece of
            // it between the experiments' altitude limits (Ranges).
            List<double> limits = AltitudeLimits(model, exps);
            var best = new List<Plan>();
            var spare = new List<Plan>();
            foreach (Band band in model.Bands())
            {
                // the band's ranges: the best plan of each, the other inclinations' plans with the range's index
                var bandBest = new List<Plan>();
                var bandSpare = new List<KeyValuePair<int, Plan>>();
                foreach (List<Plan> variants in Ranges(model, band, limits, inclinations, exps))
                {
                    // «any inclination» only when every inclination tried gives the same: one that gives nothing (the
                    // resource scanner wants 80–100°) is not «any»
                    bool allSame = variants.Count == inclinations.Count;
                    foreach (Plan p in variants)
                        allSame &= SameLines(p, variants[0]);
                    variants[0].AnyInclination = allSame;
                    if (!allSame)
                        for (int v = 1; v < variants.Count; v++)
                            if (!SameLines(variants[v], variants[0]))
                                bandSpare.Add(new KeyValuePair<int, Plan>(bandBest.Count, variants[v]));
                    bandBest.Add(variants[0]);
                }
                // A range whose science another range of the band gives too (at the same inclination or any — Covered) is no
                // row of its own: only neighbouring
                // ranges with the same plans are joined (Ranges), so the same orbit could come twice (the band cut at 50
                // and 200 km by the scanner, BEEP below and above it) or a part of another (BEEP alone under the scanner's
                // 50 km, under «BEEP + scanner» at 50–200) — and push another band's orbit out of the list.
                for (int i = 0; i < bandBest.Count; i++)
                    if (!Covered(bandBest[i], i, bandBest))
                        best.Add(bandBest[i]);
                // a spare also against the spares of other ranges kept before it: the same orbit at 0° comes from both sides
                // of the scanner's 50 km (BEEP alone at 0° under it and over it)
                var keptSpares = new List<KeyValuePair<int, Plan>>();
                foreach (KeyValuePair<int, Plan> s in bandSpare)
                    if (!Covered(s.Value, s.Key, bandBest, true)
                        && !keptSpares.Any(k => k.Key != s.Key && SameInclination(k.Value, s.Value) && s.Value.NewAgainst(k.Value) <= 0.005))
                    {
                        keptSpares.Add(s);
                        spare.Add(s.Value);
                    }
            }
            best.Sort(Better);
            spare.Sort(Better);
            foreach (Plan p in best)
                if (result.Count < Settings.TopOrbits)
                    result.Add(p);
            foreach (Plan p in spare)
                if (result.Count < Settings.TopOrbits)
                    result.Add(p);
            result.Sort(Better);
            return result;
        }

        /// <summary>
        /// Whether <paramref name="plan"/> (of the range <paramref name="own"/>) gives nothing another range's best plan
        /// does not: all its subjects are there, at the same inclination or at any (a plan at any inclination is not covered
        /// by one at a given inclination: it is the cheaper move — over Ike «above 200 km, any» stays beside «polar,
        /// 105–200 km», which gives it and the scanner). Of two ranges giving the same subjects the first stays. A spare plan
        /// (<paramref name="spare"/>: another inclination of its range) is weighed against the other ranges only — against
        /// its own range's best it was weighed already (Orbits: not the same lines).
        /// </summary>
        private static bool SameInclination(Plan a, Plan b) => Math.Abs(a.Inclination - b.Inclination) <= 0.5;

        private static bool Covered(Plan plan, int own, List<Plan> bests, bool spare = false)
        {
            for (int j = 0; j < bests.Count; j++)
            {
                if (j == own || plan.NewAgainst(bests[j]) > 0.005)
                    continue;
                if (!bests[j].AnyInclination && (plan.AnyInclination || !SameInclination(bests[j], plan)))
                    continue;
                // bests[j] gives all of plan: plan goes, unless it gives exactly as much and comes first (or is a spare)
                if (spare || bests[j].NewAgainst(plan) > 0.005 || j < own)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The plans of a band by altitude range, each range's plans at the inclinations with science, the best first: the
        /// band is cut at the experiments' altitude limits inside it (<see cref="Pieces"/>), each piece counted at its
        /// example height; neighbouring pieces with the same plans are one range again, counted at the example height of the
        /// whole (a band no limit cuts — at its own, as before the cut). Ranges without science are left out.
        /// </summary>
        private static List<List<Plan>> Ranges(BodyModel model, Band band, List<double> limits, List<double> incs,
            List<ShipExperiment> exps)
        {
            var ranges = new List<Band>();
            var plans = new List<List<Plan>>();
            var joined = new List<bool>();
            foreach (Band piece in Pieces(model, band, limits))
            {
                List<Plan> variants = Variants(model, piece, incs, exps);
                int last = ranges.Count - 1;
                if (last >= 0 && SameVariants(plans[last], variants))
                {
                    ranges[last].AltMax = piece.AltMax;   // pieces are copies of the band (Pieces): free to widen
                    joined[last] = true;
                    continue;
                }
                ranges.Add(piece);
                plans.Add(variants);
                joined.Add(false);
            }
            var result = new List<List<Plan>>();
            for (int i = 0; i < ranges.Count; i++)
            {
                List<Plan> variants = plans[i];
                if (variants.Count == 0)
                    continue;
                if (joined[i])
                {
                    ranges[i].AltRep = Core.Slices.Rep(ranges[i].AltMin, ranges[i].AltMax);
                    variants = Variants(model, ranges[i], incs, exps);
                    if (variants.Count == 0)
                        continue;
                }
                result.Add(variants);
            }
            return result;
        }

        /// <summary>Plans of a range at its example height at each inclination, those with science, the best first.</summary>
        private static List<Plan> Variants(BodyModel model, Band range, List<double> incs, List<ShipExperiment> exps)
        {
            var variants = new List<Plan>();
            foreach (double inc in incs)
            {
                Plan plan = Orbit(model, range, inc, exps);
                if (plan.Science > 0.01)
                    variants.Add(plan);
            }
            variants.Sort(Better);
            return variants;
        }

        /// <summary>The same plans at the same inclinations, in any order (equal science may sort either way by time).</summary>
        private static bool SameVariants(List<Plan> a, List<Plan> b)
        {
            if (a.Count != b.Count)
                return false;
            foreach (Plan pa in a)
            {
                bool found = false;
                foreach (Plan pb in b)
                    if (Math.Abs(pa.Inclination - pb.Inclination) < 0.05 && SameLines(pa, pb))
                    {
                        found = true;
                        break;
                    }
                if (!found)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Altitudes where some experiment's altitude limit switches (Kerbalism «requires» AltitudeMin/Max and
        /// AtmosphereAltMin/Max × the atmosphere's depth), sorted: inside a step between two of them every limit gives the
        /// same answer.
        /// </summary>
        private static List<double> AltitudeLimits(BodyModel model, List<ShipExperiment> exps)
        {
            var limits = new List<double>();
            double depth = model.Body.atmosphere ? model.Body.atmosphereDepth : double.NaN;
            foreach (ShipExperiment exp in exps)
            {
                Conditions c = exp.Where;
                foreach (double v in new[] { c.AltMin, c.AltMax, c.AtmAltMin * depth, c.AtmAltMax * depth })
                    if (!double.IsInfinity(v) && !double.IsNaN(v) && !limits.Contains(v))
                        limits.Add(v);
            }
            limits.Sort();
            return limits;
        }

        /// <summary>
        /// A band cut at the altitude limits inside it (Core.Slices.Edges: every limit, a narrow piece too):
        /// copies of the band with the narrower range, each with its own example height. No limit inside — the band itself.
        /// </summary>
        private static List<Band> Pieces(BodyModel model, Band band, List<double> limits)
        {
            List<double> edges = Core.Slices.Edges(band.AltMin, band.AltMax, limits);
            if (edges.Count <= 2)
                return new List<Band> { band };
            var pieces = new List<Band>(edges.Count - 1);
            for (int i = 0; i + 1 < edges.Count; i++)
                pieces.Add(new Band
                {
                    AltMin = edges[i], AltMax = edges[i + 1], AltRep = Core.Slices.Rep(edges[i], edges[i + 1]),
                    High = band.High, Inner = band.Inner, Outer = band.Outer, Magneto = band.Magneto,
                });
            return pieces;
        }

        private static Plan Orbit(BodyModel model, Band band, double inc, List<ShipExperiment> exps) =>
            Orbit(model, band, band.AltRep, inc, exps);

        private static Plan Orbit(BodyModel model, Band band, double alt, double inc, List<ShipExperiment> exps)
        {
            var plan = new Plan { Band = band, Inclination = inc };
            TrackPoint[] track = model.Track(inc);
            var alts = new double[track.Length];
            for (int i = 0; i < alts.Length; i++)
                alts[i] = alt;
            Fill(plan, model, track, alts, inc, 0.0, model.ShadowFraction(alt), exps);
            return plan;
        }

        /// <summary>
        /// Where to move to (todo/flightsheet-kerbalism-panel-tz.md, «Как считать», пп. 2–4): every band — every piece of it
        /// between the experiments' altitude limits (<see cref="Pieces"/>: an experiment that works only in a part of the band
        /// is not lost) — at its height nearest to the current orbit (<see cref="TargetAltitude"/>; circular), at the
        /// inclinations that give science — the current one, 0, 90, 180 and the limits of the experiments, — each with its
        /// plan there, the science of the subjects the current orbit does not give and the Δv of the move. Options without
        /// new science are left out. Heavy (a plan per piece and inclination over the whole ground track): only on demand.
        /// </summary>
        public static List<OrbitOption> Options(BodyModel model, List<ShipExperiment> exps, Orbit orbit, Plan current)
        {
            var result = new List<OrbitOption>();
            foreach (bool _ in OptionsSteps(model, exps, orbit, current, result)) { }
            return result;
        }

        /// <summary>How far inside an experiment's inclination limits the advice goes, degrees.</summary>
        private const double IncMargin = 1.0;

        /// <summary><see cref="Options"/> one plan at a time: a step after each plan, for a count spread over frames (the
        /// section in Kerbalism's panel). The orbit is read once, at the start.</summary>
        public static IEnumerable<bool> OptionsSteps(BodyModel model, List<ShipExperiment> exps, Orbit orbit, Plan current,
            List<OrbitOption> result)
        {
            if (exps.Count == 0 || model.HighMax <= model.LowMin || orbit == null)
                yield break;
            double curInc = orbit.inclination;
            double r = model.Radius, mu = model.Body.gravParameter, soi = model.Body.sphereOfInfluence;
            double pe = r + orbit.PeA, ap = r + orbit.ApA, argPe = orbit.argumentOfPeriapsis, mid = 0.5 * (orbit.PeA + orbit.ApA);
            var incs = new List<double> { curInc, 0.0, 90.0, 180.0 };
            // an experiment's inclination limits, a degree inside: the advice is a burn the player flies, and 79.8° after a
            // burn to the scanner's 80° gives nothing (Kerbalism tests the limits as they are)
            foreach (ShipExperiment exp in exps)
                if (exp.Where.HasIncLimit)
                {
                    double lo = exp.Where.IncMin, hi = Math.Min(exp.Where.IncMax, 180.0);
                    if (hi - lo > 2.0 * IncMargin)
                    {
                        lo += lo > 0.0 ? IncMargin : 0.0;
                        hi -= hi < 180.0 ? IncMargin : 0.0;
                    }
                    else
                        lo = hi = 0.5 * (lo + hi);
                    incs.Add(lo);
                    incs.Add(hi);
                }
            var seen = new HashSet<long>();
            List<double> limits = AltitudeLimits(model, exps);
            foreach (Band band in model.Bands())
            foreach (Band piece in Pieces(model, band, limits))
            {
                double alt = TargetAltitude(piece, mid, r);
                foreach (double inc in incs)
                {
                    double i = Math.Max(0.0, Math.Min(180.0, inc));
                    if (!seen.Add(((long)Math.Round(alt) << 12) | (long)Math.Round(i * 10.0)))
                        continue;
                    Plan plan = Orbit(model, piece, alt, i, exps);
                    double gain = plan.NewAgainst(current);
                    if (gain > 0.005)
                        result.Add(new OrbitOption
                        {
                            Plan = plan, Band = piece, Altitude = alt, Inclination = i, NewScience = gain,
                            Dv = Core.Transfer.DeltaV(mu, pe, ap, r + alt, curInc, i, argPe, soi),
                        });
                    yield return true;
                }
            }
        }

        /// <summary>Δv from the vessel's orbit to the circular orbit at <paramref name="alt"/> above the surface and
        /// inclination <paramref name="inc"/> (Core.Transfer: the turn at an apsis off the line of nodes costs more); the same
        /// function for the window and the advice.</summary>
        public static double DeltaV(BodyModel model, Orbit orbit, double alt, double inc)
        {
            double r = model.Radius;
            return Core.Transfer.DeltaV(model.Body.gravParameter, r + orbit.PeA, r + orbit.ApA, r + alt,
                orbit.inclination, inc, orbit.argumentOfPeriapsis, model.Body.sphereOfInfluence);
        }

        /// <summary>The height of a band (or a piece of it) nearest to the current orbit: the middle of Pe and Ap held inside
        /// the range, a margin off its edges (Core.Slices.Nearest: on an edge the situation or an experiment's limit is the
        /// other side's).</summary>
        public static double TargetAltitude(Band band, Orbit orbit) =>
            TargetAltitude(band, 0.5 * (orbit.PeA + orbit.ApA), orbit.referenceBody.Radius);

        /// <param name="mid">The middle of the current orbit's Pe and Ap above the surface, m.</param>
        /// <param name="radius">The body's radius, m.</param>
        public static double TargetAltitude(Band band, double mid, double radius) =>
            Core.Slices.Nearest(band.AltMin, band.AltMax, mid, radius);

        /// <summary>A piece of a band (an option of <see cref="Options"/>) inside a range of the window's list (a band, a piece
        /// or neighbouring pieces joined — <see cref="Orbits"/>; ranges are made anew by each count).</summary>
        public static bool Inside(Band piece, Band range) =>
            piece != null && range != null && piece.High == range.High
            && piece.AltMin >= range.AltMin - 1.0 && piece.AltMax <= range.AltMax + 1.0;

        /// <summary>
        /// The vessel's own orbit as it is (ellipse, inclination, argument of periapsis): what it still collects
        /// without any burn. Null for an escape trajectory.
        /// </summary>
        public static Plan Current(BodyModel model, Orbit orbit, List<ShipExperiment> exps)
        {
            double e = orbit.eccentricity;
            if (!(e < 1.0) || !(orbit.semiMajorAxis > 0.0))
                return null;
            double inc = orbit.inclination;
            var plan = new Plan
            {
                Current = true,
                Inclination = inc,
                Pe = orbit.PeA,
                Ap = orbit.ApA,
            };
            int along = Settings.TrackPointsAlong, across = Settings.TrackPointsAcross;
            var track = new TrackPoint[along * across];
            var alts = new double[track.Length];
            double a = orbit.semiMajorAxis, iRad = inc * Math.PI / 180.0, w = orbit.argumentOfPeriapsis * Math.PI / 180.0;
            int n = 0;
            for (int k = 0; k < along; k++)
            {
                // Even steps of mean anomaly are even steps of time.
                double m = 2.0 * Math.PI * (k + 0.5) / along;
                double ecc = m;
                for (int it = 0; it < 30; it++)
                    ecc -= (ecc - e * Math.Sin(ecc) - m) / (1.0 - e * Math.Cos(ecc));
                double nu = 2.0 * Math.Atan2(Math.Sqrt(1.0 + e) * Math.Sin(ecc / 2.0), Math.Sqrt(1.0 - e) * Math.Cos(ecc / 2.0));
                double alt = a * (1.0 - e * Math.Cos(ecc)) - model.Radius;
                double u = w + nu;
                double lat = Math.Asin(Math.Sin(iRad) * Math.Sin(u)) * 180.0 / Math.PI;
                double lonTrack = Math.Atan2(Math.Cos(iRad) * Math.Sin(u), Math.Cos(u)) * 180.0 / Math.PI;
                for (int j = 0; j < across; j++)
                {
                    double lon = (lonTrack + 360.0 * (j + 0.5) / across + 540.0) % 360.0 - 180.0;
                    alts[n] = alt;
                    track[n++] = model.Point(lat, lon);
                }
            }
            Fill(plan, model, track, alts, inc, e, model.ShadowFraction(a - model.Radius), exps);
            return plan;
        }

        /// <summary>
        /// Science and times along a ground track. Points are grouped into kinds of place (biome, hemisphere, belts,
        /// low/high space, and between which altitude limits of the experiments the point is), each kind with its
        /// share of time.
        /// </summary>
        private static void Fill(Plan plan, BodyModel model, TrackPoint[] track, double[] alts, double inc, double ecc,
            double shadow, List<ShipExperiment> exps)
        {
            List<double> steps = AltitudeLimits(model, exps);
            double depth = model.Body.atmosphere ? model.Body.atmosphereDepth : double.NaN;

            var places = new Dictionary<long, KeyValuePair<Place, int>>();
            for (int i = 0; i < track.Length; i++)
            {
                TrackPoint pt = track[i];
                double alt = alts[i];
                model.Field((model.Radius + alt) / model.Radius, pt.SinMagLat, Math.Sin(pt.Lat * Math.PI / 180.0), out bool inner, out bool outer, out bool magneto);
                int step = 0;
                while (step < steps.Count && steps[step] < alt)
                    step++;
                // Kerbalism: in space the hemisphere is "latitude > 0".
                var place = new Place
                {
                    Biome = pt.Biome, North = pt.Lat > 0.0, Inner = inner, Outer = outer, Magneto = magneto,
                    High = alt > model.Threshold, Step = step, Alt = alt,
                };
                long key = place.Key;
                places[key] = places.TryGetValue(key, out KeyValuePair<Place, int> had)
                    ? new KeyValuePair<Place, int>(had.Key, had.Value + 1)
                    : new KeyValuePair<Place, int>(place, 1);
            }
            double total = track.Length;
            var low = new[] { ScienceSituation.InSpaceLow, ScienceSituation.Space, ScienceSituation.BodyGlobal };
            var high = new[] { ScienceSituation.InSpaceHigh, ScienceSituation.Space, ScienceSituation.BodyGlobal };

            foreach (ShipExperiment exp in exps)
            {
                Conditions w = exp.Where;
                if (inc < w.IncMin || inc > w.IncMax || ecc < w.EccMin || ecc > w.EccMax)
                    continue;
                double rateFactor = (w.NeedShadow ? shadow : 1.0) * (w.NeedSunlight ? 1.0 - shadow : 1.0);
                if (rateFactor <= 0.0)
                    continue;
                bool atmLimit = !double.IsInfinity(w.AtmAltMin) || !double.IsInfinity(w.AtmAltMax);

                var shares = new Dictionary<SubjectData, double>();
                foreach (KeyValuePair<Place, int> pair in places.Values)
                {
                    Place p = pair.Key;
                    if (w.NeedInner && !p.Inner || w.NeedOuter && !p.Outer || w.NeedAnyBelt && !(p.Inner || p.Outer) || w.NeedMagnetosphere && !p.Magneto)
                        continue;
                    if (p.Alt < w.AltMin || p.Alt > w.AltMax)
                        continue;
                    if (atmLimit)
                    {
                        double atmAlt = p.Alt / depth;   // NaN without an atmosphere: Kerbalism fails the test then too
                        if (!(atmAlt >= w.AtmAltMin && atmAlt <= w.AtmAltMax))
                            continue;
                    }
                    SubjectData subject = Resolve(model, exp.Info, p.High ? high : low, p, space: true);
                    if (subject == null)
                        continue;
                    shares[subject] = (shares.TryGetValue(subject, out double s) ? s : 0.0) + pair.Value / total;
                }
                AddLine(plan, exp, shares, rateFactor);
            }
            Finish(plan);
        }

        // ------------------------------------------------------------------ landing

        /// <summary>
        /// Landing in one biome. The hemisphere is "northern": Kerbalism 3.43 tests <c>(latitude + 270) % 90 > 0</c> for
        /// a landed vessel, which is true at any latitude but exactly 0 and ±90 (so landed is always north there).
        /// </summary>
        public static Plan Landing(BodyModel model, int biome, List<ShipExperiment> exps)
        {
            var plan = new Plan { Biome = biome, BiomeTitle = model.BiomeTitle(biome), North = true };
            var situations = new[] { ScienceSituation.SrfLanded, ScienceSituation.Surface, ScienceSituation.BodyGlobal };
            var place = new Place { Biome = biome, North = true };
            foreach (ShipExperiment exp in exps)
            {
                Conditions w = exp.Where;
                // Orbit limits, belts and altitude above 0 do not happen on the ground.
                if (w.HasIncLimit || w.EccMin > 0.0 || w.NeedInner || w.NeedOuter || w.NeedAnyBelt || w.NeedMagnetosphere)
                    continue;
                if (0.0 < w.AltMin || 0.0 > w.AltMax)
                    continue;
                if (!double.IsInfinity(w.AtmAltMin) || !double.IsInfinity(w.AtmAltMax))
                {
                    if (!model.Body.atmosphere || 0.0 < w.AtmAltMin || 0.0 > w.AtmAltMax)
                        continue;
                }
                double rateFactor = (w.NeedShadow ? 0.5 : 1.0) * (w.NeedSunlight ? 0.5 : 1.0);
                SubjectData subject = Resolve(model, exp.Info, situations, place, space: false);
                if (subject == null)
                    continue;
                AddLine(plan, exp, new Dictionary<SubjectData, double> { { subject, 1.0 } }, rateFactor);
            }
            Finish(plan);
            return plan;
        }

        // ------------------------------------------------------------------ common

        private static SubjectData Resolve(BodyModel model, ExperimentInfo info, ScienceSituation[] situations, Place place, bool space)
        {
            ScienceSituation situation = ScienceSituation.None;
            foreach (ScienceSituation s in situations)
                if (s.IsAvailableForExperiment(info))
                {
                    situation = s;
                    break;
                }
            if (situation == ScienceSituation.None)
                return null;

            int biome;
            if (situation.IsVirtualBiomesRelevantForExperiment(info))
            {
                // Order of the vessel's virtual biomes in Kerbalism (storms are not planned: they come when they come).
                biome = -1;
                if (space && place.Inner && info.VirtualBiomes.Contains(VirtualBiome.InnerBelt))
                    biome = (int)VirtualBiome.InnerBelt;
                else if (space && !place.Inner && place.Outer && info.VirtualBiomes.Contains(VirtualBiome.OuterBelt))
                    biome = (int)VirtualBiome.OuterBelt;
                else if (space && place.Magneto && info.VirtualBiomes.Contains(VirtualBiome.Magnetosphere))
                    biome = (int)VirtualBiome.Magnetosphere;
                else if (place.North && info.VirtualBiomes.Contains(VirtualBiome.NorthernHemisphere))
                    biome = (int)VirtualBiome.NorthernHemisphere;
                else if (!place.North && info.VirtualBiomes.Contains(VirtualBiome.SouthernHemisphere))
                    biome = (int)VirtualBiome.SouthernHemisphere;
                else if (info.VirtualBiomes.Contains(VirtualBiome.NoBiome))
                    biome = (int)VirtualBiome.NoBiome;
                if (biome < 0)
                    return null;
            }
            else if (situation.IsBodyBiomesRelevantForExperiment(info))
            {
                if (!model.HasBiomes || place.Biome < 0)
                    return null;
                biome = place.Biome;
            }
            else
                biome = -1;

            if (!ExpIds.TryGetValue(info, out int expId))
                ExpIds[info] = expId = ExpIds.Count;
            long key = ((long)expId << 40) | ((long)model.Index << 24) | ((long)(byte)situation << 16) | (long)(biome + 1);
            if (SubjectCache.TryGetValue(key, out SubjectData cached))
                return cached;
            SubjectData subject = ScienceDB.GetSubjectData(info, new Situation(model.Index, situation, biome));
            SubjectCache[key] = subject;
            return subject;
        }

        /// <summary>
        /// Science and time of one experiment from the time shares of its subjects. A subject seen a share f of the
        /// time fills at rate x f: all subjects fill together, the rarest one decides the full time.
        /// </summary>
        private static void AddLine(Plan plan, ShipExperiment exp, Dictionary<SubjectData, double> shares, double rateFactor)
        {
            var items = new List<KeyValuePair<double, double>>();   // (time, science)
            var subjects = new List<KeyValuePair<SubjectData, double>>();
            double science = 0.0, data = 0.0;
            foreach (KeyValuePair<SubjectData, double> pair in shares)
            {
                SubjectData subject = pair.Key;
                double left = subject.ScienceRemainingToCollect;
                if (left <= 0.005 || subject.SciencePerMB <= 0.0 || pair.Value <= 0.0)
                    continue;
                double mb = left / subject.SciencePerMB;
                double time = exp.Instant ? 0.0 : mb / (exp.Rate * rateFactor * pair.Value);
                items.Add(new KeyValuePair<double, double>(time, left));
                subjects.Add(new KeyValuePair<SubjectData, double>(subject, left));
                science += left;
                data += mb;
            }
            if (items.Count == 0)
                return;
            var line = new PlanLine { Exp = exp, Subjects = items.Count };
            double scale = 1.0;
            if (exp.IsSample && data > exp.SampleDataLeft)
            {
                scale = exp.SampleDataLeft / data;
                line.SampleShort = true;
            }
            items.Sort((a, b) => a.Key.CompareTo(b.Key));
            double sum = 0.0;
            line.T90 = double.NaN;
            foreach (KeyValuePair<double, double> item in items)
            {
                sum += item.Value;
                line.TAll = item.Key;
                if (double.IsNaN(line.T90) && sum >= 0.9 * science - 1e-9)
                    line.T90 = item.Key;
            }
            line.Science = science * scale;
            line.Data = data * scale;
            plan.Lines.Add(line);
            foreach (KeyValuePair<SubjectData, double> s in subjects)
                plan.Subjects[s.Key] = (plan.Subjects.TryGetValue(s.Key, out double had) ? had : 0.0) + s.Value * scale;
        }

        private static void Finish(Plan plan)
        {
            plan.Lines.Sort((a, b) => b.Science.CompareTo(a.Science));
            foreach (PlanLine line in plan.Lines)
            {
                plan.Science += line.Science;
                plan.TAll = Math.Max(plan.TAll, line.TAll);
                plan.T90 = Math.Max(plan.T90, line.T90);
                if (line.Exp.IsSample)
                    plan.Sample += line.Data;
                else
                    plan.Data += line.Data;
            }
        }

        /// <summary>More science first (to 0.1), then the shorter one.</summary>
        public static int Better(Plan a, Plan b)
        {
            int bySci = Math.Round(b.Science, 1).CompareTo(Math.Round(a.Science, 1));
            return bySci != 0 ? bySci : a.TAll.CompareTo(b.TAll);
        }

        private static bool SameLines(Plan a, Plan b)
        {
            if (a.Lines.Count != b.Lines.Count || Math.Abs(a.Science - b.Science) > 0.05)
                return false;
            for (int i = 0; i < a.Lines.Count; i++)
                if (a.Lines[i].Exp != b.Lines[i].Exp || Math.Abs(a.Lines[i].Science - b.Lines[i].Science) > 0.05)
                    return false;
            return true;
        }

        /// <summary>Short text of a plan's orbit for the window.</summary>
        public static string OrbitTitle(Plan plan)
        {
            Band b = plan.Band;
            if (b == null)
                return string.Empty;
            string where = Localizer.Format(b.High ? "#FlightSheet_HighOrbit" : "#FlightSheet_LowOrbit");
            if (b.Inner)
                where += ", " + Localizer.Format("#FlightSheet_InnerBelt");
            else if (b.Outer)
                where += ", " + Localizer.Format("#FlightSheet_OuterBelt");
            if (b.Magneto)
                where += ", " + Localizer.Format("#FlightSheet_Magnetosphere");
            return where;
        }

        public static string InclinationText(Plan plan)
        {
            if (plan.AnyInclination)
                return Localizer.Format("#FlightSheet_IncAny");
            if (Math.Abs(plan.Inclination - 90.0) < 0.5)
                return Localizer.Format("#FlightSheet_IncPolar");
            if (plan.Inclination < 0.5)
                return Localizer.Format("#FlightSheet_IncEquatorial");
            return Localizer.Format("#FlightSheet_IncValue", plan.Inclination.ToString("0"));
        }
    }
}
