using System;
using System.Collections.Generic;

// Pure logic of radiation on bases (этап 8.1, И1; rules_radiation.txt 1.1, РД1): a copy of Kerbalism 3.43's own formula of the
// radiation around a vessel (Radiation.Compute, Kerbalism.decompiled.cs:45278-45383) with its belts, magnetopauses and the emission
// of bodies. No KSP or Unity types here: compiled into Homestead.Tests too and checked there against the model's Python copy
// (tools/wolf_economy/economy/radiation_r3.py, vectors from KSPMods/Homestead/tools/gen_radiation_vectors.py). In the game
// Radiation/KerbalismRadiation.cs fills the bodies from Kerbalism's live objects. Rates are rad/h (Kerbalism keeps rad/s).
namespace Homestead.Radiation.Core
{
    /// <summary>A vector in doubles (the copy works in world metres; Kerbalism's scaled space only rescales).</summary>
    public struct V3
    {
        public double X, Y, Z;

        public V3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator *(V3 a, double k) => new V3(a.X * k, a.Y * k, a.Z * k);
        public static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V3 Cross(V3 a, V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public double Magnitude => Math.Sqrt(Dot(this, this));

        public V3 Normalized
        {
            get
            {
                double m = Magnitude;
                return m > 0 ? new V3(X / m, Y / m, Z / m) : this;
            }
        }

        public override string ToString() => $"({X:G6}, {Y:G6}, {Z:G6})";
    }

    /// <summary>Kerbalism's RadiationModel (KerbalismConfig/System/Radiation.cfg): the shapes of the inner and outer belt and the
    /// magnetopause in the body's frame, in body radii (Kerbalism.decompiled.cs:44685-44789). Defaults — Kerbalism's.</summary>
    public sealed class RadModel
    {
        public bool HasInner;
        public double InnerDist, InnerRadius, InnerDeformXY = 1, InnerCompression = 1, InnerExtension = 1;
        public double InnerBorderDist = 0.0001, InnerBorderRadius, InnerBorderDeformXY = 1, InnerDeform;
        public bool HasOuter;
        public double OuterDist, OuterRadius, OuterDeformXY = 1, OuterCompression = 1, OuterExtension = 1;
        public double OuterBorderDist = 0.001, OuterBorderRadius, OuterBorderDeformXY = 1, OuterDeform;
        public bool HasPause;
        public double PauseRadius, PauseCompression = 1, PauseExtension = 1, PauseHeightScale = 1, PauseDeform;

        public bool HasField => HasInner || HasOuter || HasPause;

        static double Deform(double x, double y, double z, double k) =>
            k > 0.001 ? Math.Sin(x * 5) * Math.Sin(y * 7) * Math.Sin(z * 6) * k : 0;

        /// <summary>Signed distance to the inner belt (negative — inside), Inner_func.</summary>
        public double Inner(V3 p)
        {
            double x = p.X * (p.X < 0 ? InnerExtension : InnerCompression), y = p.Y, z = p.Z;
            double n = Math.Sqrt((x * x + z * z) * InnerDeformXY) - InnerDist;
            double n2 = Math.Sqrt(n * n + y * y) - InnerRadius;
            double n3 = Math.Sqrt((x * x + z * z) * InnerBorderDeformXY) - InnerBorderDist;
            double n4 = Math.Sqrt(n3 * n3 + y * y) - InnerBorderRadius;
            return Math.Max(n2, -n4) + Deform(x, y, z, InnerDeform);
        }

        /// <summary>Signed distance to the outer belt, Outer_func.</summary>
        public double Outer(V3 p)
        {
            double x = p.X * (p.X < 0 ? OuterExtension : OuterCompression), y = p.Y, z = p.Z;
            double n = Math.Sqrt((x * x + z * z) * OuterDeformXY) - OuterDist;
            double n2 = Math.Sqrt(n * n + y * y) - OuterRadius;
            double n3 = Math.Sqrt((x * x + z * z) * OuterBorderDeformXY) - OuterBorderDist;
            double n4 = Math.Sqrt(n3 * n3 + y * y) - OuterBorderRadius;
            return Math.Max(n2, -n4) + Deform(x, y, z, OuterDeform);
        }

        /// <summary>Signed distance to the magnetopause (or the heliopause of a star), Pause_func.</summary>
        public double Pause(V3 p)
        {
            double x = p.X * (p.X < 0 ? PauseExtension : PauseCompression), y = p.Y * PauseHeightScale, z = p.Z;
            return Math.Sqrt(x * x + y * y + z * z) - PauseRadius + Deform(x, y, z, PauseDeform);
        }
    }

    /// <summary>
    /// A celestial body as the copy needs it: where it is (radius, parent, orbit — for the averages of a place) and Kerbalism's
    /// RadiationBody (rad/h; a body without a RadiationBody node has none of it — no field, no emission).
    /// </summary>
    public sealed class RadBody
    {
        public string Name;
        /// <summary>Radius, m.</summary>
        public double Radius;
        /// <summary>The body it orbits; null — the star at the root of the chain.</summary>
        public RadBody Parent;
        /// <summary>A star (Kerbalism's Lib.IsSun): the chain of bodies ends here, its pause is the heliopause.</summary>
        public bool IsStar;

        /// <summary>The orbit around <see cref="Parent"/> (semi-major axis m, eccentricity, inclination °) — for the averages.</summary>
        public double Sma, Ecc, IncDeg;
        /// <summary>Tidally locked to its parent (the same side faces it).</summary>
        public bool Locked;

        public RadModel Model;
        /// <summary>RadiationBody values, rad/h; <see cref="Surface"/> ≤ 0 — no emission.</summary>
        public double Inner, InnerGradient = 3.3, Outer, OuterGradient = 2.2, Pause, Surface;
        /// <summary>The solar cycle, s (≤ 0 — none), and its offset, s.</summary>
        public double SolarCycle, SolarCycleOffset;
        /// <summary>The geomagnetic pole (body frame, °) and the field's offset along it, body radii.</summary>
        public double PoleLat = 90, PoleLon, GeomagneticOffset;

        /// <summary>The geomagnetic pole as a unit vector of the body's own frame (RadiationBody constructor).</summary>
        public V3 PoleVector
        {
            get
            {
                double la = PoleLat * Math.PI / 180, lo = PoleLon * Math.PI / 180;
                return new V3(Math.Cos(la) * Math.Cos(lo), Math.Sin(la), Math.Cos(la) * Math.Sin(lo)).Normalized;
            }
        }

        /// <summary>The star of its chain (itself for a star).</summary>
        public RadBody Star
        {
            get
            {
                var b = this;
                while (!b.IsStar && b.Parent != null)
                    b = b.Parent;
                return b;
            }
        }

        /// <summary>The body that orbits the star in its chain (the planet of a moon, the planet itself; the star for a star).</summary>
        public RadBody Planet
        {
            get
            {
                var b = this;
                while (b.Parent != null && !b.Parent.IsStar)
                    b = b.Parent;
                return b;
            }
        }

        /// <summary>From this body to its star (Radiation.Compute walks the same way).</summary>
        public List<RadBody> Chain()
        {
            var list = new List<RadBody>();
            for (var b = this; b != null; b = b.IsStar ? null : b.Parent)
                list.Add(b);
            return list;
        }

        /// <summary>Kerbalism's SolarActivity of this body at the phase of its cycle (rad); 0 without a cycle.</summary>
        public double Activity(double phase, bool clamp)
        {
            if (SolarCycle <= 0)
                return 0;
            return RadiationCopy.Activity(phase, clamp);
        }

        public override string ToString() => Name;
    }

    /// <summary>Kerbalism's settings that the copy reads (Settings.cfg, PreferencesRadiation of the save; Sim.AU).</summary>
    public sealed class RadSettings
    {
        /// <summary>Settings.ExternRadiation, rad/h (cosmic rays outside every field).</summary>
        public double ExternPerHour = 0.04;
        /// <summary>Features.SpaceWeather: without it there are no storms.</summary>
        public bool SpaceWeather = true;
        public double StormFrequency = 0.4, StormDurationHours = 2, StormRadiationPerHour = 5;
        /// <summary>Sim.AU, m (the home body's distance from its star).</summary>
        public double Au = 37525647898.0;
        /// <summary>Radiation.Nominal, rad/h — the floor.</summary>
        public double NominalPerHour = 8.333333333333333E-08 * 3600;
    }

    /// <summary>The parts of the radiation at one moment (rad/h, before the atmosphere's transparency), and where the vessel is.</summary>
    public struct RadParts
    {
        /// <summary>Settings.ExternRadiation.</summary>
        public double Extern;
        /// <summary>The star's heliopause (negative inside it).</summary>
        public double Helio;
        /// <summary>The star's emission (visible star).</summary>
        public double Sun;
        public double Inner, Outer;
        /// <summary>The planets' magnetopauses (negative inside them).</summary>
        public double Pause;
        /// <summary>The emission of bodies other than the star and the vessel's own body (Jool seen from Laythe).</summary>
        public double Emit;
        /// <summary>Inside a planet's magnetopause (storms do not reach), inside a belt.</summary>
        public bool Magnetosphere, Belt;

        public double Sum => Extern + Helio + Sun + Inner + Outer + Pause + Emit;
    }

    /// <summary>Where the bodies are at one moment and how they are turned (world frame).</summary>
    public interface IRadGeometry
    {
        V3 Position(RadBody body);
        /// <summary>The body's rotation axis (the y axis of its untilted frame).</summary>
        V3 RotationAxis(RadBody body);
        /// <summary>The body's geomagnetic pole in the world (the y axis of its tilted frame).</summary>
        V3 MagneticPole(RadBody body);
        /// <summary>The body's solar activity now, unclamped (0 without a cycle).</summary>
        double Activity(RadBody body);
    }

    public static class RadiationCopy
    {
        /// <summary>Kerbalism's clamp of a pause: full at 0,1332 radii inside it.</summary>
        public const double PauseDepth = 0.133200004696846;

        /// <summary>SolarActivity at a phase of the cycle (rad): (−cos θ + sin 75θ ÷ 5 + 0,9) ÷ 2 (Kerbalism.decompiled.cs:44909-44922).</summary>
        public static double Activity(double phase, bool clamp)
        {
            double v = (-Math.Cos(phase) + Math.Sin(phase * 75) / 5 + 0.9) / 2;
            return clamp ? Math.Max(0, Math.Min(1, v)) : v;
        }

        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        /// <summary>
        /// Gsm_space (Kerbalism.decompiled.cs:45050-45149) applied to a point: the point in the body's field frame, body radii. x —
        /// to the star, y — the rotation axis (untilted, the magnetopause) or the geomagnetic pole (tilted, the belts), shifted along y
        /// by the field's offset. A star's frame is the world's axes.
        /// </summary>
        public static V3 FieldFrame(RadBody body, V3 bodyPos, V3 starPos, V3 rotationAxis, V3 magneticPole, bool tilted, V3 point)
        {
            V3 x, y, z;
            if (body.IsStar)
            {
                x = new V3(1, 0, 0);
                y = new V3(0, 1, 0);
                z = new V3(0, 0, 1);
            }
            else
            {
                x = (starPos - bodyPos).Normalized;
                if (!tilted)
                {
                    y = rotationAxis;
                    z = V3.Cross(x, y).Normalized;
                    y = V3.Cross(z, x).Normalized;
                }
                else
                {
                    y = magneticPole.Normalized;
                    z = V3.Cross(x, y).Normalized;
                    x = V3.Cross(y, z).Normalized;
                }
            }
            V3 origin = bodyPos + y * (body.Radius * body.GeomagneticOffset);
            V3 q = (point - origin) * (1 / body.Radius);
            return new V3(V3.Dot(q, x), V3.Dot(q, y), V3.Dot(q, z));
        }

        /// <summary>
        /// Radiation.Compute without storms, emitters and the atmosphere (Kerbalism.decompiled.cs:45307-45348): the parts at a vessel
        /// of <paramref name="main"/> at <paramref name="vessel"/>. <paramref name="visible"/> says whether a body's centre is seen
        /// from the vessel (horizon, eclipses) — for the star's and the other bodies' emission; the vessel's own body never emits
        /// here (Compute skips it).
        /// </summary>
        public static RadParts Parts(RadBody main, V3 vessel, IRadGeometry geo, Func<RadBody, bool> visible, RadSettings settings)
        {
            var parts = new RadParts { Extern = settings.ExternPerHour };
            RadBody star = main.Star;
            V3 starPos = geo.Position(star);
            foreach (var b in main.Chain())
            {
                V3 pos = geo.Position(b);
                var m = b.Model;
                if (b.IsStar)
                {
                    double act = Math.Max(0, Math.Min(1, geo.Activity(b)));
                    if (m != null && m.HasPause)
                    {
                        double dd = m.Pause((vessel - pos) * (1 / b.Radius));
                        parts.Helio += Clamp01(dd / -PauseDepth) * b.Pause * (b.SolarCycle > 0 ? 1 + 0.2 * act : 1);
                    }
                    if (b.Surface > 0 && b != main && visible(b))
                        parts.Sun += Emission(b, pos, vessel, b.SolarCycle > 0 ? 1 + 0.3 * act : 1);
                    continue;
                }
                double own = geo.Activity(b);   // a planet's own cycle (none in the build: 0)
                if (m != null && (m.HasInner || m.HasOuter))
                {
                    V3 p = FieldFrame(b, pos, starPos, geo.RotationAxis(b), geo.MagneticPole(b), true, vessel);
                    if (m.HasInner)
                    {
                        double d = m.Inner(p);
                        parts.Belt |= d < 0;
                        d -= own * 0.25 / m.InnerRadius;
                        parts.Inner += Clamp01(b.InnerGradient * -d / m.InnerRadius) * b.Inner * (1 + own * 0.3);
                    }
                    if (m.HasOuter)
                    {
                        double d = m.Outer(p);
                        parts.Belt |= d < 0;
                        d -= own * 0.25 / m.OuterRadius;
                        parts.Outer += Clamp01(b.OuterGradient * -d / m.OuterRadius) * b.Outer * (1 + own * 0.3);
                    }
                }
                if (m != null && m.HasPause)
                {
                    V3 p = FieldFrame(b, pos, starPos, geo.RotationAxis(b), geo.MagneticPole(b), false, vessel);
                    double d = m.Pause(p);
                    double act = Math.Max(0, Math.Min(1, own));
                    parts.Pause += Clamp01(d / -PauseDepth) * b.Pause * (b.SolarCycle > 0 ? 1 + 0.2 * act : 1);
                    parts.Magnetosphere |= d < 0;
                }
                if (b.Surface > 0 && b != main && visible(b))
                    parts.Emit += Emission(b, pos, vessel, b.SolarCycle > 0 ? 1 + 0.3 * Math.Max(0, Math.Min(1, own)) : 1);
            }
            return parts;
        }

        /// <summary>A body's emission at a distance from its surface: min(surface × R² ÷ d², surface) (DistanceRadiation of r0).</summary>
        static double Emission(RadBody b, V3 pos, V3 vessel, double activityFactor)
        {
            double dist = (pos - vessel).Magnitude - b.Radius;
            return Math.Min(b.Surface * activityFactor * b.Radius * b.Radius / Math.Max(1, dist * dist), b.Surface);
        }

        /// <summary>The segment <paramref name="from"/> -> <paramref name="to"/> passes through the sphere (centre, radius); from inside
        /// it — always (the copy's eclipse test).</summary>
        public static bool Blocked(V3 from, V3 to, V3 centre, double radius)
        {
            V3 d = to - from;
            double length = d.Magnitude;
            if (length <= 0)
                return false;
            V3 u = d * (1 / length);
            V3 oc = centre - from;
            double t = V3.Dot(oc, u);
            if (t < 0 || t > length)
                return oc.Magnitude < radius;
            return (oc - u * t).Magnitude < radius;
        }
    }

    /// <summary>
    /// The mean storm (rules_radiation.txt 1.4; Storm.CreateStorm and RadiationStrength, Kerbalism.decompiled.cs:45530-45555,
    /// 45926-45961): what a storm gives on a sunlit place outside every magnetosphere, averaged over the solar cycle, rad/h. A storm
    /// is checked every 5…6 average storm lengths, starts with chance activity × frequency, lasts (½ + 2 × activity) average lengths
    /// × distance ÷ AU; its strength is stormRadiation × (activity ÷ 2 + ½). A star without a cycle storms at activity 1, strength ½.
    /// </summary>
    public static class StormMean
    {
        /// <summary>Points of the cycle the mean is taken over (the model's NTH).</summary>
        public const int CyclePoints = 7200;

        /// <summary>The share of time in a storm at an activity and a distance (m).</summary>
        public static double Share(double activity, double distance, RadSettings s)
        {
            double p = activity * s.StormFrequency;
            double d = (s.StormDurationHours / 2 + s.StormDurationHours * activity * 2) * distance / s.Au;
            double denominator = s.StormDurationHours * 5.5 + p * d;
            return denominator > 0 ? p * d / denominator : 0;
        }

        /// <summary>The mean storm at a distance from a star with a cycle (<paramref name="cycle"/>) or without, rad/h.</summary>
        public static double At(double distance, bool cycle, RadSettings s)
        {
            if (!s.SpaceWeather)
                return 0;
            if (!cycle)
                return Share(1, distance, s) * s.StormRadiationPerHour * 0.5;
            double sum = 0;
            for (int k = 0; k < CyclePoints; k++)
                sum += Share(Clamped[k], distance, s) * s.StormRadiationPerHour * (Unclamped[k] / 2 + 0.5);
            return sum / CyclePoints;
        }

        /// <summary>The activity at the cycle's points, clamped and not — once for the game (a far planet on an eccentric orbit asks
        /// the mean at thousands of distances: Nara would take seconds with the sines each time).</summary>
        static readonly double[] Clamped = new double[CyclePoints], Unclamped = new double[CyclePoints];

        static StormMean()
        {
            for (int k = 0; k < CyclePoints; k++)
            {
                double th = 2 * Math.PI * (k + 0.5) / CyclePoints;
                Clamped[k] = RadiationCopy.Activity(th, true);
                Unclamped[k] = RadiationCopy.Activity(th, false);
            }
        }
    }
}
