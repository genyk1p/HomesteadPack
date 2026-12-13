using System;
using System.Collections.Generic;

namespace Homestead.Yard.Core
{
    /// <summary>
    /// The shipyard of an orbital node (todo/shipyard-roster-tz.md, Y-1; tools/wolf_economy/economy/rules_roster.txt): its dry
    /// mass limit (РС36), the readiness of a ship in the node's queue (РС7, careerlog КЛВ2) and the term of a material's reserve
    /// (РС9). Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class YardRules
    {
        /// <summary>РС36: the node's limit, t — modules deployed × t a module (balance.toml [yard] limit_t_per_module, 60).
        /// The depot holds it as the Incoming of the stream ShipyardMass (1 = 1 t), so this is only for the window's words.</summary>
        public static double Limit(int modules, double perModuleT) => Math.Max(0, modules) * Math.Max(0, perModuleT);

        /// <summary>
        /// РС36: does a ship of <paramref name="dryT"/> (dry, with the items in its containers) fit under the node's limit
        /// <paramref name="limitT"/>? Not — <paramref name="shortT"/> is what is missing and <paramref name="modulesMore"/> how many
        /// more modules of <paramref name="perModuleT"/> make it fit (moon_crew_1, 186 t, at one module of 60 t: 126 t, 3 more).
        /// </summary>
        public static bool Fits(double dryT, double limitT, double perModuleT, out double shortT, out int modulesMore)
        {
            shortT = Math.Max(0, dryT - Math.Max(0, limitT));
            modulesMore = 0;
            if (shortT <= 1e-9)
            {
                shortT = 0;
                return true;
            }
            modulesMore = perModuleT > 0 ? (int)Math.Ceiling(shortT / perModuleT - 1e-9) : int.MaxValue;
            return false;
        }

        /// <summary>РС7: the smallest share of a material gathered, 0–1 (a material needing nothing — 1; no materials — 1).</summary>
        public static double MinShare(IEnumerable<KeyValuePair<double, double>> gatheredAndNeed)
        {
            double min = 1;
            if (gatheredAndNeed == null) return min;
            foreach (var p in gatheredAndNeed)
            {
                double need = p.Value;
                if (!(need > 0)) continue;
                min = Math.Min(min, Math.Max(0, p.Key) / need);
            }
            return Math.Max(0, Math.Min(1, min));
        }

        /// <summary>
        /// РС7, РС37: may the ship's work go on now? While the work done is below the whole work × the smallest share of a
        /// material gathered (the materials lag — the points go to the next work) and the node's limit is not below its dry
        /// mass (a module lost: the ship stands, its materials still gather). Done — no.
        /// </summary>
        public static bool CanRun(double workDone, double workTotal, double minShare, double dryT, double limitT) =>
            workTotal > 0 && workDone < workTotal - 1e-9 && workDone < workTotal * Math.Max(0, Math.Min(1, minShare)) - 1e-9
            && dryT <= limitT + 1e-9;

        /// <summary>РС7: how far the ship is built, 0–1: the work done of the whole (not the mass gathered).</summary>
        public static double Progress(double workDone, double workTotal) =>
            workTotal > 0 ? Math.Max(0, Math.Min(1, workDone / workTotal)) : 1;

        /// <summary>РС9: the days a material's reserve of <paramref name="flowT"/> t a day takes to gather
        /// <paramref name="needT"/> t (infinity at no flow, 0 at no need).</summary>
        public static double ReserveDays(double needT, double flowT) =>
            !(needT > 0) ? 0 : flowT > 0 ? needT / flowT : double.PositiveInfinity;
    }
}
