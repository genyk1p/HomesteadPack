using System;
using System.Globalization;

// The rules of the checklist without KSP or Unity types (tests: tests/ScanChecklist.Tests). The task:
// todo/scan-checklist-tz.md, item 4.
namespace ScanChecklist.Core
{
    /// <summary>What a scan's row shows.</summary>
    public enum Verdict
    {
        /// <summary>SCANsat has the whole body by this scan: nothing to check, no mark.</summary>
        Full,
        /// <summary>Not all of it, but no part with this scan is unlocked yet: nothing to put on, no mark.</summary>
        NotUnlocked,
        /// <summary>Not all of it, a scanner is unlocked and the vessel carries one: green tick.</summary>
        OnBoard,
        /// <summary>Not all of it, a scanner is unlocked and the vessel has none: red cross.</summary>
        Missing,
    }

    /// <summary>The scan types of SCANsat 21.1 (SCANsat.SCAN_Data.SCANtype, a short of flags) the window lists, in its order.</summary>
    public static class ScanTypes
    {
        public const int AltimetryLoRes = 1, AltimetryHiRes = 2, VisualLoRes = 4, Biome = 8, Anomaly = 16, AnomalyDetail = 32,
            VisualHiRes = 64, ResourceLoRes = 128, ResourceHiRes = 256;

        /// <summary>Rows of the window: altimetry, images, biomes, anomalies, resources — low resolution before high.</summary>
        public static readonly int[] Rows =
        {
            AltimetryLoRes, AltimetryHiRes, VisualLoRes, VisualHiRes, Biome, Anomaly, AnomalyDetail, ResourceLoRes, ResourceHiRes,
        };

        /// <summary>The SCANtype name of a row (also the end of its localization key, #ScanChecklist_Type_…).</summary>
        public static string Name(int type)
        {
            switch (type)
            {
                case AltimetryLoRes: return "AltimetryLoRes";
                case AltimetryHiRes: return "AltimetryHiRes";
                case VisualLoRes: return "VisualLoRes";
                case Biome: return "Biome";
                case Anomaly: return "Anomaly";
                case AnomalyDetail: return "AnomalyDetail";
                case VisualHiRes: return "VisualHiRes";
                case ResourceLoRes: return "ResourceLoRes";
                case ResourceHiRes: return "ResourceHiRes";
                default: return null;
            }
        }
    }

    public static class Checklist
    {
        /// <summary>
        /// The verdict of a row. <paramref name="coverage"/> is SCANsat's own percentage (SCANUtil.GetCoverage): exactly 100
        /// only when no cell is left, at most 99.9 otherwise (SCANUtil.getCoveragePercentage) — so «full» is «not below 100»,
        /// never a rounded 99.6. NaN — not known (no snapshot of SCANsat): counted as not full, the marks still remind.
        /// </summary>
        public static Verdict Judge(double coverage, bool unlocked, bool onBoard)
        {
            if (!double.IsNaN(coverage) && coverage >= 100) return Verdict.Full;
            if (!unlocked) return Verdict.NotUnlocked;
            return onBoard ? Verdict.OnBoard : Verdict.Missing;
        }

        /// <summary>
        /// The coverage as the window writes it, without « %»: one decimal cut down, not rounded — 99.96 would round to
        /// «100,0» and read as done; 100 is «100». Null for NaN (the window shows «нет данных»).
        /// </summary>
        public static string Percent(double coverage, bool comma)
        {
            if (double.IsNaN(coverage) || double.IsInfinity(coverage)) return null;
            if (coverage >= 100) return "100";
            double cut = Math.Floor(Math.Max(0, coverage) * 10) / 10;
            string s = cut.ToString("0.0", CultureInfo.InvariantCulture);
            return comma ? s.Replace('.', ',') : s;
        }

        /// <summary>An altitude of a scanner (its cfg's min_alt / max_alt / best_alt, metres) in km: whole from 10 km,
        /// thousands split by a no-break space (as the Homestead windows: «1 125»), one decimal below 10 km when there is one
        /// (R-3B starts at 7,5 km), the decimal mark a comma when <paramref name="comma"/>.</summary>
        public static string Km(double metres, bool comma)
        {
            if (double.IsNaN(metres) || double.IsInfinity(metres)) return "?";   // the module has no such field
            double km = metres / 1000;
            if (km < 10 && Math.Abs(km - Math.Round(km)) > 1e-9)
            {
                string d = (Math.Round(km * 10) / 10).ToString("0.0", CultureInfo.InvariantCulture);
                return comma ? d.Replace('.', ',') : d;
            }
            return Math.Round(km).ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ');
        }
    }
}
