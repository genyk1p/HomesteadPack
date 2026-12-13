using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Ships.Core
{
    /// <summary>
    /// The crew list of a launch from the store (todo/crew-picker-tz.md): who sits where, pure. The window keeps the seats of
    /// the whole ship as one list (seat numbers 1…N across its parts) and writes them back into the game's crew manifest.
    /// </summary>
    public static class CrewSeats
    {
        /// <summary>
        /// Put <paramref name="who"/> (null or empty — nobody) into seat <paramref name="at"/>. If they sit in another seat of
        /// this ship, the two change places: that seat gets the one who sat at <paramref name="at"/> (or stays empty) — the
        /// player's «нормально назначить», decided by the economy (TZ, п. 3). Returns the seats after; the input is not changed.
        /// </summary>
        public static string[] Assign(IReadOnlyList<string> seats, int at, string who)
        {
            if (seats == null) throw new ArgumentNullException(nameof(seats));
            if (at < 0 || at >= seats.Count) throw new ArgumentOutOfRangeException(nameof(at), at, $"seats: {seats.Count}");
            var after = seats.Select(s => string.IsNullOrEmpty(s) ? null : s).ToArray();
            who = string.IsNullOrEmpty(who) ? null : who;
            string was = after[at];
            if (who != null)
                for (int i = 0; i < after.Length; i++)
                    if (i != at && after[i] == who)
                        after[i] = was;
            after[at] = who;
            return after;
        }

        /// <summary>Order of the list: pilots, engineers, scientists, other professions, tourists.</summary>
        public static int Rank(string trait, bool tourist)
        {
            if (tourist) return 4;
            switch (trait)
            {
                case "Pilot": return 0;
                case "Engineer": return 1;
                case "Scientist": return 2;
                default: return 3;
            }
        }

        /// <summary>The kerbals in the order of the list: by <see cref="Rank"/>, other professions by their name, then by the
        /// kerbal's name (ordinal: the same order in any language of the game).</summary>
        public static List<T> Order<T>(IEnumerable<T> kerbals, Func<T, string> trait, Func<T, bool> tourist, Func<T, string> name) =>
            kerbals.OrderBy(k => Rank(trait(k), tourist(k)))
                .ThenBy(k => Rank(trait(k), tourist(k)) == 3 ? trait(k) ?? "" : "", StringComparer.Ordinal)
                .ThenBy(k => name(k) ?? "", StringComparer.Ordinal)
                .ToList();

        /// <summary>The seat (0-based) where <paramref name="who"/> sits, −1 — nowhere.</summary>
        public static int SeatOf(IReadOnlyList<string> seats, string who)
        {
            if (string.IsNullOrEmpty(who)) return -1;
            for (int i = 0; i < seats.Count; i++)
                if (seats[i] == who) return i;
            return -1;
        }

        /// <summary>
        /// The window's seats from the seating kept with a ship of the store (todo/vab-crew-remember-tz.md, п. 2–4):
        /// <paramref name="layout"/> — the ship's crewed parts in the window's order (the part's id in the craft, its seats).
        /// A kept kerbal sits where he sat in the VAB when <paramref name="absence"/> says he is free; otherwise the seat stays
        /// empty and he goes into <paramref name="absent"/> with the reason (nobody else is put there: the player decides).
        /// A seat the kept seating does not name stays empty (the VAB left it empty). A kept seat whose part or seat is not in
        /// the ship any more, or a kerbal kept twice, is not placed: counted in <paramref name="unplaced"/> (the caller logs it).
        /// </summary>
        public static string[] Restore(IReadOnlyList<(uint part, int seats)> layout, IEnumerable<SavedSeat> kept,
            Func<string, KerbalAbsence> absence, List<SeatAbsent> absent, out int unplaced)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (absence == null) throw new ArgumentNullException(nameof(absence));
            unplaced = 0;
            var first = new Dictionary<uint, int>();   // part id -> its first seat in the window
            int total = 0;
            foreach (var (part, seats) in layout)
            {
                if (!first.ContainsKey(part)) first[part] = total;
                total += Math.Max(0, seats);
            }
            var result = new string[total];
            var seated = new HashSet<string>();
            foreach (var k in kept ?? Enumerable.Empty<SavedSeat>())
            {
                if (k == null || string.IsNullOrEmpty(k.Kerbal)) continue;   // an empty seat of the VAB: empty here too
                int seatsOfPart = layout.FirstOrDefault(x => x.part == k.Part).seats;
                if (!first.TryGetValue(k.Part, out int at0) || k.Seat < 0 || k.Seat >= seatsOfPart || !seated.Add(k.Kerbal))
                {
                    unplaced++;
                    continue;
                }
                int at = at0 + k.Seat;
                var why = absence(k.Kerbal);
                if (why == KerbalAbsence.None)
                    result[at] = k.Kerbal;
                else
                    absent?.Add(new SeatAbsent { Kerbal = k.Kerbal, Seat = at, Why = why });
            }
            return result;
        }
    }

    public static class Seating
    {
        /// <summary>The same seating: the same kerbal (or nobody) in every seat, the order not counted. Used to tell the seating of
        /// an edit from the editor's own default crew of a loaded craft (todo/vab-crew-remember-tz.md, п. 1).</summary>
        public static bool Same(IEnumerable<SavedSeat> a, IEnumerable<SavedSeat> b)
        {
            if (a == null || b == null) return a == null && b == null;
            Dictionary<(uint, int), string> Map(IEnumerable<SavedSeat> x) =>
                x.Where(s => s != null).GroupBy(s => (s.Part, s.Seat))
                 .ToDictionary(g => g.Key, g => string.IsNullOrEmpty(g.First().Kerbal) ? null : g.First().Kerbal);
            var ma = Map(a);
            var mb = Map(b);
            return ma.Count == mb.Count && ma.All(kv => mb.TryGetValue(kv.Key, out var v) && v == kv.Value);
        }
    }

    /// <summary>A seat of the VAB's seating kept with a ship of the store: the part's id in the craft (PART «part = name_id»,
    /// the editor's craftID), the seat in that part (0-based), the kerbal; null or empty — the VAB left it empty.</summary>
    public sealed class SavedSeat
    {
        public uint Part;
        public int Seat;
        public string Kerbal;
    }

    /// <summary>Why a kept kerbal cannot take his seat at the launch: flying (assigned), dead (the roster's Dead — a retired
    /// kerbal too, ФН30), missing, fired (the Astronaut Complex's sack makes him an applicant), not in the roster (settled into a
    /// node, a tourist let go).</summary>
    /// <summary>OnAssignment — «on assignment» (the stock inactive flag): a route's crew, a teacher or a student of the academy;
    /// KSP gives such a kerbal no control of a vessel and no EVA.</summary>
    public enum KerbalAbsence { None, Flying, Dead, Missing, Fired, NotInRoster, OnAssignment }

    /// <summary>A kept kerbal who is not free: his seat (0-based, across the ship) stays empty.</summary>
    public sealed class SeatAbsent
    {
        public string Kerbal;
        public int Seat;
        public KerbalAbsence Why;
    }
}
