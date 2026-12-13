using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LauncherRating.Core;
using NUnit.Framework;

namespace LauncherRating.Tests
{
    /// <summary>The root of a launcher written from a craft node (todo/serial-tz.md, LR-5, LR-7) on the player's launchers
    /// (kerbalizm2, Ships/VAB/rocket): «launcher_30t» — 12 parts, a stack with two boosters on radial decouplers, root at
    /// the top tank; «launcher_92t» — 25 parts, root at the SAS ring on top.</summary>
    public class CraftRootTests
    {
        static string Data(string name) => Path.Combine(TestContext.CurrentContext.TestDirectory, "data", name);

        /// <summary>The top-level PART blocks of a craft file: their own values (not those of MODULE and other sub-nodes).</summary>
        static List<CraftPart> Read(string file)
        {
            var parts = new List<CraftPart>();
            List<KeyValuePair<string, string>> values = null;
            int depth = 0;
            foreach (var raw in File.ReadAllLines(Data(file)))
            {
                string line = raw.Trim();
                if (line == "{")
                {
                    depth++;
                    continue;
                }
                if (line == "}")
                {
                    depth--;
                    if (depth == 0 && values != null)
                    {
                        parts.Add(new CraftPart(values));
                        values = null;
                    }
                    continue;
                }
                if (depth == 0 && line == "PART") values = new List<KeyValuePair<string, string>>();
                else if (depth == 1 && values != null)
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) values.Add(new KeyValuePair<string, string>(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim()));
                }
            }
            return parts;
        }

        static CraftPart ByName(List<CraftPart> parts, string reference) => parts.Single(p => p.Ref == reference);

        /// <summary>Child -> parent by «link».</summary>
        static Dictionary<string, string> Parents(List<CraftPart> parts)
        {
            var d = new Dictionary<string, string>();
            foreach (var p in parts)
                foreach (var kv in p.Values.Where(v => v.Key == "link"))
                    d.Add(kv.Value, p.Ref);
            return d;
        }

        /// <summary>The undirected links of the tree, «a|b» with a &lt; b.</summary>
        static HashSet<string> Edges(List<CraftPart> parts) =>
            new HashSet<string>(Parents(parts).Select(kv => string.CompareOrdinal(kv.Key, kv.Value) < 0 ? kv.Key + "|" + kv.Value : kv.Value + "|" + kv.Key));

        static void AssertOneTree(List<CraftPart> parts)
        {
            var parents = Parents(parts);
            Assert.That(parents.Count, Is.EqualTo(parts.Count - 1), "links: one per part but the root");
            var roots = parts.Where(p => !parents.ContainsKey(p.Ref)).ToList();
            Assert.That(roots.Count, Is.EqualTo(1), "one part without a parent");
            Assert.That(roots[0], Is.SameAs(parts[0]), "the root is the first PART");
        }

        static void AssertNoRefsTo(List<CraftPart> parts, string gone)
        {
            foreach (var p in parts)
                foreach (var kv in p.Values)
                    if (kv.Key == "link" || kv.Key == "sym" || kv.Key == "attN" || kv.Key == "srfN")
                        Assert.That(kv.Value, Does.Not.Contain(gone + "_").And.Not.EndWith(gone).And.Not.Contain(gone + ","),
                            $"{p.Ref}: {kv.Key} = {kv.Value}");
        }

        const string Top30 = "Size3LargeTank_4292225360", Engine30 = "Size3AdvancedEngine_4292227728", Dec30 = "Decoupler.3_4292187226",
            Booster30 = "Clydesdale_4292016910";

        [Test]
        public void RootInTheMiddleGoesBackToTheTopAndTheTreeStaysTheSame()
        {
            var parts = Read("launcher_30t.craft");
            Assert.That(parts.Count, Is.EqualTo(12));
            var edges = Edges(parts);
            // the player's case before LauncherRating 0.1.1: root at the decoupler in the middle
            var middle = CraftRoot.Reroot(parts, ByName(parts, Dec30).PersistentId, out var why);
            Assert.That(why, Is.EqualTo(CraftRoot.Why.None));
            Assert.That(middle[0].Ref, Is.EqualTo(Dec30));
            AssertOneTree(middle);
            Assert.That(Edges(middle), Is.EquivalentTo(edges));
            Assert.That(Parents(middle)[Engine30], Is.EqualTo(Dec30));
            Assert.That(Parents(middle)[Top30], Is.EqualTo(Engine30));
            // and back to the top tank
            var top = CraftRoot.Reroot(middle, ByName(middle, Top30).PersistentId, out why);
            Assert.That(why, Is.EqualTo(CraftRoot.Why.None));
            Assert.That(top[0].Ref, Is.EqualTo(Top30));
            AssertOneTree(top);
            Assert.That(Edges(top), Is.EquivalentTo(edges));
            Assert.That(Parents(top), Is.EquivalentTo(Parents(Read("launcher_30t.craft"))));
            Assert.That(ByName(top, Engine30).Get("attm"), Is.EqualTo("0"));
        }

        [Test]
        public void CutPartAtTheTopIsForgottenAndTheRootGoesToTheNewTop()
        {
            // the root in the middle, the top tank cut off as a payload: what is left hangs from the decoupler; the root goes up
            // to the engine, the new top of the stack
            var middle = CraftRoot.Reroot(Read("launcher_30t.craft"), ByName(Read("launcher_30t.craft"), Dec30).PersistentId, out _);
            var left = middle.Where(p => p.Ref != Top30).ToList();
            var result = CraftRoot.Reroot(left, ByName(left, Engine30).PersistentId, out var why);
            Assert.That(why, Is.EqualTo(CraftRoot.Why.None));
            Assert.That(result.Count, Is.EqualTo(11));
            Assert.That(result[0].Ref, Is.EqualTo(Engine30));
            AssertOneTree(result);
            AssertNoRefsTo(result, Top30);
            // the engine's top node is empty now, written the way the game writes an empty node
            Assert.That(ByName(result, Engine30).Values.Single(v => v.Key == "attN" && v.Value.StartsWith("top,")).Value,
                Does.StartWith("top,Null_0_0|1.487975|0_0|1|0"));
        }

        [Test]
        public void CutRootLeavesItsChildAsTheOldRoot()
        {
            // the rocket's root is often the payload on top (a probe, a container): cut off, its child is the root of the rest
            var parts = Read("launcher_30t.craft");
            var left = parts.Where(p => p.Ref != Top30).ToList();
            var result = CraftRoot.Reroot(left, ByName(left, Engine30).PersistentId, out var why);
            Assert.That(why, Is.EqualTo(CraftRoot.Why.None));
            Assert.That(result[0].Ref, Is.EqualTo(Engine30));
            AssertOneTree(result);
            AssertNoRefsTo(result, Top30);
        }

        [Test]
        public void TheBigLauncherReroots()
        {
            var parts = Read("launcher_92t.craft");
            Assert.That(parts.Count, Is.EqualTo(25));
            var edges = Edges(parts);
            var tank = parts.First(p => p.Ref.StartsWith("Size4.Tank.02_"));
            var result = CraftRoot.Reroot(parts, tank.PersistentId, out var why);
            Assert.That(why, Is.EqualTo(CraftRoot.Why.None));
            AssertOneTree(result);
            Assert.That(Edges(result), Is.EquivalentTo(edges));
            var back = CraftRoot.Reroot(result, ByName(result, "mrs-sas-375_4292045440").PersistentId, out why);
            Assert.That(back[0].Ref, Is.EqualTo("mrs-sas-375_4292045440"));
            Assert.That(Parents(back), Is.EquivalentTo(Parents(Read("launcher_92t.craft"))));
        }

        [Test]
        public void PathThroughSurfaceAttachmentIsRefused()
        {
            var parts = Read("launcher_30t.craft");
            Assert.That(CraftRoot.Reroot(parts, ByName(parts, Booster30).PersistentId, out var why), Is.Null);
            Assert.That(why, Is.EqualTo(CraftRoot.Why.SurfacePath));
        }

        [Test]
        public void PartsHeldOnlyByTheCutAreNotOnePiece()
        {
            // the tank with both radial decouplers cut: the boosters hang on nothing
            var parts = Read("launcher_30t.craft").Where(p => p.Ref != "Size3LargeTank_4292129534").ToList();
            Assert.That(CraftRoot.Reroot(parts, ByName(parts, Top30).PersistentId, out var why), Is.Null);
            Assert.That(why, Is.EqualTo(CraftRoot.Why.NotOneTree));
        }

        [Test]
        public void UnknownTopIsRefused()
        {
            var parts = Read("launcher_30t.craft");
            Assert.That(CraftRoot.Reroot(parts, 12345, out var why), Is.Null);
            Assert.That(why, Is.EqualTo(CraftRoot.Why.NoTop));
            Assert.That(CraftRoot.Reroot(new List<CraftPart>(), 1, out why), Is.Null);
            Assert.That(why, Is.EqualTo(CraftRoot.Why.Empty));
        }

        // ------------------------------------------------------------------ the rating line (LR-6) and the description

        [TestCase("Выводит 92 т на круговую 100 км (оценка: год 13, день 248)", 92)]
        [TestCase("Lifts 131 t to a 100 km circular orbit (rated: year 14, day 56)", 131)]
        [TestCase("Носитель одноразового маршрута КЦК -> орбита¨Выводит 30 т на круговую 100 км (оценка: год 14, день 253)", 30)]
        [TestCase("Мой текст\nLifts 7 t to a 100 km circular orbit", 7)]
        [TestCase("Выводит много на круговую", -1)]
        [TestCase("", -1)]
        [TestCase(null, -1)]
        public void TonnesOfTheRatingLine(string description, int tonnes) => Assert.That(Naming.TonnesOf(description), Is.EqualTo(tonnes));

        [Test]
        public void ExtraLineStaysWhenTheRatingIsWrittenAgain()
        {
            const string extra = "Носитель одноразового маршрута КЦК -> Kerbin:LowOrbit, образец год 14, день 300";
            string first = Naming.WithLine(extra, "Выводит 92 т на круговую 100 км (оценка: год 14, день 300)");
            Assert.That(first, Is.EqualTo(extra + "\nВыводит 92 т на круговую 100 км (оценка: год 14, день 300)"));
            // read back from the file («¨»), saved again by the window with a new rating
            string fromFile = first.Replace('\n', Naming.FileLineBreak).Replace(Naming.FileLineBreak, '\n');
            string again = Naming.WithLine(fromFile, "Выводит 90 т на круговую 100 км (оценка: год 14, день 310)");
            Assert.That(again, Is.EqualTo(extra + "\nВыводит 90 т на круговую 100 км (оценка: год 14, день 310)"));
            Assert.That(Naming.TonnesOf(again), Is.EqualTo(90));
        }
    }
}
