using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Milestones.Core
{
    /// <summary>
    /// The network's «fingerprint» (СЗ13): is it the one that was counted? The relays that count, their orbits and powers, the number and the power of the stations —
    /// not their places —, the settings of the signal. Compared with allowances, not as text: the orbit of a ship visited trembles, and at a nearly round one the
    /// periapsis and the phase jump, each by itself, while the ship is where it was.
    /// </summary>
    public sealed class CommPrint
    {
        const double Axis = 1e-5, Plane = 1e-4, Phase = 1e-3, Power = 1e-6, Metres = 10, Degrees = 1e-3;

        readonly CommScene _scene;
        readonly Dictionary<string, CommRelay> _relays = new Dictionary<string, CommRelay>();

        public double Ut => _scene.Ut;

        public CommPrint(CommScene scene)
        {
            _scene = scene;
            foreach (var r in scene.Relays) _relays[r.Id] = r;
        }

        static bool Near(double a, double b, double share) => Math.Abs(a - b) <= share * Math.Max(Math.Abs(a), Math.Abs(b));

        public bool Same(CommPrint other)
        {
            var a = _scene;
            var b = other._scene;
            if (a.Bodies.Count != b.Bodies.Count || _relays.Count != other._relays.Count || a.Homes.Count != b.Homes.Count || a.HomeBody != b.HomeBody) return false;
            if (!Near(a.PointPower, b.PointPower, Power) || !Near(a.Homes.Sum(h => h.Power), b.Homes.Sum(h => h.Power), Power)) return false;
            for (int i = 0; i < a.Bodies.Count; i++)
                if (a.Bodies[i].Name != b.Bodies[i].Name || !Near(a.Bodies[i].Occluder, b.Bodies[i].Occluder, Power)) return false;
            double t = Math.Max(a.Ut, b.Ut);
            foreach (var r in _relays)
                if (!other._relays.TryGetValue(r.Key, out var q) || !Same(r.Value, q, t)) return false;
            return true;
        }

        bool Same(CommRelay a, CommRelay b, double t)
        {
            if (a.Body != b.Body || !Near(a.Power, b.Power, Power) || a.Orbit == null != (b.Orbit == null)) return false;
            if (a.Orbit == null)
                return Math.Abs(a.Lat - b.Lat) <= Degrees && Math.Abs(Turn((a.Lon - b.Lon) * Math.PI / 180)) <= Degrees * Math.PI / 180 / Math.Max(0.01, Math.Cos(a.Lat * Math.PI / 180))
                       && Math.Abs(a.Alt - b.Alt) <= Metres;
            var o = a.Orbit;
            var p = b.Orbit;
            if (!Near(o.A, p.A, Axis)) return false;
            Axes(o, out var no, out var eo);
            Axes(p, out var np, out var ep);
            if (Far(no, np) > Plane || Far(eo, ep) > Plane) return false;
            double mu = _scene.Bodies[a.Body].Mu;
            return Math.Abs(Turn(Longitude(o, mu, t) - Longitude(p, mu, t))) <= Phase;
        }

        /// <summary>The normal of the plane and the vector of the eccentricity.</summary>
        static void Axes(CommOrbit o, out CommVec normal, out CommVec ecc)
        {
            double cl = Math.Cos(o.Lan), sl = Math.Sin(o.Lan), cw = Math.Cos(o.Argp), sw = Math.Sin(o.Argp), ci = Math.Cos(o.I), si = Math.Sin(o.I);
            normal = new CommVec(sl * si, -cl * si, ci);
            ecc = new CommVec(o.E * (cl * cw - sl * sw * ci), o.E * (sl * cw + cl * sw * ci), o.E * sw * si);
        }

        static double Far(in CommVec a, in CommVec b) => Math.Max(Math.Abs(a.X - b.X), Math.Max(Math.Abs(a.Y - b.Y), Math.Abs(a.Z - b.Z)));

        /// <summary>The mean longitude at that time: node + periapsis + phase.</summary>
        static double Longitude(CommOrbit o, double mu, double t) => o.Lan + o.Argp + (o.M0 + Math.Sqrt(mu / (o.A * o.A * o.A)) * (t - o.Epoch)) % (2 * Math.PI);

        /// <summary>An angle within half a turn.</summary>
        static double Turn(double x) => x - 2 * Math.PI * Math.Round(x / (2 * Math.PI));
    }
}
