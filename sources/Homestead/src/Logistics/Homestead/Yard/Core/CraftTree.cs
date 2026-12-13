using System.Collections.Generic;

namespace Homestead.Yard.Core
{
    /// <summary>Why the parts of a craft are not one tree.</summary>
    public enum TreeProblem
    {
        None,
        /// <summary>No parts.</summary>
        Empty,
        /// <summary>Every part has a parent: they hang on each other in a ring.</summary>
        NoRoot,
        /// <summary>More than one part without a parent: pieces not attached to each other.</summary>
        SeveralRoots,
        /// <summary>A part's parent is not among the parts, or a part does not reach the root (a ring beside the tree).</summary>
        Unreachable,
    }

    /// <summary>
    /// The parts of a ship as one tree (todo/shipyard-roster-tz.md, Y-5, Y-9; РТ1): a vessel's snapshot needs its root first and
    /// every part after its parent — the game loads the parts in their order and attaches each to its parent loaded before
    /// (ProtoVessel.LoadObjects: a parent later in the list throws «index out of range», the vessel never loads). A craft file
    /// usually is in that order, but not always: wolf_lander_start (the ship Konstruction's yard broke, РС34) has its first part
    /// hanging on another one and the real root — the only part with no parent — in sixth place. Pure: compiled into
    /// Homestead.Tests too.
    /// </summary>
    public static class CraftTree
    {
        /// <summary>
        /// The order of the parts for a snapshot — <paramref name="parents"/>[i] is part i's parent (-1 — none): the craft's own when
        /// the root comes first and every part after its parent, else depth-first from the root (children in the craft's order);
        /// null when the parts are not one tree (<paramref name="why"/>).
        /// </summary>
        public static List<int> Order(IList<int> parents, out TreeProblem why)
        {
            why = TreeProblem.None;
            int n = parents?.Count ?? 0;
            if (n == 0)
            {
                why = TreeProblem.Empty;
                return null;
            }
            int root = -1, roots = 0;
            var children = new List<int>[n];
            for (int i = 0; i < n; i++)
            {
                int p = parents[i];
                if (p < 0)
                {
                    roots++;
                    root = i;
                    continue;
                }
                if (p >= n || p == i)
                {
                    why = TreeProblem.Unreachable;
                    return null;
                }
                (children[p] ?? (children[p] = new List<int>())).Add(i);
            }
            if (roots == 0)
            {
                why = TreeProblem.NoRoot;
                return null;
            }
            if (roots > 1)
            {
                why = TreeProblem.SeveralRoots;
                return null;
            }
            var order = new List<int>(n);
            var seen = new bool[n];
            var stack = new Stack<int>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                if (seen[i]) continue;
                seen[i] = true;
                order.Add(i);
                var c = children[i];
                if (c == null) continue;
                for (int k = c.Count - 1; k >= 0; k--)   // reversed: the first child is taken first
                    stack.Push(c[k]);
            }
            if (order.Count < n)
            {
                why = TreeProblem.Unreachable;
                return null;
            }
            bool own = root == 0;
            for (int i = 1; own && i < n; i++)
                if (parents[i] >= i) own = false;
            if (own)
                for (int i = 0; i < n; i++) order[i] = i;
            return order;
        }

        /// <summary>The parents of a craft file's parts from its links: <paramref name="ids"/>[i] — the i-th PART's «part» value,
        /// <paramref name="links"/>[i] — its «link» values (its children). A part linked by two — the first keeps it.
        /// <paramref name="dangling"/> — a link names no part of the file: the game refuses to load such a craft at all
        /// («Contains Invalid reference to part … File corrupted»).</summary>
        public static int[] Parents(IList<string> ids, IList<IList<string>> links, out bool dangling)
        {
            dangling = false;
            int n = ids?.Count ?? 0;
            var parents = new int[n];
            var at = new Dictionary<string, int>();
            for (int i = 0; i < n; i++)
            {
                parents[i] = -1;
                if (ids[i] != null && !at.ContainsKey(ids[i])) at[ids[i]] = i;
            }
            for (int i = 0; i < n; i++)
                foreach (var c in links?[i] ?? new List<string>())
                {
                    if (c == null) continue;
                    if (!at.TryGetValue(c, out int child))
                    {
                        dangling = true;
                        continue;
                    }
                    if (parents[child] < 0 && child != i)
                        parents[child] = i;
                }
            return parents;
        }
    }
}
