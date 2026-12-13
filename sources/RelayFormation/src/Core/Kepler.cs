using System;

namespace RelayFormation.Core
{
    /// <summary>Keplerian elements of a closed orbit, as the game keeps them (Orbit: inclination, LAN, argument of periapsis,
    /// eccentricity, semi-major axis, mean anomaly at epoch), but angles in radians.</summary>
    public struct Elements
    {
        /// <summary>Semi-major axis, m.</summary>
        public double A;
        public double E;
        public double Inc, Lan, ArgPe;
        /// <summary>Mean anomaly at <see cref="Epoch"/>, radians.</summary>
        public double M0;
        /// <summary>Universal time of <see cref="M0"/>, s.</summary>
        public double Epoch;

        public Elements(double a, double e, double inc, double lan, double argPe, double m0, double epoch)
        {
            A = a;
            E = e;
            Inc = inc;
            Lan = lan;
            ArgPe = argPe;
            M0 = m0;
            Epoch = epoch;
        }

        public double Periapsis => A * (1 - E);
        public double Apoapsis => A * (1 + E);
        public double MeanMotion(double mu) => Math.Sqrt(mu / (A * A * A));
        public double Period(double mu) => 2 * Math.PI / MeanMotion(mu);

        /// <summary>Unit normal of the orbit plane (along the angular momentum).</summary>
        public Vec3 Normal => new Vec3(Math.Sin(Inc) * Math.Sin(Lan), -Math.Sin(Inc) * Math.Cos(Lan), Math.Cos(Inc));

        public override string ToString() =>
            $"a={A:F0} e={E:F5} i={Kepler.Deg(Inc):F3} lan={Kepler.Deg(Lan):F3} w={Kepler.Deg(ArgPe):F3} M0={M0:F4}@{Epoch:F0}";
    }

    public readonly struct State
    {
        public readonly Vec3 R, V;
        public readonly double Ut;

        public State(Vec3 r, Vec3 v, double ut)
        {
            R = r;
            V = v;
            Ut = ut;
        }
    }

    /// <summary>Two-body motion: elements ↔ position and velocity, propagation, the time the orbit reaches a direction.
    /// Frame: right-handed, the reference plane XY (the body's equator in the game), X towards longitude 0 of the nodes.</summary>
    public static class Kepler
    {
        public const double TwoPi = 2 * Math.PI;

        public static double Deg(double rad) => rad * 180 / Math.PI;
        public static double Rad(double deg) => deg * Math.PI / 180;

        /// <summary>An angle brought to 0..2π.</summary>
        public static double Wrap(double a)
        {
            a %= TwoPi;
            return a < 0 ? a + TwoPi : a;
        }

        /// <summary>An angle brought to -π..π.</summary>
        public static double WrapPi(double a)
        {
            a = Wrap(a);
            return a > Math.PI ? a - TwoPi : a;
        }

        public static double MeanAnomaly(Elements el, double mu, double ut) => Wrap(el.M0 + el.MeanMotion(mu) * (ut - el.Epoch));

        public static double EccentricFromMean(double m, double e)
        {
            double ea = e < 0.8 ? m : Math.PI;
            for (int i = 0; i < 50; i++)
            {
                double f = ea - e * Math.Sin(ea) - m;
                double d = f / (1 - e * Math.Cos(ea));
                ea -= d;
                if (Math.Abs(d) < 1e-13) break;
            }
            return ea;
        }

        public static double TrueFromEccentric(double ea, double e) =>
            2 * Math.Atan2(Math.Sqrt(1 + e) * Math.Sin(ea / 2), Math.Sqrt(1 - e) * Math.Cos(ea / 2));

        public static double MeanFromTrue(double nu, double e)
        {
            double ea = 2 * Math.Atan2(Math.Sqrt(1 - e) * Math.Sin(nu / 2), Math.Sqrt(1 + e) * Math.Cos(nu / 2));
            return Wrap(ea - e * Math.Sin(ea));
        }

        public static double TrueAnomaly(Elements el, double mu, double ut) =>
            TrueFromEccentric(EccentricFromMean(MeanAnomaly(el, mu, ut), el.E), el.E);

        /// <summary>Perifocal axes in the frame: P to the periapsis, Q 90° further along the motion.</summary>
        public static void Axes(Elements el, out Vec3 p, out Vec3 q)
        {
            double cO = Math.Cos(el.Lan), sO = Math.Sin(el.Lan), ci = Math.Cos(el.Inc), si = Math.Sin(el.Inc);
            double cw = Math.Cos(el.ArgPe), sw = Math.Sin(el.ArgPe);
            p = new Vec3(cO * cw - sO * sw * ci, sO * cw + cO * sw * ci, sw * si);
            q = new Vec3(-cO * sw - sO * cw * ci, -sO * sw + cO * cw * ci, cw * si);
        }

        public static State StateAt(Elements el, double mu, double ut)
        {
            double nu = TrueAnomaly(el, mu, ut);
            return StateAtTrue(el, mu, nu, ut);
        }

        public static State StateAtTrue(Elements el, double mu, double nu, double ut)
        {
            Axes(el, out var p, out var q);
            double pSemi = el.A * (1 - el.E * el.E);
            double r = pSemi / (1 + el.E * Math.Cos(nu));
            double k = Math.Sqrt(mu / pSemi);
            var pos = p * (r * Math.Cos(nu)) + q * (r * Math.Sin(nu));
            var vel = p * (-k * Math.Sin(nu)) + q * (k * (el.E + Math.Cos(nu)));
            return new State(pos, vel, ut);
        }

        /// <summary>Elements of the orbit through a position and velocity (closed orbits). Circular or equatorial orbits get
        /// the angles they lack set to 0, the anomaly then counted from the node or from X, as the game does.</summary>
        public static Elements FromState(Vec3 r, Vec3 v, double mu, double ut)
        {
            var h = Vec3.Cross(r, v);
            double rl = r.Length, v2 = Vec3.Dot(v, v);
            var ev = (r * (v2 - mu / rl) - v * Vec3.Dot(r, v)) / mu;
            double e = ev.Length;
            double a = 1 / (2 / rl - v2 / mu);
            double hl = h.Length;
            double inc = Math.Acos(Math.Max(-1, Math.Min(1, h.Z / hl)));
            var node = new Vec3(-h.Y, h.X, 0);
            double nl = node.Length;
            const double tiny = 1e-11;
            double lan, argPe, nu;
            var hu = h / hl;
            if (nl / hl < tiny)
            {
                // equatorial: no node line; the nodes counted from X
                lan = 0;
                var xAxis = new Vec3(1, 0, 0);
                var yAxis = Vec3.Cross(hu, xAxis);
                if (e < tiny)
                {
                    argPe = 0;
                    nu = Math.Atan2(Vec3.Dot(r, yAxis), Vec3.Dot(r, xAxis));
                }
                else
                {
                    argPe = Math.Atan2(Vec3.Dot(ev, yAxis), Vec3.Dot(ev, xAxis));
                    nu = Math.Atan2(Vec3.Dot(Vec3.Cross(ev, r), hu), Vec3.Dot(ev, r));
                }
            }
            else
            {
                lan = Math.Atan2(node.Y, node.X);
                var nu1 = node / nl;
                var nPerp = Vec3.Cross(hu, nu1);
                if (e < tiny)
                {
                    argPe = 0;
                    nu = Math.Atan2(Vec3.Dot(r, nPerp), Vec3.Dot(r, nu1));
                }
                else
                {
                    argPe = Math.Atan2(Vec3.Dot(ev, nPerp), Vec3.Dot(ev, nu1));
                    nu = Math.Atan2(Vec3.Dot(Vec3.Cross(ev, r), hu), Vec3.Dot(ev, r));
                }
            }
            return new Elements(a, e, inc, Wrap(lan), Wrap(argPe), MeanFromTrue(nu, e), ut);
        }

        /// <summary>The true anomaly at which the orbit passes through a direction lying in its plane.</summary>
        public static double TrueAnomalyOfDirection(Elements el, Vec3 dir)
        {
            Axes(el, out var p, out var q);
            return Math.Atan2(Vec3.Dot(dir, q), Vec3.Dot(dir, p));
        }

        /// <summary>The first universal time not earlier than <paramref name="after"/> at which the orbit is at the true
        /// anomaly <paramref name="nu"/>.</summary>
        public static double TimeOfTrue(Elements el, double mu, double nu, double after)
        {
            double n = el.MeanMotion(mu);
            double mNow = MeanAnomaly(el, mu, after);
            double mAt = MeanFromTrue(nu, el.E);
            return after + Wrap(mAt - mNow) / n;
        }

        /// <summary>Unit vectors of the node frame of the game at a state (ManeuverNode.DeltaV): x radial out (in the plane,
        /// square to the velocity), y normal (along the angular momentum), z prograde.</summary>
        public static void NodeAxes(State s, out Vec3 radial, out Vec3 normal, out Vec3 prograde)
        {
            prograde = s.V.Unit;
            normal = Vec3.Cross(s.R, s.V).Unit;
            radial = Vec3.Cross(prograde, normal);
        }

        /// <summary>A velocity change in the node frame of the game (radial, normal, prograde).</summary>
        public static Vec3 ToNode(State s, Vec3 dv)
        {
            NodeAxes(s, out var x, out var y, out var z);
            return new Vec3(Vec3.Dot(dv, x), Vec3.Dot(dv, y), Vec3.Dot(dv, z));
        }

        /// <summary>A velocity change given in the node frame, back in the frame of the orbit.</summary>
        public static Vec3 FromNode(State s, Vec3 node)
        {
            NodeAxes(s, out var x, out var y, out var z);
            return x * node.X + y * node.Y + z * node.Z;
        }
    }
}
