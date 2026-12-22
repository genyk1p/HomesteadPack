using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Prospect.Core
{
    /// <summary>
    /// How a body's map veins run over each biome (todo/homestead-scan-deposits.md, Э1): the veins a survey would measure at the
    /// centre of every 1° cell, gathered by the cell's biome — the least and the largest of each resource there. A first survey
    /// anywhere in the biome measures its vein at its own point, so the truth of a biome is this spread, not one number. A cell
    /// without a resource counts as zero of it.
    /// </summary>
    public sealed class VeinSpread
    {
        sealed class Stat
        {
            public int Min = int.MaxValue, Max, Cells;
        }

        readonly Dictionary<string, int> cells = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Dictionary<string, Dictionary<string, Stat>> stats = new Dictionary<string, Dictionary<string, Stat>>(StringComparer.Ordinal);
        readonly Dictionary<string, int> bodyMax = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>One cell of <paramref name="biome"/>: the veins measured at its centre, steps a day by resource (zeros may be
        /// left out).</summary>
        public void AddCell(string biome, IEnumerable<KeyValuePair<string, int>> veins)
        {
            if (string.IsNullOrEmpty(biome)) return;
            cells.TryGetValue(biome, out int n);
            cells[biome] = n + 1;
            if (!stats.TryGetValue(biome, out var byResource))
                stats[biome] = byResource = new Dictionary<string, Stat>(StringComparer.Ordinal);
            if (veins == null) return;
            foreach (var v in veins)
            {
                if (v.Value <= 0) continue;
                if (!byResource.TryGetValue(v.Key, out var s))
                    byResource[v.Key] = s = new Stat();
                s.Cells++;
                if (v.Value < s.Min) s.Min = v.Value;
                if (v.Value > s.Max) s.Max = v.Value;
                bodyMax.TryGetValue(v.Key, out int m);
                if (v.Value > m) bodyMax[v.Key] = v.Value;
            }
        }

        /// <summary>The biomes counted, by name.</summary>
        public IEnumerable<string> Biomes => cells.Keys.OrderBy(b => b, StringComparer.Ordinal);

        /// <summary>The resources found anywhere on the body, by name.</summary>
        public IEnumerable<string> Resources => bodyMax.Keys.OrderBy(r => r, StringComparer.Ordinal);

        /// <summary>The cells of a biome counted.</summary>
        public int CellsOf(string biome) => cells.TryGetValue(biome ?? "", out int n) ? n : 0;

        /// <summary>The largest vein of a resource on the whole body; 0 — none anywhere.</summary>
        public int BodyMax(string resource) => bodyMax.TryGetValue(resource ?? "", out int m) ? m : 0;

        /// <summary>The least and the largest vein of a resource over the biome's cells; a cell without it is a zero. False — the
        /// biome was not counted (then 0, 0).</summary>
        public bool TryGet(string biome, string resource, out int min, out int max)
        {
            min = max = 0;
            if (!cells.TryGetValue(biome ?? "", out int n) || n == 0) return false;
            if (stats.TryGetValue(biome, out var byResource) && byResource.TryGetValue(resource ?? "", out var s))
            {
                max = s.Max;
                min = s.Cells < n ? 0 : s.Min;
            }
            return true;
        }
    }
}
