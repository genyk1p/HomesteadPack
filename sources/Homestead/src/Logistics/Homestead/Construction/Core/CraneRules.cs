using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Construction.Core
{
    /// <summary>A kerbal aboard a crane's vessel: his profession, stars and the part he sits in (its persistentId).</summary>
    public struct CrewSeat
    {
        public string Trait;
        public int Level;
        public uint Part;

        public CrewSeat(string trait, int level, uint part)
        {
            Trait = trait;
            Level = level;
            Part = part;
        }
    }

    /// <summary>A brigade connected on a crane's vessel: the part of its module and the points it needs (Р13).</summary>
    public struct SeatedBrigade
    {
        public uint Part;
        public IList<CrewNeed> Needs;

        public SeatedBrigade(uint part, IList<CrewNeed> needs)
        {
            Part = part;
            Needs = needs;
        }
    }

    /// <summary>
    /// The crane (ECONOMY_draft.txt 24.6, Р49–Р55; stage 7, portion 7.3): its mass by its capacity set in the VAB (Р53: 1 t + 0,03 t a
    /// kN — the part's numbers, from the model), the capacity's steps, and who works it (Р50: a mechanic aboard its vessel, on any seat —
    /// a free seat of a brigade's module too, if the brigade has its points without him: his own do not go to the brigade, Р14).
    /// </summary>
    public static class CraneRules
    {
        /// <summary>Р53: the mass of a crane lifting <paramref name="kn"/> kN, t.</summary>
        public static double MassT(double baseT, double tPerKN, double kn) =>
            Math.Max(0, baseT) + Math.Max(0, tPerKN) * (kn > 0 && !double.IsInfinity(kn) ? kn : 0);

        /// <summary>The capacity <paramref name="kn"/> within [<paramref name="min"/>, <paramref name="max"/>] on the steps of
        /// <paramref name="step"/> from <paramref name="min"/> (the VAB's slider; a craft file written by hand or by an older version
        /// may hold any number). Not a number — <paramref name="min"/>.</summary>
        public static double Clamp(double kn, double min, double max, double step)
        {
            if (max < min) max = min;
            if (double.IsNaN(kn)) return min;
            kn = Math.Min(max, Math.Max(min, kn));
            if (step > 0)
                kn = Math.Min(max, min + Math.Round((kn - min) / step) * step);
            return kn;
        }

        /// <summary>
        /// Р50: the crane operator among <paramref name="crew"/> (the index; −1 — none): the first kerbal of
        /// <paramref name="trait"/> whose leaving his seat would still leave every brigade of <paramref name="brigades"/> on that seat's
        /// part its points (BrigadeRules.Shortfall); a kerbal outside the brigades' parts always may. Stars do not matter (Р50: one
        /// point, any mechanic).
        /// </summary>
        public static int Operator(IList<CrewSeat> crew, string trait, IList<SeatedBrigade> brigades)
        {
            if (crew == null || string.IsNullOrEmpty(trait)) return -1;
            var list = brigades ?? new List<SeatedBrigade>();
            for (int i = 0; i < crew.Count; i++)
            {
                if (crew[i].Trait != trait) continue;
                bool free = true;
                foreach (var b in list)
                {
                    if (b.Part != crew[i].Part || b.Needs == null) continue;
                    int me = i;
                    var others = crew.Where((k, at) => at != me && k.Part == b.Part).Select(k => new SeatedKerbal(k.Trait, k.Level));
                    if (BrigadeRules.Shortfall(b.Needs, others).Count > 0)
                    {
                        free = false;
                        break;
                    }
                }
                if (free) return i;
            }
            return -1;
        }

        /// <summary>
        /// Р52 б: the crane a heavy work of <paramref name="weightKN"/> kN takes (the index; −1 — none): one that lifts now (its effect),
        /// is fixed to no work, is not being folded and lifts the weight alone (cranes do not add up) — the weakest of those, so the
        /// stronger stay free for heavier works; the first of equals.
        /// </summary>
        public static int Pick(IList<CraneLift> cranes, double weightKN)
        {
            if (cranes == null || double.IsNaN(weightKN)) return -1;
            int best = -1;
            for (int i = 0; i < cranes.Count; i++)
            {
                var c = cranes[i];
                if (!c.Effect || c.Job != 0 || c.Folding || !(c.KN >= weightKN)) continue;
                if (best < 0 || c.KN < cranes[best].KN) best = i;
            }
            return best;
        }
    }

    /// <summary>A crane of a node as a heavy work sees it (Р52 б): what it lifts, whether it lifts now, the work it is fixed to (0 — none),
    /// whether its folding is queued.</summary>
    public struct CraneLift
    {
        public double KN;
        public bool Effect;
        public int Job;
        public bool Folding;

        public CraneLift(double kn, bool effect, int job, bool folding)
        {
            KN = kn;
            Effect = effect;
            Job = job;
            Folding = folding;
        }
    }
}
