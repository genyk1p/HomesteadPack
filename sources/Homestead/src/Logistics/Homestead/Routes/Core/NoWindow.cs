using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Routes.Core
{
    /// <summary>
    /// The model's numbers of «без окон» (Economy/Routes.cfg node NOWINDOW, written by tools/gen_economy.py): the ideal ascent or
    /// landing between the surface and the low orbit — <see cref="LandingK"/> × circular speed + <see cref="LandingAddMs"/>
    /// (balance.toml [landing]); the low orbit — the model's own radius where it has one (world.toml [bodies.X].park), else
    /// radius + atmosphere + <see cref="LowOrbitMarginM"/> (balance.toml [orbits]; the model's rule for Laythe and Duna).
    /// </summary>
    public sealed class NoWindowRules
    {
        public double LandingK, LandingAddMs, LowOrbitMarginM;
        /// <summary>The low orbit's radius by body name, m.</summary>
        public readonly Dictionary<string, double> Park = new Dictionary<string, double>(StringComparer.Ordinal);

        public double ParkRadius(string body, double radiusM, double atmosphereM) =>
            Park.TryGetValue(body ?? "", out double r) ? r : radiusM + Math.Max(0, atmosphereM) + LowOrbitMarginM;
    }

    /// <summary>A body on the way from a depot up to the bodies whose phases a window waits for.</summary>
    public sealed class EndBody
    {
        public string Name;
        /// <summary>Gravitational parameter, m³/s².</summary>
        public double Mu;
        /// <summary>The low orbit's radius, m (<see cref="NoWindowRules.ParkRadius"/>).</summary>
        public double Park;
        /// <summary>Its orbit around its parent: semi-major axis, m (the model's circular orbits).</summary>
        public double OrbitRadius;
    }

    /// <summary>
    /// One end of a leg: the depot's body first, then its parent and so on up to the body of the window pair (a child of the
    /// common ancestor; the depot's own body for Mun–Minmus, Jool for a depot at Laythe). <see cref="Surface"/> — the depot is
    /// on the ground (an ascent or a landing is part of the leg), else in the low orbit.
    /// </summary>
    public sealed class LegEnd
    {
        public readonly List<EndBody> Chain = new List<EndBody>();
        public bool Surface;
    }

    /// <summary>Why a leg cannot leave any day — the window stays (<see cref="NoWindowLeg.Reason"/>).</summary>
    public enum NoWindowReason
    {
        /// <summary>Judged: <see cref="NoWindowLeg.Enough"/> says whether the reserve covers it.</summary>
        None,
        /// <summary>Fewer than half of the days of departure have a Lambert solution (a leg much longer than the orbits).</summary>
        FewDays,
        /// <summary>No Lambert solution on the sample's own day: no k_п.</summary>
        NoSampleDay,
        /// <summary>The leg burned more propellant than its recorded thrust takes (<see cref="NoWindow.ThrustLostShare"/>):
        /// thrust went unrecorded (a burn before 0.8.59, production topping the tanks up, fuel cells on the same resource) —
        /// k_п would be too low.</summary>
        ThrustLost,
        /// <summary>No exhaust speed: no thrust recorded on the leg.</summary>
        NoExhaust,
        /// <summary>No tanks of the propellants its engines drew: no Δv of the ship.</summary>
        NoTanks,
    }

    /// <summary>A leg of a sample against all days of departure (ECONOMY.md 8.4, Б4–Б5).</summary>
    public sealed class NoWindowLeg
    {
        /// <summary>The leg's time, s (from its departure to its arrival, as the sample flew it).</summary>
        public double TofS;
        /// <summary>Ideal Δv of the sample's own day of departure (its phase), m/s; NaN — no Lambert solution that day.</summary>
        public double IdealSample = double.NaN;
        /// <summary>Ideal Δv over all days of departure: the mean and the one 90 % of days fit under, m/s.</summary>
        public double Mean = double.NaN, P90 = double.NaN;
        /// <summary>Days of departure with a solution, of <see cref="Phases"/>.</summary>
        public int Solved, Phases;
        /// <summary>The sample's measured Δv (its engines' thrust), m/s.</summary>
        public double Measured;
        /// <summary>k_п = measured ÷ ideal of its day; raised to 1 by a flyby of a third body (Б5).</summary>
        public double K = double.NaN;
        public bool ThirdBody;
        /// <summary>The ship's own Δv: full tanks of what its engines burned, full cargo (its containers' capacity), m/s.</summary>
        public double ShipDv = double.NaN;
        /// <summary>The exhaust speed of the sample's engines on this leg, m/s (impulse ÷ propellant, from their thrust and Isp).</summary>
        public double Ve = double.NaN;
        /// <summary>The propellant the leg burned (from the tanks) and what its recorded thrust took at the engines' Isp, t.</summary>
        public double BurnedT, RecordedT;
        public NoWindowReason Reason;
        /// <summary>П35: the window of a ship that keeps it — the arc of departure phases behind and ahead of the sample's own that
        /// its Δv covers (<see cref="NoWindow.OpenArc"/>), rad; NaN — not worked out.</summary>
        public double ArcBehind = double.NaN, ArcAhead = double.NaN;

        static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

        /// <summary>The reserve check of Б4: judged, and the ship's Δv ≥ k_п × Δv on 90 % of days (with a fuel ratio to pay by).</summary>
        public bool Enough => Reason == NoWindowReason.None && Finite(ShipDv) && Finite(K) && Finite(P90) && ShipDv >= K * P90
                              && Finite(FuelRatio) && FuelRatio > 0;

        /// <summary>
        /// Fuel of the mean day ÷ fuel of the sample, for every resource it burned (8.4: F = F_образца × (e^(Δv_ср/ve) − 1) ÷
        /// (e^(Δv_образца/ve) − 1)). The sample's fuel is what it really burned — e^(measured/ve) − 1; the mean day pays
        /// k_п × its ideal Δv, so the losses carry over in the same proportion and, without a flyby, the sample's own day (k_п ×
        /// its ideal = measured) gives back exactly its own fuel. A flyby of a third body (Б5: k_п raised to 1) keeps its gain
        /// with the sample: the mean day pays the whole ideal Δv. The rocket equation's mass after the burn is the same ship and
        /// cargo. No exhaust speed or nothing measured — the plain ratio of the ideal Δv.
        /// </summary>
        public double FuelRatio
        {
            get
            {
                if (double.IsNaN(IdealSample) || IdealSample <= 0 || double.IsNaN(Mean))
                    return double.NaN;
                double k = double.IsNaN(K) ? 1 : K;
                if (double.IsNaN(Ve) || Ve <= 0 || Measured <= 0)
                    return Mean / IdealSample;
                return (Math.Exp(k * Mean / Ve) - 1) / (Math.Exp(Measured / Ve) - 1);
            }
        }
    }

    /// <summary>
    /// «Без окон» (ECONOMY.md Б4, Б5; ECONOMY_draft.txt 8.4; econ.py lambert, phase_scan, pstats — the same numbers): a ship of a
    /// pair of bodies that needs a launch window may leave on any day, if its Δv covers 90 % of the days of departure at the
    /// time of its sample's leg; it then pays fuel for the mean day, and its cycle is not rounded up to windows. Impulsive
    /// burns, circular coplanar orbits of the bodies (the model's: the 6° of Minmus and the eccentricities are left out — in
    /// favour of windows, small). Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class NoWindow
    {
        /// <summary>Days of departure are phases every this many degrees (econ.py phase_scan step_deg).</summary>
        public const int PhaseStepDeg = 2;
        /// <summary>The share of days the ship's reserve must cover (r4-Q1 A).</summary>
        public const double DaysShare = 0.9;
        public const double G0 = 9.80665;
        /// <summary>A leg that burned more than this × the propellant of its recorded thrust lost thrust (<see
        /// cref="NoWindowReason.ThrustLost"/>); the slack is for RCS and fuel cells on the same resource.</summary>
        public const double ThrustLostShare = 1.3;

        static void Stumpff(double z, out double c, out double s)
        {
            if (z > 1e-6)
            {
                double q = Math.Sqrt(z);
                c = (1 - Math.Cos(q)) / z;
                s = (q - Math.Sin(q)) / (q * q * q);
            }
            else if (z < -1e-6)
            {
                double q = Math.Sqrt(-z);
                c = (Math.Cosh(q) - 1) / (-z);
                s = (Math.Sinh(q) - q) / (q * q * q);
            }
            else
            {
                c = 0.5;
                s = 1.0 / 6;
            }
        }

        /// <summary>
        /// Lambert's problem in a plane (universal variables, Vallado; a port of econ.py lambert): the velocities at
        /// <paramref name="r1"/> and at <paramref name="r2"/> (m) of the orbit around a body of <paramref name="mu"/> that goes
        /// from one to the other in <paramref name="tof"/> s, the short way round (prograde) or the long one; false — none
        /// (no single-revolution solution, or the points are in a line).
        /// </summary>
        public static bool Lambert(double mu, double[] r1, double[] r2, double tof, bool longWay, out double[] v1, out double[] v2)
        {
            v1 = v2 = null;
            double n1 = Math.Sqrt(r1[0] * r1[0] + r1[1] * r1[1]), n2 = Math.Sqrt(r2[0] * r2[0] + r2[1] * r2[1]);
            double dnu = Math.Acos(Math.Max(-1.0, Math.Min(1.0, (r1[0] * r2[0] + r1[1] * r2[1]) / (n1 * n2))));
            if (r1[0] * r2[1] - r1[1] * r2[0] < 0)
                dnu = 2 * Math.PI - dnu;
            if (longWay)
                dnu = 2 * Math.PI - dnu;
            if (Math.Abs(1 - Math.Cos(dnu)) < 1e-12)
                return false;
            double a = Math.Sin(dnu) * Math.Sqrt(n1 * n2 / (1 - Math.Cos(dnu)));
            if (Math.Abs(a) < 1e-9)
                return false;
            double sqMu = Math.Sqrt(mu);
            // F(z): time of flight for z minus tof; NaN — y < 0 (no orbit for that z)
            double F(double z, out double y)
            {
                Stumpff(z, out double c, out double s);
                y = n1 + n2 + a * (z * s - 1) / Math.Sqrt(c);
                if (y < 0)
                    return double.NaN;
                double x = Math.Sqrt(y / c);
                return (x * x * x * s + a * Math.Sqrt(y)) / sqMu - tof;
            }
            double lo = -4 * Math.PI * Math.PI, hi = 4 * Math.PI * Math.PI * 0.999;
            while (double.IsNaN(F(lo, out _)) && lo < hi)
                lo += 0.1;
            double flo = F(lo, out _), fhi = F(hi, out _);
            if (double.IsNaN(flo) || double.IsNaN(fhi) || flo * fhi > 0)
                return false;
            for (int i = 0; i < 70; i++)
            {
                double mid = 0.5 * (lo + hi);
                double fm = F(mid, out _);
                if (double.IsNaN(fm))
                {
                    lo = mid;
                    continue;
                }
                if (fm * flo > 0)
                {
                    lo = mid;
                    flo = fm;
                }
                else
                    hi = mid;
            }
            F(0.5 * (lo + hi), out double yy);
            double f = 1 - yy / n1, g = a * Math.Sqrt(yy / mu), gd = 1 - yy / n2;
            v1 = new[] { (r2[0] - f * r1[0]) / g, (r2[1] - f * r1[1]) / g };
            v2 = new[] { (gd * r2[0] - r1[0]) / g, (gd * r2[1] - r1[1]) / g };
            return true;
        }

        /// <summary>Δv from a circular orbit of radius <paramref name="r"/> to a hyperbola of excess speed <paramref name="vinf"/>
        /// (and back) — econ.py hyper.</summary>
        public static double Hyper(double mu, double r, double vinf) => Math.Sqrt(vinf * vinf + 2 * mu / r) - Math.Sqrt(mu / r);

        /// <summary>
        /// Δv of one end of the leg for an excess speed <paramref name="vinf"/> against the body of the window pair (the end's
        /// last body): down the chain to the depot's body — at each moon's orbit the hyperbola's speed against the moon's circular
        /// speed (econ.py _cap_laythe), then from (into) its low orbit, plus the ascent (landing) of a surface depot (econ.py land).
        /// </summary>
        public static double EndDv(LegEnd end, double vinf, NoWindowRules rules)
        {
            double v = vinf;
            for (int i = end.Chain.Count - 1; i > 0; i--)
            {
                EndBody parent = end.Chain[i], child = end.Chain[i - 1];
                v = Math.Abs(Math.Sqrt(v * v + 2 * parent.Mu / child.OrbitRadius) - Math.Sqrt(parent.Mu / child.OrbitRadius));
            }
            var body = end.Chain[0];
            double dv = Hyper(body.Mu, body.Park, v);
            if (end.Surface)
                dv += rules.LandingK * Math.Sqrt(body.Mu / body.Park) + rules.LandingAddMs;
            return dv;
        }

        /// <summary>
        /// The ideal Δv of the leg (econ.py phase_scan, one phase): around the common ancestor (<paramref name="mu"/>) from the
        /// circular orbit <paramref name="rFrom"/> to <paramref name="rTo"/> in <paramref name="tof"/> s, the target ahead of the
        /// start by <paramref name="phase"/> rad at departure; the better of the short and the long way; NaN — no solution.
        /// </summary>
        public static double LegDv(double mu, double rFrom, double rTo, double tof, double phase, LegEnd from, LegEnd to,
                                   NoWindowRules rules)
        {
            double va = Math.Sqrt(mu / rFrom), vb = Math.Sqrt(mu / rTo), nb = Math.Sqrt(mu / (rTo * rTo * rTo));
            double th = phase + nb * tof;
            var r1 = new[] { rFrom, 0.0 };
            var r2 = new[] { rTo * Math.Cos(th), rTo * Math.Sin(th) };
            double vbx = -vb * Math.Sin(th), vby = vb * Math.Cos(th);
            double best = double.NaN;
            foreach (bool longWay in new[] { false, true })
            {
                if (!Lambert(mu, r1, r2, tof, longWay, out var v1, out var v2))
                    continue;
                double vi1 = Math.Sqrt(v1[0] * v1[0] + (v1[1] - va) * (v1[1] - va));
                double vi2 = Math.Sqrt((v2[0] - vbx) * (v2[0] - vbx) + (v2[1] - vby) * (v2[1] - vby));
                double dv = EndDv(from, vi1, rules) + EndDv(to, vi2, rules);
                if (double.IsNaN(best) || dv < best)
                    best = dv;
            }
            return best;
        }

        /// <summary>The leg on every day of departure (phases every <see cref="PhaseStepDeg"/>°), the days with a solution.</summary>
        public static List<double> Scan(double mu, double rFrom, double rTo, double tof, LegEnd from, LegEnd to, NoWindowRules rules)
        {
            var list = new List<double>();
            for (int k = 0; k < 360; k += PhaseStepDeg)
            {
                double dv = LegDv(mu, rFrom, rTo, tof, k * Math.PI / 180, from, to, rules);
                if (!double.IsNaN(dv))
                    list.Add(dv);
            }
            return list;
        }

        /// <summary>The value 90 % of days fit under: econ.py pstats p90 — the sorted list at index int(0.9 × (n − 1)).</summary>
        public static double P90(List<double> values)
        {
            if (values.Count == 0)
                return double.NaN;
            var v = values.OrderBy(x => x).ToList();
            return v[(int)(DaysShare * (v.Count - 1))];
        }

        /// <summary>
        /// One leg of the sample: <paramref name="phase"/> — where the target was ahead of the start (rad) when the leg began;
        /// <paramref name="measured"/> — its engines' Δv; <paramref name="thirdBody"/> — it was in the sphere of influence of a
        /// body other than A, B and their parents (Б5: k_п ≥ 1); <paramref name="shipDv"/> and <paramref name="ve"/> — the ship's
        /// own Δv and its engines' exhaust speed (NaN — unknown: the leg cannot leave without a window).
        /// </summary>
        public static NoWindowLeg Leg(double mu, double rFrom, double rTo, double tof, double phase, LegEnd from, LegEnd to,
                                      NoWindowRules rules, double measured, bool thirdBody, double shipDv, double ve,
                                      double burnedT, double recordedT)
        {
            var leg = new NoWindowLeg
            {
                TofS = tof, Measured = measured, ThirdBody = thirdBody, ShipDv = shipDv, Ve = ve, BurnedT = burnedT, RecordedT = recordedT,
            };
            var all = Scan(mu, rFrom, rTo, tof, from, to, rules);
            leg.Phases = 360 / PhaseStepDeg;
            leg.Solved = all.Count;
            // fewer than half of the days solved (a leg much longer than the orbits: no single-revolution transfer) — no stats
            if (all.Count * 2 >= leg.Phases)
            {
                leg.Mean = all.Average();
                leg.P90 = P90(all);
            }
            leg.IdealSample = LegDv(mu, rFrom, rTo, tof, phase, from, to, rules);
            if (!double.IsNaN(leg.IdealSample) && leg.IdealSample > 0)
            {
                leg.K = measured / leg.IdealSample;
                if (thirdBody)
                    leg.K = Math.Max(leg.K, 1);
            }
            // why it cannot be judged, the first that applies
            if (double.IsNaN(leg.P90))
                leg.Reason = NoWindowReason.FewDays;
            else if (double.IsNaN(leg.IdealSample) || leg.IdealSample <= 0)
                leg.Reason = NoWindowReason.NoSampleDay;
            else if (burnedT > ThrustLostShare * Math.Max(0, recordedT) + 1e-6)
                leg.Reason = NoWindowReason.ThrustLost;
            else if (!(ve > 0) || double.IsInfinity(ve))
                leg.Reason = NoWindowReason.NoExhaust;
            else if (!(shipDv > 0) || double.IsInfinity(shipDv))
                leg.Reason = NoWindowReason.NoTanks;
            return leg;
        }

        /// <summary>
        /// П35: the window of a leg — the arc of departure phases around the sample's own (<paramref name="phase"/>) whose transfer
        /// at the time of the sample's leg the ship's own Δv covers (k_п × ideal Δv ≤ <paramref name="shipDv"/>, as Б4 judges a day),
        /// going out each way a step of the scan at a time until a day it does not, plus half a step (the scan's resolution):
        /// <paramref name="behind"/> and <paramref name="ahead"/>, rad, at most π (both π — every day fits). No k_п or no ship Δv —
        /// half a step each side: the sample's own day.
        /// </summary>
        public static void OpenArc(double mu, double rFrom, double rTo, double tof, double phase, LegEnd from, LegEnd to, NoWindowRules rules,
                                   double k, double shipDv, out double behind, out double ahead)
        {
            double step = PhaseStepDeg * Math.PI / 180, half = step / 2;
            behind = ahead = half;
            if (!(k > 0) || double.IsInfinity(k) || !(shipDv > 0) || double.IsInfinity(shipDv))
                return;
            int most = 180 / PhaseStepDeg;
            bool Fits(double ph)
            {
                double dv = LegDv(mu, rFrom, rTo, tof, ph, from, to, rules);
                return !double.IsNaN(dv) && k * dv <= shipDv;
            }
            int i = 1;
            while (i <= most && Fits(phase + i * step))
                i++;
            ahead = Math.Min(Math.PI, (i - 1) * step + half);
            i = 1;
            while (i <= most && Fits(phase - i * step))
                i++;
            behind = Math.Min(Math.PI, (i - 1) * step + half);
        }

        /// <summary>8.4, a route whose fuel depot A pays alone: one filling of the tanks lasts both legs on 90 % of days — each leg has its
        /// reserve (<see cref="NoWindowLeg.Enough"/>) and the two together are within the ship's own Δv (the smaller of the two, when the legs
        /// flew at other exhaust speeds).</summary>
        public static bool BothOnOneFilling(NoWindowLeg there, NoWindowLeg back) =>
            there.Enough && back.Enough && there.K * there.P90 + back.K * back.P90 <= Math.Min(there.ShipDv, back.ShipDv);

        /// <summary>The ship's own Δv, m/s: full tanks of its propellants and full cargo — ve × ln(m_full ÷ m_dry) (8.4: «полные
        /// баки, полный груз»).</summary>
        public static double ShipDv(double ve, double dryT, double cargoT, double propellantT)
        {
            double empty = dryT + cargoT;
            return ve > 0 && empty > 0 && propellantT > 0 ? ve * Math.Log((empty + propellantT) / empty) : double.NaN;
        }

        /// <summary>The signed angle (rad, 0..2π) from <paramref name="a"/> to <paramref name="b"/> in the plane of the orbit with
        /// normal <paramref name="normal"/> (the direction of motion counts up): the phase of the target ahead of the start.</summary>
        public static double Phase(double[] a, double[] b, double[] normal)
        {
            double cx = a[1] * b[2] - a[2] * b[1], cy = a[2] * b[0] - a[0] * b[2], cz = a[0] * b[1] - a[1] * b[0];
            double nn = Math.Sqrt(normal[0] * normal[0] + normal[1] * normal[1] + normal[2] * normal[2]);
            double sin = (cx * normal[0] + cy * normal[1] + cz * normal[2]) / nn;
            double cos = a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
            double ang = Math.Atan2(sin, cos);
            return ang < 0 ? ang + 2 * Math.PI : ang;
        }
    }

    /// <summary>
    /// П35: a leg with a launch window leaves only in it — while the phase of the window's two bodies is within the arc of the
    /// leg's sample (FleetShip.ArcBehind / ArcAhead around the phase at the start of the sample's leg). The phase comes round
    /// once a synodic period. Pure (the phase is a function given by the caller): compiled into Homestead.Tests too.
    /// </summary>
    public static class LaunchWindow
    {
        /// <summary>Half a step of the scan each side: the window of a leg whose arc is not known (the sample's own day).</summary>
        public static double DefaultHalf => NoWindow.PhaseStepDeg * Math.PI / 180 / 2;

        /// <summary>The arc of a leg: <paramref name="behind"/> and <paramref name="ahead"/> as kept, NaN or out of 0..π —
        /// <see cref="DefaultHalf"/>.</summary>
        public static void Arc(double behind, double ahead, out double b, out double a)
        {
            b = double.IsNaN(behind) || behind < 0 || behind > Math.PI ? DefaultHalf : behind;
            a = double.IsNaN(ahead) || ahead < 0 || ahead > Math.PI ? DefaultHalf : ahead;
        }

        /// <summary>The phase <paramref name="now"/> is within the arc around <paramref name="sample"/> (rad).</summary>
        public static bool Open(double now, double sample, double behind, double ahead)
        {
            if (behind + ahead >= 2 * Math.PI - 1e-9)
                return true;
            double d = Math.IEEERemainder(now - sample, 2 * Math.PI);
            return d >= -behind - 1e-12 && d <= ahead + 1e-12;
        }

        /// <summary>Steps of a period the search walks by: the phase moves half a degree a step.</summary>
        public const int StepsAPeriod = 720;

        /// <summary>
        /// The window from <paramref name="now"/> on (UT, s): <paramref name="opens"/> — now, if it is open, else when it next opens;
        /// <paramref name="closes"/> — when that opening ends (+∞ — the arc is the whole circle). Walks by a 720th of
        /// <paramref name="periodS"/> up to one and a half periods, then halves the step 30 times at the edge. False — no opening,
        /// or no end of it, found that far (no period, or a phase that does not come round): both NaN. An arc short of the whole
        /// circle leaves a gap of at least a degree (OpenArc: whole steps of 2° plus half a step), which a half-degree walk sees.
        /// </summary>
        public static bool Next(Func<double, double> phaseAt, double now, double periodS, double sample, double behind, double ahead,
                                out double opens, out double closes)
        {
            opens = closes = double.NaN;
            if (behind + ahead >= 2 * Math.PI - 1e-9)
            {
                opens = now;
                closes = double.PositiveInfinity;
                return true;
            }
            if (!(periodS > 0) || double.IsInfinity(periodS))
                return false;
            double dt = periodS / StepsAPeriod;
            int most = StepsAPeriod * 3 / 2;
            bool IsOpen(double ut) => Open(phaseAt(ut), sample, behind, ahead);
            // the edge between a time on one side and a time on the other
            double Edge(double before, double after, bool openBefore)
            {
                for (int k = 0; k < 30; k++)
                {
                    double mid = 0.5 * (before + after);
                    if (IsOpen(mid) == openBefore)
                        before = mid;
                    else
                        after = mid;
                }
                return after;
            }
            int i = 0;
            if (IsOpen(now))
                opens = now;
            else
            {
                for (i = 1; i <= most && !IsOpen(now + i * dt); i++) { }
                if (i > most)
                    return false;
                opens = Edge(now + (i - 1) * dt, now + i * dt, false);
            }
            int j = i + 1;
            while (j <= i + most && IsOpen(now + j * dt))
                j++;
            if (j > i + most)
            {
                // open for one and a half periods with a gap in the arc: the phase is stuck — not a window
                opens = double.NaN;
                return false;
            }
            closes = Edge(Math.Max(opens, now + (j - 1) * dt), now + j * dt, true);
            return true;
        }
    }
}
