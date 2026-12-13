using System;
using System.Collections.Generic;

// No KSP or Unity types: compiled into FlightSheet.Tests too (tests/FlightSheet.Tests).
namespace FlightSheet.Core
{
    public enum AdviceKind { Yes, No, Unknown }

    /// <summary>Why the advice is «no» (one, in this order of checking).</summary>
    public enum AdviceWhy { None, NoNewScience, NoEngines, NotEnoughDv }

    /// <summary>A new orbit to move to: the science of subjects the current orbit does not give, and the Δv of the move
    /// without the reserve.</summary>
    public struct OrbitChoice
    {
        public double NewScience;
        public double Dv;

        public OrbitChoice(double newScience, double dv)
        {
            NewScience = newScience;
            Dv = dv;
        }
    }

    public sealed class AdviceResult
    {
        public AdviceKind Kind;
        public AdviceWhy Why;
        /// <summary>The advised choice (index in the list given), -1 when none.</summary>
        public int Chosen = -1;
        /// <summary>A choice with more new science the vessel cannot reach (shown as «even better»), -1 when none.</summary>
        public int Better = -1;
        /// <summary>The cheapest choice worth it: what «not enough Δv» and «unknown» name; -1 when none.</summary>
        public int Cheapest = -1;
        /// <summary>The most new science of all choices (for «only 0.4 — less than 1»).</summary>
        public double MaxNewScience;
    }

    /// <summary>
    /// Whether to move to another orbit (todo/flightsheet-kerbalism-panel-tz.md, «Как считать», п. 6): worth it — new science
    /// at least <c>minGain</c>; reachable — its Δv with the reserve not above the vessel's. «Yes» — the most new science of the
    /// reachable ones (the same within 0.05 — the cheaper); «no» — one reason: nothing new, no engines or fuel, not enough Δv
    /// (for the cheapest worth it); «unknown» — the vessel's Δv is not known and something is worth it.
    /// </summary>
    public static class Advice
    {
        /// <summary>The Δv a choice needs with the reserve, %.</summary>
        public static double WithReserve(double dv, double reservePct) => dv * (1.0 + Math.Max(0.0, reservePct) / 100.0);

        /// <param name="shipDv">The vessel's Δv in vacuum, m/s; NaN — not known; 0 (or less) — no engines or fuel.</param>
        public static AdviceResult Choose(IList<OrbitChoice> choices, double minGain, double reservePct, double shipDv)
        {
            var r = new AdviceResult();
            for (int i = 0; i < choices.Count; i++)
                r.MaxNewScience = Math.Max(r.MaxNewScience, choices[i].NewScience);

            for (int i = 0; i < choices.Count; i++)
            {
                OrbitChoice c = choices[i];
                if (!(c.NewScience >= minGain) || double.IsNaN(c.Dv))
                    continue;
                if (r.Cheapest < 0 || c.Dv < choices[r.Cheapest].Dv)
                    r.Cheapest = i;
            }
            if (r.Cheapest < 0)
            {
                r.Kind = AdviceKind.No;
                r.Why = AdviceWhy.NoNewScience;
                return r;
            }
            if (double.IsNaN(shipDv))
            {
                r.Kind = AdviceKind.Unknown;
                return r;
            }
            if (shipDv <= 0.0)
            {
                r.Kind = AdviceKind.No;
                r.Why = AdviceWhy.NoEngines;
                return r;
            }

            int best = -1, bestAll = -1;
            for (int i = 0; i < choices.Count; i++)
            {
                OrbitChoice c = choices[i];
                if (!(c.NewScience >= minGain) || double.IsNaN(c.Dv))
                    continue;
                if (bestAll < 0 || More(c, choices[bestAll]))
                    bestAll = i;
                if (WithReserve(c.Dv, reservePct) <= shipDv && (best < 0 || More(c, choices[best])))
                    best = i;
            }
            if (best < 0)
            {
                r.Kind = AdviceKind.No;
                r.Why = AdviceWhy.NotEnoughDv;
                return r;
            }
            r.Kind = AdviceKind.Yes;
            r.Chosen = best;
            if (bestAll != best && choices[bestAll].NewScience > choices[best].NewScience + 0.05)
                r.Better = bestAll;
            return r;
        }

        /// <summary>More new science (by more than 0.05), or the same and cheaper.</summary>
        static bool More(OrbitChoice a, OrbitChoice b)
        {
            if (a.NewScience > b.NewScience + 0.05) return true;
            if (a.NewScience < b.NewScience - 0.05) return false;
            return a.Dv < b.Dv;
        }
    }
}
