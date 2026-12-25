using System;

namespace Homestead.Roads.Core
{
    /// <summary>What a piece of way takes to build: the work of the brigades and the materials of the builder's free streams (ТС4, ТС5, ТС7, ТС14).</summary>
    public struct RoadCost
    {
        /// <summary>CP·days.</summary>
        public double Work;
        /// <summary>MaterialKits and Metals, t.</summary>
        public double KitsT, MetalsT;

        /// <param name="km">The whole way, km.</param>
        /// <param name="levelKm">The same in level km: every km by its price (RoadRules.Price), without tunnels and bridges; a ropeway has no use of it.</param>
        public static RoadCost Of(RoadRules r, WayKind kind, double g, double km, double levelKm, double tunnelKm, double bridgeKm)
        {
            if (kind == WayKind.Line)
            {
                r.LineTonnes(g, out double mk, out double metals);
                return new RoadCost
                {
                    KitsT = km * mk, MetalsT = km * metals,
                    // 1 CP·day a tonne, but a brigade goes no faster than MinKmPerDay; the water up to BridgeKm is a span like any other
                    Work = Math.Max(km * (mk + metals), km / r.MinKmPerDay * r.BrigadeCp),
                };
            }
            return new RoadCost
            {
                Work = levelKm * r.WorkCpKm + tunnelKm * r.TunnelCp + bridgeKm * r.BridgeMetals,
                KitsT = km * r.MkKgKm / 1000 + tunnelKm * r.TunnelMk,
                MetalsT = bridgeKm * r.BridgeMetals,
            };
        }

        /// <summary>The part of it left of a piece built to <paramref name="done"/> (0–1).</summary>
        public RoadCost Left(double done)
        {
            double k = 1 - Math.Max(0, Math.Min(1, done));
            return new RoadCost { Work = Work * k, KitsT = KitsT * k, MetalsT = MetalsT * k };
        }

        /// <summary>The days of so many brigades.</summary>
        public double Days(RoadRules r, int brigades) => Work / r.BrigadeCp / Math.Max(1, brigades);

        /// <summary>ТС14: how many shifts of one brigade the work takes, when a crew may stay <paramref name="limitDays"/> there. 0 — nothing to say (NaN — the limit is not known,
        /// infinity — there is none); -1 — such a brigade may not work there at all.</summary>
        public int Shifts(RoadRules r, double limitDays) =>
            double.IsNaN(limitDays) || double.IsInfinity(limitDays) ? 0 : limitDays <= 0 ? -1 : Math.Max(1, (int)Math.Ceiling(Days(r, 1) / limitDays - 1e-9));
    }
}
