using System.Collections.Generic;
using Homestead.Construction.Core;

namespace Homestead.Roads.Core
{
    /// <summary>A parcel over the roads (ТС30) by the same formula as by a route's ships (ParcelMath): one «ship» with one container of the heaviest piece a truck takes. Pure.</summary>
    public static class RoadParcel
    {
        /// <summary>
        /// The rate f and the term of a place of <paramref name="massT"/> whose heaviest piece is <paramref name="k"/>: f — the most the way still carries (<paramref name="maxKg"/> a day,
        /// RoadNet.MaxFlow: what goes there now is taken off already), no more than M ÷ the way's days; the term — the larger of the way and M ÷ f.
        /// </summary>
        public static ParcelPlan Plan(double k, double massT, double maxKg, double legDays, double pieceT)
        {
            var truck = new ParcelShip { LegDays = legDays, CycleDays = maxKg > 0 ? pieceT * 1000 / maxKg : double.PositiveInfinity };
            truck.ContainersT.Add(pieceT);
            // a place of no mass would take all the capacity: a kilogram
            return ParcelMath.Plan(k, massT > 0.001 ? massT : 0.001, new[] { pieceT }, new List<ParcelShip> { truck }, 1, new List<ParcelOnWay>(), 0);
        }
    }
}
