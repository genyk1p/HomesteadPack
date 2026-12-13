using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Colonies.Core;

namespace Homestead.Construction.Core
{
    /// <summary>A profession the brigade needs and its points (Р13).</summary>
    public sealed class CrewNeed
    {
        public string Trait;
        public int Points;
    }

    /// <summary>A kerbal on a seat of the brigade's module: his profession and stars.</summary>
    public struct SeatedKerbal
    {
        public string Trait;
        public int Level;

        public SeatedKerbal(string trait, int level)
        {
            Trait = trait;
            Level = level;
        }
    }

    /// <summary>
    /// The crew rule of the construction brigade (ECONOMY_draft.txt 24.3, Р13–Р15): the module needs points of each profession
    /// (mechanic 2, technician 2, engineer 1, quartermaster 1, pilot 1 — the part's <c>crewNeeds</c>, from the model); a kerbal
    /// gives his points (ResidentRules.Points: 0★ = 1, L★ = 2L) to his own profession only — one kerbal, one seat, one role.
    /// Only the kerbals on the seats of this module count (Р14): the caller gives exactly those. Extra kerbals of other
    /// professions (a crane operator, Р14) neither help nor hinder. The output is fixed (Р15): stars cut the kerbals, not add CP.
    /// </summary>
    public static class BrigadeRules
    {
        /// <summary>«Mechanic 2 Technician 2 …» — pairs of a trait and its points. Null with <paramref name="error"/> when it does
        /// not read (odd count, a number not whole or not positive, a trait twice): the module then refuses to connect.</summary>
        public static List<CrewNeed> ParseNeeds(string text, out string error)
        {
            error = null;
            var tokens = (text ?? "").Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0 || tokens.Length % 2 != 0)
            {
                error = $"«{text}»: not pairs of a profession and its points";
                return null;
            }
            var list = new List<CrewNeed>();
            for (int i = 0; i < tokens.Length; i += 2)
            {
                if (!int.TryParse(tokens[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int points) || points <= 0)
                {
                    error = $"«{text}»: the points of {tokens[i]} «{tokens[i + 1]}» are not a whole number above 0";
                    return null;
                }
                if (list.Any(n => n.Trait == tokens[i]))
                {
                    error = $"«{text}»: {tokens[i]} twice";
                    return null;
                }
                list.Add(new CrewNeed { Trait = tokens[i], Points = points });
            }
            return list;
        }

        /// <summary>The points the seated kerbals give each needed profession.</summary>
        public static Dictionary<string, int> Points(IEnumerable<CrewNeed> needs, IEnumerable<SeatedKerbal> seated)
        {
            var have = needs.ToDictionary(n => n.Trait, n => 0, StringComparer.Ordinal);
            foreach (var k in seated ?? Enumerable.Empty<SeatedKerbal>())
                if (k.Trait != null && have.ContainsKey(k.Trait))
                    have[k.Trait] += ResidentRules.Points(k.Level);
            return have;
        }

        /// <summary>The professions the seated kerbals do not cover, each with the points missing; empty — the brigade is whole.</summary>
        public static List<CrewNeed> Shortfall(IEnumerable<CrewNeed> needs, IEnumerable<SeatedKerbal> seated)
        {
            var list = needs.ToList();
            var have = Points(list, seated);
            return list.Where(n => have[n.Trait] < n.Points)
                       .Select(n => new CrewNeed { Trait = n.Trait, Points = n.Points - have[n.Trait] }).ToList();
        }
    }
}
