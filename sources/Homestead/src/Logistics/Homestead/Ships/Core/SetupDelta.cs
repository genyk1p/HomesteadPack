using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Ships.Core
{
    /// <summary>One setup of a Kerbalism Configure module (its SETUP node): name, price, mass, and the resources it puts into
    /// the part (amount when built, capacity).</summary>
    public sealed class Setup
    {
        public string Name;
        public double Cost, Mass;
        /// <summary>Resource name, amount, capacity.</summary>
        public List<Tuple<string, double, double>> Resources = new List<Tuple<string, double, double>>();
    }

    /// <summary>
    /// Kerbalism's Configure in the editor fills the empty slots of a part's setups with what is unlocked now
    /// (Configure.DoConfigure: while selected &lt; min(slots, unlocked)). A part of the store built before a setup was researched
    /// gets it the moment an edit loads its craft, for nothing. The old copy of an edit is today's price of the store's setups
    /// (РЕД3, РЕД6): <see cref="Delta"/> — what the setups selected now add to the dry price and mass over those of the store.
    /// Only a switched-on Configure counts (Kerbalism prices no setup of a module switched off, though it fills its slots);
    /// that is the caller's (ShipCopies.EditorSetups).
    /// Pure: the game's side is Ships/ShipCopies.Refit.cs.
    /// </summary>
    public static class SetupDelta
    {
        /// <summary>The selected setups as Kerbalism keeps them (Configure.cfg, its WriteArchive): a count, then each name;
        /// a number is one character, 32 + n, a text — its length so, then the text. Null — not that format.</summary>
        public static List<string> Decode(string cfg)
        {
            var names = new List<string>();
            if (string.IsNullOrEmpty(cfg)) return names;
            int at = 0;
            int count = cfg[at++] - 32;
            if (count < 0) return null;
            for (int i = 0; i < count; i++)
            {
                if (at >= cfg.Length) return null;
                int length = cfg[at++] - 32;
                if (length < 0 || at + length > cfg.Length) return null;
                names.Add(cfg.Substring(at, length));
                at += length;
            }
            return at == cfg.Length ? names : null;
        }

        /// <summary>What the setups <paramref name="now"/> add over <paramref name="before"/> (a name may stand more than once:
        /// Kerbalism counts each): to the dry price — the setup's cost and its resources at their amount less their capacity
        /// (the part's dry price takes its full tanks out, Kerbalism's price puts the amount in), to the dry mass — the setup's
        /// mass. Only setups unlocked now count, as Kerbalism counts them; a name it does not know — nothing.</summary>
        public static void Delta(IEnumerable<Setup> setups, IEnumerable<string> unlocked, IList<string> now, IList<string> before,
            IDictionary<string, double> unitCosts, out double cost, out double mass)
        {
            cost = 0;
            mass = 0;
            var open = new HashSet<string>(unlocked);
            foreach (var s in setups)
            {
                if (s == null || !open.Contains(s.Name)) continue;
                int d = now.Count(n => n == s.Name) - before.Count(n => n == s.Name);
                if (d == 0) continue;
                double c = s.Cost;
                foreach (var r in s.Resources)
                    if (unitCosts.TryGetValue(r.Item1, out double u)) c += (r.Item2 - r.Item3) * u;
                cost += d * c;
                mass += d * s.Mass;
            }
        }
    }
}
