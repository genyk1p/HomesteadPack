using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Colonies.Core;

namespace Homestead.Training.Core
{
    /// <summary>One who may teach a profession at the base.</summary>
    public sealed class CourseTeacher
    {
        public string Name;
        /// <summary>The real star, with the flights (ТУ5).</summary>
        public int Level;
        public bool Resident;
    }

    /// <summary>One who may learn at the base, for the order of the window (ТУ17).</summary>
    public sealed class CoursePupil
    {
        public string Name;
        /// <summary>The star now, and after the course asked about.</summary>
        public int Level, After;
        public double HalfYears;

        /// <summary>Crew points the course adds: a resident gives them at once, a guest when settled (Br2-8).</summary>
        public int Gain => Math.Max(0, ResidentRules.Points(After) - ResidentRules.Points(Level));
    }

    /// <summary>Stars, teachers, promised wages of the courses at the bases. Pure.</summary>
    public static class CourseRules
    {
        /// <summary>The experience of a star, the game's own steps (TrainingRules.Threshold asks the game).</summary>
        static readonly double[] Xp = { 2, 8, 16, 32, 64 };

        public static double XpOf(int star) => star <= 0 ? 0 : Xp[Math.Min(star, Xp.Length) - 1];

        public static int LevelOf(double xp) => Xp.Count(x => xp >= x - 1e-6);

        /// <summary>ТУ10: the experience after the training up to <paramref name="to"/>, of one trained up to <paramref name="trained"/>: the training's share grows, the flights' stays.</summary>
        public static double XpAfter(double xp, int trained, int to) => xp + Math.Max(0, XpOf(to) - XpOf(trained));

        /// <summary>ТУ10, Cr2-3: the real star after the course — by the sum of the experience, not by the number of the step.</summary>
        public static int LevelAfter(double xp, int trained, int to) => LevelOf(XpAfter(xp, trained, to));

        /// <summary>ТУ5: the weakest of those who teach up to the star; of equals a resident, then by name. Null — nobody.</summary>
        public static CourseTeacher Pick(IEnumerable<CourseTeacher> all, CourseTable table, int to) =>
            all.Where(t => table.CapOf(t.Level) >= to).OrderBy(t => t.Level).ThenByDescending(t => t.Resident).ThenBy(t => t.Name, StringComparer.Ordinal).FirstOrDefault();

        /// <summary>The star of the strongest of them: what may be taught at all; 0 — nothing.</summary>
        public static int Best(IEnumerable<CourseTeacher> all, CourseTable table) => all.Select(t => table.CapOf(t.Level)).DefaultIfEmpty(0).Max();

        /// <summary>ТУ14: the wage a month the course of a resident promises: of the star after it, over the wage now. Never below nothing; a guest's promises nothing.</summary>
        public static double Promised(bool resident, int now, int after, Func<int, double> wage) => resident ? Math.Max(0, wage(after) - wage(now)) : 0;

        /// <summary>ТУ17: who is next: the most points first, then the shortest course, then by name; those the course gives no point — last.</summary>
        public static IEnumerable<CoursePupil> Order(IEnumerable<CoursePupil> all) =>
            all.OrderByDescending(p => p.Gain).ThenBy(p => p.HalfYears).ThenBy(p => p.Name, StringComparer.Ordinal);

        /// <summary>The next step of a course after <paramref name="step"/> was learnt; 0 — it was the last.</summary>
        public static int StepAfter(int step, int to) => step < to ? step + 1 : 0;
    }
}
