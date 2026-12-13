using System;
using System.Collections.Generic;
using System.Linq;

namespace LauncherRating.Core
{
    /// <summary>One burn of the stock staging simulation of the vessel without payload: from the moment its engines run
    /// together to the moment one of them stops or the stage is dropped. Masses in t, thrust in kN, Isp in s.</summary>
    public sealed class Burn
    {
        /// <summary>The stock stage number, as in the staging list (the first to fire has the largest).</summary>
        public int Stage;
        public double StartMass, EndMass;
        /// <summary>Vacuum thrust of the engines running in this burn.</summary>
        public double ThrustVac;
        /// <summary>Isp of the burn in vacuum and at the home world's sea level (mass flow weighted over its engines).</summary>
        public double IspVac, IspAsl;
    }

    /// <summary>The home world, read from the game.</summary>
    public sealed class World
    {
        /// <summary>Gravitational parameter, m³/s².</summary>
        public double Mu;
        /// <summary>Radius, m.</summary>
        public double Radius;
        /// <summary>Sidereal rotation period, s (0 or less — the world does not turn).</summary>
        public double RotationPeriod;

        public double SurfaceGravity => Mu / (Radius * Radius);
    }

    /// <summary>How the rating counts (GameData/LauncherRating/Settings.cfg, node LAUNCHER_RATING).</summary>
    public sealed class Settings
    {
        /// <summary>Circular orbit the payload goes to, m above the surface.</summary>
        public double OrbitAltitude = 100000;
        /// <summary>Ascent losses (gravity, drag, steering) added to the ideal Δv, m/s: fitted to the test flight of
        /// 2026-11-30 (todo/launcher-rating-tz.md).</summary>
        public double Losses = 1220;
        /// <summary>Δv spent while the air pressure falls e times, m/s: the engines' Isp goes from sea level to vacuum
        /// by it (the first ≈ 1 500 m/s of an ascent are in dense air).</summary>
        public double PressureFade = 400;
        /// <summary>The least thrust-to-weight ratio at lift-off with the payload.</summary>
        public double MinLiftoffTwr = 1.2;
        /// <summary>An upper stage igniting with a smaller thrust-to-weight ratio needs a steep ascent: a warning.</summary>
        public double SteepTwr = 0.9;
    }

    /// <summary>What the vehicle does with a payload: Δv and thrust-to-weight ratio at ignition, per stock stage.</summary>
    public sealed class StageResult
    {
        public int Stage;
        public double DeltaV;
        public double Twr;
    }

    public enum Verdict
    {
        /// <summary>Lifts at least a tonne.</summary>
        Lifts,
        /// <summary>No burn: no engine, or the stock simulation found no fuel for one.</summary>
        NoEngines,
        /// <summary>Does not reach the orbit even without payload.</summary>
        NoOrbit,
        /// <summary>Reaches it, but lifts off too weak even without payload.</summary>
        WeakLiftoff,
        /// <summary>Reaches the orbit, but with less than a tonne.</summary>
        UnderTonne,
    }

    public sealed class Rating
    {
        public Verdict Verdict;
        /// <summary>The largest payload, t (before rounding down); 0 when it does not lift any.</summary>
        public double Payload;
        /// <summary>The payload of the name: whole tonnes, rounded down.</summary>
        public int Tonnes;
        /// <summary>Δv needed: the ideal one and the losses, m/s.</summary>
        public double Ideal, Budget;
        /// <summary>Δv of the empty vehicle, m/s.</summary>
        public double EmptyDeltaV;
        /// <summary>Thrust-to-weight ratio at lift-off: empty and with the payload of the name.</summary>
        public double EmptyLiftoffTwr, LiftoffTwr;
        /// <summary>Which limit holds the payload: Δv (false) or the lift-off thrust (true).</summary>
        public bool LimitedByLiftoff;
        /// <summary>Per stock stage, first to fire first, with the payload of the name (empty for <see cref="Verdict.NoEngines"/>).</summary>
        public List<StageResult> Stages = new List<StageResult>();
        /// <summary>The weakest upper stage ignites below <see cref="Settings.SteepTwr"/>: its stage number, else null.</summary>
        public int? SteepStage;
        public double SteepTwr;
    }

    /// <summary>The rating of a launch vehicle: the largest payload P on top of it (carried by all stages) that it puts
    /// on a circular orbit, with Δv not less than the budget (ideal Δv of the orbit + losses) and lift-off thrust-to-weight
    /// not less than the minimum. A burn's Δv with payload is Isp·g0·ln((m0 + P) / (m1 + P)); its Isp lies between the
    /// sea level and vacuum ones by the air pressure, which falls e times per <see cref="Settings.PressureFade"/> of Δv
    /// spent. Fuel flow and burn time do not depend on P, so one simulation of the empty vehicle is enough.</summary>
    public static class Ascent
    {
        /// <summary>Standard gravity, the Isp unit (KSP's PhysicsGlobals.GravitationalAcceleration).</summary>
        public const double G0 = 9.80665;

        /// <summary>Δv from the surface to a circular orbit at <paramref name="altitude"/> without losses: a Hohmann
        /// ellipse from the surface (less the speed the turning world gives at its equator) and the circularization.</summary>
        public static double IdealDeltaV(World w, double altitude)
        {
            double r0 = w.Radius, r1 = w.Radius + altitude;
            double vPeri = Math.Sqrt(2 * w.Mu * r1 / (r0 * (r0 + r1)));
            double vApo = Math.Sqrt(2 * w.Mu * r0 / (r1 * (r0 + r1)));
            double vCirc = Math.Sqrt(w.Mu / r1);
            double vTurn = w.RotationPeriod > 0 ? 2 * Math.PI * r0 / w.RotationPeriod : 0;
            return vPeri - vTurn + (vCirc - vApo);
        }

        /// <summary>Δv of the vehicle with <paramref name="payload"/> t on top; <paramref name="stages"/> (optional) gets
        /// Δv and thrust-to-weight at ignition per stock stage.</summary>
        public static double DeltaV(IList<Burn> burns, double payload, Settings s, double gravity, List<StageResult> stages = null)
        {
            double spent = 0;
            StageResult current = null;
            foreach (var b in burns)
            {
                double m0 = b.StartMass + payload, m1 = b.EndMass + payload;
                if (m0 <= 0 || m1 <= 0 || b.IspVac <= 0 || b.StartMass <= b.EndMass) continue;
                double ln = Math.Log(m0 / m1);
                // Mean pressure (share of sea level) over the burn, the span taken at vacuum Isp: exp(−v / fade) averaged
                // from v = spent to spent + Δv.
                double span = b.IspVac * G0 * ln;
                double fade = s.PressureFade;
                double pStart = fade > 0 ? Math.Exp(-spent / fade) : 0;
                double pMean = fade > 0 && span > 0 ? fade * (pStart - Math.Exp(-(spent + span) / fade)) / span : pStart;
                double ispAsl = b.IspAsl > 0 ? Math.Min(b.IspAsl, b.IspVac) : b.IspVac;
                double isp = b.IspVac - (b.IspVac - ispAsl) * pMean;
                double dv = isp * G0 * ln;
                if (stages != null)
                {
                    if (current == null || current.Stage != b.Stage)
                    {
                        // Thrust at ignition: the fuel flow is fixed, the thrust goes with the Isp at that pressure.
                        double ispStart = b.IspVac - (b.IspVac - ispAsl) * pStart;
                        double thrust = b.ThrustVac * ispStart / b.IspVac;
                        current = new StageResult { Stage = b.Stage, Twr = gravity > 0 ? thrust / (m0 * gravity) : 0 };
                        stages.Add(current);
                    }
                    current.DeltaV += dv;
                }
                spent += dv;
            }
            return spent;
        }

        /// <summary>Thrust-to-weight at lift-off: the first burn at sea level.</summary>
        public static double LiftoffTwr(IList<Burn> burns, double payload, double gravity)
        {
            var b = burns.FirstOrDefault(x => x.IspVac > 0 && x.StartMass > x.EndMass);
            if (b == null || gravity <= 0) return 0;
            double ispAsl = b.IspAsl > 0 ? Math.Min(b.IspAsl, b.IspVac) : b.IspVac;
            return b.ThrustVac * ispAsl / b.IspVac / ((b.StartMass + payload) * gravity);
        }

        public static Rating Rate(IList<Burn> burns, World w, Settings s)
        {
            var r = new Rating();
            double g = w.SurfaceGravity;
            r.Ideal = IdealDeltaV(w, s.OrbitAltitude);
            r.Budget = r.Ideal + s.Losses;
            var usable = (burns ?? new List<Burn>()).Where(b => b.IspVac > 0 && b.StartMass > b.EndMass && b.ThrustVac > 0).ToList();
            if (usable.Count == 0)
            {
                r.Verdict = Verdict.NoEngines;
                return r;
            }
            r.EmptyDeltaV = DeltaV(usable, 0, s, g);
            r.EmptyLiftoffTwr = LiftoffTwr(usable, 0, g);

            // Δv falls as the payload grows: the largest payload with Δv ≥ budget, by halving.
            double byDv = 0;
            if (r.EmptyDeltaV >= r.Budget)
            {
                double lo = 0, hi = 1;
                while (DeltaV(usable, hi, s, g) >= r.Budget && hi < 1e7) { lo = hi; hi *= 2; }
                for (int i = 0; i < 80; i++)
                {
                    double mid = (lo + hi) / 2;
                    if (DeltaV(usable, mid, s, g) >= r.Budget) lo = mid; else hi = mid;
                }
                byDv = lo;
            }
            // Lift-off: thrust ≥ minimum × weight.
            var first = usable[0];
            double ispAsl0 = first.IspAsl > 0 ? Math.Min(first.IspAsl, first.IspVac) : first.IspVac;
            double thrustAsl = first.ThrustVac * ispAsl0 / first.IspVac;
            double byLiftoff = s.MinLiftoffTwr > 0 ? thrustAsl / (s.MinLiftoffTwr * g) - first.StartMass : double.MaxValue;

            if (r.EmptyDeltaV < r.Budget) r.Verdict = Verdict.NoOrbit;
            else if (byLiftoff < 0) r.Verdict = Verdict.WeakLiftoff;
            else
            {
                r.LimitedByLiftoff = byLiftoff < byDv;
                r.Payload = Math.Min(byDv, byLiftoff);
                r.Tonnes = (int)Math.Floor(r.Payload + 1e-9);
                r.Verdict = r.Tonnes >= 1 ? Verdict.Lifts : Verdict.UnderTonne;
            }

            // The table: with the payload of the name, or empty when it lifts none.
            double shown = r.Verdict == Verdict.Lifts ? r.Tonnes : 0;
            DeltaV(usable, shown, s, g, r.Stages);
            r.LiftoffTwr = LiftoffTwr(usable, shown, g);
            // The weakest stage after the first one, if it is weak.
            foreach (var st in r.Stages.Skip(1))
                if (st.Twr < s.SteepTwr && (r.SteepStage == null || st.Twr < r.SteepTwr))
                {
                    r.SteepStage = st.Stage;
                    r.SteepTwr = st.Twr;
                }
            return r;
        }
    }
}
