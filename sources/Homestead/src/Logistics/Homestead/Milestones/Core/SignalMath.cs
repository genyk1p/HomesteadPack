using System;
using System.Collections.Generic;

// Milestones of relay networks (todo/comm-milestones-tz.md СВЗ-1; rules — tools/wolf_economy/economy/rules_comm.txt СЗ1–СЗ16): what goes into the count and the
// signal's formulas. No KSP or Unity types here: compiled into Homestead.Tests too. Units: metres, seconds, radians; places on a body — degrees.
namespace Homestead.Milestones.Core
{
    /// <summary>The model's numbers of the milestones (balance.toml comm_milestones), read from Finance/Model.cfg.</summary>
    public sealed class CommNumbers
    {
        /// <summary>Points for one level per unit of the body's recoveryValue (ВС3).</summary>
        public double PointsPerRv;
        /// <summary>The worst place's share of the time: level 1; levels 2 and 3 (СЗ6).</summary>
        public double Level1Share, Level2Share;
        /// <summary>A hop of the way counts with a signal not weaker than this (СЗ1).</summary>
        public double MinSignal;
        /// <summary>Days of the home world ahead (СЗ5); a network that has not changed is counted again after so many (СЗ13).</summary>
        public double HorizonDays, RecheckDays;
        public int TimeSamples, SurfacePoints;
        /// <summary>No count above this time warp (СЗ13).</summary>
        public double MaxWarp;
        /// <summary>The hint of a height (СЗ14): the semi-major axis in radii of the body, not over this share of its sphere of influence.</summary>
        public double HintRadii, HintSoiShare;
        /// <summary>Part names: the antenna of the probe at a place (СЗ2); the relay the hint is for while the body has none.</summary>
        public string PointAntenna, HintAntenna;
    }

    public struct CommVec
    {
        public double X, Y, Z;

        public CommVec(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>The direction of a place on a body whose turn is 0, degrees.</summary>
        public static CommVec Of(double lat, double lon)
        {
            lat *= Math.PI / 180;
            lon *= Math.PI / 180;
            return new CommVec(Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
        }

        public double Lat => Math.Asin(Math.Max(-1, Math.Min(1, Z))) * 180 / Math.PI;
        public double Lon => Math.Atan2(Y, X) * 180 / Math.PI;
    }

    /// <summary>A closed orbit about its body: pure Kepler (Ф9).</summary>
    public sealed class CommOrbit
    {
        public readonly double A, E, I, Lan, Argp, M0, Epoch;
        double _n, _b, _px, _py, _pz, _qx, _qy, _qz;

        public CommOrbit(double a, double e, double i, double lan, double argp, double m0, double epoch)
        {
            A = a;
            E = e;
            I = i;
            Lan = lan;
            Argp = argp;
            M0 = m0;
            Epoch = epoch;
        }

        public double Apoapsis => A * (1 + E);
        public double Periapsis => A * (1 - E);

        /// <summary>Before <see cref="At"/>: the mean motion about a body of this μ and the plane's axes.</summary>
        internal void Prepare(double mu)
        {
            _n = Math.Sqrt(mu / (A * A * A));
            _b = A * Math.Sqrt(1 - E * E);
            double cl = Math.Cos(Lan), sl = Math.Sin(Lan), cw = Math.Cos(Argp), sw = Math.Sin(Argp), ci = Math.Cos(I), si = Math.Sin(I);
            _px = cl * cw - sl * sw * ci;
            _py = sl * cw + cl * sw * ci;
            _pz = sw * si;
            _qx = -cl * sw - sl * cw * ci;
            _qy = -sl * sw + cl * cw * ci;
            _qz = cw * si;
        }

        /// <summary>The place at that time from the body's centre.</summary>
        internal CommVec At(double t)
        {
            double m = (M0 + _n * (t - Epoch)) % (2 * Math.PI);
            double x = E < 0.8 ? m + E * Math.Sin(m) : Math.PI, sin = 0, cos = 0;
            for (int i = 0; i < 60; i++)
            {
                sin = Math.Sin(x);
                cos = Math.Cos(x);
                double d = (x - E * sin - m) / (1 - E * cos);
                x -= d;
                if (Math.Abs(d) < 1e-9) break;   // the step is quadratic: the next one would be under 1e-17
            }
            sin = Math.Sin(x);
            cos = Math.Cos(x);
            double u = A * (cos - E), v = _b * sin;
            return new CommVec(u * _px + v * _qx, u * _py + v * _qy, u * _pz + v * _qz);
        }
    }

    public sealed class CommBody
    {
        public string Name;
        /// <summary>Index of the body it goes round, before it in the list; -1 — the root.</summary>
        public int Parent = -1;
        public bool Star;
        public double Radius, Mu;
        /// <summary>The sphere that shuts the signal off: radius × the game's occlusion multiplier (Ф4).</summary>
        public double Occluder;
        /// <summary>Period of its turn, s, 0 — it does not turn; the angle at UT 0.</summary>
        public double Period, Angle0;
        public double Soi = double.PositiveInfinity;
        /// <summary>Height of the atmosphere's top, 0 — none.</summary>
        public double AtmosphereTop;
        public CommOrbit Orbit;
    }

    /// <summary>A ship that relays: on an orbit, or standing at a place of its body.</summary>
    public sealed class CommRelay
    {
        public string Id, Name;
        public int Body;
        /// <summary>The game's power of its relay antennas, the range modifier in it (Ф3).</summary>
        public double Power;
        /// <summary>Null — it stands at <see cref="Lat"/>, <see cref="Lon"/>, <see cref="Alt"/>.</summary>
        public CommOrbit Orbit;
        public double Lat, Lon, Alt;
    }

    /// <summary>A ground station of the home body (Ф5).</summary>
    public sealed class CommHome
    {
        public double Lat, Lon, Alt, Power;
    }

    /// <summary>The network as it is now: all that the count needs of the game (СВЗ-2).</summary>
    public sealed class CommScene
    {
        /// <summary>Parents before their children; the first is the root.</summary>
        public readonly List<CommBody> Bodies = new List<CommBody>();
        /// <summary>The relays that count (СЗ3).</summary>
        public List<CommRelay> Relays = new List<CommRelay>();
        public readonly List<CommHome> Homes = new List<CommHome>();
        public int HomeBody;
        /// <summary>Power of the simple antenna at a place, the range modifier in it (СЗ2).</summary>
        public double PointPower;
        public double Ut;

        public int Find(string body) => Bodies.FindIndex(b => b.Name == body);

        /// <summary>The same with other relays (a test, the longest gap without those that never have a link).</summary>
        public CommScene With(IEnumerable<CommRelay> relays)
        {
            var s = new CommScene { HomeBody = HomeBody, PointPower = PointPower, Ut = Ut, Relays = new List<CommRelay>(relays) };
            s.Bodies.AddRange(Bodies);
            s.Homes.AddRange(Homes);
            return s;
        }

        static void Need(bool ok, string what)
        {
            if (!ok) throw new ArgumentException("the network's snapshot: " + what);
        }

        static bool Real(params double[] v)
        {
            foreach (double x in v)
                if (double.IsNaN(x) || double.IsInfinity(x)) return false;
            return true;
        }

        static bool Closed(CommOrbit o) => Real(o.A, o.E, o.I, o.Lan, o.Argp, o.M0, o.Epoch) && o.A > 0 && o.E >= 0 && o.E < 1;

        /// <summary>One relay by itself, before it goes into the scene: a ship whose numbers are none is left out, not the whole count.</summary>
        public void Check(CommRelay r)
        {
            Need(r.Body >= 0 && r.Body < Bodies.Count && Real(r.Power) && r.Power > 0, "relay " + r.Name);
            Need(r.Orbit != null ? Closed(r.Orbit) && Bodies[r.Body].Mu > 0 : Real(r.Lat, r.Lon, r.Alt), "the place of " + r.Name);
        }

        /// <summary>A number that is none would quietly give «no link»: refused instead.</summary>
        public void Check()
        {
            Need(Real(Ut, PointPower) && PointPower > 0, $"UT {Ut}, the simple antenna {PointPower}");
            Need(HomeBody >= 0 && HomeBody < Bodies.Count, "no home body");
            Need(Homes.Count > 0, "no ground station");
            for (int i = 0; i < Bodies.Count; i++)
            {
                var b = Bodies[i];
                Need(Real(b.Radius, b.Mu, b.Occluder, b.Period, b.Angle0, b.AtmosphereTop) && b.Radius > 0 && b.Occluder >= 0 && !double.IsNaN(b.Soi), "body " + b.Name);
                Need(b.Parent < i && b.Parent >= -1, $"body {b.Name} stands before the one it goes round");
                Need(b.Orbit == null ? b.Parent < 0 : b.Parent >= 0 && Closed(b.Orbit) && Bodies[b.Parent].Mu > 0, "the orbit of " + b.Name);
            }
            foreach (var h in Homes) Need(Real(h.Lat, h.Lon, h.Alt, h.Power) && h.Power > 0, "a ground station");
            foreach (var r in Relays) Check(r);
        }
    }

    public static class SignalMath
    {
        /// <summary>The signal's strength at this share of the greatest range: (3 − 2x)·x², x = 1 − d (Ф2).</summary>
        public static double Strength(double d)
        {
            double x = 1 - d;
            return x <= 0 ? 0 : x >= 1 ? 1 : (3 - 2 * x) * x * x;
        }

        /// <summary>The share of the greatest range where the strength is this much.</summary>
        public static double ShareOf(double signal)
        {
            double lo = 0, hi = 1;
            for (int i = 0; i < 80; i++)
            {
                double m = (lo + hi) / 2;
                if (Strength(m) > signal) lo = m;
                else hi = m;
            }
            return (lo + hi) / 2;
        }

        /// <summary>Above this height, m, the simple antenna hears a satellite at the edge of its sight weaker than the least signal; null — there is no such height over
        /// the surface: it is not heard from here at all.</summary>
        public static double? TopHeight(CommBody body, double pointPower, double power, double minSignal)
        {
            double r = body.Radius, k = Math.Min(1, body.Occluder / r), s = ShareOf(minSignal) * Math.Sqrt(pointPower * power), edge = r * Math.Sqrt(1 - k * k);
            if (s < edge) return null;
            double height = Math.Sqrt((s - edge) * (s - edge) + k * r * k * r) - r;
            return height > 0 ? height : (double?)null;
        }

        /// <summary>The semi-major axis of the hint (СЗ14): so many radii, inside the sphere of influence, over the atmosphere.</summary>
        public static double HintAxis(CommBody body, CommNumbers n)
        {
            double a = Math.Min(n.HintRadii * body.Radius, n.HintSoiShare * body.Soi);
            return body.AtmosphereTop > 0 ? Math.Max(a, 1.02 * (body.Radius + body.AtmosphereTop + 10000)) : a;
        }
    }
}
