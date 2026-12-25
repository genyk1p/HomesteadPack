using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Construction.Core
{
    /// <summary>A ship of a route's fleet as a parcel sees it (П6; ПК11): its cycle and its one-way leg, days, and the payloads of
    /// its containers, t.</summary>
    public sealed class ParcelShip
    {
        public double CycleDays;
        /// <summary>Its sample's leg the parcel's way, days (A -> B from its home, else B -> A), with the wait for its launch window before it (ГМ11).</summary>
        public double LegDays;
        public readonly List<double> ContainersT = new List<double>();
    }

    /// <summary>A parcel on its way along the same route (the same direction): its K, its rate f, t a day, and when it arrives.</summary>
    public sealed class ParcelOnWay
    {
        public double K;
        public double F;
        public double ArriveUT;
    }

    /// <summary>What a new parcel gets (ПК9, ПК11): it fits or not, the container size its K needs, its rate and term, or why not.</summary>
    public sealed class ParcelPlan
    {
        public ParcelVerdict Verdict;
        /// <summary>The size of the row its K falls in, t (the smallest container that takes it); NaN — larger than any of the row.</summary>
        public double SizeT = double.NaN;
        /// <summary>The fleet's largest container, t.</summary>
        public double BiggestT;
        /// <summary>f, t a day: the whole free capacity of containers not smaller than its size (ПК11: no choice of a share).</summary>
        public double F;
        /// <summary>The leg it waits at least, days: the longest wait for a window and one-way leg of the ships that carry such containers.</summary>
        public double LegDays;
        /// <summary>T = max(leg; M ÷ f), days.</summary>
        public double Days;
        /// <summary>f = 0: the nearest arrival of a parcel whose going frees such capacity; NaN — no parcel on the way frees it (the
        /// route's flows hold it, or the route has no paid flights: intensity 0).</summary>
        public double FreeUT = double.NaN;
    }

    public enum ParcelVerdict
    {
        Goes,
        /// <summary>No container of the fleet is as large as the size of the row K falls in (ПК9: «контейнеры не меньше K» — of
        /// that size and larger; a short round one is below its size): the window names the container it needs.</summary>
        NoContainer,
        /// <summary>K is larger than any container of the row (more than 120 t): no parcel — on a vessel or built on the spot.</summary>
        TooBig,
        /// <summary>All capacity under such pieces is taken (ПК11: f = 0) — till <see cref="ParcelPlan.FreeUT"/>, or by the flows.</summary>
        Full,
        /// <summary>The fleet has no ships with containers (a route before Б1: «состав не записан», ПК14).</summary>
        NoFleet,
        /// <summary>The row of container sizes is empty (the game's route containers were not read): nothing is planned.</summary>
        NoRow,
    }

    /// <summary>
    /// A parcel by a route in pieces (todo/pieces-tz.md П6; rules_pieces.txt ПК9–ПК11, ПК13; ТК1 А, ТК-К2): a place of a warehouse
    /// travels by a cargo route's fleet whole, every piece of it in containers not smaller than its K (the place keeps one number
    /// K, the sizes of its other pieces unknown — ПК8). Units: K, M — t; payloads — t; rates — t a day; legs and terms — days of
    /// the model. The row of sizes — the payloads of the game's route containers (1 / 3 / 7 / 15 / 29 / 120 t, ТК6). Pure:
    /// compiled into Homestead.Tests too.
    /// </summary>
    public static class ParcelMath
    {
        /// <summary>The noise of comparing sizes with each other and rates, t and t a day (a piece against a container — PieceRules.Fits,
        /// its own tolerance).</summary>
        const double Eps = 1e-9;

        /// <summary>The size of the row a piece of <paramref name="k"/> t falls in: the smallest of the row that takes it; NaN — none.</summary>
        public static double SizeOf(double k, IEnumerable<double> row) => PieceRules.SmallestContainer(k, row);

        /// <summary>The fleet's largest container, t (0 — none).</summary>
        public static double Biggest(IEnumerable<ParcelShip> ships) =>
            (ships ?? Enumerable.Empty<ParcelShip>()).Where(s => s != null).SelectMany(s => s.ContainersT).DefaultIfEmpty(0).Max();

        /// <summary>
        /// C(s): the capacity the fleet gives pieces of size <paramref name="s"/> — its containers of <paramref name="s"/> t and
        /// larger, t a day, at the route's intensity <paramref name="share"/> (ПК11: only the paid flights, Р72): Σ over the ships of
        /// share × their payload ÷ their cycle.
        /// </summary>
        public static double Capacity(double s, IEnumerable<ParcelShip> ships, double share)
        {
            double c = 0;
            if (!(share > 0)) return 0;
            foreach (var ship in ships ?? Enumerable.Empty<ParcelShip>())
            {
                if (ship == null || !(ship.CycleDays > 0)) continue;
                double kg = ship.ContainersT.Where(t => PieceRules.Fits(s, t)).Sum();
                c += share * kg / ship.CycleDays;
            }
            return c;
        }

        /// <summary>D(s): what takes the capacity of size <paramref name="s"/> — the parcels on the way whose K falls in
        /// <paramref name="s"/> or larger, and on the smallest size of the row also the route's flows (they go in any container).</summary>
        public static double Taken(double s, IList<double> row, IEnumerable<ParcelOnWay> parcels, double flowsT)
        {
            double d = 0;
            foreach (var p in parcels ?? Enumerable.Empty<ParcelOnWay>())
            {
                if (p == null) continue;
                double size = SizeOf(p.K, row);
                // a parcel larger than the row (a save made with another row): it holds every size
                if (double.IsNaN(size) || size >= s - Eps) d += Math.Max(0, p.F);
            }
            if (row.Count > 0 && Math.Abs(s - row[0]) <= Eps) d += Math.Max(0, flowsT);
            return d;
        }

        static List<double> Sorted(IEnumerable<double> row) =>
            (row ?? Enumerable.Empty<double>()).Where(t => t > 0).Distinct().OrderBy(t => t).ToList();

        /// <summary>
        /// The plan of a new parcel of <paramref name="k"/> (its K) and <paramref name="massT"/> (the whole place), t: does the
        /// fleet have a container for K (ПК9), its rate f — the free capacity of every size up to its own (min over s ≤ size of
        /// C(s) − D(s)), at most M ÷ leg; f = 0 — full, till the nearest arrival that frees such capacity; T = max(leg; M ÷ f).
        /// <paramref name="row"/> — the payloads of the game's containers, t; <paramref name="share"/> — the route's intensity;
        /// <paramref name="parcels"/> — the parcels on the way the same direction; <paramref name="flowsT"/> — the route's flows,
        /// t a day.
        /// </summary>
        public static ParcelPlan Plan(double k, double massT, IEnumerable<double> row, IList<ParcelShip> ships, double share,
                                      IList<ParcelOnWay> parcels, double flowsT)
        {
            var sizes = Sorted(row);
            var plan = new ParcelPlan { SizeT = SizeOf(k, sizes), BiggestT = Biggest(ships) };
            if (sizes.Count == 0)
            {
                plan.Verdict = ParcelVerdict.NoRow;
                return plan;
            }
            var carrying = (ships ?? new List<ParcelShip>()).Where(s => s != null && s.ContainersT.Any(t => t > 0)).ToList();
            if (carrying.Count == 0)
            {
                plan.Verdict = ParcelVerdict.NoFleet;
                return plan;
            }
            if (double.IsNaN(plan.SizeT))
            {
                plan.Verdict = ParcelVerdict.TooBig;
                return plan;
            }
            // ПК9: containers not smaller than K are those of its row size and larger — a short round container below the size
            // does not count, else the parcel would wait «full» for ever
            if (!PieceRules.Fits(plan.SizeT, plan.BiggestT))
            {
                plan.Verdict = ParcelVerdict.NoContainer;
                return plan;
            }
            // the leg: the longest of the ships that carry such containers (решено разработчиком: the parcel waits for the slowest
            // flight its pieces may take)
            plan.LegDays = carrying.Where(s => s.ContainersT.Any(t => PieceRules.Fits(plan.SizeT, t))).Select(s => Math.Max(0, s.LegDays))
                .DefaultIfEmpty(0).Max();
            double f = double.PositiveInfinity, bindingSize = double.NaN;
            foreach (var s in sizes.Where(s => s <= plan.SizeT + Eps))
            {
                double free = Capacity(s, carrying, share) - Taken(s, sizes, parcels, flowsT);
                if (free < f) f = free;
                if (free <= Eps) bindingSize = double.IsNaN(bindingSize) ? s : Math.Max(bindingSize, s);
            }
            if (double.IsInfinity(f)) f = 0;
            if (plan.LegDays > 0 && massT > 0) f = Math.Min(f, massT / plan.LegDays);
            if (!(f > Eps))
            {
                plan.Verdict = ParcelVerdict.Full;
                plan.F = 0;
                // the nearest arrival that frees the largest size held: a parcel of that size or larger
                if (!double.IsNaN(bindingSize))
                {
                    var frees = (parcels ?? new List<ParcelOnWay>()).Where(p => p != null && p.F > 0)
                        .Where(p => double.IsNaN(SizeOf(p.K, sizes)) || SizeOf(p.K, sizes) >= bindingSize - Eps).ToList();
                    if (frees.Count > 0) plan.FreeUT = frees.Min(p => p.ArriveUT);
                }
                return plan;
            }
            plan.Verdict = ParcelVerdict.Goes;
            plan.F = f;
            plan.Days = Math.Max(plan.LegDays, massT > 0 ? massT / f : 0);
            return plan;
        }

        /// <summary>
        /// The check by the row (ПК10, ПК11, ПК13): every size s of the row has D(s) ≤ C(s) — after the intensity changes, a ship
        /// leaves, a ship goes by itself. False — the parcels to recall first: <see cref="ToRecall"/>.
        /// </summary>
        public static bool Holds(IEnumerable<double> row, IList<ParcelShip> ships, double share, IList<ParcelOnWay> parcels, double flowsT)
        {
            var sizes = Sorted(row);
            double biggest = Biggest(ships);
            // ПК10: each parcel's row size still has a container (a parcel larger than the row — none)
            foreach (var p in parcels ?? new List<ParcelOnWay>())
            {
                if (p == null) continue;
                double size = SizeOf(p.K, sizes);
                if (double.IsNaN(size) || !PieceRules.Fits(size, biggest)) return false;
            }
            foreach (var s in sizes)
                if (Taken(s, sizes, parcels, flowsT) > Capacity(s, ships, share) + 1e-9) return false;
            return true;
        }

        /// <summary>
        /// П7 (ПК18): the place apart — its heavy item (K <paramref name="itemK"/>, <paramref name="itemT"/> t) as one parcel, then the
        /// rest (<paramref name="restK"/>, <paramref name="restT"/> t) as a second with the first on its way. Both plans when the
        /// rest needs smaller containers than the item, both go and the later of them arrives sooner than the place whole
        /// (<paramref name="wholeDays"/>) by at least a day and a hundredth of the term; else null — no gain worth taking it apart.
        /// </summary>
        public static ParcelPlan[] Apart(double itemK, double itemT, double restK, double restT, IEnumerable<double> row,
                                         IList<ParcelShip> ships, double share, IList<ParcelOnWay> parcels, double flowsT, double wholeDays)
        {
            var sizes = Sorted(row);
            double sizeItem = SizeOf(itemK, sizes), sizeRest = SizeOf(restK, sizes);
            if (double.IsNaN(sizeItem) || double.IsNaN(sizeRest) || sizeRest >= sizeItem - Eps) return null;
            var on = parcels ?? new List<ParcelOnWay>();
            var first = Plan(itemK, itemT, sizes, ships, share, on, flowsT);
            if (first.Verdict != ParcelVerdict.Goes) return null;
            var after = new List<ParcelOnWay>(on) { new ParcelOnWay { K = itemK, F = first.F, ArriveUT = first.Days } };
            var second = Plan(restK, restT, sizes, ships, share, after, flowsT);
            if (second.Verdict != ParcelVerdict.Goes) return null;
            if (Math.Max(first.Days, second.Days) > wholeDays - Math.Max(1, wholeDays * 0.01)) return null;
            return new[] { first, second };
        }

        /// <summary>
        /// ПК10, ПК13: how far the parcels on the way are from holding by the row — for every size s of the row (from the smallest)
        /// the deficit max(0, D(s) − C(s)), t a day, and last how many parcels have no container of their row size (one larger
        /// than the row counts too). All zeros — it holds. A change of the fleet must not make it worse (<see cref="Worse"/>): a
        /// route that does not hold already (its flows grew after the parcels left) is still kept from getting worse.
        /// </summary>
        public static double[] Deficit(IEnumerable<double> row, IList<ParcelShip> ships, double share, IList<ParcelOnWay> parcels, double flowsT)
        {
            var sizes = Sorted(row);
            var d = new double[sizes.Count + 1];
            for (int i = 0; i < sizes.Count; i++)
                d[i] = Math.Max(0, Taken(sizes[i], sizes, parcels, flowsT) - Capacity(sizes[i], ships, share));
            double biggest = Biggest(ships);
            foreach (var p in parcels ?? new List<ParcelOnWay>())
            {
                if (p == null) continue;
                double size = SizeOf(p.K, sizes);
                if (double.IsNaN(size) || !PieceRules.Fits(size, biggest)) d[sizes.Count] += 1;
            }
            return d;
        }

        /// <summary>
        /// ТК15: what a new flow of the route's cargo (or a larger one) may take, t a day — the free capacity of the smallest size
        /// of the row, C(s₀) − D(s₀) with the parcels on the way and the flows <paramref name="flowsT"/> already given (flows go in
        /// any container, so only s₀ holds them, <see cref="Taken"/>); 0 when the parcels already lack it. An empty row — nothing to
        /// measure by: no limit (PositiveInfinity).
        /// </summary>
        public static double FreeForFlows(IEnumerable<double> row, IList<ParcelShip> ships, double share, IList<ParcelOnWay> parcels, double flowsT)
        {
            var sizes = Sorted(row);
            if (sizes.Count == 0) return double.PositiveInfinity;
            return Math.Max(0, Capacity(sizes[0], ships, share) - Taken(sizes[0], sizes, parcels, flowsT));
        }

        /// <summary>Whether <paramref name="after"/> is worse than <paramref name="before"/> (<see cref="Deficit"/> of the same row and
        /// parcels): a size's deficit grew, or more parcels have no container of their size. Arrays of other lengths (the row read
        /// anew) — worse whenever <paramref name="after"/> does not hold.</summary>
        public static bool Worse(double[] before, double[] after)
        {
            if (after == null) return false;
            if (before == null || before.Length != after.Length) return after.Any(x => x > Eps);
            for (int i = 0; i < after.Length; i++)
                if (after[i] > before[i] + Eps) return true;
            return false;
        }

        /// <summary>
        /// ПК10 (правка C3): which parcels go back to the warehouse they left so that the rest holds — by K from the larger, the
        /// equal ones the later sent first (<paramref name="parcels"/> in the order they were sent). Their indexes (empty — it holds
        /// as it is); <paramref name="holds"/> — the rest holds after them; false — even with every parcel back the flows do not
        /// fit (the caller refuses the change then: recalling cannot help).
        /// </summary>
        public static List<int> ToRecall(IEnumerable<double> row, IList<ParcelShip> ships, double share, IList<ParcelOnWay> parcels, double flowsT,
                                         out bool holds)
        {
            var back = new List<int>();
            var rest = (parcels ?? new List<ParcelOnWay>()).Select((p, i) => (p, i)).Where(x => x.p != null).ToList();
            var order = rest.OrderByDescending(x => x.p.K).ThenByDescending(x => x.i).ToList();
            foreach (var x in order)
            {
                if (Holds(row, ships, share, rest.Select(r => r.p).ToList(), flowsT)) break;
                back.Add(x.i);
                rest.Remove(x);
            }
            holds = Holds(row, ships, share, rest.Select(r => r.p).ToList(), flowsT);
            return back;
        }
    }
}
