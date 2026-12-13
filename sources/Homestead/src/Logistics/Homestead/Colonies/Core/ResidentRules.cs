using System;

namespace Homestead.Colonies.Core
{
    /// <summary>
    /// Kerbals settled into a node (todo/finance-module-tz.md, Ф-18; tools/wolf_economy/economy/rules_finance.txt ФН50–ФН52,
    /// decisions КРБ-5, КРБ-7): their crew points and the reputation of a settling. Pure rules, no KSP; the node's list of
    /// names is Colonies/Resident.cs and Depot.cs, the settling — Colonies/Residents.cs.
    /// </summary>
    public static class ResidentRules
    {
        /// <summary>Crew points of a kerbal of <paramref name="level"/> stars (ФН51): 0★ = 1, L★ = 2L — the rule of the
        /// upstream WOLF crew recipe (Homestead_CrewModule), which takes its points from here.</summary>
        public static int Points(int level) => Math.Max(1, 2 * level);

        /// <summary>
        /// Reputation for one kerbal settling into a node (А6, ФН52; balance.toml rep_rewards «кербал впервые поселился в
        /// депо вне Кербина»): <paramref name="perName"/> for a crew kerbal settling outside the home world, never above
        /// <paramref name="max"/> (the stock cap, ФН52 «при потолке 1 000 метки нет»). Nothing on the home world — orbit
        /// included, as the upstream reward had it (rules: «заселение на Кербине очка не даёт»); nothing for a tourist (the
        /// farm of ФН52 is paid by the hire, a tourist is not hired). The amount returned is the mark «got +1» of КРБ-7, kept
        /// on the name: an unsettling (Ф-20) takes back exactly it, a 0 takes nothing.
        /// </summary>
        public static double SettleRep(bool homeWorld, bool crew, double current, double perName, double max)
        {
            if (homeWorld || !crew || !(perName > 0) || double.IsNaN(current) || double.IsNaN(max)) return 0;
            return Math.Max(0, Math.Min(perName, max - current));
        }
    }
}
