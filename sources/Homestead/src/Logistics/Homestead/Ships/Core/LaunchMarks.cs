using System.Collections.Generic;

namespace Homestead.Ships.Core
{
    /// <summary>
    /// For the career log only (item 14 of todo/dev-next-2026-11-15.md): what the copies' marks of a ship
    /// (Homestead_PartRecord.shipId, liftoff) say of the whole ship. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class LaunchMarks
    {
        public const string Lifted = "1", Stamped = "0";

        /// <summary>Of the copies' «liftoff» marks: <see cref="Lifted"/> if any copy left the ground since its rollout, else
        /// <see cref="Stamped"/> if any copy was rolled out with the marks, else "" — not known (rolled out before them).</summary>
        public static string Liftoff(IEnumerable<string> marks)
        {
            bool stamped = false;
            foreach (var m in marks)
            {
                if (m == Lifted) return Lifted;
                if (m == Stamped) stamped = true;
            }
            return stamped ? Stamped : "";
        }

        /// <summary>The ship id the copies carry, the root's first (<paramref name="rootFirst"/>: the root copy's id, then the
        /// others'): the root's when it has one, else the first not empty (a docked or edited ship may hold several);
        /// null — none.</summary>
        public static string ShipId(IEnumerable<string> rootFirst)
        {
            foreach (var id in rootFirst)
                if (!string.IsNullOrEmpty(id)) return id;
            return null;
        }

        /// <summary>Why a ship of the list needs its maintenance (the log's line «ship_service»): «flight» — it left the ground
        /// since its last rollout; «refit» — it did not, and it has copies out of an edit of the store that have not flown
        /// (<paramref name="refitCopies"/>; rules РЕД14: they pay only above the least share); «pad» — it did not, it was only
        /// taken off its pad (rules РК-К9); «unknown» — the mark is not known (rolled out before Homestead 0.8.39, or with the
        /// finance module off).</summary>
        public static string ServiceReason(string liftoff, int refitCopies)
        {
            if (liftoff == Lifted) return "flight";
            if (liftoff != Stamped) return "unknown";
            return refitCopies > 0 ? "refit" : "pad";
        }
    }
}
