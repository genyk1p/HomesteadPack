using System.Collections.Generic;
using System.Linq;
using LauncherRating.Core;
using NUnit.Framework;

namespace LauncherRating.Tests
{
    /// <summary>The top of the launcher's stack — the part the saved launcher gets as its root (todo/craft-reroot-broken-tz.md).</summary>
    public class StackTopTests
    {
        sealed class P
        {
            public readonly string Name;
            public readonly List<KeyValuePair<P, double>> Nodes = new List<KeyValuePair<P, double>>();
            public P(string name) { Name = name; }
            public override string ToString() => Name;
        }

        /// <summary>a on top of b: a's bottom node points down to b, b's top node points up to a.</summary>
        static void Stack(P upper, P lower)
        {
            lower.Nodes.Add(new KeyValuePair<P, double>(upper, 1));
            upper.Nodes.Add(new KeyValuePair<P, double>(lower, -1));
        }

        static P Top(P start) => StackTop.Find(start, p => p.Nodes);

        [Test]
        public void RootInTheMiddleClimbsToTheFreeTop()
        {
            // the player's «Ракетоноситель_92т»: decoupler / SAS ring / tank (root) / engine
            P dec = new P("decoupler"), sas = new P("sas"), tank = new P("tank"), engine = new P("engine");
            Stack(dec, sas);
            Stack(sas, tank);
            Stack(tank, engine);
            Assert.That(Top(tank), Is.SameAs(dec));
            Assert.That(Top(engine), Is.SameAs(dec));
        }

        [Test]
        public void TopRootStays()
        {
            P dec = new P("decoupler"), tank = new P("tank");
            Stack(dec, tank);
            Assert.That(Top(dec), Is.SameAs(dec));
        }

        [Test]
        public void SideAndDownNodesAreNotAbove()
        {
            // a booster on the core's side («connect», across) and an engine plate's lower nodes do not count
            P core = new P("core"), booster = new P("booster"), engineA = new P("engineA");
            core.Nodes.Add(new KeyValuePair<P, double>(booster, 0.0));
            core.Nodes.Add(new KeyValuePair<P, double>(engineA, -1));
            Assert.That(Top(core), Is.SameAs(core));
        }

        [Test]
        public void ALittleTiltStillCountsMuchDoesNot()
        {
            P lower = new P("lower"), tilted = new P("tilted"), lying = new P("lying");
            lower.Nodes.Add(new KeyValuePair<P, double>(tilted, 0.95));
            Assert.That(Top(lower), Is.SameAs(tilted));
            var other = new P("other");
            other.Nodes.Add(new KeyValuePair<P, double>(lying, 0.5));
            Assert.That(Top(other), Is.SameAs(other));
        }

        [Test]
        public void TheMostUpwardOfTwoIsTaken()
        {
            P lower = new P("lower"), straight = new P("straight"), slanted = new P("slanted");
            lower.Nodes.Add(new KeyValuePair<P, double>(slanted, 0.92));
            lower.Nodes.Add(new KeyValuePair<P, double>(straight, 1));
            Assert.That(Top(lower), Is.SameAs(straight));
        }

        [Test]
        public void ALoopEndsTheClimb()
        {
            // not a craft's tree, but a broken node list must not hang the editor
            P a = new P("a"), b = new P("b");
            a.Nodes.Add(new KeyValuePair<P, double>(b, 1));
            b.Nodes.Add(new KeyValuePair<P, double>(a, 1));
            Assert.That(new[] { a, b }.Contains(Top(a)), Is.True);
        }

        [Test]
        public void NothingGivesNothing()
        {
            Assert.That(StackTop.Find<P>(null, p => p.Nodes), Is.Null);
            var lone = new P("lone");
            Assert.That(StackTop.Find(lone, p => null), Is.SameAs(lone));
        }
    }
}
