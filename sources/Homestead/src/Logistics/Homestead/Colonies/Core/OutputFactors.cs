using System;
using System.Collections.Generic;
using System.Globalization;

namespace Homestead.Colonies.Core
{
    /// <summary>
    /// Chem 4.1 (ХВ7, R5A-8) and ВЭ2 (в): the outputs of a recipe × a factor of the body it works on — He-3 from regolith: the
    /// body's sunlight, × k at k ≥ 1 (ceiling 2.5), × k² below (the model's solar_night_out.csv he3_factor, the rows with a vein
    /// — Д-chem-23, ВЭ-К4; tools/gen_economy.py writes them into Homestead_RecipeOption.OutputFactors). The module joins the depot with a scaled copy of its recipe
    /// (Homestead_ConverterModule.ConnectToDepot); the part's own recipe stays as it is. Pure.
    /// </summary>
    public static class OutputFactors
    {
        /// <summary>«Body:factor,…» -> body -> factor; null — some pair is not «name:number ≥ 0», or a body is twice (the whole
        /// field is refused rather than half read). Empty text — an empty table.</summary>
        public static Dictionary<string, double> Parse(string text)
        {
            var table = new Dictionary<string, double>();
            if (string.IsNullOrEmpty(text))
                return table;
            foreach (var pair in text.Split(','))
            {
                var p = pair.Split(':');
                if (p.Length != 2)
                    return null;
                var body = p[0].Trim();
                if (body.Length == 0 || table.ContainsKey(body)
                    || !double.TryParse(p[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var k)
                    || double.IsNaN(k) || double.IsInfinity(k) || k < 0)
                    return null;
                table[body] = k;
            }
            return table;
        }

        /// <summary>Below a whole step by less than this, a product is that step: q × k in doubles may miss an exact whole by a
        /// trifle (the model's own floor, econ.py units_out, adds the same).</summary>
        const double FloorTolerance = 1e-6;

        /// <summary>A copy of <paramref name="outputs"/>, each × <paramref name="factor"/>, rounded down to a whole step — as every
        /// output of the model (R3A-9: a recipe gives no more than its physics; Д-chem-23: Moho ×2.5 of 873 = 2 182), at most
        /// int.MaxValue. An output that falls below one step on this body is left out (Д-chem-23: LqdNitrogen on Dres and Edna);
        /// the generator checks the factors leave the main output at least one step.</summary>
        public static Dictionary<string, int> Scale(IDictionary<string, int> outputs, double factor)
        {
            var scaled = new Dictionary<string, int>();
            if (outputs == null)
                return scaled;
            foreach (var o in outputs)
            {
                var v = Math.Floor(o.Value * factor + FloorTolerance);
                if (v < 1)
                    continue;
                scaled[o.Key] = v >= int.MaxValue ? int.MaxValue : (int)v;
            }
            return scaled;
        }

        /// <summary>The output a recipe exists for that <see cref="Scale"/> left out: the resource of a vein it takes (LqdHe3 of
        /// LqdHe3Vein) — Д-chem-23: «отказывать, только если 0 у гелия-3», the by-products may vanish. Without such an output,
        /// any output: a recipe left with none only eats. Null — nothing lost that matters.</summary>
        public static string LostMainOutput(IEnumerable<string> inputs, IDictionary<string, int> outputs,
                                            IDictionary<string, int> scaled)
        {
            const string vein = "Vein";
            if (outputs == null || outputs.Count == 0)
                return null;
            if (inputs != null)
                foreach (var input in inputs)
                {
                    if (input == null || !input.EndsWith(vein, StringComparison.Ordinal))
                        continue;
                    var main = input.Substring(0, input.Length - vein.Length);
                    if (outputs.ContainsKey(main) && (scaled == null || !scaled.ContainsKey(main)))
                        return main;
                }
            if (scaled == null || scaled.Count == 0)
                foreach (var o in outputs)
                    return o.Key;
            return null;
        }
    }
}
