using System;
using System.Collections.Generic;
using System.Linq;

// The concrete slab of a building (ECONOMY_draft.txt 24.5, 24.7: Р41, Р43, Р58, Р60, Р90; 24.10 Н2, Н8; stage 7, portion 7.2): no KSP
// or Unity types, compiled into Homestead.Tests too. The game's side — Construction/BasePlan.cs (the cells and their ground) and
// Construction/JobsSlab.cs (the slab's work in the queue).
namespace Homestead.Construction.Core
{
    /// <summary>The slab's numbers of Economy/Construction.cfg (balance.toml [slab], [build_misc]).</summary>
    public sealed class SlabNumbers
    {
        /// <summary>The slab under a module, m² (4 × 8 m), and its long side, m.</summary>
        public double FootM2, FootLongM;
        /// <summary>The slab itself under the wedge, m (Р58: 0,15 m).</summary>
        public double MinM;
        /// <summary>Concrete, t/m³ (Р90).</summary>
        public double TPerM3;
        /// <summary>The brigade's work, CP·days a tonne of concrete (Р41, C10 A: 0,2).</summary>
        public double CpDayPerT;
        /// <summary>Days the slab sets after its work (Р41: 3).</summary>
        public double CureDays;

        public double FootShortM => FootLongM > 0 ? FootM2 / FootLongM : 0;

        /// <summary>Why the numbers cannot be used, or null.</summary>
        public string Invalid()
        {
            if (!(FootM2 > 0) || !(FootLongM > 0) || FootLongM * FootLongM < FootM2) return $"the foot {FootM2} m², long side {FootLongM} m";
            if (!(MinM > 0) || !(TPerM3 > 0)) return $"the slab {MinM} m at {TPerM3} t/m³";
            if (!(CpDayPerT > 0) || !(CureDays >= 0)) return $"the work {CpDayPerT} CP·days a tonne, {CureDays} days to set";
            return null;
        }
    }

    /// <summary>Where the concrete of a slab comes from (Р60: the player's choice).</summary>
    public enum ConcreteSource
    {
        /// <summary>а) the tanks of the vessels at the base — taken at the queueing (Н8).</summary>
        Tanks,
        /// <summary>б) the node's free stream of concrete — booked while the slab gathers it (Н2).</summary>
        Stream,
        /// <summary>в) the tanks first, the rest by the stream.</summary>
        Mix,
    }

    /// <summary>The concrete of the slabs of a batch from their source: what each takes of the tanks and what it gathers by the stream.</summary>
    public sealed class ConcreteSplit
    {
        /// <summary>A slab each: t of the tanks, t by the stream.</summary>
        public readonly List<(double TankT, double StreamT)> Slabs = new List<(double, double)>();
        public double NeedT, TankT, StreamT;
        /// <summary>Days the stream gathers <see cref="StreamT"/> at the free stream now (one slab after another, Н2); 0 — none.</summary>
        public double StreamDays;
        /// <summary>Why the source does not give it: the tanks short (by <see cref="ShortT"/>), or no free stream.</summary>
        public ConcreteShort Short;
        public double ShortT;
    }

    public enum ConcreteShort
    {
        None,
        /// <summary>The tanks at the base hold less than the slabs need (source «tanks»).</summary>
        Tanks,
        /// <summary>The node has no free stream of concrete, and the slabs need some of it.</summary>
        Stream,
    }

    /// <summary>
    /// The slab (Р58, Р90): concrete = t/m³ × the foot × (the slab 0,15 m + the mean fill up to the highest point of the ground)
    /// by 25 points of the relief under the foot — a 5 × 5 grid over it, its edges and its middle (a plane slope along the long
    /// side gives the model's slab_t: the mean fill is half the drop). The foot lies across the slope (<see cref="Angle"/>). The work is 0,2 CP·day a tonne (Р41), then it sets 3 days.
    /// </summary>
    public static class SlabRules
    {
        /// <summary>Points a side of the foot (Р90: 25 points).</summary>
        public const int Side = 5;

        /// <summary>Tonnes below this count as none (sums of floats).</summary>
        public const double Eps = 1e-6;

        /// <summary>The 25 points under the foot, m from its middle, its long side turned <paramref name="angle"/> degrees from the north to
        /// the east (<see cref="Angle"/>); 0 — along the meridian: east along the short side, north along the long one.</summary>
        public static List<(double East, double North)> Points(SlabNumbers n, double angle = 0) => Points(n.FootShortM, n.FootLongM, angle);

        /// <summary>The same under a foot of <paramref name="a"/> × <paramref name="b"/> m, <paramref name="b"/> — the side that is turned.</summary>
        public static List<(double East, double North)> Points(double a, double b, double angle)
        {
            var list = new List<(double, double)>(Side * Side);
            double s = Math.Sin(angle * Math.PI / 180), c = Math.Cos(angle * Math.PI / 180);
            for (int j = 0; j < Side; j++)
                for (int i = 0; i < Side; i++)
                {
                    double across = -a / 2 + a * i / (Side - 1), along = -b / 2 + b * j / (Side - 1);
                    list.Add((across * c + along * s, along * c - across * s));
                }
            return list;
        }

        /// <summary>Ground flatter than this has no slope to lie across, degrees.</summary>
        public const double FlatDeg = 0.5;

        /// <summary>The points the slope under a cell is read at, m from its middle: 3 × 3 over the cell.</summary>
        public static List<(double East, double North)> SlopePoints()
        {
            var list = new List<(double, double)>(9);
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                    list.Add((i * PlanGrid.CellM / 2, j * PlanGrid.CellM / 2));
            return list;
        }

        /// <summary>
        /// The player's answer to Д-build-8 (2026-12-12, ВЭ11: «в»): the slab lies across the slope, its long side along the contour — the
        /// least concrete. The angle of the long side, degrees from the north to the east, [0, 180), by the mean slope (the plane nearest
        /// to the heights of <see cref="SlopePoints"/>); ground flatter than <see cref="FlatDeg"/> — 0, along the meridian, as before
        /// 0.9.9. NaN — a height unknown.
        /// </summary>
        public static double Angle(IList<(double East, double North)> points, IList<double> heights)
        {
            if (points == null || heights == null || points.Count != heights.Count || heights.Any(h => double.IsNaN(h) || double.IsInfinity(h))) return double.NaN;
            // the points are symmetric round the middle: the plane's slopes east and north apart
            double ee = points.Sum(p => p.East * p.East), nn = points.Sum(p => p.North * p.North);
            if (!(ee > 0) || !(nn > 0)) return 0;
            double east = 0, north = 0;
            for (int i = 0; i < points.Count; i++)
            {
                east += points[i].East * heights[i] / ee;
                north += points[i].North * heights[i] / nn;
            }
            if (Math.Atan(Math.Sqrt(east * east + north * north)) * 180 / Math.PI < FlatDeg) return 0;
            double angle = Math.Atan2(-north, east) * 180 / Math.PI;   // the contour's direction (-north, east) from the north
            angle = (angle % 180 + 180) % 180;
            return angle > 180 - 1e-9 ? 0 : angle;
        }

        /// <summary>Р90: the concrete of a slab over ground of these heights (m, the points of <see cref="Points"/>), t; NaN — a height
        /// unknown (the caller says so).</summary>
        public static double Tonnes(SlabNumbers n, IList<double> heights)
        {
            if (heights == null || heights.Count == 0 || heights.Any(h => double.IsNaN(h) || double.IsInfinity(h))) return double.NaN;
            double top = heights.Max();
            double fill = heights.Average(h => top - h);
            return n.TPerM3 * n.FootM2 * (n.MinM + fill);
        }

        /// <summary>Р41: the brigade's CP·days for a slab of <paramref name="t"/> t of concrete.</summary>
        public static double Work(SlabNumbers n, double t) => t > 0 && !double.IsInfinity(t) ? t * n.CpDayPerT : 0;

        /// <summary>
        /// Р60, Н2, Н8: the concrete of slabs needing <paramref name="needs"/> t each, from <paramref name="source"/> — the tanks at
        /// the base holding <paramref name="tanksT"/> t, the node's free stream <paramref name="streamTPerDay"/> t a day. Tanks: all
        /// of it from them (short — refused); stream: all of it gathered (no free stream — refused); mix: the tanks first, slab by
        /// slab in order, the rest gathered.
        /// </summary>
        public static ConcreteSplit Split(IList<double> needs, ConcreteSource source, double tanksT, double streamTPerDay)
        {
            var s = new ConcreteSplit();
            // Math.Max(0, NaN) is NaN: a NaN or an infinity counts as none
            tanksT = Finite(tanksT);
            streamTPerDay = Finite(streamTPerDay);
            double tanks = source == ConcreteSource.Stream ? 0 : tanksT;
            foreach (double raw in needs ?? new List<double>())
            {
                double need = Finite(raw);
                double fromTank = Math.Min(need, tanks);
                if (source == ConcreteSource.Tanks) fromTank = need;   // short tanks are said below
                tanks = Math.Max(0, tanks - fromTank);
                double gathered = Math.Max(0, need - fromTank);
                if (gathered < Eps) gathered = 0;
                s.Slabs.Add((fromTank, gathered));
                s.NeedT += need;
                s.TankT += fromTank;
                s.StreamT += gathered;
            }
            if (source == ConcreteSource.Tanks && s.NeedT > tanksT + Eps)
            {
                s.Short = ConcreteShort.Tanks;
                s.ShortT = s.NeedT - tanksT;
            }
            else if (s.StreamT > Eps && !(streamTPerDay > 0))
            {
                s.Short = ConcreteShort.Stream;
                s.ShortT = s.StreamT;
            }
            s.StreamDays = s.StreamT > Eps && streamTPerDay > 0 ? s.StreamT / streamTPerDay : 0;
            return s;
        }

        static double Finite(double v) => v > 0 && !double.IsInfinity(v) ? v : 0;

        /// <summary>Н2: t a slab gathering at <paramref name="tPerDay"/> has after <paramref name="days"/> more, up to what it needs.</summary>
        public static double Gather(double gotT, double needT, double tPerDay, double days) =>
            Math.Min(Math.Max(0, needT), Math.Max(0, gotT) + Math.Max(0, tPerDay) * Math.Max(0, days));
    }
}
