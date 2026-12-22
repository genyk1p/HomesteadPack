using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Colonies.Core
{
    /// <summary>A step of needs (Economy/Living.cfg, node LEVEL): who lives by it and what one kerbal of it takes.</summary>
    public sealed class LivingLevel
    {
        public string Name;
        /// <summary>The last kerbal of the settlement living by it; the last level — int.MaxValue.</summary>
        public int UpTo = int.MaxValue;
        /// <summary>The recipe key of its housing: a place of it, or of a later level's, holds a kerbal of it.</summary>
        public string Housing;
        /// <summary>ColonySupplies, kg a day.</summary>
        public double GoodsKg;
        /// <summary>Kerbals a point of a medic; 0 — no medic needed.</summary>
        public double MedicPer;
        /// <summary>What he takes of the clubs (Recreation) and of the domes (Greenhouse).</summary>
        public int Recreation, Greenhouse;
    }

    /// <summary>The numbers of a settlement's needs (Economy/Living.cfg).</summary>
    public sealed class LivingModel
    {
        /// <summary>Bases of one body no farther from each other than this are one settlement, m.</summary>
        public double LinkM;
        /// <summary>The levels, in the order of <see cref="LivingLevel.UpTo"/>.</summary>
        public readonly List<LivingLevel> Levels = new List<LivingLevel>();
        /// <summary>Recreation of one club, Greenhouse of one dome: for the texts.</summary>
        public int ClubGives, DomeGives;
        /// <summary>Kg of one step of ColonySupplies (Economy/Units.cfg).</summary>
        public double GoodsStepKg;

        /// <summary>Why the numbers cannot be used, or null.</summary>
        public string Broken()
        {
            if (!(LinkM > 0)) return "linkKm";
            if (!(GoodsStepKg > 0)) return "the step of ColonySupplies";
            if (ClubGives <= 0 || DomeGives <= 0) return "recreationPerClub, greenhousePerDome";
            if (Levels.Count == 0) return "no LEVEL";
            int before = 0;
            foreach (var l in Levels)
            {
                if (string.IsNullOrEmpty(l.Housing)) return $"{l.Name}: housing";
                if (l.UpTo <= before) return $"{l.Name}: upTo";
                if (!(l.GoodsKg >= 0) || !(l.MedicPer >= 0) || l.Recreation < 0 || l.Greenhouse < 0) return $"{l.Name}: a number below 0";
                before = l.UpTo;
            }
            return before == int.MaxValue ? null : "the last LEVEL has an upTo";
        }
    }

    /// <summary>What a settlement of some kerbals needs.</summary>
    public sealed class SettlementNeeds
    {
        public int Heads;
        /// <summary>By level: the places of its housing or of a later level's the settlement needs — the kerbals living by it or by a later one.</summary>
        public int[] Places;
        /// <summary>Steps a day (points, shares) by the stream: ColonySupplies, MedicCrewPoint, Recreation, Greenhouse; only above 0.</summary>
        public readonly Dictionary<string, int> Streams = new Dictionary<string, int>(StringComparer.Ordinal);

        public int Of(string stream) => Streams.TryGetValue(stream, out int n) ? n : 0;
    }

    /// <summary>
    /// А8 (tools/wolf_economy/ECONOMY.md, sections 7 and 17; decisions r4-Q4 A, r6-Q4 A, R6B-9; rules_finance.txt ФН48, ФН57): a settlement
    /// is a connected group of bases of one body, its kerbals are counted together and live by the steps of needs — the first ones by the
    /// spartan norms, the next by the normal ones, from the 21st by the comfortable. What lacks only holds the growth: nothing is switched
    /// off. Pure rules, no KSP; the game's side — Colonies/Settlements.cs.
    /// </summary>
    public static class SettlementRules
    {
        public const string Goods = "ColonySupplies", Medic = "MedicCrewPoint", Recreation = "Recreation", Greenhouse = "Greenhouse";

        /// <summary>The streams a settlement's kerbals take besides their bed and life support, in the order shown.</summary>
        public static readonly string[] Streams = { Recreation, Greenhouse, Goods, Medic };

        /// <summary>The settlements among the bases: connected groups, neighbours no farther than <paramref name="link"/> (A—B and B—C near are one
        /// group, however far A—C).</summary>
        public static List<List<T>> Groups<T>(IEnumerable<T> bases, Func<T, T, double> distance, double link)
        {
            var left = bases.ToList();
            var groups = new List<List<T>>();
            while (left.Count > 0)
            {
                var group = new List<T> { left[0] };
                left.RemoveAt(0);
                for (int i = 0; i < group.Count; i++)
                {
                    var near = left.Where(b => distance(group[i], b) <= link).ToList();
                    group.AddRange(near);
                    left.RemoveAll(near.Contains);
                }
                groups.Add(group);
            }
            return groups;
        }

        /// <summary>How many of <paramref name="heads"/> kerbals live by each level: every next one adds the norms of his own step.</summary>
        public static int[] ByLevel(LivingModel m, int heads)
        {
            var by = new int[m.Levels.Count];
            int before = 0;
            for (int i = 0; i < by.Length; i++)
            {
                by[i] = Math.Max(0, Math.Min(heads, m.Levels[i].UpTo) - before);
                before = m.Levels[i].UpTo;
            }
            return by;
        }

        /// <summary>The level of the kerbal number <paramref name="nth"/>.</summary>
        public static LivingLevel LevelOf(LivingModel m, int nth) => m.Levels.First(l => nth <= l.UpTo);

        public static SettlementNeeds Needs(LivingModel m, int heads)
        {
            var by = ByLevel(m, heads);
            var n = new SettlementNeeds { Heads = heads, Places = new int[by.Length] };
            double goods = 0, medics = 0;
            int recreation = 0, greenhouse = 0, above = 0;
            for (int i = by.Length - 1; i >= 0; i--)
            {
                var l = m.Levels[i];
                n.Places[i] = above += by[i];
                goods += by[i] * l.GoodsKg;
                if (l.MedicPer > 0) medics += by[i] / l.MedicPer;
                recreation += by[i] * l.Recreation;
                greenhouse += by[i] * l.Greenhouse;
            }
            void Add(string stream, int steps)
            {
                if (steps > 0) n.Streams[stream] = steps;
            }
            Add(Recreation, recreation);
            Add(Greenhouse, greenhouse);
            Add(Goods, Up(goods / m.GoodsStepKg));
            Add(Medic, Up(medics));
            return n;
        }

        static int Up(double x) => (int)Math.Ceiling(x - 1e-9);

        /// <summary>The level of a module's housing by its recipe key. Housing the levels do not name — a module without a record (it joined
        /// before 0.8.136), another mod's — counts as the normal one, the part's first recipe.</summary>
        public static int LevelOfHousing(LivingModel m, string recipeKey)
        {
            int at = m.Levels.FindIndex(l => l.Housing == recipeKey);
            return at >= 0 ? at : Math.Min(1, m.Levels.Count - 1);
        }

        /// <summary>The places by level -> the places of each level or of a later one.</summary>
        public static int[] OrBetter(int[] places)
        {
            var sum = (int[])places.Clone();
            for (int i = sum.Length - 2; i >= 0; i--) sum[i] += sum[i + 1];
            return sum;
        }

        /// <summary>The level whose places lack — «level 1» for the second — and how many; the first level's are the beds themselves, every kerbal
        /// holds one in his own node already.</summary>
        public static List<KeyValuePair<int, int>> LackPlaces(SettlementNeeds needs, int[] orBetter)
        {
            var lack = new List<KeyValuePair<int, int>>();
            for (int i = 1; i < needs.Places.Length; i++)
                if (needs.Places[i] > orBetter[i]) lack.Add(new KeyValuePair<int, int>(i, needs.Places[i] - orBetter[i]));
            return lack;
        }

        /// <summary>What lacks of the streams, <paramref name="has"/> — what the settlement's nodes hold for its kerbals already and have free.</summary>
        public static List<KeyValuePair<string, int>> LackStreams(SettlementNeeds needs, Func<string, int> has) =>
            Streams.Select(s => new KeyValuePair<string, int>(s, needs.Of(s) - Math.Max(0, has(s)))).Where(kv => kv.Value > 0).ToList();

        /// <summary>
        /// How the nodes share a change of a stream held for the settlement's kerbals: <paramref name="held"/> and <paramref name="free"/> of
        /// each node, the first is the one the kerbal joins or leaves. Positive — the node holds more: the first one takes what it can, then
        /// the others, those with the most free first; negative — it lets go: the first one first. What no node can take stays a lack.
        /// </summary>
        public static int[] Share(int need, IList<int> held, IList<int> free)
        {
            var change = new int[held.Count];
            int left = need - held.Sum();
            var order = Enumerable.Range(0, held.Count).ToList();
            if (left > 0)
                foreach (int i in order.Take(1).Concat(order.Skip(1).OrderByDescending(i => free[i])))
                {
                    change[i] = Math.Min(left, Math.Max(0, free[i]));
                    left -= change[i];
                }
            else
                foreach (int i in order)
                {
                    change[i] = -Math.Min(-left, held[i]);
                    left -= change[i];
                }
            return change;
        }
    }
}
