using System;
using System.Collections.Generic;
using System.Linq;

// Pure logic of the tickets of passenger routes (ECONOMY.md Б17; passenger_proposals_r4.txt П46–П51, 2.3; порция 5-6): the
// schedule of a way's paid flights, the path through the network, what a ticket holds. No KSP or Unity types here: compiled into
// Homestead.Tests too.
namespace Homestead.Passengers.Core
{
    /// <summary>One leg of a ticket: a flight of a passenger route from one node to the next, planned for its slot (П47).</summary>
    public sealed class TicketLeg
    {
        public string FromBody, FromBiome, ToBody, ToBiome;
        /// <summary>When it is planned to leave, UT (П47); moved by П48 when the flight could not go then.</summary>
        public double SlotUT;
        /// <summary>The flight's days as planned (the leg of the ship that would fly it then, at least a day).</summary>
        public double Days;
        /// <summary>The kerbal has left on it (the flight holds him from then on, Trips).</summary>
        public bool Departed;
        /// <summary>The ticket holds a bed and life support at the leg's arrival node (П47, П51: from the purchase until the kerbal
        /// leaves on this leg — the flight holds it then); never at the Space Center (home: no bed). Cleared only when the bed is
        /// released or handed to the flight: a release that failed leaves it set, so whose the bed is stays known.</summary>
        public bool Held;

        public string From => FromBody + ":" + FromBiome;
        public string To => ToBody + ":" + ToBiome;
    }

    /// <summary>
    /// A kerbal's ticket to his final node (П46, П47): the legs in order, each with its slot; the first not departed is
    /// <see cref="Next"/>. While it has legs to go the kerbal waits for <see cref="Next"/> at its departure node — a guest there,
    /// or at the Space Center «не на службе» (П49) — or flies to it. A ticket broken (П50) stays as a note («билет прерван в X»,
    /// «новый путь») until a new ticket, a dismissal or the kerbal leaving; it holds nothing — unless releasing a bed failed (that
    /// leg stays <see cref="TicketLeg.Held"/>, released when the note goes).
    /// </summary>
    public sealed class Ticket
    {
        public string Id, Kerbal;
        public double BoughtUT;
        public readonly List<TicketLeg> Legs = new List<TicketLeg>();
        public bool Broken;
        public string BrokenBody, BrokenBiome, BrokenWhy;
        public double BrokenUT;

        /// <summary>The index of the first leg not departed; <see cref="Legs"/>.Count — all departed.</summary>
        public int Next
        {
            get
            {
                int i = Legs.FindIndex(l => !l.Departed);
                return i < 0 ? Legs.Count : i;
            }
        }

        public TicketLeg NextLeg => Next < Legs.Count ? Legs[Next] : null;

        /// <summary>Not broken and a leg still to go.</summary>
        public bool Active => !Broken && NextLeg != null;

        public string FinalBody => Legs.Count == 0 ? null : Legs[Legs.Count - 1].ToBody;
        public string FinalBiome => Legs.Count == 0 ? null : Legs[Legs.Count - 1].ToBiome;
    }

    /// <summary>
    /// One way of a passenger fleet as the tickets plan it (П31, П47, П48): the paid flights accrued as of <see cref="NowUT"/>,
    /// the rate they accrue at, the most they reach (its ships), the departures planned (UT -> kerbals). Each planned UT is one
    /// flight: kerbals join a departure only while it has room (<see cref="TicketRules.Slot"/>), and a new departure never takes the
    /// UT of one planned (it goes a second later) — so every key costs one paid flight.
    /// </summary>
    public sealed class WaySchedule
    {
        public double NowUT, Paid, RatePerSecond;
        public int Cap;
        public readonly SortedDictionary<double, int> Planned = new SortedDictionary<double, int>();

        public void Add(double ut, int kerbals)
        {
            Planned.TryGetValue(ut, out int n);
            Planned[ut] = n + kerbals;
        }
    }

    /// <summary>An edge of the network: a passenger route flown from one node to the other (each route gives two).</summary>
    public sealed class TicketEdge
    {
        public string FromBody, FromBiome, ToBody, ToBiome;
        /// <summary>The caller's own (the route and the way).</summary>
        public object Tag;

        public string From => FromBody + ":" + FromBiome;
        public string To => ToBody + ":" + ToBiome;
    }

    /// <summary>A leg of a path found, with its times.</summary>
    public sealed class PathLeg
    {
        public TicketEdge Edge;
        public double DepartUT, ArriveUT;
    }

    /// <summary>A path to the final node (П46): its legs in order.</summary>
    public sealed class TicketPath
    {
        public readonly List<PathLeg> Legs = new List<PathLeg>();
        public double ArriveUT => Legs.Count == 0 ? double.NaN : Legs[Legs.Count - 1].ArriveUT;
        public double DepartUT => Legs.Count == 0 ? double.NaN : Legs[0].DepartUT;
    }

    /// <summary>When a leg leaves no sooner than <paramref name="notBefore"/> and when it arrives (UT); false — never (the way
    /// does not fly, too many for its flights).</summary>
    public delegate bool LegTimer(TicketEdge edge, double notBefore, out double departUT, out double arriveUT);

    public static class TicketRules
    {
        const double Eps = 1e-9;

        /// <summary>A new departure that would take the UT of a planned one goes this much later, s (one key — one flight).</summary>
        public const double Apart = 1;

        /// <summary>The most legs a path may have (decided by the developer: the topology П1–П5 needs at most five — surface,
        /// orbit, orbit, orbit, surface — one more for a spaceplane's runway).</summary>
        public const int MaxLegs = 6;

        /// <summary>The variants the window shows (П46).</summary>
        public const int Variants = 3;

        /// <summary>Legs tried at most in one search: a dense network stops there, the paths of fewer legs found first (the search
        /// goes one leg deeper at a time).</summary>
        public const int MaxPathsTried = 4000;

        static double Clamp(double paid, int cap) => double.IsNaN(paid) || paid < 0 ? 0 : Math.Min(Math.Max(0, cap), paid);

        /// <summary>
        /// The departures in time order from <paramref name="now"/> (one before now — as if now: it is due): the flights accrue at
        /// <paramref name="rate"/> a second up to <paramref name="cap"/>, a departure that finds one spends it; one that finds none is
        /// short (true in the result) and spends nothing — it cannot go then and moves (П48).
        /// </summary>
        static bool[] Shorts(double now, double paid, double rate, int cap, IList<double> sorted)
        {
            var shorts = new bool[sorted.Count];
            double p = Clamp(paid, cap), t = now;
            rate = rate > 0 && !double.IsInfinity(rate) ? rate : 0;
            for (int i = 0; i < sorted.Count; i++)
            {
                double d = Math.Max(sorted[i], now);
                if (d > t && !double.IsInfinity(d))
                {
                    p = Math.Min(cap, p + rate * (d - t));
                    t = d;
                }
                if (p < 1 - Eps || double.IsInfinity(d))
                    shorts[i] = true;
                else
                    p -= 1;
            }
            return shorts;
        }

        /// <summary>
        /// П31, П47: do the departures all find a paid flight? From <paramref name="now"/> the flights accrue at
        /// <paramref name="ratePerSecond"/> up to <paramref name="cap"/>; each departure spends one (a departure before now — as
        /// if now: it is due).
        /// </summary>
        public static bool Feasible(double now, double paid, double ratePerSecond, int cap, IEnumerable<double> departures)
        {
            var sorted = (departures ?? Enumerable.Empty<double>()).OrderBy(x => x).ToList();
            return !Shorts(now, paid, ratePerSecond, cap, sorted).Any(s => s);
        }

        /// <summary>
        /// П47: a new departure at <paramref name="ut"/> finds a paid flight and takes none a planned departure finds now (the
        /// planned ones already short stay short: a plan the intensity no longer pays for is not made worse, П48 moves them).
        /// </summary>
        public static bool Fits(WaySchedule w, double ut)
        {
            if (double.IsNaN(ut) || double.IsInfinity(ut))
                return false;
            var deps = w.Planned.Keys.OrderBy(d => d).ToList();
            var before = Shorts(w.NowUT, w.Paid, w.RatePerSecond, w.Cap, deps);
            // the new one after the planned ones at the same moment (they were there first)
            int at = deps.Count(d => Math.Max(d, w.NowUT) <= Math.Max(ut, w.NowUT));
            var with = new List<double>(deps);
            with.Insert(at, ut);
            var after = Shorts(w.NowUT, w.Paid, w.RatePerSecond, w.Cap, with);
            if (after[at])
                return false;
            for (int i = 0; i < deps.Count; i++)
                if (after[i < at ? i : i + 1] && !before[i])
                    return false;
            return true;
        }

        /// <summary>
        /// The earliest moment, not before <paramref name="notBefore"/> (nor <see cref="WaySchedule.NowUT"/>), a new departure of
        /// the way <see cref="Fits"/>; never the UT of a planned departure (<see cref="Apart"/> later); +∞ — never (intensity 0 and
        /// nothing accrued for it). Between two planned departures the earliest moment the paid flights reach one is the best of
        /// that stretch (later in it leaves the later departures no more: with the ships' cap, less).
        /// </summary>
        public static double EarliestNew(WaySchedule w, double notBefore)
        {
            var deps = w.Planned.Keys.OrderBy(d => d).ToList();
            var keys = new HashSet<double>(deps);
            var shorts = Shorts(w.NowUT, w.Paid, w.RatePerSecond, w.Cap, deps);
            double rate = w.RatePerSecond > 0 && !double.IsInfinity(w.RatePerSecond) ? w.RatePerSecond : 0;
            double start = Math.Max(w.NowUT, double.IsNaN(notBefore) ? w.NowUT : notBefore);
            if (double.IsInfinity(start))
                return double.PositiveInfinity;
            // the paid flights at the start: the departures before it took theirs (the short ones none)
            double p = Clamp(w.Paid, w.Cap), t = w.NowUT;
            int i = 0;
            for (; i < deps.Count && Math.Max(deps[i], w.NowUT) <= start; i++)
            {
                double d = Math.Max(deps[i], w.NowUT);
                p = Math.Min(w.Cap, p + rate * (d - t));
                t = d;
                if (!shorts[i])
                    p -= 1;
            }
            p = Math.Min(w.Cap, p + rate * (start - t));
            double s = start;
            while (true)
            {
                double end = i < deps.Count ? Math.Max(deps[i], w.NowUT) : double.PositiveInfinity;
                double c = p >= 1 - Eps ? s : rate > 0 ? s + (1 - p) / rate : double.PositiveInfinity;
                // one key — one flight: not at the UT of a planned departure
                while (keys.Contains(c))
                    c += Apart;
                if (!double.IsInfinity(c) && c <= end + Apart && Fits(w, c))
                    return c;
                if (double.IsInfinity(end))
                    return double.PositiveInfinity;
                p = Math.Min(w.Cap, p + rate * (end - s));
                if (!shorts[i])
                    p = Math.Max(0, p - 1);
                s = end;
                i++;
            }
        }

        /// <summary>
        /// П47: the slot for <paramref name="kerbals"/> on the way, not before <paramref name="notBefore"/> (nor the schedule's
        /// now): a planned departure with room left (<paramref name="joins"/>; at most <paramref name="max"/> a flight) or a new one
        /// that takes no paid flight a planned departure has, in its launch window (<paramref name="nextOpen"/>: the earliest moment
        /// from a time the way's window is open, that time itself — open, +∞ or NaN — never; null — no window). +∞ — never.
        /// </summary>
        public static double Slot(WaySchedule w, double notBefore, int kerbals, int max, Func<double, double> nextOpen, out bool joins)
        {
            joins = false;
            if (kerbals <= 0 || kerbals > max)
                return double.PositiveInfinity;
            double t = Math.Max(double.IsNaN(notBefore) ? w.NowUT : notBefore, w.NowUT);
            double best = double.PositiveInfinity;
            // join a planned departure with room — one that finds its paid flight (a short one will move, П48)
            var keys = w.Planned.Keys.OrderBy(d => d).ToList();
            var shorts = Shorts(w.NowUT, w.Paid, w.RatePerSecond, w.Cap, keys);
            for (int i = 0; i < keys.Count; i++)
                if (keys[i] >= t - 1e-6 && !shorts[i] && w.Planned[keys[i]] + kerbals <= max)
                {
                    best = keys[i];
                    joins = true;
                    break;
                }
            // the window and the paid flights each push the moment later until both agree (a few rounds; bounded)
            for (int round = 0; round < 64 && t < best; round++)
            {
                double open = nextOpen == null ? t : nextOpen(t);
                if (double.IsNaN(open) || open >= best)
                    break;
                double c = EarliestNew(w, open);
                if (c >= best)
                    break;
                if (c <= open + 1e-6)
                {
                    best = c;
                    joins = false;
                    break;
                }
                t = c;
            }
            return best;
        }

        /// <summary>
        /// П46: the paths from the start to the goal over the edges, each timed by <paramref name="timer"/> from
        /// <paramref name="now"/> (a leg leaves no sooner than the one before it arrives), the earliest arrival first, then the
        /// fewest legs; at most <paramref name="variants"/>. A node is passed through only if <paramref name="transfer"/> allows
        /// (null — any; the start and the goal are not transfers), never twice; at most <see cref="MaxLegs"/> legs. The search goes
        /// one leg deeper at a time, so when a dense network stops it (<see cref="MaxPathsTried"/>) the shorter paths are in.
        /// </summary>
        public static List<TicketPath> Paths(string startBody, string startBiome, string goalBody, string goalBiome, IList<TicketEdge> edges,
                                             double now, LegTimer timer, Func<string, string, bool> transfer = null, int variants = Variants)
        {
            var found = new List<TicketPath>();
            string start = startBody + ":" + startBiome, goal = goalBody + ":" + goalBiome;
            if (edges == null || timer == null || start == goal)
                return found;
            var byFrom = edges.Where(e => e != null).GroupBy(e => e.From).ToDictionary(g => g.Key, g => g.ToList());
            var visited = new HashSet<string> { start };
            var legs = new List<PathLeg>();
            int tried = 0;

            void Walk(string node, double t, int depth)
            {
                if (tried >= MaxPathsTried || legs.Count >= depth || !byFrom.TryGetValue(node, out var outs))
                    return;
                foreach (var e in outs)
                {
                    if (visited.Contains(e.To))
                        continue;
                    bool last = legs.Count + 1 == depth;
                    if (last != (e.To == goal))
                        continue;   // the goal only as the last leg of this depth; a transfer only before it
                    if (!last && transfer != null && !transfer(e.ToBody, e.ToBiome))
                        continue;
                    if (++tried > MaxPathsTried)
                        return;
                    if (!timer(e, t, out double dep, out double arr) || double.IsNaN(dep) || double.IsInfinity(dep) || double.IsNaN(arr)
                        || double.IsInfinity(arr))
                        continue;
                    legs.Add(new PathLeg { Edge = e, DepartUT = dep, ArriveUT = arr });
                    if (last)
                    {
                        var path = new TicketPath();
                        path.Legs.AddRange(legs);
                        found.Add(path);
                    }
                    else
                    {
                        visited.Add(e.To);
                        Walk(e.To, arr, depth);
                        visited.Remove(e.To);
                    }
                    legs.RemoveAt(legs.Count - 1);
                }
            }

            for (int depth = 1; depth <= MaxLegs && tried < MaxPathsTried; depth++)
                Walk(start, now, depth);
            return found.OrderBy(p => p.ArriveUT).ThenBy(p => p.Legs.Count).Take(Math.Max(0, variants)).ToList();
        }

        /// <summary>The arrival nodes whose bed and life support a new ticket holds (П47): every leg's, but the Space Center's
        /// (home: no bed), each as many times as it is reached.</summary>
        public static List<string> NodesToHold(IEnumerable<TicketLeg> legs, Func<string, string, bool> isSpaceCenter) =>
            (legs ?? Enumerable.Empty<TicketLeg>()).Where(l => !l.Departed && (isSpaceCenter == null || !isSpaceCenter(l.ToBody, l.ToBiome)))
                .Select(l => l.To).ToList();

        /// <summary>
        /// П50, 2.3: what the ticket holds — the beds of the legs not departed, to release (the caller clears <see cref="TicketLeg.Held"/>
        /// of each released: one that fails stays held, so whose the bed is stays known). The leg in flight holds nothing of the
        /// ticket's (its flight holds its bed).
        /// </summary>
        public static List<TicketLeg> Held(Ticket t) =>
            t == null ? new List<TicketLeg>() : t.Legs.Where(l => !l.Departed && l.Held).ToList();

        /// <summary>The kerbal left on the ticket's next leg: departed, its bed now the flight's (not the ticket's). False — no leg
        /// to go.</summary>
        public static bool Depart(Ticket t)
        {
            var leg = t?.NextLeg;
            if (leg == null)
                return false;
            leg.Departed = true;
            leg.Held = false;
            return true;
        }

        /// <summary>П50: the first leg to go whose way does not fly now (<paramref name="flies"/> false: the route cancelled or
        /// intensity 0), or null.</summary>
        public static TicketLeg NotFlying(Ticket t, Func<TicketLeg, bool> flies) =>
            t == null || flies == null ? null : t.Legs.Skip(t.Next).FirstOrDefault(l => !flies(l));
    }
}
