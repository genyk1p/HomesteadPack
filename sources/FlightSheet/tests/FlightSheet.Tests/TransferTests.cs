using System;
using FlightSheet.Core;
using NUnit.Framework;

namespace FlightSheet.Tests
{
    [TestFixture]
    public class TransferTests
    {
        const double EarthMu = 3.986004418e14;
        const double Inf = double.PositiveInfinity;

        /// <summary>From inclination 0, argument of periapsis 0, to inclination <paramref name="turn"/>.</summary>
        static double Dv(double rp, double ra, double rt, double turn, double soi) =>
            Transfer.DeltaV(EarthMu, rp, ra, rt, 0, turn, 0, soi);

        [Test]
        public void Hohmann_LEO_to_GEO_is_the_textbook_number()
        {
            // 6 678 km -> 42 164 km: 2 426 + 1 467 = 3 893 m/s
            Assert.AreEqual(3893, Dv(6678e3, 6678e3, 42164e3, 0, Inf), 5);
        }

        [Test]
        public void Turn_of_a_circular_orbit_by_90_is_v_root_2()
        {
            double r = 7000e3, v = Math.Sqrt(EarthMu / r);
            Assert.AreEqual(v * Math.Sqrt(2), Dv(r, r, r, 90, Inf), 1e-6 * v);
        }

        [Test]
        public void Already_there_costs_nothing()
        {
            Assert.AreEqual(0, Dv(7000e3, 7000e3, 7000e3, 0, Inf), 1e-6);
        }

        [Test]
        public void Rounding_an_ellipse_at_its_apoapsis_is_one_impulse()
        {
            double rp = 7000e3, ra = 9000e3;
            double expect = Math.Sqrt(EarthMu / ra) - Transfer.Vis(EarthMu, ra, 0.5 * (rp + ra));
            Assert.AreEqual(expect, Dv(rp, ra, ra, 0, Inf), 1e-6);
        }

        [Test]
        public void Turn_with_the_climb_is_cheaper_than_apart()
        {
            double r1 = 7000e3, r2 = 12000e3;
            double flat = Dv(r1, r1, r2, 0, Inf);
            double turn = Dv(r2, r2, r2, 30, Inf);
            double both = Dv(r1, r1, r2, 30, Inf);
            Assert.Less(both, flat + turn);
            Assert.Greater(both, flat);
        }

        [Test]
        public void A_big_turn_goes_high_when_the_sphere_lets_it()
        {
            double r = 7000e3, v = Math.Sqrt(EarthMu / r);
            double near = Dv(r, r, r, 90, 1.2 * r);      // no room above: the turn in place
            double far = Dv(r, r, r, 90, 100 * r);       // raise, turn at the top, come down
            Assert.AreEqual(v * Math.Sqrt(2), near, 1e-3 * v);
            Assert.Less(far, near);
        }

        [Test]
        public void Turn_on_the_line_of_nodes_is_the_change_of_inclination()
        {
            Assert.AreEqual(30 * Math.PI / 180, Transfer.TurnAt(40 * Math.PI / 180, 70 * Math.PI / 180, 0), 1e-12);
        }

        [Test]
        public void Turn_off_the_nodes_costs_more_or_cannot_be_done()
        {
            double d = Math.PI / 180;
            // at 30° latitude (orbit 30°, the apsis at its highest point) to 90°: more than 60°
            Assert.Greater(Transfer.TurnAt(30 * d, 90 * d, 30 * d), 60 * d);
            // an equatorial plane does not pass 60° latitude
            Assert.IsNaN(Transfer.TurnAt(60 * d, 0, 60 * d));
        }

        [Test]
        public void An_ellipse_with_its_apsides_off_the_nodes_pays_more()
        {
            double rp = 7000e3, ra = 9000e3, rt = 9000e3;
            double onNodes = Transfer.DeltaV(EarthMu, rp, ra, rt, 30, 90, 0, Inf);
            double offNodes = Transfer.DeltaV(EarthMu, rp, ra, rt, 30, 90, 90, Inf);
            Assert.Greater(offNodes, onNodes);
            // to the equator from 60° with the apsides at the highest latitude: only on the final circular orbit
            double rounded = Dv(rt, rt, rt, 0, Inf);
            Assert.IsFalse(double.IsInfinity(Transfer.DeltaV(EarthMu, rp, ra, rt, 60, 0, 90, Inf)));
            Assert.Greater(Transfer.DeltaV(EarthMu, rp, ra, rt, 60, 0, 90, Inf), rounded);
        }

        [Test]
        public void Bad_input_is_NaN()
        {
            Assert.IsNaN(Transfer.DeltaV(0, 1, 1, 1, 0, 0, 0, Inf));
            Assert.IsNaN(Dv(9000e3, 7000e3, 8000e3, 0, Inf));
        }
    }
}
