using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Construction.Core
{
    /// <summary>A work of a node's queue as the CP see it: how much it needs, how much is done, whether it may take CP now.</summary>
    public sealed class JobWork
    {
        /// <summary>CP·days the work needs (Р40: its tonnes).</summary>
        public double Work;
        /// <summary>CP·days done.</summary>
        public double Done;
        /// <summary>It takes CP now: its step began (its inputs are held, Р42) and nothing pauses it (Р45: a crane missing for a
        /// heavy module, Р52 б).</summary>
        public bool Goes;

        public double Left => Math.Max(0, Work - Done);
        public bool Finished => Work > 0 ? Done >= Work - Eps : Done > 0 || Work <= 0;

        /// <summary>CP·days below this count as none (the sums of many small steps).</summary>
        public const double Eps = 1e-9;
    }

    /// <summary>
    /// The work queue of a node (ECONOMY_draft.txt 24.5, Р40, Р42, Р44; stage 7, portion 7-1г): one CP account a node — every CP
    /// its brigades earn goes to the first work of the queue that may take them, what is left of it to the next one; a module's
    /// inputs are held from the start of its step (the batch's sums together, Р33), its output comes at the end.
    /// </summary>
    public static class JobRules
    {
        /// <summary>Р40 (C6 A): a CP·day unpacks (or packs) one tonne.</summary>
        public const double TonnesPerCpDay = 1.0;

        /// <summary>CP·days a batch of <paramref name="massT"/> t needs.</summary>
        public static double WorkOf(double massT) => massT > 0 && !double.IsInfinity(massT) ? massT / TonnesPerCpDay : 0;

        /// <summary>
        /// Р44: <paramref name="cpDays"/> to the works in their order — each that <see cref="JobWork.Goes"/> takes what it lacks,
        /// the rest goes on to the next. Returns what is left over (no work took it).
        /// </summary>
        public static double Give(IEnumerable<JobWork> queue, double cpDays)
        {
            if (!(cpDays > 0) || double.IsInfinity(cpDays)) return 0;
            double left = cpDays;
            foreach (var w in queue)
            {
                if (left <= JobWork.Eps) break;
                if (w == null || !w.Goes || w.Finished) continue;
                double take = Math.Min(left, w.Left);
                w.Done += take;
                left -= take;
            }
            return left > JobWork.Eps ? left : 0;
        }

        /// <summary>
        /// Р42 with Р33: what a batch holds of the depot at the start of its step — each resource's inputs over what the batch
        /// itself gives of it (a module fed by another of the same batch takes nothing from the depot for that). The rest of the
        /// inputs and all the outputs come at the end, with the modules (Depot.Negotiate of the whole batch then: the held part
        /// given back first).
        /// </summary>
        public static Dictionary<string, int> Held(IEnumerable<KeyValuePair<string, int>> inputs, IEnumerable<KeyValuePair<string, int>> outputs)
        {
            var sumIn = Sum(inputs);
            var sumOut = Sum(outputs);
            var held = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in sumIn)
            {
                sumOut.TryGetValue(kv.Key, out int given);
                int net = kv.Value - given;
                if (net > 0) held[kv.Key] = net;
            }
            return held;
        }

        static Dictionary<string, int> Sum(IEnumerable<KeyValuePair<string, int>> items)
        {
            var sum = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in items ?? Enumerable.Empty<KeyValuePair<string, int>>())
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Value <= 0) continue;
                sum.TryGetValue(kv.Key, out int v);
                sum[kv.Key] = v + kv.Value;
            }
            return sum;
        }

        /// <summary>Days to finish <paramref name="leftCpDays"/> at <paramref name="cp"/> CP; infinity — no CP.</summary>
        public static double DaysLeft(double leftCpDays, double cp) =>
            leftCpDays <= JobWork.Eps ? 0 : cp > 0 ? leftCpDays / cp : double.PositiveInfinity;

        /// <summary>
        /// Р33 (the window's «подобрать партию»): the place to add to a batch short of <paramref name="missing"/> — of
        /// <paramref name="candidates"/> (each with what it gives), the one that covers the most of the shortfall (in the
        /// resources' steps, each counted up to what is missing of it); the first such on a tie; -1 — none gives any of it.
        /// </summary>
        public static int BestCover(IDictionary<string, int> missing, IList<IDictionary<string, int>> candidates)
        {
            int best = -1;
            long bestCover = 0;
            if (missing == null || candidates == null) return -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                var gives = candidates[i];
                if (gives == null) continue;
                long cover = 0;
                foreach (var kv in missing)
                    if (kv.Value > 0 && gives.TryGetValue(kv.Key, out int g) && g > 0)
                        cover += Math.Min(g, kv.Value);
                if (cover > bestCover)
                {
                    bestCover = cover;
                    best = i;
                }
            }
            return best;
        }
    }
}
