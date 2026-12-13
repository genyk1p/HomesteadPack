using System;
using System.Collections.Generic;

namespace Homestead.Yard.Core
{
    /// <summary>A material of a ship in the yard's queue (or a resource to refuel), as «Авто» sees it.</summary>
    public sealed class AutoMaterial
    {
        public string Name;
        /// <summary>Still to gather, t (the need less what is gathered already).</summary>
        public double NeedT;
        /// <summary>The model's step of the resource, kg (a whole number of the depot is a step a day).</summary>
        public double StepKg;
        /// <summary>Free steps a day of the node's stream (Available, with this ship's own reserve given back).</summary>
        public int FreeSteps;
    }

    /// <summary>What «Авто» puts into the fields.</summary>
    public sealed class AutoResult
    {
        /// <summary>The material that sets the term; null — the brigades do (their work ÷ points), or nothing to do.</summary>
        public string Bottleneck;
        /// <summary>The term, days: the bottleneck's (infinity — a material with no free flow at all).</summary>
        public double Days;
        /// <summary>The brigades' days (work ÷ points); infinity — no points (the window says «очков нет»).</summary>
        public double BrigadeDays;
        /// <summary>Steps a day for each material, by name (within its free flow).</summary>
        public readonly Dictionary<string, int> FlowSteps = new Dictionary<string, int>();
        /// <summary>A material with nothing free: no term at all (the window says what is missing and where it comes from).</summary>
        public string NoFlow;
    }

    /// <summary>
    /// The button «Авто» of the yard (РС38, РС23; careerlog КЛВ2): finds the bottleneck — the longest term among the materials
    /// at all their free flow and the brigades (work ÷ points); gives the bottleneck material all its free flow, the others the
    /// flow that gathers them a margin faster than the bottleneck (balance.toml [yard] auto_margin, 10 %), never more than free,
    /// rounded up to a whole step within free. No points — by the materials only. Fills the fields, starts nothing. Pure:
    /// compiled into Homestead.Tests too.
    /// </summary>
    public static class AutoFlow
    {
        public static AutoResult Fill(IList<AutoMaterial> materials, double workT, double pointsPerDay, double margin)
        {
            var r = new AutoResult
            {
                BrigadeDays = pointsPerDay > 0 && workT > 0 ? workT / pointsPerDay : workT > 0 ? double.PositiveInfinity : 0,
            };
            double longest = 0;
            string slowest = null;
            foreach (var m in materials ?? new List<AutoMaterial>())
            {
                if (m == null || string.IsNullOrEmpty(m.Name) || !(m.NeedT > 0)) continue;
                double free = Tonnes(m.FreeSteps, m.StepKg);
                if (!(free > 0))
                {
                    r.NoFlow = r.NoFlow ?? m.Name;
                    continue;
                }
                double days = m.NeedT / free;
                if (days > longest)
                {
                    longest = days;
                    slowest = m.Name;
                }
            }
            if (r.NoFlow != null)
            {
                r.Bottleneck = r.NoFlow;
                r.Days = double.PositiveInfinity;
            }
            else if (slowest != null && (double.IsInfinity(r.BrigadeDays) || longest >= r.BrigadeDays))
            {
                r.Bottleneck = slowest;
                r.Days = longest;
            }
            else
                r.Days = double.IsInfinity(r.BrigadeDays) ? longest : Math.Max(longest, r.BrigadeDays);

            double target = r.Days * (1 - Math.Max(0, Math.Min(0.99, margin)));
            foreach (var m in materials ?? new List<AutoMaterial>())
            {
                if (m == null || string.IsNullOrEmpty(m.Name)) continue;
                int free = Math.Max(0, m.FreeSteps);
                int flow;
                if (!(m.NeedT > 0) || !(m.StepKg > 0))
                    flow = 0;
                else if (m.Name == r.Bottleneck || double.IsInfinity(r.Days) || !(target > 0))
                    flow = free;
                else
                {
                    double steps = m.NeedT * 1000 / m.StepKg / target;
                    flow = steps >= free ? free : (int)Math.Min(free, Math.Ceiling(steps - 1e-9));
                }
                r.FlowSteps[m.Name] = flow;
            }
            return r;
        }

        /// <summary>T a day of <paramref name="steps"/> steps of <paramref name="stepKg"/> kg.</summary>
        public static double Tonnes(int steps, double stepKg) => Math.Max(0, steps) * Math.Max(0, stepKg) / 1000;
    }
}
