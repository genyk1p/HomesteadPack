using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RelayFormation.Core;

namespace RelayFormation.Tests
{
    public class TechGateTests
    {
        const string Stock = TechGate.StockNode;

        static TechPart Part(string node) => new TechPart { Node = node, Buildable = true };
        static TechPart Probe(string node) => new TechPart { Node = node, Buildable = true, FullSasProbe = true };

        static readonly Dictionary<string, double> StockTree = new Dictionary<string, double>
        {
            ["start"] = 0, ["unmannedTech"] = 160, [Stock] = 550, ["largeUnmanned"] = 1000,
        };

        /// <summary>As Gradual Progression Tech Tree leaves it: the stock nodes are there, the parts are in its own.</summary>
        static readonly Dictionary<string, double> OtherTree = new Dictionary<string, double>
        {
            ["start"] = 0, [Stock] = 550, ["gptt_probe2"] = 60, ["gptt_probe3"] = 150, ["gptt_probe4"] = 300,
        };

        static bool Open(TechGate g, params string[] researched) => g.IsOpen(researched.Contains);

        [Test]
        public void StockTreeWaitsForTheStockNodeOnly()
        {
            var g = TechGate.For(StockTree, new[] { Part("start"), Probe(Stock), Probe("largeUnmanned"), Probe("unmannedTech") });
            Assert.That(g.Stock, Is.True);
            Assert.That(g.Nodes, Is.EqualTo(new[] { Stock }));
            Assert.That(Open(g, "start", "unmannedTech", "largeUnmanned"), Is.False);
            Assert.That(Open(g, Stock), Is.True);
        }

        [Test]
        public void AnyPartToBuildWithKeepsTheStockNode()
        {
            // the tree keeps the node for the player, with a probe in it or not
            var g = TechGate.For(StockTree, new[] { Part(Stock), Probe("largeUnmanned") });
            Assert.That(g.Stock, Is.True);
        }

        [Test]
        public void EmptyStockNodeGivesWayToTheProbesNodes()
        {
            var g = TechGate.For(OtherTree, new[] { Part("gptt_probe2"), Probe("gptt_probe4"), Probe("gptt_probe3"), Probe("gptt_probe3") });
            Assert.That(g.Stock, Is.False);
            Assert.That(g.Nodes, Is.EqualTo(new[] { "gptt_probe3", "gptt_probe4" }), "the cheapest first: the one to name");
            Assert.That(Open(g, "start", "gptt_probe2"), Is.False);
            Assert.That(Open(g, "gptt_probe3"), Is.True);
            Assert.That(Open(g, "gptt_probe4"), Is.True, "any of them");
        }

        [Test]
        public void StockNodeWithNothingToBuildWithIsEmpty()
        {
            // a hidden probe, or a mod's line about its feature: MechJebTweaks and SurveyedLanding put theirs there
            var line = new TechPart { Node = Stock };
            var hidden = new TechPart { Node = Stock, FullSasProbe = true };
            var g = TechGate.For(OtherTree, new[] { line, hidden, Probe("gptt_probe3") });
            Assert.That(g.Nodes, Is.EqualTo(new[] { "gptt_probe3" }));
        }

        [Test]
        public void HiddenProbeElsewhereDoesNotCount()
        {
            var hidden = new TechPart { Node = "gptt_probe2", FullSasProbe = true };
            Assert.That(TechGate.For(OtherTree, new[] { hidden, Probe("gptt_probe4") }).Nodes, Is.EqualTo(new[] { "gptt_probe4" }));
        }

        [Test]
        public void TreeWithoutTheStockNode()
        {
            var tree = OtherTree.Where(n => n.Key != Stock).ToDictionary(n => n.Key, n => n.Value);
            // a part may still name the node the tree dropped
            var g = TechGate.For(tree, new[] { Probe(Stock), Probe("gptt_probe4") });
            Assert.That(g.Nodes, Is.EqualTo(new[] { "gptt_probe4" }));
            Assert.That(Open(g, "gptt_probe3"), Is.False);
        }

        [Test]
        public void NoProbeWithAFullSasIsOpen()
        {
            var g = TechGate.For(OtherTree, new[] { Part("gptt_probe3"), Probe("gptt_dropped"), Probe(""), Probe(null) });
            Assert.That(g.Nodes, Is.Empty);
            Assert.That(g.Stock, Is.False);
            Assert.That(Open(g), Is.True);
        }

        [Test]
        public void ProbeOfTheStartNodeOpensAtOnce()
        {
            var g = TechGate.For(OtherTree, new[] { Probe("gptt_probe3"), Probe("start") });
            Assert.That(g.Nodes[0], Is.EqualTo("start"));
            Assert.That(Open(g, "start"), Is.True);
        }

        [Test]
        public void EqualCostsKeepOneOrder()
        {
            var tree = new Dictionary<string, double> { ["b"] = 90, ["a"] = 90 };
            Assert.That(TechGate.For(tree, new[] { Probe("b"), Probe("a") }).Nodes, Is.EqualTo(new[] { "a", "b" }));
        }
    }
}
