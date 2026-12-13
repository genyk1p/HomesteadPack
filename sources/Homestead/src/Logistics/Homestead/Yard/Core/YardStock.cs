using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Yard.Core
{
    /// <summary>
    /// A material an order of the yard gathers (todo/shipyard-roster-tz.md, Y-2; rules_roster.txt РС7, РС9, РС12): what it needs
    /// and has so far, in the material's own measure — t for the seven materials and MaterialKits, units for EnrichedUranium — and
    /// the reserve of the node's stream it holds: <see cref="Flow"/> steps a day, gathered up to <see cref="FlowUT"/>.
    /// <see cref="PerStep"/> (not saved: the depot's step of the resource, Economy/Units.cfg) turns steps into the measure.
    /// </summary>
    public sealed class YardStock
    {
        public string Name;
        /// <summary>What the ship needs and what is gathered (the material's measure: t, or units for the uranium).</summary>
        public double Need, Got;
        /// <summary>Steps a day of the node's stream it holds (0 — none: it stands); the UT gathered up to (&lt; 0 — not yet).</summary>
        public int Flow;
        public double FlowUT = -1;
        /// <summary>One step of the stream in the material's measure (t a step, or units a step); 0 — unknown.</summary>
        public double PerStep;

        public bool In => YardStockRules.IsIn(Got, Need);
        public double Left => Math.Max(0, Need - Got);
        /// <summary>The share gathered, 0–1 (nothing needed — 1).</summary>
        public double Share => Need > 0 ? Math.Max(0, Math.Min(1, Got / Need)) : 1;
    }

    /// <summary>
    /// The gathering of an order's materials (РС7, РС9). Every order gathers from the moment it is placed, each material from its
    /// own reserve; the reserve of F steps a day holds while the material is not in (need ÷ F days) and ends by itself; F may change
    /// at any moment — more only of what is free, less frees at once. The ship's work may go on while the work done is below the
    /// whole work × the smallest share gathered. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class YardStockRules
    {
        /// <summary>Sums of many small steps: below this a material counts as in.</summary>
        public const double Eps = 1e-9;

        public static bool IsIn(double got, double need) => !(need > 0) || got >= need * (1 - 1e-9) - Eps;

        /// <summary>What <paramref name="got"/> becomes after <paramref name="days"/> at <paramref name="flow"/> steps a day of
        /// <paramref name="perStep"/> each, never above <paramref name="need"/> (no time, no flow, no step — as it was).</summary>
        public static double Gather(double got, double need, int flow, double perStep, double days)
        {
            got = Math.Max(0, got);
            if (!(need > 0)) return got;
            if (flow <= 0 || !(perStep > 0) || !(days > 0) || double.IsInfinity(days)) return Math.Min(got, need);
            return Math.Min(need, got + flow * perStep * days);
        }

        /// <summary>Days the stock still takes at its flow (0 — in; infinity — no flow or no step).</summary>
        public static double DaysLeft(YardStock s)
        {
            if (s == null || s.In) return 0;
            return s.Flow > 0 && s.PerStep > 0 ? s.Left / (s.Flow * s.PerStep) : double.PositiveInfinity;
        }

        /// <summary>РС7: the smallest share gathered among the stocks (none — 1).</summary>
        public static double MinShare(IEnumerable<YardStock> stocks)
        {
            double min = 1;
            foreach (var s in stocks ?? Enumerable.Empty<YardStock>())
                if (s != null && s.Need > 0) min = Math.Min(min, s.Share);
            return Math.Max(0, Math.Min(1, min));
        }

        /// <summary>РС7: the work the ship may have had so far — the whole work × the smallest share gathered (all in — the whole).</summary>
        public static double WorkCap(double workTotal, IEnumerable<YardStock> stocks)
        {
            if (!(workTotal > 0)) return 0;
            var list = (stocks ?? Enumerable.Empty<YardStock>()).Where(s => s != null).ToList();
            return list.All(s => s.In) ? workTotal : workTotal * MinShare(list);
        }

        /// <summary>The longest term of the stocks still gathering at their flows, days (all in — 0; one with no flow — infinity).</summary>
        public static double SlowestDays(IEnumerable<YardStock> stocks, out string slowest)
        {
            slowest = null;
            double longest = 0;
            foreach (var s in stocks ?? Enumerable.Empty<YardStock>())
            {
                double d = DaysLeft(s);
                if (d > longest)
                {
                    longest = d;
                    slowest = s.Name;
                }
            }
            return longest;
        }

        /// <summary>
        /// РС9: the flow of a stock the player asks for, within what it may take — at most its own reserve plus what is free of
        /// the stream now; nothing to gather — 0. The steps the depot must give more (&gt; 0) or take back (&lt; 0) to get there.
        /// </summary>
        public static int Change(YardStock s, int wanted, int free, out int flow)
        {
            int own = Math.Max(0, s?.Flow ?? 0);
            flow = s == null || s.In ? 0 : Math.Max(0, Math.Min(wanted, own + Math.Max(0, free)));
            return flow - own;
        }
    }
}
