using System;
using NUnit.Framework;
using RelayFormation.Core;

namespace RelayFormation.Tests
{
    public class KeplerTests
    {
        const double Mu = 6.5138398e10;   // stock Mun

        static Elements El(double a, double e, double incDeg, double lanDeg, double argDeg, double m0, double epoch = 0) =>
            new Elements(a, e, Kepler.Rad(incDeg), Kepler.Rad(lanDeg), Kepler.Rad(argDeg), m0, epoch);

        [TestCase(800e3, 0.1, 30, 40, 50, 1.0)]
        [TestCase(1200e3, 0.0001, 89, 200, 10, 4.0)]
        [TestCase(500e3, 0.3, 120, 300, 270, 6.0)]
        [TestCase(700e3, 0.02, 5, 10, 300, 0.5)]
        public void ElementsSurviveStateRoundTrip(double a, double e, double inc, double lan, double arg, double m0)
        {
            var el = El(a, e, inc, lan, arg, m0, 1000);
            double ut = 54321;
            var st = Kepler.StateAt(el, Mu, ut);
            var back = Kepler.FromState(st.R, st.V, Mu, ut);
            Assert.That(back.A, Is.EqualTo(a).Within(1e-6 * a));
            Assert.That(back.E, Is.EqualTo(e).Within(1e-8));
            Assert.That(back.Inc, Is.EqualTo(el.Inc).Within(1e-9));
            var st2 = Kepler.StateAt(back, Mu, ut + 3333);
            var st1 = Kepler.StateAt(el, Mu, ut + 3333);
            Assert.That((st2.R - st1.R).Length, Is.LessThan(1e-3));
            Assert.That((st2.V - st1.V).Length, Is.LessThan(1e-6));
        }

        [Test]
        public void CircularEquatorialRoundTripKeepsPosition()
        {
            var el = El(900e3, 0, 0, 0, 0, 2.0, 0);
            var st = Kepler.StateAt(el, Mu, 100);
            var back = Kepler.FromState(st.R, st.V, Mu, 100);
            var again = Kepler.StateAt(back, Mu, 5000);
            Assert.That((again.R - Kepler.StateAt(el, Mu, 5000).R).Length, Is.LessThan(1e-3));
        }

        [Test]
        public void TimeOfTrueLandsOnIt()
        {
            var el = El(800e3, 0.2, 30, 40, 50, 1.0);
            double t = Kepler.TimeOfTrue(el, Mu, 2.5, 100);
            Assert.That(t, Is.GreaterThanOrEqualTo(100));
            Assert.That(t - 100, Is.LessThan(el.Period(Mu)));
            Assert.That(Kepler.WrapPi(Kepler.TrueAnomaly(el, Mu, t) - 2.5), Is.EqualTo(0).Within(1e-9));
        }

        [Test]
        public void NodeFrameIsRadialNormalPrograde()
        {
            var el = El(800e3, 0, 0, 0, 0, 0);
            var st = Kepler.StateAt(el, Mu, 0);   // at +X, moving +Y, normal +Z
            Kepler.NodeAxes(st, out var radial, out var normal, out var prograde);
            Assert.That(radial.X, Is.EqualTo(1).Within(1e-12));
            Assert.That(normal.Z, Is.EqualTo(1).Within(1e-12));
            Assert.That(prograde.Y, Is.EqualTo(1).Within(1e-12));
            var dv = new Vec3(3, -4, 5);
            var round = Kepler.FromNode(st, Kepler.ToNode(st, dv));
            Assert.That((round - dv).Length, Is.LessThan(1e-12));
        }
    }
}
