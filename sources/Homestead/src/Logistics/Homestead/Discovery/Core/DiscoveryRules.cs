using System;
using System.Collections.Generic;
using System.Linq;

// The discovery of celestial bodies (todo/discovery-tz.md; tools/wolf_economy/economy/rules_discovery.txt ОН1–ОН24): pure rules.
// No KSP or Unity types here: compiled into Homestead.Tests too.
namespace Homestead.Discovery.Core
{
    /// <summary>A telescope part as the rules know it (balance.toml [discovery].instruments, ОН9).</summary>
    public sealed class ScopeInstrument
    {
        public string Part;
        /// <summary>The mirror, m; the wavelength, μm.</summary>
        public double ApertureM, WavelengthUm;
        /// <summary>How well it sees a star wobble in one turn of the planet, milliseconds of arc.</summary>
        public double SigmaMas;
        /// <summary>The coronagraph: the contrast, magnitudes; the inner angle, λ/D; the faintest magnitude it images.</summary>
        public double Contrast, InnerLd, LimitMag;
        public double EcPerS;
        /// <summary>The science of discoveries a month of observing gives at most (ОН12, ОНВ10: no jump).</summary>
        public double SciencePerMonth;

        public double InnerArcsec => InnerLd * WavelengthUm * 1e-6 / ApertureM * DiscoveryRules.Arcsec;
    }

    /// <summary>The numbers of the model: GameData/Homestead/Discovery/Discovery.cfg, written by tools/gen_discovery.py.</summary>
    public sealed class DiscoverySettings
    {
        /// <summary>The bodies known from the start (ОН1: what the Earth knew by October 1957).</summary>
        public readonly HashSet<string> Known = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<ScopeInstrument> Instruments = new List<ScopeInstrument>();
        /// <summary>The science of a body ÷ its value high in space (without Kerbalism: how long a telescope writes it).</summary>
        public double ScienceCap;
        /// <summary>Days of a close-up observation of one body (ОНВ19).</summary>
        public double NearDays;
        /// <summary>A planet is found when the star's wobble is this many times the instrument's accuracy ÷ √turns (ОН8 а).</summary>
        public double KSigma;
        /// <summary>Days of observing until a direct image (ОН8 б).</summary>
        public double ImagingDays;
        /// <summary>The navigation camera of any controllable vessel (ОН7): the faintest magnitude, the resolution, seconds of arc.</summary>
        public double NavMag, NavResArcsec;
        /// <summary>The glare of a bright neighbour: magnitudes a decade of angle (ОН4 б).</summary>
        public double GlareK;
        /// <summary>The albedo of a body whose config has none.</summary>
        public double DefaultAlbedo;
        /// <summary>The star's magnitude at the home's light.</summary>
        public double StarMagHome;
        /// <summary>Days of the game's month (the tempo of an instrument is a month's).</summary>
        public double MonthDays;

        /// <summary>What is wrong with the numbers (null — fine).</summary>
        public string Check()
        {
            var bad = new List<string>();
            void Positive(string what, double v)
            {
                if (!(v > 0) || double.IsInfinity(v)) bad.Add(what + " " + v.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            if (Known.Count == 0) bad.Add("no known bodies");
            if (Instruments.Count == 0) bad.Add("no instruments");
            Positive("scienceCap", ScienceCap);
            Positive("nearDays", NearDays);
            Positive("kSigma", KSigma);
            Positive("imagingDays", ImagingDays);
            Positive("navResArcsec", NavResArcsec);
            Positive("glareK", GlareK);
            Positive("defaultAlbedo", DefaultAlbedo);
            Positive("monthDays", MonthDays);
            if (double.IsNaN(NavMag) || double.IsNaN(StarMagHome)) bad.Add("a magnitude");
            foreach (var i in Instruments)
            {
                if (string.IsNullOrEmpty(i.Part)) bad.Add("an instrument without a part");
                Positive(i.Part + " apertureM", i.ApertureM);
                Positive(i.Part + " wavelengthUm", i.WavelengthUm);
                Positive(i.Part + " sigmaMas", i.SigmaMas);
                Positive(i.Part + " innerLd", i.InnerLd);
                Positive(i.Part + " ec", i.EcPerS);
                Positive(i.Part + " sciencePerMonth", i.SciencePerMonth);
            }
            return bad.Count == 0 ? null : string.Join(", ", bad.ToArray());
        }
    }

    /// <summary>A celestial body as the rules need it; lengths m, <see cref="Gm"/> m³/s², <see cref="PeriodS"/> s.</summary>
    public sealed class SkyBody
    {
        public string Name, Parent;
        public bool Star;
        public double Radius, Sma, Ecc, Gm, PeriodS, Albedo;
        /// <summary>A star's light to the home star's at one distance.</summary>
        public double Light = 1;
    }

    /// <summary>Every body of the game, by name, and the home's orbit round its star (the unit of light).</summary>
    public sealed class Sky
    {
        readonly Dictionary<string, SkyBody> _bodies = new Dictionary<string, SkyBody>(StringComparer.Ordinal);
        /// <summary>The home's distance to its star, m.</summary>
        public double HomeSma;

        public IEnumerable<SkyBody> Bodies => _bodies.Values;
        public void Add(SkyBody b) => _bodies[b.Name] = b;
        public SkyBody this[string name] => name != null && _bodies.TryGetValue(name, out var b) ? b : null;

        /// <summary>The star a body goes round, itself for a star; null — none (a barycenter).</summary>
        public SkyBody StarOf(string name)
        {
            var b = this[name];
            for (int guard = 0; b != null && !b.Star && guard < 20; guard++) b = this[b.Parent];
            return b;
        }

        /// <summary>The planet of a star a body belongs to (itself for a planet); null — a star, or no star.</summary>
        public SkyBody PlanetOf(string name)
        {
            var b = this[name];
            for (int guard = 0; b != null && !b.Star && guard < 20; guard++)
            {
                var p = this[b.Parent];
                if (p == null) return null;
                if (p.Star) return b;
                b = p;
            }
            return null;
        }

        public bool IsPlanet(SkyBody b) => b != null && !b.Star && this[b.Parent]?.Star == true;
    }

    public static class DiscoveryRules
    {
        /// <summary>Seconds of arc in a radian.</summary>
        public const double Arcsec = 206264.80624709636;

        /// <summary>The phase of a body lit from <paramref name="alpha"/> radians aside (Lambert's sphere).</summary>
        static double Lambert(double alpha) => (Math.Sin(alpha) + (Math.PI - alpha) * Math.Cos(alpha)) / Math.PI;

        /// <summary>Half lit: the model counts every distant body so.</summary>
        static readonly double HalfPhase = Lambert(Math.PI / 2);

        // ---------------------------------------------------------------- a planet of another star from afar (ОН8)

        /// <summary>How far the planet swings its star, milliseconds of arc at <paramref name="distance"/> m.</summary>
        public static double WobbleMas(SkyBody planet, SkyBody star, double distance) =>
            planet.Sma * planet.Gm / (star.Gm + planet.Gm) / distance * Arcsec * 1000;

        /// <summary>The planet's angle from its star, seconds of arc.</summary>
        public static double SeparationArcsec(SkyBody planet, double distance) => planet.Sma / distance * Arcsec;

        /// <summary>How much fainter than its star the planet is, magnitudes (half lit; the star's light and the distance cancel).</summary>
        public static double ContrastMag(SkyBody planet) =>
            -2.5 * Math.Log10(planet.Albedo * planet.Radius * planet.Radius / (planet.Sma * planet.Sma) * HalfPhase);

        /// <summary>The magnitude of the planet lit by <paramref name="star"/> seen from <paramref name="distance"/> m.</summary>
        static double ReflectedMag(DiscoverySettings s, Sky sky, SkyBody star, SkyBody body, double toStar, double distance) =>
            s.StarMagHome - 2.5 * Math.Log10(star.Light * body.Albedo * body.Radius * body.Radius * sky.HomeSma * sky.HomeSma * HalfPhase
                                             / (toStar * toStar * distance * distance));

        static double StarMag(DiscoverySettings s, Sky sky, SkyBody star, double distance) =>
            s.StarMagHome - 2.5 * Math.Log10(star.Light * sky.HomeSma * sky.HomeSma / (distance * distance));

        /// <summary>
        /// ОН8: the days an instrument watches the star until the planet is a candidate — by the star's wobble (a whole turn, or
        /// as many as bring 3σ ÷ √turns below it), or sooner by a direct image (far enough off the star, not too faint beside it).
        /// </summary>
        public static double DetectDays(DiscoverySettings s, Sky sky, ScopeInstrument i, SkyBody planet, double distance, double daySeconds)
        {
            var star = sky[planet?.Parent];
            if (star == null || !star.Star || !(planet.PeriodS > 0) || !(distance > 0) || !(daySeconds > 0)) return double.PositiveInfinity;
            double turns = s.KSigma * i.SigmaMas / WobbleMas(planet, star, distance);
            double days = Math.Max(1, turns * turns) * planet.PeriodS / daySeconds;
            if (days > s.ImagingDays && SeparationArcsec(planet, distance) >= i.InnerArcsec && ContrastMag(planet) <= i.Contrast
                && ReflectedMag(s, sky, star, planet, planet.Sma, distance) <= i.LimitMag)
                days = s.ImagingDays;
            return double.IsNaN(days) ? double.PositiveInfinity : days;
        }

        // ---------------------------------------------------------------- the navigation camera of a vessel there (ОН7)

        /// <summary>
        /// ОН7: how near the navigation camera must come to see the body, m: to a planet of a star — the distance to it; to a moon
        /// — the distance to the body it goes round (seen aside, half lit). 0 — never.
        /// </summary>
        public static double NavRange(DiscoverySettings s, Sky sky, string name)
        {
            var b = sky[name];
            var parent = sky[b?.Parent];
            var star = sky.StarOf(name);
            var planet = sky.PlanetOf(name);
            if (b == null || parent == null || star == null || planet == null || star == b) return 0;
            double toStar = planet.Sma * (1 + planet.Ecc);
            bool Sees(double d)
            {
                double angle = Math.Atan2(b.Sma, d) * Arcsec, mag, neighbour;
                if (parent.Star)
                {
                    mag = ReflectedMag(s, sky, star, b, toStar, d);
                    neighbour = StarMag(s, sky, star, Math.Sqrt(b.Sma * b.Sma + d * d));
                }
                else
                {
                    mag = ReflectedMag(s, sky, star, b, toStar, Math.Sqrt(d * d + b.Sma * b.Sma));
                    neighbour = ReflectedMag(s, sky, star, parent, toStar, d);
                }
                return mag <= s.NavMag && (mag <= neighbour || angle >= s.NavResArcsec * Math.Pow(10, (mag - neighbour) / s.GlareK));
            }
            double low = Math.Max((parent.Star ? b.Radius : parent.Radius) * 2, 1);
            const int steps = 600;
            double At(int k) => low * Math.Pow(1e17 / low, k / (double)steps);
            int last = -1;
            for (int k = steps; k >= 0 && last < 0; k--)
                if (Sees(At(k))) last = k;
            if (last < 0) return 0;
            if (last == steps) return At(last);
            double lo = At(last), hi = At(last + 1);
            for (int n = 0; n < 60; n++)
            {
                double mid = Math.Sqrt(lo * hi);
                if (Sees(mid)) lo = mid;
                else hi = mid;
            }
            return lo;
        }
    }
}
