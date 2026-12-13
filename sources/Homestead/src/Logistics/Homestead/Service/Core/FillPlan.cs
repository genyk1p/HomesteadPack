using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Service.Core
{
    /// <summary>A tank of maintenance materials of a ship in the editor: the mixed one, or of one material.</summary>
    public sealed class ServiceTank
    {
        /// <summary>The material; null — the mixed tank.</summary>
        public string Material;
        /// <summary>The units of each material it can hold.</summary>
        public readonly Dictionary<string, double> Capacity = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>The share of its capacity to fill, 0…1 (<see cref="FillPlan.Make"/>).</summary>
        public double Fill;
    }

    /// <summary>
    /// «Fill the maintenance materials for N sessions» of the editor (Э9е): the mixed tanks take the litres that hold N sessions at
    /// the least share, the tanks of one material — what the mixed ones do not give, and what engines at their full wear need on
    /// top; everything else in these tanks is emptied. Tanks of one kind are filled to the same share (symmetry and the centre of mass
    /// stay). No tank of other things is touched: the caller gives only the containers of these materials.
    /// </summary>
    public sealed class FillPlan
    {
        /// <summary>Litres put into the mixed tanks in all.</summary>
        public double MixLitres;
        /// <summary>What did not fit: units by material; empty — all in.</summary>
        public Dictionary<string, double> Short = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <param name="session">units a session at the least share takes</param>
        /// <param name="full">units a session takes with the engines at their full wear (never below <paramref name="session"/>)</param>
        public static FillPlan Make(ServiceTable table, IDictionary<string, double> session, IDictionary<string, double> full, int sessions,
                                    IList<ServiceTank> tanks)
        {
            var plan = new FillPlan();
            int n = Math.Max(0, sessions);
            var mixed = tanks.Where(t => t.Material == null).ToList();
            // litres by the mix's own proportion: every material of a mixed tank gives the same number
            double capacity = mixed.Sum(t => Litres(table, t));
            double want = n * ServiceCost.MixLitres(table, session);
            plan.MixLitres = Math.Min(want, capacity);
            double share = capacity > 0 ? plan.MixLitres / capacity : 0;
            foreach (var t in mixed) t.Fill = share;
            foreach (var mat in full.Keys.Union(session.Keys).Union(tanks.Where(t => t.Material != null).Select(t => t.Material)).ToList())
            {
                double need = n * Math.Max(Get(full, mat), Get(session, mat));
                double rest = Math.Max(0, need - mixed.Sum(t => Get(t.Capacity, mat)) * share);
                var own = tanks.Where(t => t.Material == mat).ToList();
                double room = own.Sum(t => Get(t.Capacity, mat));
                double fill = room > 0 ? Math.Min(1, rest / room) : 0;
                foreach (var t in own) t.Fill = fill;
                double lack = rest - room * fill;
                if (lack > Math.Max(1e-6, need * 1e-6)) plan.Short[mat] = lack;
            }
            return plan;
        }

        static double Litres(ServiceTable table, ServiceTank t)
        {
            foreach (var kv in t.Capacity)
                if (table.Mix.TryGetValue(kv.Key, out double x) && x > 0) return kv.Value / table.UnitsPerLitre / x;
            return 0;
        }

        static double Get(IDictionary<string, double> d, string key) => d.TryGetValue(key, out double v) ? v : 0;
    }
}
