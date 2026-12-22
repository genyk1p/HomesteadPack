using System;
using System.Collections.Generic;
using System.Linq;

// Which of the modules built for a depot on Kerbin can stand by the depot's sums (Ф-19; HomeSites/Sites.cs): no KSP or Unity types,
// compiled into Homestead.Tests too.
namespace Homestead.HomeSites.Core
{
    /// <summary>What a module takes from its depot and gives it, steps a day by resource.</summary>
    public sealed class SiteRecipe
    {
        public readonly IDictionary<string, int> In, Out;

        public SiteRecipe(IDictionary<string, int> takes, IDictionary<string, int> gives)
        {
            In = takes ?? new Dictionary<string, int>();
            Out = gives ?? new Dictionary<string, int>();
        }

        /// <summary>What it takes of a resource over what it gives of it itself.</summary>
        public int Net(string resource) =>
            (In.TryGetValue(resource, out int i) ? i : 0) - (Out.TryGetValue(resource, out int o) ? o : 0);
    }

    /// <summary>The sums of several modules against what the depot has free, as Depot.Negotiate counts a batch (its inputs and outputs of
    /// one resource offset first).</summary>
    public static class SiteSums
    {
        static int Of(IDictionary<string, int> d, string key) => d != null && d.TryGetValue(key, out int v) ? v : 0;

        /// <summary>What the depot with <paramref name="free"/> lacks for the batch; empty — it joins.</summary>
        public static Dictionary<string, int> Missing(IDictionary<string, int> free, IEnumerable<SiteRecipe> batch)
        {
            var list = batch.ToList();
            var missing = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string r in list.SelectMany(b => b.In.Keys).Distinct())
            {
                int need = list.Sum(b => b.Net(r)) - Of(free, r);
                if (need > 0) missing[r] = need;
            }
            return missing;
        }

        /// <summary>
        /// The largest batch this finds of <paramref name="waiting"/> (in the queue's order) that joins together: who takes more of a
        /// resource than there would be with all the batch's outputs goes first, then — the resource is there but not for all — the last
        /// in the queue that takes it. So a module that lacks what nobody gives does not hold the others. Empty — none.
        /// </summary>
        public static List<int> Together(IDictionary<string, int> free, IList<SiteRecipe> recipes, IEnumerable<int> waiting)
        {
            var set = waiting.ToList();
            while (set.Count > 0)
            {
                var missing = Missing(free, set.Select(i => recipes[i]));
                if (missing.Count == 0) return set;
                var hopeless = set.Where(i => missing.Keys.Any(r =>
                    recipes[i].Net(r) > Of(free, r) + set.Where(k => k != i).Sum(k => Math.Max(0, -recipes[k].Net(r))))).ToList();
                if (hopeless.Count > 0)
                {
                    set.RemoveAll(hopeless.Contains);
                    continue;
                }
                string first = missing.Keys.OrderBy(r => r, StringComparer.Ordinal).First();
                set.Remove(set.Last(i => recipes[i].Net(first) > 0));
            }
            return set;
        }

        /// <summary>
        /// Which of the modules (in the queue's order) stand once all are built: each alone while any joins, then the ones left together —
        /// as HomeSites.Sites.Tick goes. <paramref name="after"/> — what the depot has free then.
        /// </summary>
        public static HashSet<int> Standing(IDictionary<string, int> free, IList<SiteRecipe> recipes, out Dictionary<string, int> after)
        {
            var now = new Dictionary<string, int>(free ?? new Dictionary<string, int>(), StringComparer.Ordinal);
            var stands = new HashSet<int>();
            var left = Enumerable.Range(0, recipes.Count).ToList();
            void Join(int i)
            {
                foreach (string r in recipes[i].In.Keys.Concat(recipes[i].Out.Keys).Distinct()) now[r] = Of(now, r) - recipes[i].Net(r);
                stands.Add(i);
                left.Remove(i);
            }
            while (left.Count > 0)
            {
                int one = left.FindIndex(i => Missing(now, new[] { recipes[i] }).Count == 0);
                if (one >= 0)
                {
                    Join(left[one]);
                    continue;
                }
                var batch = Together(now, recipes, left);
                if (batch.Count == 0) break;
                foreach (int i in batch) Join(i);
            }
            after = now;
            return stands;
        }
    }
}
