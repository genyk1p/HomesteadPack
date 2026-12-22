using System;
using System.Collections.Generic;
using System.Globalization;

namespace Homestead.Prospect.Core
{
    /// <summary>What SCANsat has of a biome's resources (todo/homestead-scan-deposits.md): nothing enough, the M700's low resolution
    /// (SCANtype 128), the narrow-band high resolution (256). <see cref="Hi"/> also stands for «known roughly» — the home world, no
    /// SCANsat, the scan admission off (Э3, Э4).</summary>
    public enum ScanLevel { None = 0, Lo = 1, Hi = 2 }

    /// <summary>A shown range of a vein, steps a day; Low ≤ the truth ≤ High.</summary>
    public struct VeinRange
    {
        public int Low, High;

        public VeinRange(int low, int high)
        {
            Low = low;
            High = high;
        }

        public bool Contains(int steps) => steps >= Low && steps <= High;
        public bool Inside(VeinRange outer) => Low >= outer.Low && High <= outer.High;
        public override string ToString() => Low + "-" + High;
    }

    /// <summary>
    /// The shares of the ranges (GameData/Homestead/Prospect.cfg, HOMESTEAD_PROSPECT; changed without a rebuild). The narrow (Hi)
    /// range of a biome whose veins run from Tmin to Tmax is Tmin × (1 - a) .. Tmax × (1 + b), a and b drawn apart from each other
    /// within [HiMin; HiMax]. The wide (Lo) one is the narrow one widened again by shares drawn apart from the truth, so that all in
    /// all its ends lie LoMin..LoMax away from Tmin and Tmax; a player who saw both learns nothing the narrow one alone does not
    /// tell (the TZ: «пара показаний не даёт больше, чем Hi один»). «Small» — the top of a biome with no or little vein: at least
    /// the body's largest vein of the resource times a share drawn within [SmallMin; SmallMax] (a zero must not read as an exact
    /// zero), widened for Lo as the rest.
    /// </summary>
    public sealed class ProspectSettings
    {
        public double LoMin = 0.20, LoMax = 0.50, HiMin = 0.05, HiMax = 0.15;
        public double SmallMin = 0.02, SmallMax = 0.05;

        /// <summary>Milliseconds a frame the count of a body's veins may take while the tab is shown.</summary>
        public double FrameMs = 8;

        /// <summary>The least share and the least spread of a band: a zero share would show the truth as an end, one share for a
        /// whole band would put the truth in the middle of the range.</summary>
        public const double Floor = 0.01, Gap = 0.02, Top = 0.95;

        /// <summary>
        /// Puts the shares in order and says what it changed (for KSP.log): each within Floor..Top; HiMax at least HiMin + Gap; LoMin
        /// not below HiMax (the wide band starts where the narrow one ends); LoMax at least LoMin + Gap; the same Gap in Small;
        /// FrameMs within 1..50. Empty — nothing changed.
        /// </summary>
        public List<string> Normalize()
        {
            var fixes = new List<string>();
            HiMin = Within("hiMin", HiMin, Floor, Top - 3 * Gap, fixes);
            HiMax = Within("hiMax", HiMax, HiMin + Gap, Top - 2 * Gap, fixes);
            LoMin = Within("loMin", LoMin, HiMax, Top - Gap, fixes);
            LoMax = Within("loMax", LoMax, LoMin + Gap, Top, fixes);
            SmallMin = Within("smallMin", SmallMin, Floor, Top - Gap, fixes);
            SmallMax = Within("smallMax", SmallMax, SmallMin + Gap, Top, fixes);
            if (double.IsNaN(FrameMs) || FrameMs < 1 || FrameMs > 50)
            {
                var was = FrameMs;
                FrameMs = double.IsNaN(FrameMs) ? 8 : Math.Max(1, Math.Min(50, FrameMs));
                fixes.Add($"frameMs {Num(was)}: {Num(FrameMs)}");
            }
            return fixes;
        }

        static double Within(string name, double v, double min, double max, List<string> fixes)
        {
            if (!double.IsNaN(v) && v >= min - 1e-12 && v <= max + 1e-12) return v;
            double to = double.IsNaN(v) || v < min ? min : max;
            fixes.Add($"{name} {Num(v)} out of {Num(min)}..{Num(max)}: {Num(to)}");
            return to;
        }

        static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The range of a vein a scan shows (todo/homestead-scan-deposits.md, «Диапазон» and its three traps): not the truth, not its
    /// middle — the ends move apart from each other by chance, the same chance every time it is shown (from the game's seed, the body,
    /// the biome and the resource; nothing in the save), and an empty biome shows «0 – a little». The wide range is the narrow one
    /// widened by chance that does not depend on the truth, so it always holds the narrow one and adds nothing to it.
    /// </summary>
    public static class ProspectRange
    {
        /// <summary>FNV-1a over the UTF-16 code units, then a mix (murmur's finaliser): the same on every machine and run, unlike
        /// string.GetHashCode.</summary>
        public static uint Hash(string text)
        {
            uint h = 2166136261;
            foreach (char c in text ?? "")
            {
                h ^= (byte)c;
                h *= 16777619;
                h ^= (byte)(c >> 8);
                h *= 16777619;
            }
            h ^= h >> 16;
            h *= 0x85ebca6b;
            h ^= h >> 13;
            h *= 0xc2b2ae35;
            h ^= h >> 16;
            return h;
        }

        /// <summary>A number in [0; 1) fixed by the game's seed, the place, the resource and the draw («low», «high», «small» —
        /// the narrow range's; «wideLow», «wideHigh» — the widening of the wide one).</summary>
        public static double Unit(int gameSeed, string body, string biome, string resource, string draw) =>
            Hash(gameSeed.ToString(CultureInfo.InvariantCulture) + "|" + body + "|" + biome + "|" + resource + "|" + draw) / 4294967296d;

        /// <summary>
        /// The range of a biome whose vein of <paramref name="resource"/> runs from <paramref name="min"/> to <paramref name="max"/>
        /// steps a day over its points; <paramref name="bodyMax"/> — the largest vein of it on the whole body (the «little» of an
        /// empty biome is a share of it). Ends rounded outwards to a whole step; the top at least 1, at most int.MaxValue.
        /// </summary>
        public static VeinRange Of(int min, int max, int bodyMax, ScanLevel level, ProspectSettings s,
            int gameSeed, string body, string biome, string resource)
        {
            if (level == ScanLevel.None) throw new ArgumentException("no range without a scan", nameof(level));
            if (min < 0 || max < min) throw new ArgumentException($"bad spread {min}..{max}");
            double a = Between(s.HiMin, s.HiMax, Unit(gameSeed, body, biome, resource, "low"));
            double b = Between(s.HiMin, s.HiMax, Unit(gameSeed, body, biome, resource, "high"));
            double z = Between(s.SmallMin, s.SmallMax, Unit(gameSeed, body, biome, resource, "small"));
            double low = min * (1 - a);
            double high = Math.Max(1, Math.Max(max * (1 + b), Math.Max(bodyMax, max) * z));
            if (level == ScanLevel.Lo)
            {
                // 1 - (1 - a)(1 - c) runs over LoMin..LoMax when a runs over HiMin..HiMax and c over these; the same for the top
                double c = Between(Math.Max(0, 1 - (1 - s.LoMin) / (1 - s.HiMin)), Math.Max(0, 1 - (1 - s.LoMax) / (1 - s.HiMax)),
                    Unit(gameSeed, body, biome, resource, "wideLow"));
                double d = Between(Math.Max(0, (1 + s.LoMin) / (1 + s.HiMin) - 1), Math.Max(0, (1 + s.LoMax) / (1 + s.HiMax) - 1),
                    Unit(gameSeed, body, biome, resource, "wideHigh"));
                low *= 1 - c;
                high *= 1 + d;
            }
            int lowEnd = (int)Math.Floor(low + 1e-9);
            int highEnd = (int)Math.Min(int.MaxValue, Math.Ceiling(high - 1e-9));
            return new VeinRange(Math.Max(0, Math.Min(lowEnd, min)), Math.Max(highEnd, max));
        }

        static double Between(double from, double to, double unit) => from + (to - from) * unit;
    }
}
