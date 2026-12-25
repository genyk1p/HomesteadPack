using System.Collections.Generic;
using System.Linq;

namespace Homestead.Yard.Core
{
    /// <summary>Why a kerbal of a ship's crew list cannot board at «Запустить» (РС20).</summary>
    public enum CrewMissing
    {
        /// <summary>Not among the node's guests (flew away, settled, retired, left on another ship…).</summary>
        NotGuest,
        /// <summary>A guest holding a ticket: the ticket took him already.</summary>
        Ticket,
        /// <summary>A guest who learns or teaches at the base (rules_training.txt ТУ11).</summary>
        Course,
    }

    /// <summary>
    /// The crew list of a ship in the roster (РС17, РС20; todo/shipyard-roster-tz.md, Y-1, Y-11): the player names who he wants
    /// aboard — only the node's guests without a ticket can be picked, no more than the craft's seats; at «Запустить» each must
    /// still be such a guest, or the ship does not go out and the window names whom and why. One kerbal may stand in the lists of
    /// two ships (the first launch takes him, the second then refuses). An empty list launches the ship without crew. Pure:
    /// compiled into Homestead.Tests too.
    /// </summary>
    public static class CrewList
    {
        /// <summary>Who the list may offer: the node's guests without a ticket (residents are not guests).</summary>
        public static List<string> Offered(IEnumerable<string> guests, ICollection<string> withTicket) =>
            (guests ?? Enumerable.Empty<string>()).Where(g => !string.IsNullOrEmpty(g) && (withTicket == null || !withTicket.Contains(g)))
            .Distinct().ToList();

        /// <summary>The list kept as the player set it: no blanks, no repeats, no more than <paramref name="seats"/>
        /// (the rest dropped).</summary>
        public static List<string> Clean(IEnumerable<string> listed, int seats)
        {
            var kept = new List<string>();
            foreach (var n in listed ?? Enumerable.Empty<string>())
            {
                if (kept.Count >= System.Math.Max(0, seats)) break;
                if (!string.IsNullOrEmpty(n) && !kept.Contains(n)) kept.Add(n);
            }
            return kept;
        }

        /// <summary>РС20: everyone of <paramref name="listed"/> who cannot board now, with why; empty — all board.</summary>
        public static List<KeyValuePair<string, CrewMissing>> Missing(IEnumerable<string> listed, ICollection<string> guests,
                                                                     ICollection<string> withTicket, ICollection<string> onCourse = null)
        {
            var missing = new List<KeyValuePair<string, CrewMissing>>();
            foreach (var n in (listed ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrEmpty(n)).Distinct())
            {
                if (guests == null || !guests.Contains(n))
                    missing.Add(new KeyValuePair<string, CrewMissing>(n, CrewMissing.NotGuest));
                else if (withTicket != null && withTicket.Contains(n))
                    missing.Add(new KeyValuePair<string, CrewMissing>(n, CrewMissing.Ticket));
                else if (onCourse != null && onCourse.Contains(n))
                    missing.Add(new KeyValuePair<string, CrewMissing>(n, CrewMissing.Course));
            }
            return missing;
        }
    }
}
