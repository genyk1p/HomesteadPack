using System;
using System.Collections.Generic;
using System.Linq;

// The line between the buildings of a base that stand on no slab (todo/base-look-2-tz.md, Лаг-3): two pipes and a cable on low stands.
// No KSP or Unity types, compiled into Homestead.Tests too. The game's side - Construction/SiteFrames.cs. The designer's sketch of the
// same rule — concepts/camp/lines.py: a change here belongs there too.
namespace Homestead.Construction.Core
{
    /// <summary>A building that takes the line: where it stands, the place of its pipes; <see cref="Turned"/> — its door looks north.</summary>
    public sealed class CampBuilding
    {
        public int Id;
        public GridCell Cell;
        public LinePort Port;
        public bool Turned;
    }

    /// <summary>
    /// How the line goes, m east and north of the depot: boxes where it turns, branches or begins (<see cref="Nodes"/>), stands between
    /// them, cabinets at the buildings (<see cref="Ends"/>), the places it goes into the ground (<see cref="Dives"/>), the pipes between two
    /// of these (<see cref="Spans"/>). Way — the direction the line goes there, radians from the east to the north (an end — to the
    /// building, a dive — into the ground).
    /// The rule: the nearest building to the depot first, every next one goes the shortest way along the borders of cells to what is laid
    /// already or to a place to go into the ground — the corners of the depot's square and of cells with a slab (under the concrete the
    /// line is in the ground). So it is a tree; it goes through no cell and not through the depot's square.
    /// </summary>
    public sealed class CampNet
    {
        /// <summary>A pipe from one place to another; its height at each end is the line's height at the point <c>At</c> there.</summary>
        public struct Span
        {
            public (double E, double N) From, To, AtFrom, AtTo;
        }

        public readonly List<(double E, double N)> Nodes = new List<(double, double)>();
        public readonly List<(double E, double N, double Way)> Stands = new List<(double, double, double)>(), Ends = new List<(double, double, double)>(),
            Dives = new List<(double, double, double)>();
        public readonly List<Span> Spans = new List<Span>();

        /// <summary>A stand every so many metres.</summary>
        const double StepM = 2.5;
        /// <summary>From a building's port to its cabinet's middle, from there to the cabinet's stub; a port nearer to the border of its cell
        /// than <see cref="NearM"/> has no cabinet, the pipes go <see cref="InM"/> into the building.</summary>
        const double BoxM = 0.95, StubM = 0.6, NearM = 1.7, InM = 0.15;
        /// <summary>From the corner to the middle of the dive, its stub.</summary>
        const double DiveM = 1.1, DiveStubM = 0.5;
        /// <summary>A turn costs as much as so many cm of the way: of two ways of one length — the straighter one.</summary>
        const int TurnCm = 50;

        // the ways are counted in whole centimetres
        const int Cell = (int)(PlanGrid.CellM * 100), Half = Cell / 2, Edge = PlanGrid.DepotZoneCells * Cell + Half;

        struct P : IEquatable<P>
        {
            public readonly int X, Y;

            public P(int x, int y)
            {
                X = x;
                Y = y;
            }

            public bool Equals(P o) => X == o.X && Y == o.Y;
            public override bool Equals(object o) => o is P p && Equals(p);
            public override int GetHashCode() => unchecked(X * 486187739 ^ Y);
            public (double E, double N) M => (X / 100.0, Y / 100.0);
        }

        /// <summary>The line of the <paramref name="buildings"/> without a slab; <paramref name="slabs"/> — the cells with one.</summary>
        public static CampNet Of(IEnumerable<CampBuilding> buildings, IEnumerable<GridCell> slabs)
        {
            var net = new CampNet();
            var all = buildings.OrderBy(b => (long)b.Cell.X * b.Cell.X + (long)b.Cell.Y * b.Cell.Y).ThenBy(b => b.Id).ToList();
            if (all.Count == 0) return net;
            // a foot — the point of the cell's border opposite the port
            var feet = all.Select(b => FootOf(b)).ToList();
            int reach = Math.Max(PlanGrid.DepotZoneCells + 1, all.Max(b => Math.Max(Math.Abs(b.Cell.X), Math.Abs(b.Cell.Y)) + 1)) * Cell + Half;
            var on = new Dictionary<(bool East, int At), List<int>>();   // the feet on a border: does it go east, where it lies — their places along it
            foreach (var f in feet)
            {
                if (OnLine(f.Y)) Put(on, (true, f.Y), f.X);
                if (OnLine(f.X)) Put(on, (false, f.X), f.Y);
            }
            var dive = DivesOf(slabs);
            var laid = new Dictionary<P, List<P>>();
            var joined = new List<P>();
            foreach (var start in feet)
            {
                var way = Way(start, on, reach, p => laid.ContainsKey(p) || dive.ContainsKey(p));
                if (way == null) continue;
                var p = way[0];
                if (dive.ContainsKey(p) && !laid.ContainsKey(p)) joined.Add(p);
                if (!laid.ContainsKey(p)) laid[p] = new List<P>();
                foreach (var q in way.Skip(1))
                {
                    if (!laid.ContainsKey(q)) laid[q] = new List<P>();
                    Link(laid, q, p);
                    Link(laid, p, q);
                    p = q;
                }
            }
            var places = new HashSet<P>(feet.Concat(joined));
            var done = new HashSet<(P, P)>();
            foreach (var kv in laid)
            {
                var p = kv.Key;
                var by = kv.Value;
                if (by.Count == 2 && !places.Contains(p) && Cross(by[0], p, by[1]) == 0)
                {
                    bool first = by[0].X < by[1].X || by[0].X == by[1].X && by[0].Y < by[1].Y;
                    net.Stands.Add((p.M.E, p.M.N, first ? WayOf(by[0], by[1]) : WayOf(by[1], by[0])));
                }
                else net.Nodes.Add(p.M);
                foreach (var q in by)
                {
                    if (done.Contains((q, p)) || !done.Add((p, q))) continue;
                    double dx = (q.X - p.X) / 100.0, dy = (q.Y - p.Y) / 100.0;
                    int n = Math.Max(1, (int)Math.Round(Math.Sqrt(dx * dx + dy * dy) / StepM));
                    (double E, double N) At(int k) => (p.M.E + dx * k / n, p.M.N + dy * k / n);
                    for (int k = 0; k < n; k++)
                    {
                        net.Spans.Add(new Span { From = At(k), To = At(k + 1), AtFrom = At(k), AtTo = At(k + 1) });
                        if (k > 0) net.Stands.Add((At(k).E, At(k).N, WayOf(p, q)));
                    }
                }
            }
            foreach (var p in joined)
            {
                double way = Math.Round(WayOf(p, dive[p]) / (Math.PI / 4)) * Math.PI / 4, c = Math.Cos(way), s = Math.Sin(way);
                var at = (p.M.E + DiveM * c, p.M.N + DiveM * s);
                net.Dives.Add((at.Item1, at.Item2, way));
                net.Spans.Add(new Span { From = p.M, AtFrom = p.M, To = (at.Item1 - DiveStubM * c, at.Item2 - DiveStubM * s), AtTo = at });
            }
            for (int i = 0; i < all.Count; i++)
            {
                if (!laid.ContainsKey(feet[i])) continue;
                var (x, y, dx, dy, far) = PortOf(all[i]);
                var foot = feet[i].M;
                if (far < NearM)
                {
                    var into = (x - dx * InM, y - dy * InM);
                    net.Spans.Add(new Span { From = foot, AtFrom = foot, To = into, AtTo = into });
                    continue;
                }
                var box = (E: x + dx * BoxM, N: y + dy * BoxM);
                net.Ends.Add((box.E, box.N, Math.Atan2(-dy, -dx)));
                net.Spans.Add(new Span { From = foot, AtFrom = foot, To = (box.E + dx * StubM, box.N + dy * StubM), AtTo = box });
            }
            return net;
        }

        /// <summary>A building's port on the plan, m, the way out of it and how far the border of its cell is.</summary>
        static (double X, double Y, double DX, double DY, double Far) PortOf(CampBuilding b)
        {
            int s = b.Turned ? -1 : 1;
            var p = b.Port;
            double px = s * p.X, pz = s * p.Z;
            return (b.Cell.X * PlanGrid.CellM + px, b.Cell.Y * PlanGrid.CellM + pz, s * p.DX, s * p.DZ, PlanGrid.CellM / 2 - Math.Abs(p.DX != 0 ? px : pz));
        }

        static P FootOf(CampBuilding b)
        {
            var (x, y, dx, dy, far) = PortOf(b);
            return new P((int)Math.Round((x + dx * far) * 100), (int)Math.Round((y + dy * far) * 100));
        }

        /// <summary>The corners the line may go into the ground at, and what is there to go under: the cells round the depot, the cells with a
        /// slab.</summary>
        static Dictionary<P, P> DivesOf(IEnumerable<GridCell> slabs)
        {
            var dive = new Dictionary<P, P>();
            var cells = slabs.ToList();
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    foreach (var c in cells)
                    {
                        var corner = new P(c.X * Cell + sx * Half, c.Y * Cell + sy * Half);
                        if (!dive.ContainsKey(corner)) dive[corner] = new P(c.X * Cell, c.Y * Cell);
                    }
            for (int k = -PlanGrid.DepotZoneCells; k <= PlanGrid.DepotZoneCells; k++)
                for (int s = -1; s <= 1; s += 2)
                    for (int e = -1; e <= 1; e += 2)
                    {
                        dive[new P(k * Cell + e * Half, s * Edge)] = new P(k * Cell, 0);
                        dive[new P(s * Edge, k * Cell + e * Half)] = new P(0, k * Cell);
                    }
            return dive;
        }

        /// <summary>The shortest way along the borders from <paramref name="start"/> to the nearest point that is <paramref name="there"/>, from
        /// that point back to the start; null — none.</summary>
        static List<P> Way(P start, Dictionary<(bool, int), List<int>> on, int reach, Func<P, bool> there)
        {
            var queue = new SortedSet<(int D, int N)> { (0, 0) };
            var of = new Dictionary<int, (P At, P? Before)> { [0] = (start, null) };
            var back = new Dictionary<P, P?>();
            int pushed = 0;
            while (queue.Count > 0)
            {
                var first = queue.Min;
                queue.Remove(first);
                var (p, before) = of[first.N];
                of.Remove(first.N);
                if (back.ContainsKey(p)) continue;
                back[p] = before;
                if (there(p))
                {
                    var way = new List<P>();
                    for (P? q = p; q != null; q = back[q.Value]) way.Add(q.Value);
                    return way;
                }
                foreach (var q in Near(p, on, reach))
                {
                    int turn = before != null && Cross(before.Value, p, q) != 0 ? TurnCm : 0;
                    pushed++;
                    of[pushed] = (q, p);
                    queue.Add((first.D + Math.Abs(q.X - p.X) + Math.Abs(q.Y - p.Y) + turn, pushed));
                }
            }
            return null;
        }

        /// <summary>The next points from <paramref name="p"/> along the borders it lies on: corners and feet, not across the depot's square.</summary>
        static IEnumerable<P> Near(P p, Dictionary<(bool, int), List<int>> on, int reach)
        {
            bool east = OnLine(p.Y), north = OnLine(p.X);
            // the border that lies lower first: only for the same choice between ways of one length as in lines.py
            foreach (bool e in p.Y <= p.X ? new[] { true, false } : new[] { false, true })
            {
                if (!(e ? east : north)) continue;
                int at = e ? p.Y : p.X, here = e ? p.X : p.Y;
                on.TryGetValue((e, at), out var feet);
                foreach (int side in new[] { -1, 1 })
                {
                    // the next corner, or a foot before it
                    int next = side > 0 ? Floor(here - Half) * Cell + Cell + Half : -Floor(Half - here) * Cell - Cell + Half;
                    foreach (int f in feet ?? None)
                        if ((f - here) * side > 0 && (next - f) * side > 0) next = f;
                    if (Math.Abs(next) > reach || Math.Abs(at) < Edge && Math.Abs((here + next) / 2.0) < Edge) continue;
                    yield return e ? new P(next, at) : new P(at, next);
                }
            }
        }

        static readonly List<int> None = new List<int>();

        static int Floor(int cm) => (int)Math.Floor((double)cm / Cell);

        /// <summary>On a border between two rows or columns of cells.</summary>
        static bool OnLine(int cm) => ((cm - Half) % Cell) == 0;

        static long Cross(P a, P p, P b) => (long)(p.X - a.X) * (b.Y - p.Y) - (long)(p.Y - a.Y) * (b.X - p.X);

        static double WayOf(P a, P b) => Math.Atan2(b.Y - a.Y, b.X - a.X);

        static void Link(Dictionary<P, List<P>> laid, P a, P b)
        {
            if (!laid[a].Contains(b)) laid[a].Add(b);
        }

        static void Put(Dictionary<(bool, int), List<int>> on, (bool, int) key, int at)
        {
            if (!on.TryGetValue(key, out var list)) on[key] = list = new List<int>();
            list.Add(at);
        }
    }
}
