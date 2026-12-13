using System;
using System.Collections.Generic;

namespace LauncherRating.Core
{
    /// <summary>The top of the launcher's stack (todo/craft-reroot-broken-tz.md): the part a saved launcher must have as its root.
    /// The stock «Merge» picks a craft up by its root and attaches it by that part's free nodes; a launcher held by a tank in
    /// its middle (both stack nodes taken) attaches nowhere — the player's «Ракетоноситель_92т» (2026-12-04).</summary>
    public static class StackTop
    {
        /// <summary>The least cosine between a stack node's direction in the world and «up» for the part across it to count as
        /// above: 0.9 ≈ 26°. Side nodes (a booster's «connect») and down nodes stay out; a node of a part tilted a little stays in.</summary>
        public const double MinUp = 0.9;

        /// <summary>Climbs from <paramref name="start"/> while there is a part above it across a stack node and returns the
        /// last one: the top of the stack <paramref name="start"/> stands in. <paramref name="above"/> gives the parts
        /// attached to a part across its stack nodes with how much each node points up (the cosine to «up», −1…1); of those
        /// at least <see cref="MinUp"/> the most upward is taken. A part met twice ends the climb (it cannot happen on a craft's
        /// tree, but a broken one must not hang the editor).</summary>
        public static T Find<T>(T start, Func<T, IEnumerable<KeyValuePair<T, double>>> above) where T : class
        {
            if (start == null) return null;
            var seen = new HashSet<T> { start };
            T at = start;
            while (true)
            {
                T next = null;
                double best = MinUp;
                foreach (var kv in above(at) ?? Array.Empty<KeyValuePair<T, double>>())
                    if (kv.Key != null && kv.Value >= best && !seen.Contains(kv.Key))
                    {
                        next = kv.Key;
                        best = kv.Value;
                    }
                if (next == null) return at;
                seen.Add(next);
                at = next;
            }
        }
    }
}
