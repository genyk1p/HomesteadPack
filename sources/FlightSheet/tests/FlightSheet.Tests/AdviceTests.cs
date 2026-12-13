using FlightSheet.Core;
using NUnit.Framework;

namespace FlightSheet.Tests
{
    [TestFixture]
    public class AdviceTests
    {
        static OrbitChoice C(double sci, double dv) => new OrbitChoice(sci, dv);

        [Test]
        public void Yes_the_most_new_science_it_can_reach()
        {
            var r = Advice.Choose(new[] { C(5, 200), C(22, 1450), C(15, 420) }, 1, 10, 1200);
            Assert.AreEqual(AdviceKind.Yes, r.Kind);
            Assert.AreEqual(2, r.Chosen);
            Assert.AreEqual(1, r.Better);   // 22 is better, 1 450 x 1.1 > 1 200
        }

        [Test]
        public void Same_science_the_cheaper()
        {
            var r = Advice.Choose(new[] { C(15, 900), C(15.02, 420) }, 1, 10, 1200);
            Assert.AreEqual(1, r.Chosen);
            Assert.AreEqual(-1, r.Better);
        }

        [Test]
        public void The_reserve_counts()
        {
            Assert.AreEqual(AdviceKind.No, Advice.Choose(new[] { C(15, 1100) }, 1, 10, 1200).Kind);       // 1 210 > 1 200
            Assert.AreEqual(AdviceKind.Yes, Advice.Choose(new[] { C(15, 1090) }, 1, 10, 1200).Kind);      // 1 199
        }

        [Test]
        public void No_new_science_comes_first()
        {
            var r = Advice.Choose(new[] { C(0.4, 100), C(0.2, 50) }, 1, 10, double.NaN);
            Assert.AreEqual(AdviceKind.No, r.Kind);
            Assert.AreEqual(AdviceWhy.NoNewScience, r.Why);
            Assert.AreEqual(0.4, r.MaxNewScience, 1e-9);
            Assert.AreEqual(AdviceWhy.NoNewScience, Advice.Choose(new OrbitChoice[0], 1, 10, 1000).Why);
        }

        [Test]
        public void Unknown_vessel_dv_names_the_cheapest()
        {
            var r = Advice.Choose(new[] { C(15, 900), C(5, 420) }, 1, 10, double.NaN);
            Assert.AreEqual(AdviceKind.Unknown, r.Kind);
            Assert.AreEqual(1, r.Cheapest);
        }

        [Test]
        public void No_engines_then_not_enough_dv()
        {
            var none = Advice.Choose(new[] { C(15, 420) }, 1, 10, 0);
            Assert.AreEqual(AdviceWhy.NoEngines, none.Why);
            var shortDv = Advice.Choose(new[] { C(22, 1450), C(15, 900) }, 1, 10, 300);
            Assert.AreEqual(AdviceWhy.NotEnoughDv, shortDv.Why);
            Assert.AreEqual(1, shortDv.Cheapest);
        }
    }
}
