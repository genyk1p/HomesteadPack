using System;
using System.Collections.Generic;
using System.Linq;

// Where the masts and the stations of a ropeway stand (todo/roads-tz.md, ДО-7; the model's ТС5). No KSP or Unity types, compiled into Homestead.Tests too.
// The game's side — Roads/SiteRopeway.cs.
namespace Homestead.Roads.Core
{
    /// <summary>A mast of a ropeway: metres along the way; how much higher its ropes are than on a mast as it is drawn (40 m).</summary>
    public struct RopeMast
    {
        public double At, RaiseM;
    }

    /// <summary>
    /// The rope between two masts is straight, a car on it presses it down — a corner under the car, <see cref="PushM"/> in the middle of the longest span. The masts stand by
    /// the ground, not at equal steps: on the ridges, no farther than <see cref="SpanM"/> apart, as low as the ground lets them (usually 40–60 m, rarely 80–130): the empty
    /// rope <see cref="ClearM"/> over the ground, a loaded car clear of it. Every <see cref="StationEveryM"/> and at every turn — a tension station, where the ropes come
    /// down; what is between two of them does not depend on the rest of the line.
    /// </summary>
    public static class RopeRules
    {
        /// <summary>The longest span, m.</summary>
        public const double SpanM = 600;
        /// <summary>How deep a loaded car (15 t of cargo, 19 t in all) presses the rope in the middle of such a span, m; an empty one (4 t) — less in the same ratio.</summary>
        public const double PushM = 30, EmptyPart = 4.0 / 19;
        /// <summary>The empty rope over the ground, m; at an end, where it comes down to <see cref="CarM"/>, less: it grows by the third number a metre of the way.</summary>
        public const double ClearM = 10, CarM = 4.5, RiseM = 0.1;
        public const double StationEveryM = 5000;
        /// <summary>The ground is asked so often, m; a mast is no nearer than this to an end of its section and to another mast.</summary>
        const double StepM = 25, NearM = 50;
        /// <summary>A station looks for a level place so far to each side, by such steps, and is level over so much, m.</summary>
        const double ShiftM = 200, ShiftStepM = 20, FootM = 8;
        /// <summary>The masts are made higher by these, m.</summary>
        static readonly double[] Raises = { 0, 5, 10, 20, 40, 65, 90 };

        /// <summary>How much lower than the straight rope a car hangs at the share <paramref name="s"/> of a span of so many metres.</summary>
        public static double Push(double spanM, double s, bool loaded) => (loaded ? 1 : EmptyPart) * PushM * spanM / SpanM * 4 * s * (1 - s);

        /// <summary>The stations of a line between its ends at <paramref name="from"/> and <paramref name="to"/>, m along it, the ends among them: at its turns, and between
        /// these every five kilometres about, where the ground is level; none in water: masts lead the ropes over it.
        /// <paramref name="height"/> — the ground, below 0 under the sea.</summary>
        public static List<double> Stations(double from, double to, IEnumerable<double> turns, Func<double, double> height)
        {
            var fixedAt = new List<double> { from };
            foreach (double t in turns.OrderBy(t => t))
                if (t - fixedAt[fixedAt.Count - 1] > 2 * ShiftM && to - t > 2 * ShiftM && height(t) >= 0) fixedAt.Add(t);
            fixedAt.Add(to);
            var all = new List<double> { from };
            for (int i = 1; i < fixedAt.Count; i++)
            {
                double a = fixedAt[i - 1], length = fixedAt[i] - a;
                int parts = Math.Max(1, (int)Math.Round(length / StationEveryM));
                for (int k = 1; k < parts; k++)
                    if (Level(a + length * k / parts, height) is double at && height(at) >= 0) all.Add(at);
                all.Add(fixedAt[i]);
            }
            return all;
        }

        static double Level(double at, Func<double, double> height)
        {
            double best = double.PositiveInfinity, place = at;
            for (double d = -ShiftM; d <= ShiftM; d += ShiftStepM)
            {
                double h = height(at + d), off = Math.Abs(height(at + d + FootM) - height(at + d - FootM)) + Math.Abs(d) * 0.002 + (h < 1 ? 100 : 0);
                if (off >= best) continue;
                best = off;
                place = at + d;
            }
            return place;
        }

        /// <summary>The masts of a section: between two supports at <paramref name="from"/> and <paramref name="to"/> whose ropes are so high over the ground
        /// (<paramref name="fromRope"/>, <paramref name="toRope"/>), the ropes of a mast as drawn — <paramref name="mastRope"/>. The cheapest set: few, low, evenly set masts; where
        /// no set holds the rope clear of the ground, the one that comes nearest to it.</summary>
        public static List<RopeMast> Masts(double from, double to, double fromRope, double toRope, double mastRope, Func<double, double> height)
        {
            double length = to - from;
            int n = Math.Max(1, (int)Math.Ceiling(length / StepM)), most;
            double step = length / n;
            most = Math.Max(1, (int)Math.Floor(SpanM / step + 1e-9));
            var g = new double[n + 1];
            var wet = new bool[n + 1];
            for (int k = 0; k <= n; k++)
            {
                double h = height(from + k * step);
                wet[k] = h < 0;
                g[k] = Math.Max(0, h);
            }
            int near = (int)Math.Ceiling(NearM / step - 1e-9), hs = Raises.Length;
            // the least cost of a line that ends in the mast k of the height h; where it comes from
            var cost = new double[(n + 1) * hs];
            var back = new int[(n + 1) * hs];
            for (int i = 0; i < cost.Length; i++) cost[i] = double.PositiveInfinity;
            cost[0] = 0;
            for (int i = 0; i < n; i++)
                for (int h = 0; h < hs; h++)
                {
                    double sum = cost[i * hs + h];
                    if (double.IsInfinity(sum)) continue;
                    double z = g[i] + (i == 0 ? fromRope : mastRope + Raises[h]);
                    for (int j = i + 1; j <= Math.Min(n, i + most); j++)
                    {
                        if (j < n && (j - i < near || n - j < near)) continue;
                        double span = (j - i) * step, needs = double.NegativeInfinity;
                        for (int k = i + 1; k < j; k++)
                        {
                            double s = (double)(k - i) / (j - i), end = Math.Min(k, n - k) * step;
                            double over = g[k] + Math.Max(Math.Min(ClearM, CarM + RiseM * end), Push(span, s, true) + CarM);
                            needs = Math.Max(needs, (over - (1 - s) * z) / s);
                        }
                        double even = 0.1 * (span / SpanM) * (span / SpanM);
                        for (int q = 0; q < (j < n ? hs : 1); q++)
                        {
                            double top = g[j] + (j < n ? mastRope + Raises[q] : toRope), lacks = needs - top;
                            double c = sum + even + (j < n ? 1 + 0.012 * Raises[q] + (wet[j] ? 3 : 0) : 0) + (lacks > 1e-6 ? 5 + lacks : 0);
                            if (c >= cost[j * hs + q]) continue;
                            cost[j * hs + q] = c;
                            back[j * hs + q] = i * hs + h;
                        }
                    }
                }
            var list = new List<RopeMast>();
            for (int at = back[n * hs]; at / hs > 0; at = back[at]) list.Add(new RopeMast { At = from + at / hs * step, RaiseM = Raises[at % hs] });
            list.Reverse();
            return list;
        }

        /// <summary>How far along the way from one car (or truck) to the next, m: <paramref name="most"/> with little cargo, <paramref name="least"/> with the way full
        /// (<paramref name="share"/> 0–1). By their real numbers one would come by in hours: this is for the look only.</summary>
        public static double Apart(double share, double most, double least) => most + (least - most) * Math.Max(0, Math.Min(1, share));
    }
}
