using System;
using System.Collections.Generic;
using System.Linq;

// The landing places of a base (todo/pad-tz.md; tools/wolf_economy/economy/rules_pad.txt ПЛ1–ПЛ26): the shape of a hard level pad over the
// ground as it is drawn, the soil it takes, the cells it holds, who stands in its square, which place is offered and which one is aimed at.
// No KSP or Unity types, compiled into Homestead.Tests too. The game's side — Construction/PadGround.cs (the rays), SitePads.cs.
namespace Homestead.Construction.Core
{
    /// <summary>The pads' numbers of Economy/Construction.cfg (balance.toml [pad]) and what they take of the slabs' and the berms'.</summary>
    public sealed class PadNumbers
    {
        /// <summary>The concrete, m (ПЛ9: 0,20); the soil, t/m³; the ramps, metres along to a metre up (ПЛ10).</summary>
        public double ThickM, SoilTPerM3, RampRun;
        /// <summary>The most drop of the ground under a kit's pad and under any pad, m (ПЛ6, ПЛ11).</summary>
        public double KitDropM, ConcreteDropM;
        /// <summary>The top of a kit's plates over the highest point of the ground, m (ПЛ19); a concrete pad's is <see cref="ThickM"/>.</summary>
        public double KitOverM;
        /// <summary>The advice of the way to the people, m; between the middles of two places, m (ПЛ14).</summary>
        public double AdviceM, GapM;
        /// <summary>The slabs' concrete, t/m³, its work, CP·days a tonne, its days to set; the work of a tonne of soil (РД6).</summary>
        public double ConcreteTPerM3, ConcreteCpDayPerT, CureDays, SoilCpDayPerT;

        /// <summary>The concrete of a pad, t (ПЛ9: 192 at any slope).</summary>
        public double ConcreteT => 4 * AroundRules.PadHalfM * AroundRules.PadHalfM * ThickM * ConcreteTPerM3;

        /// <summary>Why the numbers cannot be used, or null.</summary>
        public string Invalid()
        {
            if (!(ThickM > 0) || !(KitOverM > 0)) return $"the plates {KitOverM} m, the concrete {ThickM} m";
            if (!(SoilTPerM3 > 0) || !(RampRun > 0)) return $"the soil {SoilTPerM3} t/m³, the ramps 1 : {RampRun}";
            if (!(KitDropM > 0) || !(ConcreteDropM >= KitDropM)) return $"the drops {KitDropM} and {ConcreteDropM} m";
            if (!(AdviceM > 0) || !(GapM >= 2 * AroundRules.PadHalfM)) return $"the advice {AdviceM} m, between places {GapM} m";
            if (!(ConcreteTPerM3 > 0) || !(ConcreteCpDayPerT > 0) || !(SoilCpDayPerT > 0) || !(CureDays >= 0))
                return $"concrete {ConcreteTPerM3} t/m³, {ConcreteCpDayPerT} and {SoilCpDayPerT} CP·days a tonne, {CureDays} days to set";
            return null;
        }
    }

    /// <summary>Why no hard pad may lie at a place.</summary>
    public enum PadFault
    {
        None,
        /// <summary>The ground is not drawn there in full (far from the vessel).</summary>
        Unread,
        /// <summary>The drop of the ground under the square is over the limit.</summary>
        Steep,
        /// <summary>The ground under the pad or its ramps is below the sea.</summary>
        Water,
        /// <summary>A ramp does not come down to the ground within the net: a cliff near.</summary>
        Cliff,
    }

    /// <summary>
    /// ПЛ19, ПЛ10: a hard pad over the ground at a place — a level square of 20 × 20 m, its top over the highest point of the ground under it,
    /// and ramps round it, 1 : 4 by the distance from the square (so the corners are round), down to the ground. The ground — by a net of
    /// <see cref="NetPoints"/> × <see cref="NetPoints"/> rays <see cref="StepM"/> apart round the middle, between them linear.
    /// </summary>
    public sealed class PadShape
    {
        /// <summary>The net: so many points a side, so far apart, m — ±32 m; its inner 11 × 11 lie on the square's edge and inside it.</summary>
        public const int NetPoints = 33;
        public const double StepM = 2;
        const int Mid = (NetPoints - 1) / 2, Half = (int)(AroundRules.PadHalfM / StepM);
        /// <summary>The foot reaches so far under the lowest ground the ramps come to, m.</summary>
        const double UnderM = 0.3;
        /// <summary>The soil is summed by squares of a quarter of the net's step.</summary>
        const int Sub = 4;

        /// <summary>None — the ground is read, dry, the ramps come down to it; the drop is another question (<see cref="FaultOf"/>).</summary>
        public PadFault Fault { get; private set; }
        /// <summary>The highest less the lowest point of the ground under the square, m.</summary>
        public double DropM { get; private set; }
        /// <summary>Over the sea level, m: the top, the foot of the ramps' body.</summary>
        public double Top { get; private set; }
        public double Bottom { get; private set; }
        /// <summary>The soil under the plates and in the ramps, m³.</summary>
        public double SoilM3 { get; private set; }
        /// <summary>How far from the square the ramps go, m.</summary>
        public double ReachM { get; private set; }
        /// <summary>Where the pad or a ramp is over the ground — middles of the squares of half a metre, m east and north of the pad's own.</summary>
        readonly List<(double E, double N)> _on = new List<(double, double)>();

        /// <summary>Where a point of the net is, m from the middle.</summary>
        public static double At(int i) => (i - Mid) * StepM;

        /// <summary>How far a point is from the square, m; 0 — in it.</summary>
        public static double FromSquare(double e, double n)
        {
            double dx = Math.Max(0, Math.Abs(e) - AroundRules.PadHalfM), dy = Math.Max(0, Math.Abs(n) - AroundRules.PadHalfM);
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>
        /// The pad over the ground <paramref name="net"/> (m over the sea level, row by row to the north, in a row to the east; NaN — not read),
        /// its top <paramref name="overM"/> over the highest point under the square — or at <paramref name="top"/>, when it is known already;
        /// <paramref name="thickM"/> of that is not soil. <paramref name="sea"/> — the body has a sea.
        /// </summary>
        public static PadShape Of(double[] net, double overM, double thickM, double rampRun, bool sea, double top = double.NaN)
        {
            var s = new PadShape { DropM = double.NaN, Top = double.NaN, Bottom = double.NaN };
            if (net == null || net.Length != NetPoints * NetPoints) throw new ArgumentException($"a net of {net?.Length ?? 0} points");
            if (net.Any(h => double.IsNaN(h) || double.IsInfinity(h)))
            {
                s.Fault = PadFault.Unread;
                return s;
            }
            double G(int x, int y) => net[y * NetPoints + x];
            double hi = double.NegativeInfinity, lo = double.PositiveInfinity;
            for (int y = Mid - Half; y <= Mid + Half; y++)
                for (int x = Mid - Half; x <= Mid + Half; x++)
                {
                    hi = Math.Max(hi, G(x, y));
                    lo = Math.Min(lo, G(x, y));
                }
            s.DropM = hi - lo;
            s.Top = double.IsNaN(top) ? hi + overM : top;
            // the ramps go down from the square till they come to the ground; the foot is as deep as the lowest ground there. A deep foot reaches
            // farther than its ramp on another side: it may come out of the ground behind a rise — that ground is under the pad then too. Over
            // again until nothing new comes out
            double low = lo;
            bool cliff = false;
            var under = new bool[net.Length];
            for (int y = Mid - Half; y <= Mid + Half; y++)
                for (int x = Mid - Half; x <= Mid + Half; x++) under[y * NetPoints + x] = true;
            bool Beside(int x, int y)
            {
                for (int j = Math.Max(0, y - 1); j <= Math.Min(NetPoints - 1, y + 1); j++)
                    for (int i = Math.Max(0, x - 1); i <= Math.Min(NetPoints - 1, x + 1); i++)
                        if (under[j * NetPoints + i]) return true;
                return false;
            }
            for (bool more = true; more;)
            {
                more = false;
                for (int y = 0; y < NetPoints; y++)
                    for (int x = 0; x < NetPoints; x++)
                    {
                        double ramp = SurfaceAt(s.Top, rampRun, At(x), At(y));
                        if (under[y * NetPoints + x] || ramp <= G(x, y) || ramp <= low - UnderM && !Beside(x, y)) continue;
                        under[y * NetPoints + x] = more = true;
                        cliff |= x == 0 || y == 0 || x == NetPoints - 1 || y == NetPoints - 1;
                        low = Math.Min(low, G(x, y));
                    }
            }
            s.Bottom = low - UnderM;
            s.Fault = sea && low < 0 ? PadFault.Water : cliff ? PadFault.Cliff : PadFault.None;
            double h = StepM / Sub;
            for (int j = 0; j < (NetPoints - 1) * Sub; j++)
            {
                double n = At(0) + (j + 0.5) * h, w = (j % Sub + 0.5) / Sub;
                int y = j / Sub;
                for (int i = 0; i < (NetPoints - 1) * Sub; i++)
                {
                    double e = At(0) + (i + 0.5) * h, u = (i % Sub + 0.5) / Sub;
                    int x = i / Sub;
                    double ground = (G(x, y) * (1 - u) + G(x + 1, y) * u) * (1 - w) + (G(x, y + 1) * (1 - u) + G(x + 1, y + 1) * u) * w;
                    double from = FromSquare(e, n);
                    bool inside = from <= 0;
                    double surface = s.Top - (inside ? thickM : from / rampRun), soil = surface - ground;
                    if (!inside && (soil <= 0 || surface <= s.Bottom)) continue;
                    s.SoilM3 += Math.Max(0, soil) * h * h;
                    s.ReachM = Math.Max(s.ReachM, from);
                    s._on.Add((e, n));
                }
            }
            return s;
        }

        /// <summary>Why no pad may lie here with the ground dropping at most <paramref name="mostDropM"/> under its square. The drop is said before
        /// the rest: on a slope all of them may be true.</summary>
        public PadFault FaultOf(double mostDropM) =>
            Fault == PadFault.Unread ? Fault : DropM > mostDropM + 1e-9 ? PadFault.Steep : Fault;

        /// <summary>
        /// The cells of the base's plan under the pad and its ramps: its middle at (<paramref name="east"/>, <paramref name="north"/>) of the
        /// plan, its north turned from the plan's to the east by <paramref name="turnDeg"/> (nothing but near a pole).
        /// </summary>
        public List<GridCell> Cells(double east, double north, double turnDeg = 0)
        {
            double cos = Math.Cos(turnDeg * Math.PI / 180), sin = Math.Sin(turnDeg * Math.PI / 180);
            return _on.Select(p => PlanGrid.CellAt(east + p.E * cos + p.N * sin, north - p.E * sin + p.N * cos)).Distinct().ToList();
        }

        /// <summary>The top of the pad or of a ramp over a point, m over the sea level (outside the ramps — under the ground).</summary>
        public static double SurfaceAt(double top, double rampRun, double e, double n) => top - FromSquare(e, n) / rampRun;

        /// <summary>
        /// The points of the hard body, m east, up from the top and north: the square first (four corners), then the foot — the square moved out by
        /// <paramref name="rampRun"/> × <paramref name="deepM"/>, its corners round, <see cref="ArcPoints"/> points each, counterclockwise seen from
        /// above from the south-east. Its hull is the shape the soil is counted by.
        /// </summary>
        public static List<(double E, double Up, double N)> Body(double deepM, double rampRun)
        {
            double r = rampRun * deepM, a = AroundRules.PadHalfM;
            var corners = new[] { (a, -a, -90.0), (a, a, 0.0), (-a, a, 90.0), (-a, -a, 180.0) };
            var points = corners.Select(c => (c.Item1, 0.0, c.Item2)).ToList();
            foreach (var (e, n, from) in corners)
                for (int i = 0; i < ArcPoints; i++)
                {
                    double at = (from + 90.0 * i / (ArcPoints - 1)) * Math.PI / 180;
                    points.Add((e + r * Math.Cos(at), -deepM, n + r * Math.Sin(at)));
                }
            return points;
        }

        /// <summary>The points of a round corner of the foot.</summary>
        public const int ArcPoints = 5;

        /// <summary>The top of the soil of a pad being built, m over the sea level: it rises level from the lowest ground under the pad to where the
        /// concrete begins, as the <paramref name="share"/> of the work is done.</summary>
        public static double SoilTop(double top, double bottom, double thickM, double share)
        {
            double full = top - thickM, low = Math.Min(full, bottom + UnderM);
            return low + (full - low) * Math.Max(0, Math.Min(1, share));
        }
    }

    /// <summary>What is seen of a pad of concrete until it is ready (todo/look-concrete_pad-tz.md, п. 4).</summary>
    public enum PadStage
    {
        /// <summary>Ordered, no work begun: four stakes at its corners, as of a mark.</summary>
        Staked,
        /// <summary>The soil is being laid.</summary>
        Soil,
        /// <summary>The soil is there, the concrete is gathered: the forms with the rebar.</summary>
        Forms,
        /// <summary>The concrete is being cast; cast, it sets: wet in the forms.</summary>
        Wet,
        /// <summary>It has set: the pad itself.</summary>
        Done,
    }

    public static class PadStages
    {
        /// <summary>By the works in the queue: whether the soil's is there still, whether each has begun.</summary>
        public static PadStage OfWorks(bool soilLeft, bool soilBegun, bool pourBegun) =>
            soilLeft ? soilBegun ? PadStage.Soil : PadStage.Staked : pourBegun ? PadStage.Wet : PadStage.Forms;

        /// <summary>By a pad that is laid.</summary>
        public static PadStage OfPad(bool concrete, double curedUT, double now) => concrete && curedUT > now ? PadStage.Wet : PadStage.Done;
    }

    /// <summary>What is aimed at when a base is the target (ПЛ17).</summary>
    public enum AimAt
    {
        /// <summary>A pad ready to land on, a mark, the yard of the depot (the middle of a place of view), another free place.</summary>
        Pad,
        Mark,
        Yard,
        Spare,
    }

    /// <summary>A place of a base as the choice of the target sees it.</summary>
    public struct AimPlace
    {
        public bool IsPad;
        /// <summary>A vessel may land on it: a pad that is ready and hard; a mark always.</summary>
        public bool Fit;
        public bool Taken;
        public double East, North;
    }

    /// <summary>Which places are offered and which one is aimed at (ПЛ6, ПЛ14, ПЛ16, ПЛ17). Metres east and north of the depot, as on the plan.</summary>
    public static class PadPlaces
    {
        /// <summary>From the edge of the square of a place to a point — the middle of a building or of the depot's yard, m.</summary>
        public static double EdgeM((double E, double N) place, double east, double north) => PadShape.FromSquare(east - place.E, north - place.N);

        /// <summary>From the place to the people nearest to it — a building or the yard, m.</summary>
        public static double PeopleM((double E, double N) place, IEnumerable<(double E, double N)> people) =>
            Math.Min(EdgeM(place, 0, 0), people.Select(p => EdgeM(place, p.E, p.N)).DefaultIfEmpty(double.PositiveInfinity).Min());

        /// <summary>ПЛ14: the place keeps the advice.</summary>
        public static bool ByAdvice((double E, double N) place, IEnumerable<(double E, double N)> people, double adviceM) =>
            PeopleM(place, people) >= adviceM - 1e-6;

        /// <summary>A place no nearer to those there are than <paramref name="gapM"/> between the middles.</summary>
        public static bool Apart((double E, double N) place, IEnumerable<(double E, double N)> others, double gapM) =>
            others.All(o => Sq(o.E - place.E, o.N - place.N) >= gapM * gapM - 1e-6);

        static double Sq(double a, double b) => a * a + b * b;

        /// <summary>
        /// The cells of <paramref name="ring"/> (PlanGrid.ByDistance) in the order places are offered: the nearest to <paramref name="near"/>
        /// (a kit's ship; null — to the places there are, the first — to the depot); of those as near to the depot — the one nearer to the
        /// base's reactors.
        /// </summary>
        public static List<GridCell> InOrder(IEnumerable<GridCell> ring, (double E, double N)? near, IReadOnlyList<(double E, double N)> places,
                                             IReadOnlyList<(double E, double N)> reactors)
        {
            double Far(GridCell c)
            {
                var (e, n) = PlanGrid.Middle(c);
                if (near is ValueTuple<double, double> to) return Sq(e - to.Item1, n - to.Item2);
                return places.Count == 0 ? Sq(e, n) : places.Min(p => Sq(e - p.E, n - p.N));
            }
            double Core(GridCell c)
            {
                var (e, n) = PlanGrid.Middle(c);
                return reactors.Count == 0 ? 0 : reactors.Min(p => Sq(e - p.E, n - p.N));
            }
            // OrderBy keeps the ring's own order (the nearest to the depot, south to north, west to east) among equals
            return ring.OrderBy(Far).ThenBy(c => (long)c.X * c.X + (long)c.Y * c.Y).ThenBy(Core).ToList();
        }

        /// <summary>ПЛ16: the box of a vessel round its point (<paramref name="e"/>, <paramref name="n"/> m from the middle of the place) comes into the
        /// square.</summary>
        public static bool InSquare(double e, double n, Footprint box) =>
            e + box.E0 < AroundRules.PadHalfM && e + box.E1 > -AroundRules.PadHalfM && n + box.N0 < AroundRules.PadHalfM && n + box.N1 > -AroundRules.PadHalfM;

        /// <summary>The cells of the plan the square of a place comes into: nine, when its middle is a cell's.</summary>
        public static List<GridCell> SquareCells(double e, double n) =>
            PlanGrid.Covered(e, n, AroundRules.PadHalfM * Math.Sqrt(2)).Where(c =>
            {
                var (ce, cn) = PlanGrid.Middle(c);
                return Math.Abs(ce - e) < AroundRules.PadHalfM + PlanGrid.CellM / 2 && Math.Abs(cn - n) < AroundRules.PadHalfM + PlanGrid.CellM / 2;
            }).ToList();

        /// <summary>A disc of <paramref name="r"/> m round a point comes into the square.</summary>
        public static bool InSquare(double e, double n, double r) => PadShape.FromSquare(e, n) < r;

        /// <summary>
        /// ПЛ17: what «Цель» of a base aims at — the nearest to the depot free pad, then such a mark (<paramref name="at"/> — its number), then the
        /// yard; somebody in the yard too — a free place is to be looked for (<see cref="AimAt.Spare"/>).
        /// </summary>
        public static AimAt Aim(IReadOnlyList<AimPlace> places, bool yardTaken, out int at)
        {
            at = -1;
            foreach (bool pad in new[] { true, false })
            {
                at = Enumerable.Range(0, places.Count).Where(i => places[i].IsPad == pad && places[i].Fit && !places[i].Taken)
                    .OrderBy(i => Sq(places[i].East, places[i].North)).DefaultIfEmpty(-1).First();
                if (at >= 0) return pad ? AimAt.Pad : AimAt.Mark;
            }
            return yardTaken ? AimAt.Spare : AimAt.Yard;
        }
    }
}
