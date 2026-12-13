using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SurveyedLanding.Core;

namespace SurveyedLanding.Tests
{
    [TestFixture]
    public class GeoTests
    {
        const double MunRadius = 400000.0;   // JNSQ

        // SCANsat's own index functions (SCANUtil.icLON / icLAT), for comparison.
        static int ScanLon(double lon) => (int)(lon + 360.0 + 180.0) % 360;
        static int ScanLat(double lat) => (int)(lat + 180.0 + 90.0) % 180;

        [Test]
        public void Cell_indexes_are_scansats()
        {
            foreach (double lon in new[] { -180.0, -179.99, -0.5, 0.0, 0.5, 45.3, 179.99 })
                Assert.AreEqual(ScanLon(lon), Geo.CellLon(lon), $"lon {lon}");
            foreach (double lat in new[] { -90.0, -89.5, -0.01, 0.0, 33.3, 89.99 })
                Assert.AreEqual(ScanLat(lat), Geo.CellLat(lat), $"lat {lat}");
            // a longitude past 180 wraps as SCANsat's does
            Assert.AreEqual(ScanLon(-180.0), Geo.CellLon(180.0));
            Assert.AreEqual(Geo.CellLon(-170.0), Geo.CellLon(190.0));
            // the north pole itself: the last row (SCANsat's formula gives row 0, the south pole)
            Assert.AreEqual(179, Geo.CellLat(90.0));
        }

        [Test]
        public void Cell_centres_fall_in_their_cells()
        {
            for (int i = 0; i < 360; i++)
                Assert.AreEqual(i, Geo.CellLon(Geo.CellCentreLon(i)));
            for (int i = 0; i < 180; i++)
                Assert.AreEqual(i, Geo.CellLat(Geo.CellCentreLat(i)));
        }

        [Test]
        public void Distance_of_a_degree_on_the_equator()
        {
            double d = Geo.Distance(MunRadius, 0, 0, 0, 1);
            Assert.AreEqual(MunRadius * Math.PI / 180.0, d, 1e-6);
            Assert.AreEqual(d, Geo.Distance(MunRadius, Unit.Of(0, 0), Unit.Of(0, 1)), 1e-3);
            // across the date line
            Assert.AreEqual(d, Geo.Distance(MunRadius, 0, 179.5, 0, -179.5), 1e-6);
        }

        [Test]
        public void Offset_goes_the_distance_and_the_way()
        {
            Geo.Offset(MunRadius, 10, 20, 0, 5000, out double lat, out double lon);
            Assert.Greater(lat, 10);
            Assert.AreEqual(20, lon, 1e-9);
            Assert.AreEqual(5000, Geo.Distance(MunRadius, 10, 20, lat, lon), 1e-3);
            Geo.Offset(MunRadius, 10, 20, 90, 5000, out lat, out lon);
            Assert.Greater(lon, 20);
            Assert.AreEqual(5000, Geo.Distance(MunRadius, 10, 20, lat, lon), 1e-3);
            // over the date line the longitude wraps
            Geo.Offset(MunRadius, 0, 179.99, 90, 5000, out lat, out lon);
            Assert.Less(lon, -179);
        }

        static HashSet<KeyValuePair<int, int>> Around(double lat, double lon, double metres) =>
            new HashSet<KeyValuePair<int, int>>(Geo.CellsAround(MunRadius, lat, lon, metres));

        [Test]
        public void Margin_inside_one_cell_is_that_cell()
        {
            // 1 km on the Mun is 0.14°: a point in the middle of a cell needs only its own cell
            var cells = Around(0.5, 0.5, 1000);
            CollectionAssert.AreEquivalent(new[] { new KeyValuePair<int, int>(180, 90) }, cells);
        }

        [Test]
        public void Margin_near_a_cell_corner_takes_the_neighbours()
        {
            var cells = Around(0.05, 0.05, 1000);   // near the corner of four cells
            CollectionAssert.AreEquivalent(new[]
            {
                new KeyValuePair<int, int>(179, 89), new KeyValuePair<int, int>(180, 89),
                new KeyValuePair<int, int>(179, 90), new KeyValuePair<int, int>(180, 90),
            }, cells);
        }

        [Test]
        public void Margin_box_covers_the_whole_circle()
        {
            // every point of the circle lies in a listed cell, at several latitudes
            var rnd = new Random(7);
            foreach (double lat in new[] { 0.3, 45.7, 70.2, 85.9, -60.4 })
            {
                double lon = rnd.NextDouble() * 360 - 180;
                var cells = Around(lat, lon, 30000);
                for (int k = 0; k < 360; k++)
                {
                    Geo.Offset(MunRadius, lat, lon, k, 30000, out double la, out double lo);
                    Assert.IsTrue(cells.Contains(new KeyValuePair<int, int>(Geo.CellLon(lo), Geo.CellLat(la))), $"lat {lat}, bearing {k}");
                }
            }
        }

        [Test]
        public void Margin_wraps_over_the_date_line_and_takes_whole_rows_at_a_pole()
        {
            var cells = Around(0.5, 179.95, 1000);
            CollectionAssert.AreEquivalent(new[] { new KeyValuePair<int, int>(359, 90), new KeyValuePair<int, int>(0, 90) }, cells);

            var polar = Around(89.9, 10, 1000);
            Assert.AreEqual(360, polar.Count(c => c.Value == 179));
            Assert.IsTrue(polar.All(c => c.Value == 179));
        }

        [Test]
        public void Dms_as_mechjeb_takes_it()
        {
            Assert.AreEqual("43° 30' 0\" N", Geo.Dms(43.5, true));
            Assert.AreEqual("127° 20' 6\" W", Geo.Dms(-127.335, false));
            // 59.9999" rounds up into the next minute and degree
            Assert.AreEqual("11° 0' 0\" S", Geo.Dms(-10.99999, true));
            Assert.AreEqual("0° 0' 0\" E", Geo.Dms(0.0, false));
        }

        [Test]
        public void Divert_and_impact_speed()
        {
            Assert.AreEqual(100.0, Geo.DivertDv(5000, 100), 1e-9);
            Assert.IsTrue(double.IsPositiveInfinity(Geo.DivertDv(5000, 0.5)));
            // falling from rest at 2R to R: v = sqrt(mu / R)
            double mu = 6.5138398e10;
            Assert.AreEqual(Math.Sqrt(mu / MunRadius), Geo.ImpactSpeed(mu, 2 * MunRadius, 0, MunRadius), 1e-6);
        }
    }
}
