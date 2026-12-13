using System;
using System.Collections.Generic;
using System.Linq;

// Pure logic of the SCANsat survey milestones (todo/scan-milestones-tz.md, СВ-2; rules — tools/wolf_economy/economy/rules_scan.txt
// СК8–СК11). No KSP or Unity types here: compiled into Homestead.Tests too and tested without the game.
namespace Homestead.Milestones.Core
{
    /// <summary>A body's milestone: «map» (AltimetryHiRes + Biome) or «resources» (ResourceHiRes).</summary>
    public enum MilestoneKind { Map, Resources }

    /// <summary>A milestone that may be taken: the body (CelestialBody.name), its kind, the coverage of each of its scans, %.</summary>
    public sealed class MilestoneCandidate
    {
        public string Body;
        public MilestoneKind Kind;
        public double[] Coverages;
    }

    public static class MilestoneMath
    {
        /// <summary>SCANtype bits of the milestones (SCANsat SCANtype; the same as the base admission, Bases/ScanGate.cs).</summary>
        public const int AltimetryHiRes = 2, Biome = 8, ResourceHiRes = 256;

        /// <summary>The scans of a milestone (the model's map_scans / resources_scans).</summary>
        public static int[] Scans(MilestoneKind kind) =>
            kind == MilestoneKind.Map ? new[] { AltimetryHiRes, Biome } : new[] { ResourceHiRes };

        /// <summary>Points of a milestone: points per unit of the body's recoveryValue × the recoveryValue (СК9).</summary>
        public static double Points(double recoveryValue, double pointsPerRv) => pointsPerRv * recoveryValue;

        /// <summary>Every scan of the milestone covers at least the threshold, each on its own (СК8).</summary>
        public static bool Reached(IReadOnlyList<double> coverages, double threshold) =>
            coverages != null && coverages.Count > 0 && coverages.All(c => c >= threshold);

        /// <summary>N of «N % to go»: ceil(threshold − the lowest coverage) while the lowest is under the threshold (then N ≥ 1);
        /// null when every scan has reached it — the state «covered, counting now», not «0 % to go».</summary>
        public static int? Left(IReadOnlyList<double> coverages, double threshold)
        {
            double low = coverages == null || coverages.Count == 0 ? 0 : coverages.Min();
            if (low >= threshold) return null;
            return Math.Max(1, (int)Math.Ceiling(threshold - low));
        }

        /// <summary>
        /// Can the milestone's scans cover this body at all (СК11, a label — a covered milestone counts anyway): for each of its
        /// scans the top of the atmosphere must be under min(the highest max_alt of the scanners of that scan, SOI − radius)
        /// (the top of a scanner's window, SCANcontroller.cs:2489, :2416). A scan no scanner has — unavailable. No scanners
        /// found at all (<paramref name="maxAltByScan"/> empty: SCANsat changed) — everything available, the label not counted.
        /// </summary>
        public static bool Available(double atmosphereTop, double soiMinusRadius, IReadOnlyDictionary<int, double> maxAltByScan,
            IEnumerable<int> scans)
        {
            if (maxAltByScan == null || maxAltByScan.Count == 0) return true;
            foreach (int scan in scans)
            {
                if (!maxAltByScan.TryGetValue(scan, out double top)) return false;
                if (!(atmosphereTop < Math.Min(top, soiMinusRadius))) return false;
            }
            return true;
        }

        /// <summary>The milestones to take in this check: not taken yet (<paramref name="taken"/> says) and reached, in the order of
        /// the candidates (the bodies' order); a milestone taken once is never returned again.</summary>
        public static List<MilestoneCandidate> Due(Func<string, MilestoneKind, bool> taken, IEnumerable<MilestoneCandidate> candidates,
            double threshold) =>
            candidates.Where(c => c != null && !taken(c.Body, c.Kind) && Reached(c.Coverages, threshold)).ToList();

        /// <summary>The milestone's name in the save and the career log: «map», «resources».</summary>
        public static string Name(MilestoneKind kind) => kind == MilestoneKind.Map ? "map" : "resources";

        public static bool TryParse(string name, out MilestoneKind kind)
        {
            kind = name == "resources" ? MilestoneKind.Resources : MilestoneKind.Map;
            return name == "map" || name == "resources";
        }
    }
}
