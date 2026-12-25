using System;
using System.Collections.Generic;
using System.Linq;

// Where the masts and the end stations of a power line stand (todo/look-around-tz.md, Ок-3). No KSP or Unity types, compiled into
// Homestead.Tests too. The game's side - Construction/SiteLines.cs. The designer's sketch of the same rules — concepts/around/rules.py
// (station, masts, along): a change here belongs there too; only here — a station does not stand in another one or on the pipes of a camp.
namespace Homestead.Construction.Core
{
    /// <summary>The way of a line: the shortest arc of the body from the centre of one node (or field) to the other's.</summary>
    public struct LineArc
    {
        readonly double[] _from, _across;
        readonly double _radius;
        /// <summary>From centre to centre along the ground, m.</summary>
        public readonly double LengthM;

        public LineArc(double lat1, double lon1, double lat2, double lon2, double radiusM)
        {
            _from = Unit(lat1, lon1);
            var to = Unit(lat2, lon2);
            double d = Dot(_from, to);
            var u = _from;
            var w = to.Select((y, i) => y - d * u[i]).ToArray();
            double l = Math.Sqrt(Dot(w, w));
            _across = l > 1e-9 ? w.Select(x => x / l).ToArray() : null;   // less than a millimetre apart: one place
            _radius = radiusM;
            LengthM = radiusM * Math.Atan2(l, d);
        }

        /// <summary>The two places differ: there is a way between them.</summary>
        public bool Is => _across != null;

        /// <summary>The point of the arc <paramref name="m"/> metres from its beginning, degrees.</summary>
        public (double Lat, double Lon) At(double m)
        {
            double t = m / _radius, c = Math.Cos(t), s = Math.Sin(t);
            double x = _from[0] * c + _across[0] * s, y = _from[1] * c + _across[1] * s, z = _from[2] * c + _across[2] * s;
            return (Math.Atan2(z, Math.Sqrt(x * x + y * y)) * 180 / Math.PI, Math.Atan2(y, x) * 180 / Math.PI);
        }

        /// <summary>How far along the arc the point of it nearest to the place is, m.</summary>
        public double Nearest(double lat, double lon)
        {
            var p = Unit(lat, lon);
            double t = Math.Atan2(Dot(p, _across), Dot(p, _from)), end = LengthM / _radius;
            if (t >= 0 && t <= end) return t * _radius;
            // off the ends: the nearer of them, round the body
            double back = t < 0 ? -t : 2 * Math.PI - t, past = t > end ? t - end : t + 2 * Math.PI - end;
            return back < past ? 0 : LengthM;
        }

        static double[] Unit(double lat, double lon)
        {
            double a = lat * Math.PI / 180, o = lon * Math.PI / 180;
            return new[] { Math.Cos(a) * Math.Cos(o), Math.Cos(a) * Math.Sin(o), Math.Sin(a) };
        }

        static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    }

    /// <summary>What stands at the edge of a base: metres east and north of its centre, its circle; and the way that goes out of it, if one does — by the
    /// heading (degrees from the north to the east, NaN — none), half as wide as this, m.</summary>
    public struct WayOut
    {
        public double E, N, R, Heading, HalfM;
    }

    public static class MastRules
    {
        /// <summary>The circles of the end station and of a building, half the width of the wires, m; a gap between two things.</summary>
        public const double StationM = 3.3, WiresM = 2.5;
        const double BuildingM = 5, GapM = 0.5;
        /// <summary>The middle of the pipes is this far from the station at least; it looks for a free place no farther than the second, m.</summary>
        const double PipesM = StationM + 0.7, SearchM = 40;
        /// <summary>The station is out of the depot's square; a mast at least every so many metres.</summary>
        public const double NearestM = 23, EveryM = 50;

        /// <summary>How far from the centre of a base (or a field) the station of a line stands that goes out by <paramref name="heading"/>,
        /// degrees from the north to the east: before it all is under the ground, after it the wires cross no cell of
        /// <paramref name="taken"/>. Farther still — out of the stations of other lines there (<paramref name="others"/>, m east and north) and
        /// off the pipes of the camp (<paramref name="spans"/>).</summary>
        public static double Station(double heading, IEnumerable<GridCell> taken, ICollection<(double E, double N)> others, ICollection<CampNet.Span> spans)
        {
            double a = heading * Math.PI / 180, e = Math.Sin(a), n = Math.Cos(a), m = NearestM;
            foreach (var c in taken)
            {
                var (ce, cn) = PlanGrid.Middle(c);
                double along = ce * e + cn * n, aside = Math.Abs(ce * n - cn * e);
                if (along > 0 && aside < BuildingM + Math.Max(WiresM, StationM)) m = Math.Max(m, along + BuildingM + StationM + GapM);
            }
            bool Free(double at) => others.All(o => Math.Sqrt((o.E - at * e) * (o.E - at * e) + (o.N - at * n) * (o.N - at * n)) >= 2 * StationM + GapM)
                                    && spans.All(s => AroundRules.Far((at * e, at * n), s.From, s.To) >= PipesM);
            // pipes may go along the way for long: then it stands where it would without them
            for (double at = m; at <= m + SearchM; at += 1)
                if (Free(at)) return at;
            return m;
        }

        // ------------------------------------------------------------------ the ends of the roads and the ropeways (Roads/SiteWays)

        /// <summary>Two ways out of a base side by side are so far from each other, m; less than this between their headings — they go one way, degrees; so many
        /// places to each side are tried.</summary>
        const double AsideM = 14, SameDeg = 20;
        const int Asides = 3;

        /// <summary>Where the end of a way that goes out by <paramref name="heading"/> stands — a gate, a station of the circle <paramref name="standM"/>, the way
        /// itself <paramref name="wayM"/> to each side: past the last building on its way, no nearer than <paramref name="nearestM"/>, off the
        /// <paramref name="others"/> and their ways; where one of them goes the same way — beside it. <paramref name="side"/> — 1 or −1, which side is tried first: the
        /// two ends of a way have different ones, then two ways between the same bases do not cross.</summary>
        public static (double E, double N) End(double heading, int side, ICollection<GridCell> taken, ICollection<WayOut> others, ICollection<CampNet.Span> spans, double standM,
            double wayM, double nearestM)
        {
            double a = heading * Math.PI / 180, e = Math.Sin(a), n = Math.Cos(a), best = double.PositiveInfinity;
            (double E, double N) At(double along, double aside) => (along * e + aside * n, along * n - aside * e);
            double First(double aside)
            {
                double m = nearestM;
                foreach (var c in taken)
                {
                    var (ce, cn) = PlanGrid.Middle(c);
                    double along = ce * e + cn * n;
                    if (along > 0 && Math.Abs(ce * n - cn * e - aside) < BuildingM + Math.Max(wayM, standM)) m = Math.Max(m, along + BuildingM + standM + GapM);
                }
                return m;
            }
            var place = At(First(0), 0);   // no free place at all: where it would stand without the others
            for (int k = 0; k <= 2 * Asides; k++)
            {
                double aside = (k + 1) / 2 * AsideM * (k % 2 == 1 ? side : -side), first = First(aside);
                for (double at = first; at <= first + SearchM && at + Math.Abs(aside) < best; at += 1)
                {
                    var p = At(at, aside);
                    if (others.Any(o => Far(p, (o.E, o.N)) < standM + o.R + GapM) || spans.Any(s => AroundRules.Far(p, s.From, s.To) < standM + GapM)
                        || others.Any(o => !double.IsNaN(o.Heading) && FarFromWay(p, o) < standM + o.HalfM + GapM) || !Clear(p, heading, others, wayM)) continue;
                    (best, place) = (at + Math.Abs(aside), p);
                    break;
                }
            }
            return place;
        }

        /// <summary>A way out of the place by the heading meets no building (their cells, <paramref name="taken"/>) and nothing of the
        /// <paramref name="others"/>.</summary>
        public static bool Open((double E, double N) from, double heading, IEnumerable<GridCell> taken, IEnumerable<WayOut> others, double wayM) =>
            taken.All(c => !On(PlanGrid.Middle(c), BuildingM, from, heading, wayM)) && Clear(from, heading, others, wayM);

        /// <summary>None of the others stands on the way out of the place, none goes the same way side by side with it.</summary>
        static bool Clear((double E, double N) from, double heading, IEnumerable<WayOut> others, double wayM) =>
            others.All(o => !On((o.E, o.N), o.R, from, heading, wayM)
                            && (double.IsNaN(o.Heading) || Math.Abs(Turn(o.Heading - heading)) > SameDeg || FarFromWay(from, o) >= wayM + o.HalfM + GapM));

        /// <summary>The circle lies on the way out of the place.</summary>
        static bool On((double E, double N) p, double r, (double E, double N) from, double heading, double wayM)
        {
            double a = heading * Math.PI / 180, e = Math.Sin(a), n = Math.Cos(a), de = p.E - from.E, dn = p.N - from.N;
            return de * e + dn * n > 0 && Math.Abs(de * n - dn * e) < r + wayM;
        }

        /// <summary>How far the place is from the middle of the way that goes out of there.</summary>
        static double FarFromWay((double E, double N) p, WayOut o)
        {
            double a = o.Heading * Math.PI / 180, e = Math.Sin(a), n = Math.Cos(a), de = p.E - o.E, dn = p.N - o.N;
            return de * e + dn * n <= 0 ? Math.Sqrt(de * de + dn * dn) : Math.Abs(de * n - dn * e);
        }

        static double Far((double E, double N) a, (double E, double N) b) => Math.Sqrt((a.E - b.E) * (a.E - b.E) + (a.N - b.N) * (a.N - b.N));

        /// <summary>The angle from −180 to 180.</summary>
        public static double Turn(double deg) => deg - 360 * Math.Round(deg / 360);

        // ------------------------------------------------------------------ the masts

        /// <summary>How many masts a line has between its stations at <paramref name="from"/> and <paramref name="to"/>, m along it: the spans are
        /// of one length, <see cref="EveryM"/> at most.</summary>
        public static int Masts(double from, double to) => Math.Max(1, (int)Math.Ceiling((to - from) / EveryM - 1e-9)) - 1;

        /// <summary>Where the <paramref name="i"/>-th of <paramref name="masts"/> stands, m along the line; 0 and the number after the last — the
        /// stations.</summary>
        public static double Mast(int i, int masts, double from, double to) => from + (to - from) * i / (masts + 1);
    }
}
