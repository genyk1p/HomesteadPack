using System;

namespace Homestead.Bases.Core
{
    /// <summary>
    /// Share of a biome covered by a scan (roadmap item 2, decided 2026-11-01): SCANsat keeps coverage on a 1°×1°
    /// grid (360 × 180 cells); take the cells whose centre lies in the biome, weighted by area (cos of latitude),
    /// and count the covered ones. Small biomes have few cells, so the check is coarser there, but it works.
    /// </summary>
    public static class BiomeCoverage
    {
        public const int LON_CELLS = 360;
        public const int LAT_CELLS = 180;

        /// <summary>Centre of a cell: longitude -179.5 .. 179.5, latitude -89.5 .. 89.5.</summary>
        public static double CellLongitude(int lonIndex) => lonIndex - 180 + 0.5;
        public static double CellLatitude(int latIndex) => latIndex - 90 + 0.5;

        /// <summary>Biome name at every cell centre, [lon, lat].</summary>
        public static string[,] BiomeGrid(Func<double, double, string> biomeAt)
        {
            var grid = new string[LON_CELLS, LAT_CELLS];
            for (var x = 0; x < LON_CELLS; x++)
                for (var y = 0; y < LAT_CELLS; y++)
                    grid[x, y] = biomeAt(CellLatitude(y), CellLongitude(x));
            return grid;
        }

        /// <summary>
        /// Covered share of the biome, 0..1, and the number of its cells. A biome that no cell centre falls into
        /// (tiny) is judged by the cell of the base itself: covered = 1, not covered = 0.
        /// </summary>
        public static double Share(string[,] biomes, string biome, Func<double, double, bool> covered,
            double baseLatitude, double baseLongitude, out int cells)
        {
            const double toRad = Math.PI / 180d;
            double total = 0, done = 0;
            cells = 0;
            for (var x = 0; x < LON_CELLS; x++)
            {
                for (var y = 0; y < LAT_CELLS; y++)
                {
                    if (biomes[x, y] != biome)
                        continue;
                    var lat = CellLatitude(y);
                    var weight = Math.Cos(lat * toRad);
                    cells++;
                    total += weight;
                    if (covered(lat, CellLongitude(x)))
                        done += weight;
                }
            }
            if (cells == 0)
                return covered(baseLatitude, baseLongitude) ? 1d : 0d;
            return total > 0 ? done / total : 0d;
        }

        /// <summary>
        /// The covered share of every biome of the grid at once, 0..1, weighted as <see cref="Share"/> (one pass over the grid, one
        /// call of <paramref name="covered"/> a cell — the prospecting tab shows all the biomes of a body). Only biomes with a cell.
        /// </summary>
        public static System.Collections.Generic.Dictionary<string, double> Shares(string[,] biomes, Func<double, double, bool> covered)
        {
            const double toRad = Math.PI / 180d;
            var total = new System.Collections.Generic.Dictionary<string, double>(StringComparer.Ordinal);
            var done = new System.Collections.Generic.Dictionary<string, double>(StringComparer.Ordinal);
            for (var x = 0; x < LON_CELLS; x++)
            {
                for (var y = 0; y < LAT_CELLS; y++)
                {
                    var biome = biomes[x, y];
                    if (string.IsNullOrEmpty(biome))
                        continue;
                    var lat = CellLatitude(y);
                    var weight = Math.Cos(lat * toRad);
                    total.TryGetValue(biome, out var t);
                    total[biome] = t + weight;
                    if (covered(lat, CellLongitude(x)))
                    {
                        done.TryGetValue(biome, out var d);
                        done[biome] = d + weight;
                    }
                }
            }
            var shares = new System.Collections.Generic.Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var kv in total)
            {
                done.TryGetValue(kv.Key, out var d);
                shares[kv.Key] = kv.Value > 0 ? d / kv.Value : 0d;
            }
            return shares;
        }
    }
}
