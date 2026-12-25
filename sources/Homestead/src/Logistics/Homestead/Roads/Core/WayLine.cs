using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;

// The way of a piece of road or ropeway as it is seen on the ground (todo/look-roads-tz.md, ДО-7). No KSP or Unity types, compiled into Homestead.Tests too.
// The game's side — Roads/SiteWays.cs, SiteRoad.cs, SiteRopeway.cs.
namespace Homestead.Roads.Core
{
    /// <summary>The points of a piece (RoadPiece.Path: the turns, kilometres apart) joined by the shortest arcs of the body; the corners of a road are rounded, those of
    /// a ropeway stay (<see cref="Turns"/>: a station stands there). A place of the way is told by the metres along it from its beginning.</summary>
    public sealed class WayLine
    {
        /// <summary>A rounded corner is a part of a circle, in short straights each of which turns by this at the most; a turn less than the second is none, radians.</summary>
        const double Bend = 0.06, NoTurn = 0.01;
        const double Deg = Math.PI / 180;

        readonly List<double[]> _at = new List<double[]>();
        /// <summary>The metres to each of <see cref="_at"/>; the middle of the arc after it, as a unit vector.</summary>
        readonly List<double> _m = new List<double>();
        readonly List<double[]> _middle = new List<double[]>();
        readonly double _r;

        public double LengthM => _m[_m.Count - 1];
        /// <summary>Where it turns, m: the corners (a rounded one — its middle), without the two ends.</summary>
        public List<double> Turns { get; } = new List<double>();

        /// <summary>Where on the plan of a base (metres to the east and to the north of it) the way to a far point goes: a point of the arc to it no farther than half the
        /// radius of the body — the plan ends a quarter of the body away, and on a small one the other base may lie behind that. Null — the two are one place.</summary>
        public static (double East, double North)? Toward(double lat, double lon, double[] to, double radiusM)
        {
            var arc = new LineArc(lat, lon, to[0], to[1], radiusM);
            if (!arc.Is) return null;
            var (aLat, aLon) = arc.At(Math.Min(arc.LengthM, radiusM / 2));
            return PlanGrid.Local(lat, lon, aLat, aLon, radiusM);
        }

        /// <param name="points">Latitude, longitude; two different ones at least.</param>
        /// <param name="roundM">A corner is rounded from so far before it to so far after it (less, where a leg is short); 0 — not at all.</param>
        public WayLine(IEnumerable<double[]> points, double radiusM, double roundM)
        {
            _r = radiusM;
            var p = new List<double[]>();
            foreach (var x in points)
            {
                var u = Unit(x[0], x[1]);
                if (p.Count == 0 || Angle(p[p.Count - 1], u) * _r > 1) p.Add(u);
            }
            if (p.Count < 2) throw new ArgumentException("a way needs two different ends");
            Add(p[0]);
            for (int i = 1; i < p.Count - 1; i++)
            {
                double before = Angle(p[i - 1], p[i]), after = Angle(p[i], p[i + 1]), turn = Turn(p[i - 1], p[i], p[i + 1]);
                if (turn < NoTurn) Add(p[i]);
                else if (!(roundM > 0))
                {
                    Add(p[i]);
                    Turns.Add(LengthM);
                }
                else
                {
                    double t = Math.Min(roundM / _r, 0.45 * Math.Min(before, after));
                    double[] a = Between(p[i], p[i - 1], t / before), b = Between(p[i], p[i + 1], t / after);
                    // the circle that touches both legs there: its middle is on the way half between them
                    double[] back = Minus(a, p[i]), on = Minus(b, p[i]), half = Normal(new[] { back[0] + on[0], back[1] + on[1], back[2] + on[2] });
                    double l = Math.Sqrt(Dot(back, back)), far = l * l / Math.Max(1e-15, Dot(back, half));
                    double[] c = { p[i][0] + half[0] * far, p[i][1] + half[1] * far, p[i][2] + half[2] * far }, from = Minus(a, c), to = Minus(b, c);
                    int corner = _at.Count, parts = Math.Max(4, (int)Math.Ceiling(turn / Bend));
                    for (int k = 0; k <= parts; k++)
                    {
                        double x = Math.Sin(turn * (parts - k) / parts) / Math.Sin(turn), y = Math.Sin(turn * k / parts) / Math.Sin(turn);
                        // a turn back: no circle — by the chord
                        if (Math.Sin(turn) < 1e-3) (x, y) = (1 - (double)k / parts, (double)k / parts);
                        Add(Normal(new[] { c[0] + x * from[0] + y * to[0], c[1] + x * from[1] + y * to[1], c[2] + x * from[2] + y * to[2] }));
                    }
                    Turns.Add((_m[corner] + LengthM) / 2);
                }
            }
            Add(p[p.Count - 1]);
        }

        void Add(double[] u)
        {
            if (_at.Count > 0)
            {
                var last = _at[_at.Count - 1];
                _middle.Add(Between(last, u, 0.5));
                _m.Add(LengthM + Angle(last, u) * _r);
            }
            else _m.Add(0);
            _at.Add(u);
        }

        // ---------------------------------------------------------------- places of the way

        double[] Vector(double m)
        {
            m = Math.Max(0, Math.Min(LengthM, m));
            int i = _m.BinarySearch(m);
            if (i < 0) i = ~i - 1;
            i = Math.Max(0, Math.Min(_at.Count - 2, i));
            double l = _m[i + 1] - _m[i];
            return l > 0 ? Between(_at[i], _at[i + 1], (m - _m[i]) / l) : _at[i];
        }

        /// <summary>The way out of the point along the way, a unit vector.</summary>
        double[] Along(double m)
        {
            // over a corner of the arcs it turns gradually
            double[] a = Vector(m - 2), b = Vector(m + 2), p = Vector(m);
            var d = Minus(b, a);
            double up = Dot(d, p);
            return Normal(new[] { d[0] - up * p[0], d[1] - up * p[1], d[2] - up * p[2] });
        }

        /// <summary>The point <paramref name="m"/> metres along the way (its nearer end — past them), <paramref name="aside"/> metres to the right of it; degrees.</summary>
        public (double Lat, double Lon) At(double m, double aside = 0)
        {
            var p = Vector(m);
            if (aside != 0)
            {
                var t = Along(m);
                double k = aside / _r;
                p = new[] { p[0] + k * (t[1] * p[2] - t[2] * p[1]), p[1] + k * (t[2] * p[0] - t[0] * p[2]), p[2] + k * (t[0] * p[1] - t[1] * p[0]) };
            }
            return (Math.Atan2(p[2], Math.Sqrt(p[0] * p[0] + p[1] * p[1])) / Deg, Math.Atan2(p[1], p[0]) / Deg);
        }

        /// <summary>Which way it goes there, degrees from the north to the east.</summary>
        public double Heading(double m)
        {
            double[] p = Vector(m), t = Along(m);
            double l = Math.Sqrt(p[0] * p[0] + p[1] * p[1]);
            if (l < 1e-12) return 0;   // the very pole
            double[] east = { -p[1] / l, p[0] / l, 0 }, north = { -p[2] * p[0] / l, -p[2] * p[1] / l, l };
            return Math.Atan2(Dot(t, east), Dot(t, north)) / Deg;
        }

        /// <summary>How far along the way its point nearest to the place is, m.</summary>
        public double Nearest(double lat, double lon)
        {
            var p = Unit(lat, lon);
            double best = double.PositiveInfinity, at = 0;
            for (int i = 0; i < _middle.Count; i++)
            {
                double half = (_m[i + 1] - _m[i]) / 2 / _r;
                if (Angle(p, _middle[i]) - half >= best) continue;
                double[] a = _at[i], b = _at[i + 1];
                double l = 2 * half, t = 0;
                if (l > 0)
                {
                    // the tangent at a to b; the foot of the place on their circle
                    double d = Dot(a, b);
                    var w = Normal(new[] { b[0] - d * a[0], b[1] - d * a[1], b[2] - d * a[2] });
                    double foot = Math.Atan2(Dot(p, w), Dot(p, a));
                    t = foot >= 0 && foot <= l ? foot / l : Angle(p, a) <= Angle(p, b) ? 0 : 1;
                }
                double far = Angle(p, Between(a, b, t));
                if (far >= best) continue;
                best = far;
                at = _m[i] + t * (_m[i + 1] - _m[i]);
            }
            return at;
        }

        /// <summary>The points without those that lie nearer than <paramref name="offM"/> to the way without them: a ropeway goes straight over the turns of a road.</summary>
        public static List<double[]> Straight(IList<double[]> points, double radiusM, double offM)
        {
            var u = points.Select(x => Unit(x[0], x[1])).ToList();
            var keep = new bool[points.Count];
            keep[0] = keep[keep.Length - 1] = true;
            var todo = new Stack<(int From, int To)>();
            todo.Push((0, points.Count - 1));
            while (todo.Count > 0)
            {
                var (from, to) = todo.Pop();
                int far = -1;
                double most = offM / radiusM;
                for (int i = from + 1; i < to; i++)
                {
                    double off = Off(u[i], u[from], u[to]);
                    if (off <= most) continue;
                    most = off;
                    far = i;
                }
                if (far < 0) continue;
                keep[far] = true;
                todo.Push((from, far));
                todo.Push((far, to));
            }
            return points.Where((x, i) => keep[i]).ToList();
        }

        /// <summary>How far the point is from the arc a – b, radians.</summary>
        static double Off(double[] p, double[] a, double[] b)
        {
            double[] n = Cross(a, b);
            double l = Math.Sqrt(Dot(n, n));
            if (l < 1e-12) return Angle(p, a);
            n = new[] { n[0] / l, n[1] / l, n[2] / l };
            // it lies between the ends: aside of the circle; else — from the nearer end
            return Dot(Cross(a, p), n) >= 0 && Dot(Cross(p, b), n) >= 0 ? Math.Abs(Math.Asin(Math.Max(-1, Math.Min(1, Dot(p, n))))) : Math.Min(Angle(p, a), Angle(p, b));
        }

        // ---------------------------------------------------------------- unit vectors

        static double[] Unit(double lat, double lon)
        {
            double a = lat * Deg, o = lon * Deg;
            return new[] { Math.Cos(a) * Math.Cos(o), Math.Cos(a) * Math.Sin(o), Math.Sin(a) };
        }

        static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        static double[] Minus(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        static double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };

        static double[] Normal(double[] v)
        {
            double l = Math.Sqrt(Dot(v, v));
            return l > 0 ? new[] { v[0] / l, v[1] / l, v[2] / l } : v;
        }

        /// <summary>By the chord: exact for the smallest angles, where the cosine is not.</summary>
        static double Angle(double[] a, double[] b)
        {
            var d = Minus(a, b);
            return 2 * Math.Asin(Math.Min(1, Math.Sqrt(Dot(d, d)) / 2));
        }

        /// <summary>The point of the arc from a to b, the share <paramref name="t"/> of it.</summary>
        static double[] Between(double[] a, double[] b, double t)
        {
            double all = Angle(a, b), s = Math.Sin(all);
            if (s < 1e-12) return t < 0.5 ? a : b;
            double p = Math.Sin((1 - t) * all) / s, q = Math.Sin(t * all) / s;
            return new[] { p * a[0] + q * b[0], p * a[1] + q * b[1], p * a[2] + q * b[2] };
        }

        static double Turn(double[] a, double[] b, double[] c)
        {
            double[] n1 = Normal(Cross(a, b)), n2 = Normal(Cross(b, c));
            return Angle(n1, n2);
        }
    }
}
