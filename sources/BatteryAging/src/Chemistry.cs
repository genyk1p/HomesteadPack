using System.Collections.Generic;
using System.Linq;
using KSP.Localization;

namespace BatteryAging
{
    /// <summary>
    /// A battery chemistry (BATTERY_CHEMISTRY node in Settings.cfg). Wear is counted as "damage": 1.0 = end of life,
    /// where the battery has lost eolLoss of its capacity. Past that it keeps fading towards maxLoss, reached at deathAt.
    /// </summary>
    public class Chemistry
    {
        public string Name = "";
        public string Title = "";
        /// <summary>Picked for parts whose tech node costs at least this much (the most expensive match wins).</summary>
        public double MinTechCost = -1;
        /// <summary>Cycles to end of life at 100 % depth of discharge.</summary>
        public double CycleLife100 = 1000;
        /// <summary>Cycle life at depth d is CycleLife100 * d^-DodExponent: shallow cycles wear much less.</summary>
        public double DodExponent = 1.7;
        /// <summary>Years on the shelf (charged, idle) to end of life.</summary>
        public double CalendarLifeYears = 10;
        public double EolLoss = 0.2;
        public double MaxLoss = 0.95;
        /// <summary>Damage at which the capacity reaches MaxLoss.</summary>
        public double DeathAt = 3;
        /// <summary>Mean years between sudden cell failures of one battery (0 = none).</summary>
        public double FailureMtbfYears = 0;
        /// <summary>Capacity lost by one failed cell.</summary>
        public double CellLoss = 0.125;

        public string LocalizedTitle => Localizer.Format(Title);

        public static readonly Dictionary<string, Chemistry> All = new Dictionary<string, Chemistry>();
        private static readonly Dictionary<string, double> TechCost = new Dictionary<string, double>();
        private static bool _loaded;

        /// <summary>Seconds in a year of the home body (a JNSQ Kerbin year is 365 days of 12 h).</summary>
        public static double YearSeconds
        {
            get
            {
                CelestialBody home = FlightGlobals.GetHomeBody();
                return home != null && home.orbit != null ? home.orbit.period : 9203545;
            }
        }

        public static void Load()
        {
            if (_loaded)
                return;
            _loaded = true;
            foreach (ConfigNode n in GameDatabase.Instance.GetConfigNodes("BATTERY_CHEMISTRY"))
            {
                var c = new Chemistry();
                n.TryGetValue("name", ref c.Name);
                n.TryGetValue("title", ref c.Title);
                n.TryGetValue("minTechCost", ref c.MinTechCost);
                n.TryGetValue("cycleLife100", ref c.CycleLife100);
                n.TryGetValue("dodExponent", ref c.DodExponent);
                n.TryGetValue("calendarLifeYears", ref c.CalendarLifeYears);
                n.TryGetValue("eolLoss", ref c.EolLoss);
                n.TryGetValue("maxLoss", ref c.MaxLoss);
                n.TryGetValue("deathAt", ref c.DeathAt);
                n.TryGetValue("failureMtbfYears", ref c.FailureMtbfYears);
                n.TryGetValue("cellLoss", ref c.CellLoss);
                if (c.Name.Length > 0)
                    All[c.Name] = c;
            }
            foreach (ConfigNode tree in GameDatabase.Instance.GetConfigNodes("TechTree"))
                foreach (ConfigNode node in tree.GetNodes("RDNode"))
                {
                    string id = node.GetValue("id");
                    double cost = 0;
                    if (id != null && node.TryGetValue("cost", ref cost))
                        TechCost[id] = cost;
                }
            Log.Info($"{All.Count} chemistries, {TechCost.Count} tech nodes");
        }

        /// <summary>The chemistry named by the part config, or the one of its tech node's era.</summary>
        public static Chemistry For(Part part, string configured)
        {
            Load();
            if (!string.IsNullOrEmpty(configured) && configured != "auto" && All.TryGetValue(configured, out Chemistry fixedOne))
                return fixedOne;
            string tech = part?.partInfo?.TechRequired;
            double cost = tech != null && TechCost.TryGetValue(tech, out double c) ? c : 0;
            return All.Values.Where(x => x.MinTechCost >= 0 && x.MinTechCost <= cost)
                .OrderByDescending(x => x.MinTechCost).FirstOrDefault();
        }

        /// <summary>Fraction of the capacity lost at this damage (sudden failures not included).</summary>
        public double Loss(double damage)
        {
            if (damage <= 1)
                return EolLoss * damage;
            double t = DeathAt > 1 ? (damage - 1) / (DeathAt - 1) : 1;
            return EolLoss + (MaxLoss - EolLoss) * (t > 1 ? 1 : t);
        }

        /// <summary>Damage of one cycle of this depth (0..1).</summary>
        public double CycleDamage(double depth)
        {
            if (depth <= 0)
                return 0;
            if (depth > 1)
                depth = 1;
            return System.Math.Pow(depth, DodExponent) / CycleLife100;
        }
    }
}
