using FlightSheet.Core;
using NUnit.Framework;

namespace FlightSheet.Tests
{
    [TestFixture]
    public class SlicesTests
    {
        const double MunRadius = 400000.0;   // JNSQ; its low band 12–200 km (the terrain up to 10 km)

        [Test]
        public void No_limit_inside_the_band_stays_whole()
        {
            CollectionAssert.AreEqual(new[] { 12000.0, 200000.0 }, Slices.Edges(12000, 200000, new double[0]));
            // limits at the edges or outside do not cut
            CollectionAssert.AreEqual(new[] { 12000.0, 200000.0 },
                Slices.Edges(12000, 200000, new[] { 12000.0, 200000.0, 5000.0, 300000.0 }));
        }

        [Test]
        public void Resource_scanner_at_the_Mun_cuts_the_low_band_at_50_km()
        {
            // AltitudeMin 50 km, AltitudeMax 200 km (= the low/high threshold, the band's top)
            var edges = Slices.Edges(12000, 200000, new[] { 50000.0, 200000.0 });
            CollectionAssert.AreEqual(new[] { 12000.0, 50000.0, 200000.0 }, edges);
            // the piece 50–200 km is counted at 125 km (narrow: the middle), inside the scanner's range
            Assert.AreEqual(125000.0, Slices.Rep(50000, 200000), 1e-6);
            // the whole band's example height (49 km) is below the scanner's 50 km: why it was lost
            Assert.AreEqual(48990.0, Slices.Rep(12000, 200000), 1.0);
        }

        [Test]
        public void A_narrow_piece_is_cut_off_too()
        {
            // the scanner's 200 km under a band edge at 204 km: the piece 200–204 km is its own (counted at its middle, 202 km,
            // where the scanner gives nothing); joined to 50–200 km, that piece's height from above (204 less the margin,
            // 201.75 km) would be on the wrong side of 200 km
            CollectionAssert.AreEqual(new[] { 12000.0, 50000.0, 200000.0, 204000.0 },
                Slices.Edges(12000, 204000, new[] { 50000.0, 200000.0 }));
            Assert.AreEqual(202000.0, Slices.Nearest(200000, 204000, 377000, MunRadius), 1e-6);
            Assert.AreEqual(197750.0, Slices.Nearest(50000, 200000, 377000, MunRadius), 1e-6);
            // two limits 500 m apart: three pieces
            CollectionAssert.AreEqual(new[] { 12000.0, 50000.0, 50500.0, 200000.0 },
                Slices.Edges(12000, 200000, new[] { 50500.0, 50000.0 }));
        }

        [Test]
        public void A_sliver_narrower_than_MinWidth_stays_with_its_neighbour()
        {
            // 50 m under the top, 50 m over the bottom, 50 m over another limit: no piece of their own
            CollectionAssert.AreEqual(new[] { 12000.0, 200000.0 }, Slices.Edges(12000, 200000, new[] { 199950.0 }));
            CollectionAssert.AreEqual(new[] { 12000.0, 200000.0 }, Slices.Edges(12000, 200000, new[] { 12050.0 }));
            CollectionAssert.AreEqual(new[] { 12000.0, 50000.0, 200000.0 },
                Slices.Edges(12000, 200000, new[] { 50050.0, 50000.0 }));
        }

        [Test]
        public void Nearest_height_is_held_inside_the_piece()
        {
            // from 377 km down to the piece 50–200 km: its top less the margin (0.5 % of 450 km = 2.25 km)
            Assert.AreEqual(197750.0, Slices.Nearest(50000, 200000, 377000, MunRadius), 1e-6);
            // inside — the orbit itself
            Assert.AreEqual(120000.0, Slices.Nearest(50000, 200000, 120000, MunRadius), 1e-6);
            // a piece narrower than two margins — its middle
            Assert.AreEqual(50500.0, Slices.Nearest(50000, 51000, 377000, MunRadius), 1e-6);
        }

        [Test]
        public void Margin_at_least_a_kilometre()
        {
            Assert.AreEqual(1000.0, Slices.Margin(60000, 10000), 1e-9);
            Assert.AreEqual(3500.0, Slices.Margin(600000, 100000), 1e-9);
        }
    }
}
