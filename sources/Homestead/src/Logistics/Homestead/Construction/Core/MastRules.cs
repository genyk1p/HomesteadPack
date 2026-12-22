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

    public static class MastRules
    {
        /// <summary>The circles of the end station and of a building, half the width of the wires, m; a gap between two things.</summary>
        const double StationM = 3.3, BuildingM = 5, WiresM = 2.5, GapM = 0.5;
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

        /// <summary>How many masts a line has between its stations at <paramref name="from"/> and <paramref name="to"/>, m along it: the spans are
        /// of one length, <see cref="EveryM"/> at most.</summary>
        public static int Masts(double from, double to) => Math.Max(1, (int)Math.Ceiling((to - from) / EveryM - 1e-9)) - 1;

        /// <summary>Where the <paramref name="i"/>-th of <paramref name="masts"/> stands, m along the line; 0 and the number after the last — the
        /// stations.</summary>
        public static double Mast(int i, int masts, double from, double to) => from + (to - from) * i / (masts + 1);
    }
}
