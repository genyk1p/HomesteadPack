using System;
using System.Collections.Generic;

// Pure logic of the brigade's window (этап 8.6, И8, И23; rules_radiation.txt РД11, РД14, РД32, РД37, РД42): the dose of a whole trip of a
// construction brigade and how many of them it takes, its stress. The formulas are the model's (tools/wolf_economy/economy/
// radiation_r3.py leg_dose, approach_dose; radiation_r4.py approach_incl, capture_dv, st_rate; radiation_r5.py ow_wall, shift_plan,
// matka_need); Homestead.Tests checks them against its tables. No KSP or Unity types. Doses in rad, rates in rad/h, days — the home
// world's. In the game: Radiation/BrigadeTrips (the live bodies, the node, the ship), Construction/TripWindow.
namespace Homestead.Radiation.Core
{
    /// <summary>The way between two bodies of a star, or near the home planet: what its space gives.</summary>
    public struct TransitLevel
    {
        /// <summary>The background of space, rad/h (cosmic rays less the heliopause, the star's own), and the mean storm in the light.</summary>
        public double Background, Storm;
    }

    public static class Transit
    {
        /// <summary>Half of the period of the ellipse between two circles of radii <paramref name="r1"/>, <paramref name="r2"/> (Hohmann), s.</summary>
        public static double HohmannSeconds(double r1, double r2, double mu) =>
            mu > 0 && r1 > 0 && r2 > 0 ? Math.PI * Math.Sqrt(Math.Pow((r1 + r2) / 2, 3) / mu) : 0;

        /// <summary>The background between the planets at <paramref name="r"/> from the star's centre, the mean of its cycle, rad/h.</summary>
        static double BackgroundAt(RadBody star, double r, RadSettings s)
        {
            double act = star.SolarCycle > 0 ? MeanActivity : 0, v = s.ExternPerHour;
            var m = star.Model;
            if (m != null && m.HasPause)
            {
                double depth = m.Pause(new V3(r / star.Radius, 0, 0)) / -RadiationCopy.PauseDepth;
                v += Math.Max(0, Math.Min(1, depth)) * star.Pause * (1 + 0.2 * act);
            }
            double d = Math.Max(1, r - star.Radius);
            if (star.Surface > 0) v += Math.Min(star.Surface * (1 + 0.3 * act) * star.Radius * star.Radius / (d * d), star.Surface);
            return Math.Max(v, 0);
        }

        /// <summary>The mean of the solar cycle's activity.</summary>
        static readonly double MeanActivity = Mean();

        static double Mean()
        {
            const int n = StormMean.CyclePoints;
            double sum = 0;
            for (int k = 0; k < n; k++) sum += RadiationCopy.Activity(2 * Math.PI * (k + 0.5) / n, true);
            return sum / n;
        }

        /// <summary>
        /// The mean level of the way from <paramref name="r1"/> to <paramref name="r2"/> (m from the star; the same — a flight near the
        /// home planet): along the ellipse as a body on it moves, or — <paramref name="direct"/>, a ship faster than that — along a straight
        /// way, speeding up half of the time and slowing down the other half (the model's two kinds).
        /// </summary>
        public static TransitLevel Level(RadBody star, double r1, double r2, bool direct, RadSettings s, int points = 400)
        {
            bool cycle = star.SolarCycle > 0;
            if (!(Math.Abs(r2 - r1) > 0))
                return new TransitLevel { Background = BackgroundAt(star, r1, s), Storm = StormMean.At(r1, cycle, s) };
            double a = (r1 + r2) / 2, e = Math.Abs(r2 - r1) / (r2 + r1);
            var sum = new TransitLevel();
            // the mean storm changes slowly: once a hundredth of an AU
            var storms = new Dictionary<double, double>();
            for (int k = 0; k < points; k++)
            {
                double f = (k + 0.5) / points, r;
                if (direct)
                {
                    double way = f < 0.5 ? 2 * f * f : 1 - 2 * (1 - f) * (1 - f);
                    r = r1 + (r2 - r1) * way;
                }
                else
                {
                    double mean = Math.PI * f, ea = mean;
                    for (int i = 0; i < 20; i++) ea -= (ea - e * Math.Sin(ea) - mean) / (1 - e * Math.Cos(ea));
                    r = a * (1 - e * Math.Cos(ea));
                }
                double key = Math.Round(r / s.Au, 2);
                if (!storms.TryGetValue(key, out double storm)) storms[key] = storm = StormMean.At(r, cycle, s);
                sum.Background += BackgroundAt(star, r, s) / points;
                sum.Storm += storm / points;
            }
            return sum;
        }
    }

    /// <summary>Through the belts of a planet down to an orbit (or up from it): a parabola (Barker's equation), the least a ship takes; the
    /// belts averaged over the day and the planet's year.</summary>
    public static class BeltApproach
    {
        /// <summary>A node's orbit stands in the planet's equator; the way with its plane turned by this passes the belts above and below
        /// (the model's example, РД9).</summary>
        public const double InclinedDeg = 30;

        static double RateAt(RadBody body, V3 p, int step)
        {
            var m = body.Model;
            const int suns = 6, turns = 4;
            double sum = 0;
            for (int i = 0; i < suns; i++)
                for (int j = 0; j < turns; j++)
                {
                    // the grid turns with the step: 400 steps look at 400 × 24 different hours
                    double sun = 2 * Math.PI * ((i + (step * 0.381966) % 1) / suns), turn = 2 * Math.PI * ((j + (step * 0.618034) % 1) / turns);
                    double la = body.PoleLat * Math.PI / 180, lo = body.PoleLon * Math.PI / 180 + turn;
                    var pole = new V3(Math.Cos(la) * Math.Cos(lo), Math.Sin(la), Math.Cos(la) * Math.Sin(lo));
                    var star = new V3(Math.Cos(sun) * 1e12, 0, Math.Sin(sun) * 1e12);
                    V3 q = RadiationCopy.FieldFrame(body, new V3(0, 0, 0), star, new V3(0, 1, 0), pole, true, p);
                    if (m.HasInner) sum += Math.Max(0, Math.Min(1, body.InnerGradient * -m.Inner(q) / m.InnerRadius)) * body.Inner;
                    if (m.HasOuter) sum += Math.Max(0, Math.Min(1, body.OuterGradient * -m.Outer(q) / m.OuterRadius)) * body.Outer;
                }
            return sum / (suns * turns);
        }

        /// <summary>The dose without protection of one pass between far away and the periapsis <paramref name="q"/> (m from the planet's
        /// centre), rad; <paramref name="hours"/> — the time on the way through. 0 — a planet without belts.</summary>
        public static double Dose(RadBody planet, double mu, double q, double inclinationDeg, out double hours, int steps = 400)
        {
            hours = 0;
            var m = planet?.Model;
            if (m == null || (!m.HasInner && !m.HasOuter) || !(mu > 0) || !(q > 0)) return 0;
            // the model's start, 13 radii (Jool); for a moon near or beyond that — 1,5 of its own distance (the model's 20 radii to Aden)
            double start = q < 12 * planet.Radius ? 13 * planet.Radius : 1.5 * q;
            double k = 0.5 * Math.Sqrt(Math.Pow(2 * q, 3) / mu), far = Math.Sqrt(start / q - 1);
            double si = Math.Sin(inclinationDeg * Math.PI / 180), ci = Math.Cos(inclinationDeg * Math.PI / 180);
            double dose = 0;
            for (int i = 0; i < steps; i++)
            {
                double d0 = far * i / steps, d1 = far * (i + 1) / steps;
                double h = k * (d1 + d1 * d1 * d1 / 3 - d0 - d0 * d0 * d0 / 3) / 3600;
                double d = (d0 + d1) / 2, nu = 2 * Math.Atan(d), r = q * (1 + d * d);
                dose += RateAt(planet, new V3(r * Math.Cos(nu), r * Math.Sin(nu) * si, r * Math.Sin(nu) * ci), i) * h;
                hours += h;
            }
            return dose;
        }

        /// <summary>What the turned plane costs at the periapsis, m/s: from the parabola onto the equator's circle at once, against the
        /// same in one plane.</summary>
        public static double InclinedCost(double mu, double q, double inclinationDeg)
        {
            if (!(mu > 0) || !(q > 0)) return 0;
            double escape = Math.Sqrt(2 * mu / q), circle = Math.Sqrt(mu / q);
            return Math.Sqrt(escape * escape + circle * circle - 2 * escape * circle * Math.Cos(inclinationDeg * Math.PI / 180)) - (escape - circle);
        }
    }

    /// <summary>A trip of a brigade: where, how long, in what.</summary>
    public sealed class BrigadeTrip
    {
        /// <summary>The place of the work: its level (rad/h, without protection).</summary>
        public SiteRadiation Place;
        /// <summary>The low orbit on the way down, its level; null — none (the work is in orbit).</summary>
        public SiteRadiation LowOrbit;
        /// <summary>The work, days of one brigade; the hours of a day of the home world.</summary>
        public double WorkDays, DayHours = 12;
        /// <summary>One way between the planets (or to a moon of the home planet), days, and its level.</summary>
        public double WayDays;
        public TransitLevel Way;
        /// <summary>One pass through the home planet's belts and through those round the place's planet, rad without protection.</summary>
        public double HomeBelts, PlaceBelts;
        /// <summary>The share Kerbalism's Shielding takes of everything (0…1).</summary>
        public double Shielding;
        /// <summary>What the walls of the ship let through; they do not act while an ordinary brigade works.</summary>
        public WallShare Walls = WallShare.None;
        /// <summary>The module with drones: the walls act at work too.</summary>
        public bool Drones;
        /// <summary>An active shield on the whole way, rad/h it takes off before Shielding (0 — none).</summary>
        public double ActiveShield;
        /// <summary>Tanks between the cabin and the Sun on the way: of a storm only what they make themselves gets in.</summary>
        public bool TanksToSun = true;
        /// <summary>Kerbalism's multiplier of the worst kerbal (1 + the rule's variance) and its dangerous dose, rad.</summary>
        public double Worst = 1.1, Danger = 37.5;
        /// <summary>The dose he has already.</summary>
        public double Had;
        /// <summary>The kerbals are at the place already: the way there is behind them (it is in <see cref="Had"/>).</summary>
        public bool There;
        public double NominalPerHour = 0.0003;

        /// <summary>An hour on the low orbit down to the ground (the model's DWELL_H).</summary>
        public const double LowOrbitHours = 1;
        /// <summary>The share of a storm a tank 1 m away lets in (Kerbalism's secondary rays: 1 ÷ 4π of a tenth).</summary>
        public const double BehindTanks = 1 / (4 * Math.PI) / 10;

        double Pass => 1 - Math.Max(0, Math.Min(1, Shielding));

        double Level(SiteRadiation r, WallShare w) => Pass * (r.Background + (r.Belt + r.Planet) * w.Belt + r.Storm * w.Storm);

        // the mean kerbal's doses; the window shows the worst one's (× Worst)

        public double WayHome => Pass * HomeBelts;
        /// <summary>The way itself: the walls are not counted there (the model's reserve: a ship of the way has more cabins).</summary>
        public double WayDose => Pass * (Math.Max(Way.Background - ActiveShield, NominalPerHour) + Way.Storm * (TanksToSun ? BehindTanks : 1)) * WayDays * DayHours;
        public double WayBelts => Pass * PlaceBelts * Walls.Belt;
        public double WayLow => LowOrbit == null ? 0 : Level(LowOrbit, Walls) * LowOrbitHours;
        /// <summary>There or back, rad.</summary>
        public double OneWay => WayHome + WayDose + WayBelts + WayLow;
        /// <summary>A day of work, rad.</summary>
        public double WorkPerDay => Level(Place, Drones ? Walls : WallShare.None) * DayHours;
        /// <summary>A day of waiting at the place, rad: the walls act.</summary>
        public double WaitPerDay => Level(Place, Walls) * DayHours;
        /// <summary>The ways still ahead: there and back, or only back.</summary>
        public int Ways => There ? 1 : 2;
        /// <summary>The whole trip of one brigade doing all the work, the worst kerbal.</summary>
        public double WholeWorst => Worst * (Ways * OneWay + WorkPerDay * WorkDays) + Had;
        /// <summary>What the mean kerbal may take for the worst one to stay within the danger.</summary>
        public double Budget => Math.Max(0, (Danger - Had) / Worst);
        /// <summary>Days of work till the danger, with the ways still ahead.</summary>
        public double DaysLeft => WorkPerDay > 0 ? Math.Max(0, (Budget - Ways * OneWay) / WorkPerDay) : double.PositiveInfinity;

        /// <summary>The other brigades come from home with no dose; the first one is this (<see cref="Had"/>, <see cref="There"/>).</summary>
        public ShiftPlan Shifts(double beforeRestDays, double restDays, int atLeast = 0) =>
            ShiftPlan.Of(WorkDays, OneWay, WorkPerDay, beforeRestDays, Danger / Worst, restDays, atLeast,
                         There || Had > 0 ? Budget - (There ? 0 : OneWay) : (double?)null);
    }

    /// <summary>
    /// How an ordinary brigade does a work in shifts (radiation_r5.py shift_plan; РД14): the brigades of the first visit — one stays, the
    /// others work as long as their way home leaves them and fly; until the camp's berms and the terminal are done there is no rest
    /// on the spot; then one brigade works in turns with 30 days of rest as guests of the node.
    /// </summary>
    public sealed class ShiftPlan
    {
        /// <summary>Days of work one brigade from home may do with both ways; with one way (its first turn, then it rests there; its last,
        /// after a rest); between two rests.</summary>
        public double Alone, First, Middle;
        /// <summary>Brigades at once so that nobody rests; 0 — it cannot be done so (the way alone takes the dose). The days they take.</summary>
        public int AtOnce;
        public double AtOnceDays;
        /// <summary>The first visit in turns: brigades; 0 — not even in turns.</summary>
        public int FirstVisit;
        public int Rests;
        public double CalendarDays;

        const double Small = 1e-9;

        static int Up(double v) => (int)Math.Ceiling(v - Small);

        /// <param name="here">What the brigade that is at the place already (or will be, with the dose it has) may take from its coming
        /// there, rad; null — all come from home with none (the model's).</param>
        public static ShiftPlan Of(double work, double oneWay, double perDay, double beforeRest, double budget, double restDays, int atLeast,
                                   double? here = null)
        {
            var p = new ShiftPlan();
            if (!(work > 0))
                return p;
            double mine = here ?? budget - oneWay;
            if (!(perDay > 0))
            {
                p.Alone = p.First = p.Middle = double.PositiveInfinity;
                p.AtOnce = mine >= oneWay ? 1 : 0;
                p.FirstVisit = mine >= 0 && budget >= oneWay ? 1 : 0;
                p.CalendarDays = p.AtOnceDays = work;
                return p;
            }
            p.Alone = (budget - 2 * oneWay) / perDay;
            p.First = (budget - oneWay) / perDay;
            p.Middle = budget / perDay;
            // the first brigade's own: if it then flies home, if it rests on the spot
            double flies = Math.Max(0, (mine - oneWay) / perDay), stays = Math.Max(0, mine / perDay);
            if (flies >= work - Small) p.AtOnce = 1;
            else if (p.Alone > 0) p.AtOnce = here == null ? Up(work / p.Alone) : 1 + Math.Max(1, Up((work - flies) / p.Alone));
            p.AtOnceDays = p.AtOnce > 0 ? Together(work, p.AtOnce, flies, p.Alone) : 0;
            if (!(p.First > 0)) return p;   // nobody comes home from there, rested or not
            double done;
            if (p.Alone > 0)
            {
                p.FirstVisit = Math.Max(1 + Math.Max(0, Up((beforeRest - stays) / p.Alone)), atLeast);
                done = stays + (p.FirstVisit - 1) * p.Alone;
            }
            else
            {
                // nobody may fly home without a rest: all of the first visit rest there
                p.FirstVisit = Math.Max(1 + Math.Max(0, Up((beforeRest - stays) / p.First)), atLeast);
                done = stays + (p.FirstVisit - 1) * p.First;
            }
            double left = work - done;
            if (left <= 0)
            {
                p.Rests = p.AtOnce > 0 && p.FirstVisit >= p.AtOnce ? 0 : 1;
                p.CalendarDays = (here == null ? work / p.FirstVisit : Together(work, p.FirstVisit, stays, p.Alone > 0 ? p.Alone : p.First)) + p.Rests * restDays;
                return p;
            }
            p.Rests = 1 + (left > p.First ? Up((left - p.First) / p.Middle) : 0);
            p.CalendarDays = stays + left + p.Rests * restDays;
            return p;
        }

        /// <summary>Days <paramref name="n"/> brigades take together: evenly, but the first no longer than <paramref name="first"/>, each of the
        /// others no longer than <paramref name="other"/>.</summary>
        static double Together(double work, int n, double first, double other) =>
            n <= 1 ? work : Math.Max(work / n, Math.Max((work - first) / (n - 1), work - (n - 1) * other));
    }

    /// <summary>Kerbalism's stress (its rule «stress»; РД42): a kerbal's grows with the crowding and the lack of comforts, never falls by
    /// itself on the way.</summary>
    public sealed class CrewStress
    {
        /// <summary>The rule: a second's growth at the best, the spread of the worst kerbal, its danger.</summary>
        public double PerSecond = 4.63e-9, Variance = 0.33, Danger = 0.66;
        /// <summary>The player's Kerbalism settings: m³ a kerbal that crowd nobody; the comforts; what a star takes off.</summary>
        public double LivingSpace = 20, FirmGround = 0.1, NotAlone = 0.3, CallHome = 0.2, Exercise = 0.2, PerStar = 0.1;
        /// <summary>The comforts nobody lacks (Comforts.CalculateFactor).</summary>
        const double Base = 0.1;
        const double Least = 0.1;

        static double Clamp(double v) => Math.Max(Least, Math.Min(1, v));

        public double Comfort(bool ground, bool alone, bool exercise) =>
            Clamp(Base + (ground ? FirmGround : 0) + (alone ? 0 : NotAlone) + CallHome + (exercise ? Exercise : 0));

        /// <summary>The worst kerbal's growth a day, with the stars of the crew's least.</summary>
        public double PerDay(double m3PerKerbal, double comfort, int stars, double daySeconds) =>
            PerSecond / Clamp(m3PerKerbal / LivingSpace) / comfort * (1 + Variance) / (1 + PerStar * Math.Max(0, stars)) * daySeconds;

        /// <summary>m³ a kerbal a ship of the way needs so that its <paramref name="days"/> add no more than <paramref name="room"/>; null —
        /// no ship is that big (more than the space that crowds nobody); 0 — any cabin will do (Kerbalism crowds nobody further below a
        /// tenth of that space).</summary>
        public double? SpaceNeeded(double room, double days, double comfort, int stars, double daySeconds)
        {
            if (!(room > 0)) return null;
            if (!(days > 0)) return 0;
            double share = PerDay(LivingSpace, comfort, stars, daySeconds) * days / room;   // of the living space: at 1 the growth is this
            return share <= Least ? 0 : share <= 1 ? share * LivingSpace : (double?)null;
        }
    }
}
