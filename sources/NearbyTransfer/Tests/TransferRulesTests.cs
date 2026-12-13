using NearbyTransfer.Core;
using NUnit.Framework;

namespace NearbyTransfer.Tests
{
    [TestFixture]
    public class TransferRulesTests
    {
        static PortSpec Port(string types, bool gendered = false, bool female = false) => new PortSpec(types, gendered, female);

        [Test]
        public void Same_size_ungendered_ports_dock()
        {
            Assert.IsTrue(TransferRules.CanDock(Port("size1"), Port("size1")));
        }

        [Test]
        public void Different_sizes_do_not_dock()
        {
            Assert.IsFalse(TransferRules.CanDock(Port("size1"), Port("size2")));
        }

        [Test]
        public void A_port_of_several_types_docks_with_any_of_them()
        {
            Assert.IsTrue(TransferRules.CanDock(Port("size1, size2"), Port("size2")));
            Assert.IsTrue(TransferRules.CanDock(Port("size0,size1"), Port("size1")));
        }

        [Test]
        public void Gendered_ports_need_opposite_genders()
        {
            Assert.IsTrue(TransferRules.CanDock(Port("size1", true, true), Port("size1", true, false)));
            Assert.IsFalse(TransferRules.CanDock(Port("size1", true, true), Port("size1", true, true)));
            Assert.IsFalse(TransferRules.CanDock(Port("size1", true, false), Port("size1", true, false)));
        }

        [Test]
        public void A_gendered_port_does_not_dock_with_an_ungendered_one()
        {
            Assert.IsFalse(TransferRules.CanDock(Port("size1", true, true), Port("size1")));
        }

        [Test]
        public void Any_pair_of_two_lists()
        {
            var a = new[] { Port("size2"), Port("size1", true, true) };
            var b = new[] { Port("size0"), Port("size1", true, false) };
            Assert.IsTrue(TransferRules.AnyPairDocks(a, b));
            Assert.IsFalse(TransferRules.AnyPairDocks(a, new[] { Port("size0") }));
            Assert.IsFalse(TransferRules.AnyPairDocks(a, new PortSpec[0]));
        }

        [Test]
        public void Describe_lists_sizes_and_gender()
        {
            Assert.AreEqual("size1/size2", Port("size2, size1").Describe("m", "f"));
            Assert.AreEqual("size1 f", Port("size1", true, true).Describe("m", "f"));
        }

        [Test]
        public void Step_moves_a_tenth_of_the_receiver_a_second()
        {
            Assert.AreEqual(20.0, TransferRules.Step(0.1, 2000, 1000, 2000, -1), 1e-9);
        }

        [Test]
        public void Step_stops_at_what_the_giver_has_and_the_receiver_takes()
        {
            Assert.AreEqual(5.0, TransferRules.Step(0.1, 2000, 5, 2000, -1), 1e-9, "giver");
            Assert.AreEqual(3.0, TransferRules.Step(0.1, 2000, 1000, 3, -1), 1e-9, "receiver");
        }

        [Test]
        public void Step_stops_at_the_amount_left()
        {
            Assert.AreEqual(7.0, TransferRules.Step(0.1, 2000, 1000, 2000, 7), 1e-9);
            Assert.AreEqual(0.0, TransferRules.Step(0.1, 2000, 1000, 2000, 0), "the amount is done");
        }

        [Test]
        public void A_tank_too_small_for_a_step_fills_at_once()
        {
            Assert.AreEqual(1e-4, TransferRules.Step(0.02, 1e-4, 1, 1e-4, -1), 1e-12);
        }

        [Test]
        public void Step_is_zero_when_nothing_can_move()
        {
            Assert.AreEqual(0.0, TransferRules.Step(0.1, 2000, 0, 2000, -1));
            Assert.AreEqual(0.0, TransferRules.Step(0.1, 2000, 1000, 0, -1));
            Assert.AreEqual(0.0, TransferRules.Step(0, 2000, 1000, 2000, -1));
            Assert.AreEqual(0.0, TransferRules.Step(0.1, 0, 1000, 0, -1), "no capacity: no room");
        }
    }
}
