using System.Collections.Generic;
using FlightSheet.Core;
using NUnit.Framework;

namespace FlightSheet.Tests
{
    [TestFixture]
    public class CellsTests
    {
        const double MunRadius = 400000.0;   // JNSQ

        [Test]
        public void Indexes_are_scansats()
        {
            foreach (double lon in new[] { -180.0, -0.5, 0.0, 45.3, 179.99 })
                Assert.AreEqual((int)(lon + 360.0 + 180.0) % 360, Cells.Lon(lon), $"lon {lon}");
            foreach (double lat in new[] { -90.0, -0.01, 0.0, 89.99 })
                Assert.AreEqual((int)(lat + 180.0 + 90.0) % 180, Cells.Lat(lat), $"lat {lat}");
        }

        [Test]
        public void Margin_in_a_cell_middle_and_at_a_corner()
        {
            CollectionAssert.AreEquivalent(new[] { new KeyValuePair<int, int>(180, 90) }, Cells.Around(MunRadius, 0.5, 0.5, 1000));
            CollectionAssert.AreEquivalent(new[]
            {
                new KeyValuePair<int, int>(179, 89), new KeyValuePair<int, int>(180, 89),
                new KeyValuePair<int, int>(179, 90), new KeyValuePair<int, int>(180, 90),
            }, Cells.Around(MunRadius, 0.05, 0.05, 1000));
            // over the date line
            CollectionAssert.AreEquivalent(new[] { new KeyValuePair<int, int>(359, 90), new KeyValuePair<int, int>(0, 90) },
                Cells.Around(MunRadius, 0.5, 179.95, 1000));
        }
    }
}
