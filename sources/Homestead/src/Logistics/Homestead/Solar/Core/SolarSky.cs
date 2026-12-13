using System;

namespace Homestead.Solar.Core
{
    /// <summary>
    /// The orbit of a body around its star — of the body itself, or of the planet of a moon (Д2: «склонение Солнца = ± наклонение
    /// орбиты вокруг Солнца самого тела, у луны — её планеты»). In KSP every body turns about one axis and the inclinations are to
    /// the plane across it, so the inclination works as an axial tilt: the Sun's declination is −asin(sin i × sin(ν + ω)).
    /// </summary>
    public sealed class SkyYear
    {
        /// <summary>rad</summary>
        public double Inclination, Eccentricity, ArgPeriapsis;
        /// <summary>The year, s, and the semi-major axis, m.</summary>
        public double Period, SemiMajorAxis;
        /// <summary>The mean anomaly now, rad.</summary>
        public double MeanAnomalyNow;

        /// <summary>The Sun's declination (rad) and the distance to the star (m) <paramref name="t"/> s from now.</summary>
        public void SunAt(double t, out double declination, out double distance)
        {
            double e = Math.Min(Math.Max(Eccentricity, 0), 0.99);
            double m = MeanAnomalyNow + (Period > 0 ? 2 * Math.PI * t / Period : 0);
            m %= 2 * Math.PI;
            double E = m;
            for (int k = 0; k < 30; k++)
            {
                double d = (E - e * Math.Sin(E) - m) / (1 - e * Math.Cos(E));
                E -= d;
                if (Math.Abs(d) < 1e-12)
                    break;
            }
            double nu = 2 * Math.Atan2(Math.Sqrt(1 + e) * Math.Sin(E / 2), Math.Sqrt(1 - e) * Math.Cos(E / 2));
            distance = SemiMajorAxis * (1 - e * Math.Cos(E));
            // the Sun is seen from the body in the direction −r
            declination = -Math.Asin(Math.Sin(Inclination) * Math.Sin(nu + ArgPeriapsis));
        }
    }

    /// <summary>A place on a body's surface under its sky (Д2, Д3, Д5).</summary>
    public sealed class SkySpec
    {
        /// <summary>rad</summary>
        public double Latitude;
        /// <summary>The horizon of the relief: its elevation, rad, by azimuth — bins evenly from the north through the east; null — a
        /// flat horizon at −<see cref="Dip"/>.</summary>
        public double[] Horizon;
        /// <summary>The dip of a flat horizon from the mast, rad: √(2 × mast ÷ R).</summary>
        public double Dip;
        public SkyYear Year;
        /// <summary>The star's radius, m: its disc's angular radius is this ÷ the distance (the shadow is the lower edge under the
        /// horizon, R6A-2).</summary>
        public double StarRadius;
        /// <summary>The solar day, s: 1 ÷ (1 ÷ T_turn − 1 ÷ T_year), negative — the Sun goes backwards; 0 or infinite — it stands
        /// (a body turned to its star for good).</summary>
        public double SolarDay;
        /// <summary>The Sun's local hour angle now, rad (west of the meridian positive): anchors the day to the year where they are
        /// not apart (Moho).</summary>
        public double HourAngleNow;
        /// <summary>The air by the game's own formula (Д5, ВЭ6: CelestialBody.GetSolarAtmosphericEffects, as Kerbalism's panels):
        /// the body's radiusAtmoFactor (R ÷ the depth of the air × ln 10⁶ — the airmass of a spherical layer), the density at the
        /// place ÷ the home's at its sea level, and S = PhysicsGlobals.SolarInsolationAtHome. No air — all 0 (<see cref="HasAir"/>).</summary>
        public double RadiusAtmoFactor, DensityRatio, Insolation;

        /// <summary>The place is under air: the three numbers of it usable.</summary>
        public bool HasAir => RadiusAtmoFactor > 0 && DensityRatio > 0 && Insolation > 0 && Insolation < 1;
        /// <summary>The parent planet's shadow (umbra + half the penumbra), s a pass, and how often, s (the synodic month); 0 — no
        /// parent.</summary>
        public double EclipseDuration, EclipsePeriod;
        /// <summary>A moon turned to its planet for good: the planet stands in its sky, the eclipse comes at the planet's hour angle
        /// (<see cref="ParentHourAngle"/>, rad) — noon under the planet, midnight on the far side. Otherwise it comes at any hour.</summary>
        public bool EclipseLocked;
        public double ParentHourAngle;
    }

    /// <summary>The sky of a place over its full cycle.</summary>
    public sealed class SkyResult
    {
        /// <summary>The dark share of the full cycle.</summary>
        public double Dark;
        /// <summary>Fixed panels tilted by the latitude: the mean of max(0, cos δ cos H) over the light, each point weighted by the
        /// air's transmission there (a real fixed panel gives ∝ cos × T, rules_solaratm СА3); no air — the plain mean.</summary>
        public double FixedIncidence;
        /// <summary>The mean transmission of the air over the light, points alike (the tracking panels; 1 — no air; 0 — never light).</summary>
        public double Transmission;
        /// <summary>The longest dark strip, s.</summary>
        public double LongestDark;
        /// <summary>The points counted (for the log).</summary>
        public int Steps;
    }

    /// <summary>
    /// Д2: the Sun run over the full cycle «год тела × солнечные сутки» with the real declination, the horizon of the relief (Д3) and
    /// the planet's shadow; the balance is the dark share, the store the longest dark strip. Where the year is many solar days long
    /// the declination is taken as standing for a day: <see cref="YearPhases"/> days spread over the year, each in
    /// <see cref="DaySteps"/> hours; otherwise (Moho: its solar day is two of its years) the time is run as it is.
    /// </summary>
    public static class SolarSky
    {
        public const int YearPhases = 360, DaySteps = 720;
        /// <summary>From this many solar days a year the day is counted with a standing declination (the Mun: 13.5 a year).</summary>
        public const double PhaseRatio = 8;
        /// <summary>The joint run counts at most this many points (a longer cycle takes longer steps).</summary>
        public const int MaxJointSteps = 2000000;

        /// <summary>The sky of a place on a surface.</summary>
        public static SkyResult Surface(SkySpec s)
        {
            if (s == null || s.Year == null)
                throw new ArgumentNullException(nameof(s));
            var c = new Counter(s);
            bool stands = s.SolarDay == 0 || double.IsInfinity(s.SolarDay) || double.IsNaN(s.SolarDay) || Math.Abs(s.SolarDay) > 1e15;
            if (!stands && s.Year.Period > 0 && s.Year.Period / Math.Abs(s.SolarDay) >= PhaseRatio)
                c.Phases();
            else
                c.Joint(stands);
            var r = c.Result();
            // the planet's shadow over a moon turning on its own: at any hour — its expected share of the light; it may come at dusk
            // and join the night (the model's Minmus: «тень Кербина может примкнуть к ночи», R6A-5а)
            if (!s.EclipseLocked && s.EclipseDuration > 0 && s.EclipsePeriod > 0)
                AddLooseEclipse(r, s.EclipseDuration, s.EclipsePeriod);
            return r;
        }

        /// <summary>An orbit of radius <paramref name="r"/> around a body (R5A-1: «орбиты — по той же формуле, тень витка — ночь»):
        /// the shadow asin(R ÷ r) ÷ π of the turn (its plane through the Sun — the worst), the station on the Sun all the light;
        /// plus the parent's shadow over a moon's orbit.</summary>
        public static SkyResult Orbit(double bodyRadius, double r, double mu, double eclipseDuration, double eclipsePeriod)
        {
            double share = Math.Asin(Math.Min(1, bodyRadius / r)) / Math.PI;
            double turn = 2 * Math.PI * Math.Sqrt(r * r * r / mu);
            var res = new SkyResult { Dark = share, LongestDark = share * turn, FixedIncidence = 1, Transmission = 1, Steps = 1 };
            if (eclipseDuration > 0 && eclipsePeriod > 0)
                AddLooseEclipse(res, eclipseDuration, eclipsePeriod);
            return res;
        }

        static void AddLooseEclipse(SkyResult r, double duration, double period)
        {
            double share = Math.Min(1, duration / period);
            r.Dark += share * (1 - r.Dark);
            r.LongestDark += duration;
        }

        /// <summary>The turn of an orbit, s.</summary>
        public static double Turn(double r, double mu) => 2 * Math.PI * Math.Sqrt(r * r * r / mu);

        /// <summary>1 ÷ (1 ÷ <paramref name="t"/> − 1 ÷ <paramref name="year"/>): the solar day of a body turning in
        /// <paramref name="t"/> s (or the synodic month of a moon of that period); infinite — it stands to the Sun. Either period
        /// negative — that motion goes the other way (a retrograde orbit: the day is shorter).</summary>
        public static double Synodic(double t, double year)
        {
            double w = (t != 0 && !double.IsInfinity(t) && !double.IsNaN(t) ? 1 / t : 0)
                - (year != 0 && !double.IsInfinity(year) && !double.IsNaN(year) ? 1 / year : 0);
            return w == 0 ? double.PositiveInfinity : 1 / w;
        }

        /// <summary>The model's _eclipse_h, in s: a moon on a round orbit <paramref name="moonDistance"/> passes the shadow of its
        /// planet (radius, distance from the star, μ) — the umbra and half the penumbra, (2 r_u + (r_p − r_u)) ÷ v.</summary>
        public static double EclipseDuration(double parentRadius, double parentDistance, double moonDistance, double parentMu,
                                             double starRadius)
        {
            double v = Math.Sqrt(parentMu / moonDistance);
            double ru = parentRadius - moonDistance * (starRadius - parentRadius) / parentDistance;
            double rp = parentRadius + moonDistance * (starRadius + parentRadius) / parentDistance;
            double d = (2 * ru + (rp - ru)) / v;
            return d > 0 ? d : 0;
        }

        /// <summary>The game's solarAirMass at a sine of the Sun's elevation (a copy of CelestialBody.GetSolarAtmosphericEffects,
        /// CelestialBody.cs:2209–2230): a spherical layer of <paramref name="radiusAtmoFactor"/>; the Sun under the horizon (the mast,
        /// the disc's edge) — as at the horizon.</summary>
        public static double GameAirmass(double sinElevation, double radiusAtmoFactor)
        {
            double x = radiusAtmoFactor * sinElevation;
            return x < 0 ? Math.Sqrt(2 * radiusAtmoFactor + 1) : Math.Sqrt(x * x + 2 * radiusAtmoFactor + 1) - x;
        }

        /// <summary>The game's share of the flux through the air (CelestialBody.GetSolarPowerFactor of the density × the airmass,
        /// CelestialBody.cs:679–712): a ÷ (a + ρ·m·S), a = (1 − S)·ρ_home — with the density as a ratio to the home's sea level
        /// (1 − S) ÷ ((1 − S) + ratio·m·S) (rules_solaratm СА1).</summary>
        public static double GameTransmission(double sinElevation, double radiusAtmoFactor, double densityRatio, double insolation)
        {
            double a = 1 - insolation;
            return a / (a + densityRatio * GameAirmass(sinElevation, radiusAtmoFactor) * insolation);
        }

        static double Wrap(double a)
        {
            a %= 2 * Math.PI;
            if (a > Math.PI) a -= 2 * Math.PI;
            else if (a < -Math.PI) a += 2 * Math.PI;
            return a;
        }

        /// <summary>The sums of one run: the dark in seconds (the planet's shadow over a moon turned to it may be counted to its exact
        /// length), the light's means by points.</summary>
        sealed class Counter
        {
            readonly SkySpec _s;
            readonly double _sinLat, _cosLat, _halfEclipse;
            readonly bool _air;
            // over the lit points: Σ cos × T (fixed panels), Σ T (tracking ones)
            double _darkS, _allS, _incidence, _transmission, _longest;
            long _litSteps, _steps;

            public Counter(SkySpec s)
            {
                _s = s;
                _sinLat = Math.Sin(s.Latitude);
                _cosLat = Math.Cos(s.Latitude);
                _air = s.HasAir;
                _halfEclipse = s.EclipseLocked && s.EclipseDuration > 0 && s.EclipsePeriod > 0
                    ? Math.Min(Math.PI, Math.PI * s.EclipseDuration / s.EclipsePeriod) : 0;
            }

            /// <summary>The Sun at declination (cos, sin) and hour angle (cos, sin): lit by the relief while the lower edge of its disc
            /// (angular radius <paramref name="disc"/>) is above the horizon (R6A-2); <paramref name="inc"/> — its cosine on fixed
            /// panels tilted by the latitude, <paramref name="tr"/> — the air's transmission.</summary>
            bool LitTerrain(double cd, double sd, double ch, double sh, double disc, out double inc, out double tr)
            {
                inc = tr = 0;
                double up = sd * _sinLat + cd * ch * _cosLat;
                double elevation = Math.Asin(Math.Max(-1, Math.Min(1, up)));
                double horizon = -_s.Dip;
                var hz = _s.Horizon;
                if (hz != null && hz.Length > 0)
                {
                    double east = -cd * sh, north = sd * _cosLat - cd * ch * _sinLat;
                    double az = Math.Atan2(east, north);
                    if (az < 0) az += 2 * Math.PI;
                    double x = az / (2 * Math.PI) * hz.Length;
                    int i = (int)Math.Floor(x);
                    double w = x - i;
                    i %= hz.Length;
                    horizon = hz[i] * (1 - w) + hz[(i + 1) % hz.Length] * w;
                }
                if (elevation - disc < horizon)
                    return false;
                inc = Math.Max(0, cd * ch);
                tr = _air ? GameTransmission(up, _s.RadiusAtmoFactor, _s.DensityRatio, _s.Insolation) : 1;
                return true;
            }

            bool InEclipse(double h) => _halfEclipse > 0 && Math.Abs(Wrap(h - _s.ParentHourAngle)) < _halfEclipse;

            /// <summary>A lit point: the fixed panels' cosine weighted by the air (no air: tr = 1, the sums the plain ones).</summary>
            void Light(double inc, double tr)
            {
                _litSteps++;
                _incidence += inc * tr;
                _transmission += tr;
            }

            /// <summary>The year in <see cref="YearPhases"/> days; each day's declination stands. The planet's shadow over a moon
            /// turned to it comes once a solar day at the planet's hour angle: in the full light it is counted to its exact length
            /// (a pass is a few points of the day), touching the dark — by points, joined to it.</summary>
            public void Phases()
            {
                int ny = YearPhases, nh = DaySteps;
                var cosH = new double[nh];
                var sinH = new double[nh];
                var hs = new double[nh];
                var inEclipse = new bool[nh];
                int nearest = -1;
                double nearestGap = double.MaxValue;
                for (int k = 0; k < nh; k++)
                {
                    hs[k] = 2 * Math.PI * (k + 0.5) / nh;
                    cosH[k] = Math.Cos(hs[k]);
                    sinH[k] = Math.Sin(hs[k]);
                    inEclipse[k] = InEclipse(hs[k]);
                    double gap = Math.Abs(Wrap(hs[k] - _s.ParentHourAngle));
                    if (_halfEclipse > 0 && gap < nearestGap)
                    {
                        nearestGap = gap;
                        nearest = k;
                    }
                }
                double dayS = Math.Abs(_s.SolarDay), hourS = dayS / nh;
                var lit = new bool[nh];
                var inc = new double[nh];
                var tr = new double[nh];
                var dayDark = new bool[nh];
                var fullDark = new bool[ny];
                var nightOf = new double[ny];   // the longest dark of each day, s
                double longestDay = 0;
                for (int j = 0; j < ny; j++)
                {
                    _s.Year.SunAt(_s.Year.Period * (j + 0.5) / ny, out double dec, out double dist);
                    double cd = Math.Cos(dec), sd = Math.Sin(dec), disc = _s.StarRadius / dist;
                    for (int k = 0; k < nh; k++)
                        lit[k] = LitTerrain(cd, sd, cosH[k], sinH[k], disc, out inc[k], out tr[k]);
                    // the shadow in the full light: its points and their neighbours lit by the relief
                    bool clear = false;
                    if (nearest >= 0)
                    {
                        clear = lit[nearest] && lit[(nearest + 1) % nh] && lit[(nearest + nh - 1) % nh];
                        for (int k = 0; k < nh && clear; k++)
                            if (inEclipse[k] && !(lit[k] && lit[(k + 1) % nh] && lit[(k + nh - 1) % nh]))
                                clear = false;
                    }
                    int darkSteps = 0;
                    for (int k = 0; k < nh; k++)
                    {
                        bool dark = !lit[k] || (!clear && inEclipse[k]);
                        dayDark[k] = dark;
                        if (dark)
                            darkSteps++;
                        else if (!(clear && inEclipse[k]))
                            Light(inc[k], tr[k]);
                    }
                    _darkS += darkSteps * hourS + (clear ? _s.EclipseDuration : 0);
                    _allS += dayS;
                    _steps += nh;
                    fullDark[j] = darkSteps == nh;
                    nightOf[j] = CircularRun(dayDark) * hourS;
                    longestDay = Math.Max(longestDay, nightOf[j]);
                    if (clear)
                        longestDay = Math.Max(longestDay, _s.EclipseDuration);
                }
                // a polar night: days dark all through, one after another, and half the night of the day on each side of it (the
                // dusk before it and the dawn after it join it; the day's own hours are not in time order across the phases)
                _longest = Math.Max(longestDay, PolarNight(fullDark, nightOf, _s.Year.Period / ny));
            }

            /// <summary>The time run as it is: several of the longer cycle in steps of the shorter.</summary>
            public void Joint(bool stands)
            {
                double ty = _s.Year.Period > 0 ? _s.Year.Period : Math.Abs(_s.SolarDay);
                double tmax = stands ? ty : Math.Max(ty, Math.Abs(_s.SolarDay));
                double tmin = stands ? ty : Math.Min(ty, Math.Abs(_s.SolarDay));
                double total = (stands ? 2 : 4) * tmax;
                double dt = tmin / DaySteps;
                long n = (long)Math.Ceiling(total / dt);
                if (n > MaxJointSteps)
                {
                    n = MaxJointSteps;
                    dt = total / n;
                }
                long run = 0, best = 0;
                for (long i = 0; i < n; i++)
                {
                    double t = (i + 0.5) * dt;
                    _s.Year.SunAt(t, out double dec, out double dist);
                    double h = stands ? _s.HourAngleNow : _s.HourAngleNow + 2 * Math.PI * t / _s.SolarDay;
                    bool lit = LitTerrain(Math.Cos(dec), Math.Sin(dec), Math.Cos(h), Math.Sin(h), _s.StarRadius / dist,
                                          out double inc, out double tr) && !InEclipse(h);
                    _steps++;
                    _allS += dt;
                    if (lit)
                    {
                        Light(inc, tr);
                        run = 0;
                    }
                    else
                    {
                        _darkS += dt;
                        best = Math.Max(best, ++run);
                    }
                }
                _longest = best * dt;
            }

            public SkyResult Result() => new SkyResult
            {
                Dark = _allS > 0 ? Math.Min(1, _darkS / _allS) : 1,
                // Σ(cos·T) ÷ ΣT: with no air ΣT is the count of the lit points, the mean the plain one
                FixedIncidence = _transmission > 0 ? _incidence / _transmission : 0,
                Transmission = _litSteps > 0 ? _transmission / _litSteps : 0,
                LongestDark = _longest,
                Steps = (int)Math.Min(int.MaxValue, _steps),
            };

            /// <summary>The longest chain of days dark all through on the ring of the year, s, with half the night of the day before
            /// and of the day after it; 0 — none.</summary>
            static double PolarNight(bool[] fullDark, double[] nightOf, double phaseS)
            {
                int n = fullDark.Length, start = Array.IndexOf(fullDark, false);
                if (start < 0)
                    return n * phaseS;
                double best = 0;
                int run = 0;
                for (int k = 1; k <= n; k++)
                {
                    int j = (start + k) % n;
                    if (fullDark[j])
                    {
                        run++;
                        continue;
                    }
                    if (run > 0)
                    {
                        int before = (j - run - 1 + 2 * n) % n;
                        best = Math.Max(best, run * phaseS + (nightOf[before] + nightOf[j]) / 2);
                    }
                    run = 0;
                }
                return best;
            }

            /// <summary>The longest run of true on a ring.</summary>
            static int CircularRun(bool[] a)
            {
                int n = a.Length, start = Array.IndexOf(a, false);
                if (start < 0)
                    return n;
                int best = 0, run = 0;
                for (int k = 1; k <= n; k++)
                {
                    if (a[(start + k) % n])
                        best = Math.Max(best, ++run);
                    else
                        run = 0;
                }
                return best;
            }
        }
    }

    /// <summary>The light of a place from its sky (Д2–Д5).</summary>
    public static class SolarPlace
    {
        /// <summary>
        /// <paramref name="flux"/> — the star's flux at the body (or its planet) to the home's (the distance, and the star's
        /// luminosity where the star is another); the air — the sky's mean transmission over the light (the game's formula, Д5);
        /// k is in units of <see cref="SolarSettings.KUnit"/> of the vacuum's light at Kerbin's distance (rules_solaratm СА4: a
        /// vacuum is 1 ÷ 0.8); <paramref name="cycle"/> — one dark a cycle of this many s (the solar day, an orbit's turn),
        /// <paramref name="homeYear"/> s: thousands of cycles a year — the low orbits' depth of discharge (Д4).
        /// </summary>
        public static SiteSolar From(SkyResult sky, bool orbit, double flux, double cycle, double homeYear, SolarSettings s, double ut)
        {
            double cyclesAYear = cycle > 0 && !double.IsInfinity(cycle) && homeYear > 0 ? homeYear / cycle : 0;
            return new SiteSolar
            {
                Orbit = orbit,
                Air = SiteSolar.GameAir,
                K = flux * (orbit ? 1 : sky.Transmission) / s.KUnit,
                Dark = Math.Max(0, Math.Min(1, sky.Dark)),
                StoreHours = sky.LongestDark / 3600,
                FixedIncidence = orbit ? 1 : Math.Max(0, Math.Min(1, sky.FixedIncidence)),
                Dod = cyclesAYear >= s.LowOrbitCyclesPerYear ? s.DodLowOrbit : 1,
                Ut = ut,
            };
        }
    }
}
