using System;
using System.Collections.Generic;
using System.Linq;

namespace RelayFormation.Core
{
    /// <summary>A part as the tech gate sees it.</summary>
    public struct TechPart
    {
        /// <summary>Id of the tech node the part is in.</summary>
        public string Node;
        /// <summary>The player can build with it: not hidden by a mod, nor a line about a mod's feature (a «part» of no
        /// category that MechJeb, MechJebTweaks or SurveyedLanding put into a node to tell what it opens). Other parts leave
        /// their node empty: a tree that moved its parts away does not know of them, and nobody gets to the node.</summary>
        public bool Buildable;
        /// <summary>A probe core holding a full SAS («maneuver», «target») without a crew.</summary>
        public bool FullSasProbe;
    }

    /// <summary>
    /// Which tech nodes open the window. The stock tree: <see cref="StockNode"/>, the first one where the usual probe cores
    /// hold a full SAS. A mod's tree may keep that node with no parts to build with in it, hidden and never to be researched (Gradual
    /// Progression Tech Tree), or drop it: then the same is asked of the parts — any node of a probe with a full SAS.
    /// </summary>
    public sealed class TechGate
    {
        /// <summary>Title in the game: «Advanced Unmanned Tech».</summary>
        public const string StockNode = "advUnmanned";

        /// <summary>The window opens with any one of these, the cheapest first. Empty — the tree has nothing to wait for:
        /// the window is open.</summary>
        public readonly IReadOnlyList<string> Nodes;

        /// <summary>The window waits for the stock node.</summary>
        public bool Stock => Nodes.Count == 1 && Nodes[0] == StockNode;

        TechGate(IReadOnlyList<string> nodes) => Nodes = nodes;

        /// <param name="tree">Nodes of the tech tree and their cost, science.</param>
        /// <param name="parts">All the parts of the game.</param>
        public static TechGate For(IReadOnlyDictionary<string, double> tree, IEnumerable<TechPart> parts)
        {
            // a node a part names and the tree does not have cannot be researched
            var known = parts.Where(p => p.Buildable && !string.IsNullOrEmpty(p.Node) && tree.ContainsKey(p.Node)).ToList();
            if (known.Any(p => p.Node == StockNode)) return new TechGate(new[] { StockNode });
            return new TechGate(known.Where(p => p.FullSasProbe).Select(p => p.Node).Distinct()
                .OrderBy(n => tree[n]).ThenBy(n => n, StringComparer.Ordinal).ToList());
        }

        public bool IsOpen(Func<string, bool> researched) => Nodes.Count == 0 || Nodes.Any(researched);
    }
}
