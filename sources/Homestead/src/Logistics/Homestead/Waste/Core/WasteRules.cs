using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Waste.Core
{
    /// <summary>
    /// The waste rules (stage 6, Е4; ECONOMY_draft.txt section 20) — Economy/Waste.cfg, generated from waste_out.csv by
    /// tools/gen_economy.py. A repository or the reprocessing of spent fuel offers a free intake: an abstract stream of the depot
    /// its module provides (like Power). A station whose recipe gives a waste takes that intake when it joins:
    /// <list type="bullet">
    /// <item>a repository's intake (<see cref="Intake"/>): a hot waste takes <c>units</c> heat units a step (the heat of a step of
    /// the coolest waste is one), activated metal its own steps;</item>
    /// <item>the reprocessing's intake: the spent fuel step for step; it gives the useful share back (rounded down: no fuel from
    /// nothing) and the waste share (rounded up: no waste lost), which then goes the same way as any waste.</item>
    /// </list>
    /// </summary>
    public sealed class WasteRules
    {
        public sealed class Intake
        {
            public string Name;
            /// <summary>Waste resource -> intake units a step.</summary>
            public readonly Dictionary<string, int> Units = new Dictionary<string, int>();
        }

        public readonly List<Intake> Intakes = new List<Intake>();
        /// <summary>The reprocessing: its intake stream, its input (spent fuel), the useful output and the waste output with their
        /// shares of the input's steps.</summary>
        public string ReprocessIntake, ReprocessInput, Useful, ReprocessWaste;
        public double UsefulShare, WasteShare;

        /// <summary>Every waste the rules know (an intake takes it, or the reprocessing).</summary>
        public IEnumerable<string> Wastes => Intakes.SelectMany(i => i.Units.Keys).Concat(new[] { ReprocessInput, ReprocessWaste })
            .Where(n => !string.IsNullOrEmpty(n)).Distinct();

        public bool IsWaste(string resource) => resource != null && Wastes.Contains(resource);

        /// <summary>The names of the intake streams (repositories' and the reprocessing's).</summary>
        public IEnumerable<string> IntakeNames => Intakes.Select(i => i.Name).Concat(new[] { ReprocessIntake })
            .Where(n => !string.IsNullOrEmpty(n));

        /// <summary>The repository that takes <paramref name="waste"/>, or null.</summary>
        public Intake IntakeOf(string waste) => Intakes.FirstOrDefault(i => i.Units.ContainsKey(waste));

        /// <summary>Steps of the useful output for <paramref name="steps"/> of spent fuel reprocessed: rounded down.</summary>
        public int UsefulOf(int steps) => (int)Math.Floor(steps * UsefulShare + 1e-9);

        /// <summary>Steps of the waste the reprocessing leaves of <paramref name="steps"/> of spent fuel: rounded up.</summary>
        public int WasteOf(int steps) => (int)Math.Ceiling(steps * WasteShare - 1e-9);

        /// <summary>What is wrong with the rules (null — nothing): every waste has a way, no name twice, shares in (0, 1].</summary>
        public string Check()
        {
            if (Intakes.Count == 0)
                return "no INTAKE";
            foreach (var i in Intakes)
            {
                if (string.IsNullOrEmpty(i.Name))
                    return "an INTAKE without a name";
                if (i.Units.Count == 0 || i.Units.Values.Any(u => u < 1))
                    return $"INTAKE {i.Name}: no WASTE, or units below 1";
            }
            var names = IntakeNames.ToList();
            if (names.Distinct().Count() != names.Count)
                return "an intake name twice";
            var taken = Intakes.SelectMany(i => i.Units.Keys).ToList();
            if (taken.Distinct().Count() != taken.Count)
                return "a waste in two repositories";
            if (string.IsNullOrEmpty(ReprocessIntake) || string.IsNullOrEmpty(ReprocessInput) || string.IsNullOrEmpty(Useful)
                || string.IsNullOrEmpty(ReprocessWaste))
                return "REPROCESSING: intake, input, useful, waste — all needed";
            if (!(UsefulShare > 0 && UsefulShare <= 1) || !(WasteShare > 0 && WasteShare <= 1) || UsefulShare + WasteShare > 1 + 1e-9)
                return $"REPROCESSING: shares {UsefulShare} + {WasteShare}";
            if (IntakeOf(ReprocessWaste) == null)
                return $"REPROCESSING: its waste {ReprocessWaste} has no repository";
            if (IntakeOf(ReprocessInput) == null)
                return $"REPROCESSING: its input {ReprocessInput} has no repository (no other way when none reprocesses)";
            return null;
        }
    }
}
