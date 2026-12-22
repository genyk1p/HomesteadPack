using System;
using System.Collections.Generic;
using System.Globalization;

// Pure logic: the level of a place (этап 8.1–8.2, И1, И3; rules_radiation.txt РД1–РД3, РД5): Kerbalism's radiation there averaged
// over the solar cycle, the orbits of the bodies and the day, by parts — background, storms, belts, the planet's emission; its class
// and the berm that brings it down. No KSP or Unity types: compiled into Homestead.Tests too.
namespace Homestead.Radiation.Core
{
    /// <summary>Where a place is (the copy's «where»).</summary>
    public sealed class SiteSpec
    {
        public RadBody Body;
        /// <summary>An orbit (equatorial circle at <see cref="Altitude"/>) — else the surface at <see cref="LatitudeDeg"/>.</summary>
        public bool Orbit;
        /// <summary>Above the body's radius, m (orbit: the circle; surface: the ground above the datum, may be below 0).</summary>
        public double Altitude;
        public double LatitudeDeg;
        /// <summary>A tidally locked moon of a planet: the place's longitude from the point under its planet, ° (0 — the near side,
        /// 180 — the far side); null — any longitude (a turning body, or a place not tied to a side).</summary>
        public double? LockedLongitudeDeg;
        /// <summary>The model's spread around <see cref="LockedLongitudeDeg"/>, ° (its «near» / «far» are ±60°); 0 — the exact place.</summary>
        public double LockedSpreadDeg;
        /// <summary>The model's «point of eternal light»: the star is always seen.</summary>
        public bool SunAlways;
        /// <summary>The atmosphere's transparency at the place (Sim.GammaTransparency; 1 — none).</summary>
        public double Gamma = 1;
    }

    /// <summary>The class of a place (РД2).</summary>
    public enum RadClass
    {
        /// <summary>No berm needed: ≤ 0,005 rad/h, or nothing a berm could take.</summary>
        Quiet,
        /// <summary>Storms or the planet's emission to take.</summary>
        Open,
        /// <summary>Inside a belt more than 1 % of the time.</summary>
        Belt,
    }

    /// <summary>The level of a place as kept in the save (BASE of a base, DEPOT of an orbital node).</summary>
    public sealed class SiteRadiation
    {
        /// <summary>rad/h: the background (cosmic rays, pauses, the star; with Kerbalism's floor), storms, belts, the planet's
        /// emission; the whole mean.</summary>
        public double Background, Storm, Belt, Planet, Total;
        public RadClass Class;
        /// <summary>The berm per building, g/cm²: of regolith, of water (counted twice as good by mass, РД3).</summary>
        public double SigmaRegolith, SigmaWater;
        /// <summary>Counted with Kerbalism's radiation (false — no Kerbalism or its radiation is off: all 0, counted again when it is there).</summary>
        public bool Ok;
        /// <summary>When it was counted (UT).</summary>
        public double Ut;
        /// <summary>Shares of the samples: inside a magnetosphere, inside a belt, the star seen. Only the belt's is saved (rad_belt_share,
        /// since 0.9.21: the brigade's window, <see cref="AllInBelt"/>); NaN — a loaded place of an older version, not known yet
        /// (RadiationSites.CatchUp counts it once for a belt place). The other two — for checks.</summary>
        public double MagnetosphereShare, BeltShare, SunlitShare;

        /// <summary>What a berm can take (storms, belts, the planet's emission), rad/h.</summary>
        public double Shieldable => Storm + Belt + Planet;

        /// <summary>
        /// The same place as if it were inside the belt the whole time (М5, решение игрока 2026-12-17): a moon inside its planet's belt
        /// only a part of its orbit (Vall 81–86 %, Aden 28 %) gets on a short stay at a bad stretch the belt's rate while inside — the
        /// mean of the level divided by that share (the level keeps the mean over the orbit, rules_radiation.txt 1.7). Storms, the
        /// planet's emission and the background stay the mean ones. Null — not a belt place, the share not known, or the place is
        /// inside it (almost) always (Laythe, Krel). Whether the place is a moon is the caller's (TripWindow).
        /// </summary>
        public SiteRadiation AllInBelt()
        {
            if (Class != RadClass.Belt || !(Belt > 0) || !(BeltShare > SiteLevel.BeltShare) || !(BeltShare < SiteLevel.AlwaysInBelt))
                return null;
            var r = (SiteRadiation)MemberwiseClone();
            r.Belt = Belt / BeltShare;
            r.Total = Total + r.Belt - Belt;
            r.BeltShare = 1;
            return r;
        }

        public static string ClassKey(RadClass c) => c == RadClass.Quiet ? "quiet" : c == RadClass.Belt ? "belt" : "open";

        public static bool TryClass(string key, out RadClass c)
        {
            switch (key)
            {
                case "quiet": c = RadClass.Quiet; return true;
                case "open": c = RadClass.Open; return true;
                case "belt": c = RadClass.Belt; return true;
                default: c = RadClass.Quiet; return false;
            }
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The keys of the save (И3): rad_bg, rad_storm, rad_belt, rad_planet, rad_total (rad/h), rad_class, rad_sigma_regolith,
        /// rad_sigma_water (g/cm²), rad_ok, rad_ut; rad_belt_share (0…1) when known.</summary>
        public void Save(Action<string, string> set)
        {
            if (!double.IsNaN(BeltShare))
                set("rad_belt_share", BeltShare.ToString("R", Inv));
            set("rad_bg", Background.ToString("R", Inv));
            set("rad_storm", Storm.ToString("R", Inv));
            set("rad_belt", Belt.ToString("R", Inv));
            set("rad_planet", Planet.ToString("R", Inv));
            set("rad_total", Total.ToString("R", Inv));
            set("rad_class", ClassKey(Class));
            set("rad_sigma_regolith", SigmaRegolith.ToString("R", Inv));
            set("rad_sigma_water", SigmaWater.ToString("R", Inv));
            set("rad_ok", Ok ? "True" : "False");
            set("rad_ut", Ut.ToString("R", Inv));
        }

        /// <summary>Null — the node has no level (no rad_class: a place of an older version); <paramref name="bad"/> — keys there but
        /// not read (the level is then not trusted: null, counted again).</summary>
        public static SiteRadiation Load(Func<string, string> get, List<string> bad)
        {
            string cls = get("rad_class");
            if (cls == null)
            {
                // a place of an older version has none of the keys; some of them without the class — a broken level
                foreach (var key in new[] { "rad_bg", "rad_storm", "rad_belt", "rad_planet", "rad_ok" })
                    if (get(key) != null)
                    {
                        bad.Add("rad_class (none)");
                        break;
                    }
                return null;
            }
            var r = new SiteRadiation();
            int before = bad.Count;
            if (!TryClass(cls, out r.Class))
                bad.Add("rad_class " + cls);
            r.Background = Number(get, "rad_bg", bad);
            r.Storm = Number(get, "rad_storm", bad);
            r.Belt = Number(get, "rad_belt", bad);
            r.Planet = Number(get, "rad_planet", bad);
            string total = get("rad_total");
            r.Total = total == null ? r.Background + r.Belt + r.Planet + r.Storm : Number(get, "rad_total", bad);
            r.SigmaRegolith = Number(get, "rad_sigma_regolith", bad);
            r.SigmaWater = Number(get, "rad_sigma_water", bad);
            r.Ut = Number(get, "rad_ut", bad);
            string ok = get("rad_ok");
            if (ok == null || !bool.TryParse(ok, out r.Ok))
                bad.Add("rad_ok " + (ok ?? "(none)"));
            // a place of an older version has no share (not known: NaN); a broken one is a broken key like the others
            string share = get("rad_belt_share");
            r.BeltShare = double.NaN;
            if (share != null && !(double.TryParse(share, NumberStyles.Float, Inv, out r.BeltShare) && r.BeltShare >= 0 && r.BeltShare <= 1))
                bad.Add("rad_belt_share " + share);
            return bad.Count > before ? null : r;
        }

        static double Number(Func<string, string> get, string key, List<string> bad)
        {
            string s = get(key);
            if (s != null && double.TryParse(s, NumberStyles.Float, Inv, out double v) && !double.IsNaN(v) && !double.IsInfinity(v) && v >= 0)
                return v;
            bad.Add(key + " " + (s ?? "(none)"));
            return 0;
        }

        public override string ToString() =>
            string.Format(Inv, "{0}: total {1:G4} rad/h (bg {2:G4}, storms {3:G4}, belts {4:G4}{9}, planet {5:G4}), berm {6:F1} g/cm² regolith / {7:F1} water{8}",
                ClassKey(Class), Total, Background, Storm, Belt, Planet, SigmaRegolith, SigmaWater, Ok ? "" : " (not counted: no Kerbalism radiation)",
                Class != RadClass.Belt ? "" : double.IsNaN(BeltShare) ? " inside ? of the time" : string.Format(Inv, " inside {0:F3} of the time", BeltShare));
    }

    /// <summary>
    /// The level of a place (РД1): the copy (<see cref="RadiationCopy"/>) at many random moments — every body at a random point of
    /// its orbit, the place at a random hour of the day, the star at a random point of its cycle — averaged. Each moment draws its
    /// randoms in the order of the model's Python copy (radiation_r3.py state()), so the same draws give the same numbers.
    /// </summary>
    public static class SiteLevel
    {
        /// <summary>A «quiet place» by the whole level, rad/h (РД2).</summary>
        public const double Quiet = 0.005;
        /// <summary>What a berm leaves of storms, belts and emission where the background is above quiet, rad/h (РД3).</summary>
        public const double ExposedSoft = 0.001;
        /// <summary>Attenuation lengths in regolith, g/cm²: storms; belts and the planet's emission (РД3).</summary>
        public const double LambdaStorm = 8, LambdaBelt = 15;
        /// <summary>The share of the time inside a belt that makes a place a belt place (РД2).</summary>
        public const double BeltShare = 0.01;
        /// <summary>A place inside a belt this share of the time or more is in it always (Laythe, Krel: the brigade's window gives one
        /// number, SiteRadiation.AllInBelt).</summary>
        public const double AlwaysInBelt = 0.95;

        /// <summary>One moment: where the bodies are (the draws), and what the vessel there gets.</summary>
        sealed class Moment : IRadGeometry
        {
            readonly Dictionary<RadBody, V3> _pos = new Dictionary<RadBody, V3>();
            readonly Dictionary<RadBody, double> _rot = new Dictionary<RadBody, double>();
            public double Phase;

            public void Set(RadBody b, V3 pos, double rot)
            {
                _pos[b] = pos;
                _rot[b] = rot;
            }

            public V3 Position(RadBody b) => _pos[b];
            public V3 RotationAxis(RadBody b) => new V3(0, 1, 0);

            public V3 MagneticPole(RadBody b)
            {
                double la = b.PoleLat * Math.PI / 180, lo = b.PoleLon * Math.PI / 180 + _rot[b];
                return new V3(Math.Cos(la) * Math.Cos(lo), Math.Sin(la), Math.Cos(la) * Math.Sin(lo)).Normalized;
            }

            public double Activity(RadBody b) => b.Activity(Phase, false);
        }

        /// <summary>A position on a Keplerian orbit at a mean anomaly and an argument (the model's orbit_pos: plane tilted about x).</summary>
        public static V3 OrbitPosition(double a, double e, double incDeg, double meanAnomaly, double argument)
        {
            double ea = meanAnomaly;
            for (int k = 0; k < 12; k++)
                ea -= (ea - e * Math.Sin(ea) - meanAnomaly) / (1 - e * Math.Cos(ea));
            double nu = 2 * Math.Atan2(Math.Sqrt(1 + e) * Math.Sin(ea / 2), Math.Sqrt(1 - e) * Math.Cos(ea / 2));
            double r = a * (1 - e * Math.Cos(ea));
            double u = nu + argument, i = incDeg * Math.PI / 180;
            return new V3(r * Math.Cos(u), r * Math.Sin(u) * Math.Sin(i), r * Math.Sin(u) * Math.Cos(i));
        }

        /// <summary>What one moment gives: the parts × the atmosphere, the floor, the storm on a sunlit place outside magnetospheres.</summary>
        public struct Sample
        {
            public RadParts Parts;
            public double Gamma, PlanetDistance, Activity;
            public bool SunVisible;
        }

        /// <summary>One random moment of the place (the model's state()): <paramref name="uniform"/>(a, b) gives each draw.</summary>
        public static Sample One(SiteSpec site, Func<double, double, double> uniform, RadSettings settings)
        {
            var body = site.Body;
            var chain = body.Chain();
            var m = new Moment();
            for (int k = chain.Count - 1; k >= 0; k--)
            {
                var b = chain[k];
                if (b.IsStar || b.Parent == null)
                {
                    m.Set(b, new V3(0, 0, 0), 0);
                    continue;
                }
                double ma = uniform(0, 2 * Math.PI), w = uniform(0, 2 * Math.PI);
                V3 p = m.Position(b.Parent) + OrbitPosition(b.Sma, b.Ecc, b.IncDeg, ma, w);
                m.Set(b, p, uniform(0, 2 * Math.PI));
            }
            m.Phase = uniform(0, 2 * Math.PI);
            double activity = RadiationCopy.Activity(m.Phase, true);

            V3 c = m.Position(body);
            V3 vessel;
            V3? normal = null;
            if (site.Orbit)
            {
                double r = body.Radius + site.Altitude, ps = uniform(0, 2 * Math.PI);
                vessel = c + new V3(r * Math.Cos(ps), 0, r * Math.Sin(ps));
            }
            else
            {
                double lat = site.LatitudeDeg * Math.PI / 180;
                var parent = body.Parent;
                V3 n;
                if (body.Locked && parent != null && !parent.IsStar && site.LockedLongitudeDeg.HasValue)
                {
                    V3 dp = m.Position(parent) - c;
                    V3 e1 = new V3(dp.X, 0, dp.Z).Normalized;
                    V3 e3 = V3.Cross(new V3(0, 1, 0), e1).Normalized;
                    double spread = site.LockedSpreadDeg * Math.PI / 180;
                    double lam = site.LockedLongitudeDeg.Value * Math.PI / 180 + (spread > 0 ? uniform(-spread, spread) : 0);
                    n = e1 * (Math.Cos(lat) * Math.Cos(lam)) + e3 * (Math.Cos(lat) * Math.Sin(lam)) + new V3(0, Math.Sin(lat), 0);
                }
                else
                {
                    double lam = uniform(0, 2 * Math.PI);
                    n = new V3(Math.Cos(lat) * Math.Cos(lam), Math.Sin(lat), Math.Cos(lat) * Math.Sin(lam));
                }
                normal = n;
                vessel = c + n * (body.Radius * 1.000001 + site.Altitude);
            }

            var star = body.Star;
            bool Visible(RadBody target)
            {
                V3 t = m.Position(target);
                if (normal.HasValue)
                {
                    if (site.Altitude <= 0)
                    {
                        if (V3.Dot(normal.Value, (t - vessel).Normalized) <= 0)
                            return false;
                    }
                    else if (RadiationCopy.Blocked(vessel, t, c, body.Radius))
                        return false;
                }
                else if (RadiationCopy.Blocked(vessel, t, c, body.Radius))
                    return false;
                var par = body.Parent;
                if (par != null && !par.IsStar && par != target && RadiationCopy.Blocked(vessel, t, m.Position(par), par.Radius))
                    return false;
                return true;
            }
            bool sunVisible = site.SunAlways || body.IsStar || Visible(star);   // around a star itself: always in its light
            var parts = RadiationCopy.Parts(body, vessel, m, b => b == star ? sunVisible : Visible(b), settings);
            return new Sample
            {
                Parts = parts,
                Gamma = site.Orbit ? 1 : site.Gamma,
                PlanetDistance = body.IsStar ? (vessel - c).Magnitude : (m.Position(body.Planet) - m.Position(star)).Magnitude,
                Activity = activity,
                SunVisible = sunVisible,
            };
        }

        /// <summary>
        /// The level of a place over <paramref name="samples"/> moments (the model's place()). The mean storm is taken once per
        /// hundredth of an AU of the planet's distance (as the model caches it).
        /// </summary>
        public static SiteRadiation Average(SiteSpec site, int samples, Func<double, double, double> uniform, RadSettings settings)
        {
            if (samples <= 0)
                throw new ArgumentOutOfRangeException(nameof(samples));
            var star = site.Body.Star;
            bool cycle = star.SolarCycle > 0;
            var storms = new Dictionary<double, double>();
            double baseSum = 0, storm = 0, extern_ = 0, helio = 0, sun = 0, inner = 0, outer = 0, pause = 0, emit = 0;
            int mag = 0, belt = 0, sunlit = 0;
            for (int k = 0; k < samples; k++)
            {
                var s = One(site, uniform, settings);
                var p = s.Parts;
                double g = s.Gamma;
                baseSum += Math.Max(p.Sum * g, settings.NominalPerHour);
                extern_ += p.Extern * g;
                helio += p.Helio * g;
                sun += p.Sun * g;
                inner += p.Inner * g;
                outer += p.Outer * g;
                pause += p.Pause * g;
                emit += p.Emit * g;
                double key = Math.Round(s.PlanetDistance / settings.Au, 2);
                if (!storms.TryGetValue(key, out double mean))
                    storms[key] = mean = StormMean.At(s.PlanetDistance, cycle, settings);
                if (!p.Magnetosphere && s.SunVisible)
                    storm += mean;
                if (p.Magnetosphere) mag++;
                if (p.Belt) belt++;
                if (s.SunVisible) sunlit++;
            }
            double n = samples;
            var r = new SiteRadiation
            {
                Storm = storm / n,
                Belt = (inner + outer) / n,
                Planet = emit / n,
                MagnetosphereShare = mag / n,
                BeltShare = belt / n,
                SunlitShare = sunlit / n,
                Ok = true,
            };
            double baseMean = baseSum / n;
            r.Background = Math.Max(baseMean - r.Belt - r.Planet, 0);
            r.Total = baseMean + r.Storm;
            Classify(r);
            return r;
        }

        /// <summary>The level a berm brings a place to: max(quiet − background, 0,001) of what a berm can take (РД3).</summary>
        public static double TargetSoft(SiteRadiation r) => Math.Max(Quiet - r.Background, ExposedSoft);

        /// <summary>Class (РД2) and berm (РД3: storms 8, belts and emission 15 g/cm²; water twice as good by mass).</summary>
        public static void Classify(SiteRadiation r)
        {
            if (r.Total <= Quiet || r.Shieldable <= TargetSoft(r))
                r.Class = RadClass.Quiet;
            else if (r.BeltShare > BeltShare && r.Belt > ExposedSoft)
                r.Class = RadClass.Belt;
            else
                r.Class = RadClass.Open;
            r.SigmaRegolith = r.Class == RadClass.Quiet ? 0 : Sigma(r.Storm, r.Belt + r.Planet, TargetSoft(r));
            r.SigmaWater = r.SigmaRegolith / 2;
        }

        /// <summary>The regolith (g/cm²) that brings storm × e^(−σ/8) + belt × e^(−σ/15) down to the target (the model's bisection).</summary>
        public static double Sigma(double storm, double belt, double target)
        {
            if (storm + belt <= target)
                return 0;
            double lo = 0, hi = 2000;
            for (int k = 0; k < 80; k++)
            {
                double mid = (lo + hi) / 2;
                if (storm * Math.Exp(-mid / LambdaStorm) + belt * Math.Exp(-mid / LambdaBelt) > target)
                    lo = mid;
                else
                    hi = mid;
            }
            return hi;
        }

        /// <summary>The berm per building of 4 × 8 × 4 m on the ground (top and sides) or a module Ø 4 × 8 m in orbit (all round), t
        /// (РД5): thickness = σ ÷ (100 × density), density t/m³ (regolith 1,5, water 1).</summary>
        public static double BermTons(double sigma, double density, bool orbit, out double thicknessM)
        {
            double t = sigma / (density * 100);
            thicknessM = t;
            if (orbit)
                return (Math.PI * (2 + t) * (2 + t) * (8 + 2 * t) - Math.PI * 4 * 8) * density;
            return ((4 + 2 * t) * (8 + 2 * t) * (4 + t) - 4 * 8 * 4) * density;
        }

        /// <summary>A seed from the place, the same each time (the model's «зерно от координат»): FNV-1a of the text.</summary>
        public static int Seed(string text)
        {
            uint h = 2166136261;
            foreach (char ch in text ?? "")
            {
                h = (h ^ (byte)ch) * 16777619;
                h = (h ^ (byte)(ch >> 8)) * 16777619;
            }
            return (int)(h & 0x7fffffff);
        }

        /// <summary>The worst of the heights of a node's band (РД1, РД9): the most a berm would have to take.</summary>
        public static SiteRadiation Worst(IEnumerable<SiteRadiation> levels)
        {
            SiteRadiation worst = null;
            foreach (var r in levels)
                if (worst == null || r.Shieldable > worst.Shieldable)
                    worst = r;
            return worst;
        }
    }
}
