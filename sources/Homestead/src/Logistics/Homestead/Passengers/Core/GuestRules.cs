using System;
using System.Collections.Generic;

// Pure logic of the guests of a node (ECONOMY.md Б13; passenger_proposals_r4.txt П39–П45, 2.2, 2.9). No KSP or Unity types here:
// compiled into Homestead.Tests too.
namespace Homestead.Passengers.Core
{
    /// <summary>A guest of a node (П39): a kerbal in the node's roster, not added to it — he waits for a flight, changes flights or
    /// rests; gives the node nothing, holds a bed and life support (<see cref="GuestRules.Booking"/>).</summary>
    public sealed class Guest
    {
        public string Name;
        public string Body;
        /// <summary>The node's depot «biome».</summary>
        public string Biome;
        /// <summary>When he came into this node's roster.</summary>
        public double SinceUT;
        /// <summary>Since when he stays in the roster of this one node without a break (П43: the 30 days of rest; a virtual flight
        /// or a change of node starts it again).</summary>
        public double RestSinceUT;
        /// <summary>РД14 (8.5): since when his rest does not count — a building of the node stands without its berm; below 0 — it counts.</summary>
        public double RestHeldUT = -1;
        /// <summary>His Kerbalism data when he came under Homestead's care (P13 B) — a KSP ConfigNode, kept as an object here so
        /// the logic needs no KSP; null — none (no Kerbalism, or Kerbalism had none of him).</summary>
        public object Health;
    }

    /// <summary>Why a guest's record does not hold any more (2.9: the check at load).</summary>
    public enum GuestCheck
    {
        Ok,
        /// <summary>No such kerbal in the roster (removed, renamed by a save edit).</summary>
        NoKerbal,
        /// <summary>Not a crew kerbal any more (П36: only crew are guests).</summary>
        NotCrew,
        /// <summary>Dead, missing, or sitting in a vessel (Assigned) — not in the roster of a node.</summary>
        NotAvailable,
        /// <summary>No depot of his node any more.</summary>
        NoNode,
        /// <summary>A second record of the same kerbal.</summary>
        Twice,
    }

    /// <summary>A node's beds or life support split for the window (<see cref="GuestRules.Share"/>). <see cref="Free"/> may be
    /// below zero: the depot gives out more than it makes (a shortfall).</summary>
    public sealed class NodeShare
    {
        public int Total, Residents, Guests, Booked, Other, Free;
    }

    public static class GuestRules
    {
        /// <summary>The rest that resets a kerbal's health as at home (П43, P13 B): 30 days in a row in one node's roster.</summary>
        public const double RestDays = 30;

        /// <summary>A guest's bed and life support in his node (П40): 1 Habitation and 1 LifeSupport, steps a day.</summary>
        public static Dictionary<string, int> Booking(int guests) => new Dictionary<string, int>
        {
            { "Habitation", guests },
            { "LifeSupport", guests },
        };

        /// <summary>
        /// A node's beds (Habitation) or life support for the window (1.13 RB-14: «всего / жители / гости / брони»): what its depot
        /// makes (<paramref name="incoming"/>), what it gives out (<paramref name="outgoing"/>) of it to the residents (one each, the
        /// crew recipe), the guests (one each, П40) and the bookings (one a kerbal of a flight held by this node, one a ticket's
        /// kerbal who has this node ahead as a transfer or the end — П47), the rest
        /// of what it gives out (route crews, modules) and what is free.
        /// </summary>
        public static NodeShare Share(int incoming, int outgoing, int residents, int guests, int booked)
        {
            int named = Math.Max(0, residents) + Math.Max(0, guests) + Math.Max(0, booked);
            return new NodeShare
            {
                Total = incoming,
                Residents = Math.Max(0, residents),
                Guests = Math.Max(0, guests),
                Booked = Math.Max(0, booked),
                Other = Math.Max(0, outgoing - named),
                Free = incoming - outgoing,
            };
        }

        /// <summary>The rest has reset his health: 30 days or more in this node's roster without a break.</summary>
        public static bool Rested(double restSinceUT, double now, double daySeconds) =>
            now - restSinceUT >= RestDays * daySeconds - 1e-6;

        /// <summary>РД14: his rest counts up to now, or to when it was held.</summary>
        public static double RestUpTo(Guest g, double now) => g.RestHeldUT >= 0 ? Math.Min(now, g.RestHeldUT) : now;

        /// <summary>РД14 «до этого счёт 30 суток стоит»: the node's camp stands without its berms (<paramref name="hold"/>) — the rest is
        /// held where it is; once it is bermed, it goes on from there (the days between do not count).</summary>
        public static void HoldRest(Guest g, bool hold, double now)
        {
            if (hold)
            {
                if (g.RestHeldUT < 0) g.RestHeldUT = now;
            }
            else if (g.RestHeldUT >= 0)
            {
                g.RestSinceUT += Math.Max(0, now - g.RestHeldUT);
                g.RestHeldUT = -1;
            }
        }

        public static bool Rested(Guest g, double now, double daySeconds) => Rested(g.RestSinceUT, RestUpTo(g, now), daySeconds);

        public static double RestLeftDays(Guest g, double now, double daySeconds) => RestLeftDays(g.RestSinceUT, RestUpTo(g, now), daySeconds);

        /// <summary>Days of rest left until his health resets (0 — rested).</summary>
        public static double RestLeftDays(double restSinceUT, double now, double daySeconds) =>
            Math.Max(0, RestDays - (now - restSinceUT) / daySeconds);

        /// <summary>The check of a guest at load (2.9): <paramref name="exists"/> — the roster has him, <paramref name="crew"/> — of
        /// type crew, <paramref name="available"/> — his status is Available (a guest is never Assigned without a vessel),
        /// <paramref name="node"/> — his node's depot is there, <paramref name="seenBefore"/> — an earlier record had his name.</summary>
        public static GuestCheck Check(bool exists, bool crew, bool available, bool node, bool seenBefore)
        {
            if (seenBefore) return GuestCheck.Twice;
            if (!exists) return GuestCheck.NoKerbal;
            if (!crew) return GuestCheck.NotCrew;
            if (!available) return GuestCheck.NotAvailable;
            if (!node) return GuestCheck.NoNode;
            return GuestCheck.Ok;
        }
    }
}
