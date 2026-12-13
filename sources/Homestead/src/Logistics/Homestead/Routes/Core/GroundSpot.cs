using System;
using System.Collections.Generic;

namespace Homestead.Routes.Core
{
    /// <summary>
    /// Where on the ground a fleet's ship stands when it comes back (ВЭ5, todo/wolf-economy-implementation.md Д-route-2): its own place
    /// when nothing took it meanwhile, else the nearest free one round it — rings, a dozen bearings each. Pure: compiled into
    /// Homestead.Tests too.
    /// </summary>
    public static class GroundSpot
    {
        /// <summary>Distances tried from the ship's own place, m.</summary>
        public static readonly double[] Rings = { 20, 35, 50, 75, 100, 150, 200, 300, 400, 500 };
        public const int Bearings = 12;

        /// <summary>The place: distance (m) and bearing (degrees) from the ship's own; (0, 0) — its own; null — every one is taken.
        /// <paramref name="free"/> — may the ship stand there.</summary>
        public static (double Distance, double Bearing)? Pick(Func<double, double, bool> free)
        {
            if (free == null) throw new ArgumentNullException(nameof(free));
            foreach (var p in Places())
                if (free(p.Distance, p.Bearing)) return p;
            return null;
        }

        /// <summary>Every place in the order tried, nearest first.</summary>
        public static IEnumerable<(double Distance, double Bearing)> Places()
        {
            yield return (0, 0);
            foreach (double d in Rings)
                for (int i = 0; i < Bearings; i++)
                    yield return (d, 360.0 * i / Bearings);
        }
    }
}
