using System;

namespace Homestead.Colonies.Core
{
    /// <summary>
    /// A resident leaving his node and the service term around a node (rules_finance.txt ФН48–ФН56, КРБ-4…КРБ-7; Ф-20). Pure rules, no KSP;
    /// the game's side — Colonies/Unsettling.cs.
    /// </summary>
    public static class UnsettleRules
    {
        /// <summary>ФН51: crew points the node still lacks to let one of <paramref name="points"/> go, <paramref name="free"/> — those no
        /// working module uses; 0 — he may go.</summary>
        public static int Lacking(int points, int free) => Math.Max(0, points - Math.Max(0, free));

        /// <summary>ФН54: may a kerbal settle by his service term. Without Aevumin — at least <paramref name="minShare"/> of the whole term
        /// (hire to retirement, with its extensions) is left; with it — more than <paramref name="minYears"/> years of Kerbin. A term not
        /// known (the finance module was off) does not hold him.</summary>
        public static bool TermAllows(double now, double hiredAt, double retireAt, bool aevumin, double minShare, double minYears, double yearSeconds)
        {
            if (double.IsNaN(retireAt)) return true;
            double left = retireAt - now;
            if (aevumin) return left > minYears * yearSeconds;
            if (double.IsNaN(hiredAt) || retireAt <= hiredAt) return left > 0;
            return left >= minShare * (retireAt - hiredAt) - 1e-6;
        }

        /// <summary>ТУ17, Cr2-4: up to when he may settle again (<see cref="TermAllows"/> turns false after it); infinity — his term does not hold him. The hire and the retirement — those he has
        /// after he left (<see cref="RetireAt"/>, <see cref="HiredAt"/>).</summary>
        public static double SettleBefore(double hiredAt, double retireAt, bool aevumin, double minShare, double minYears, double yearSeconds)
        {
            if (double.IsNaN(retireAt)) return double.PositiveInfinity;
            if (aevumin) return retireAt - minYears * yearSeconds;
            return double.IsNaN(hiredAt) || retireAt <= hiredAt ? retireAt : retireAt - minShare * (retireAt - hiredAt);
        }

        /// <summary>ФН55: the retirement of a resident who leaves now. Off the home world his term stood while he lived there; on it the term
        /// went on.</summary>
        public static double RetireAt(double retireAt, double settledAt, double now, bool homeWorld) =>
            homeWorld || double.IsNaN(retireAt) ? retireAt : retireAt + Math.Max(0, now - settledAt);

        /// <summary>The hire moves with the retirement (<see cref="RetireAt"/>): the stay is no part of his term, so the share of it left
        /// (<see cref="TermAllows"/>) is the one he settled with.</summary>
        public static double HiredAt(double hiredAt, double retireAt, double retireAfter) =>
            double.IsNaN(hiredAt) || double.IsNaN(retireAt) || double.IsNaN(retireAfter) ? hiredAt : hiredAt + (retireAfter - retireAt);

        /// <summary>РД14: since when the rest of a kerbal who settled at <paramref name="settledAt"/> does not count, when the oldest building
        /// without its berm stands since <paramref name="bareSince"/>.</summary>
        public static double RestHeldAt(double settledAt, double bareSince) => Math.Max(settledAt, bareSince);

        /// <summary>ФН52: the reputation after he leaves — exactly the point his settling gave (its mark) goes back.</summary>
        public static double RepAfter(double now, double mark) => mark > 0 ? now - mark : now;
    }
}
