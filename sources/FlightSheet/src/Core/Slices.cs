using System;
using System.Collections.Generic;

// No KSP or Unity types: compiled into FlightSheet.Tests too (tests/FlightSheet.Tests).
namespace FlightSheet.Core
{
    /// <summary>
    /// Altitude ranges of circular orbits: a band (BodyModel.Bands — one situation and belts) cut where an experiment's
    /// altitude limit is inside it (Kerbalism «requires» AltitudeMin/Max, AtmosphereAltMin/Max): inside a piece every limit
    /// gives the same answer, so one height counts for the whole piece. Without the cut a band is counted at one height
    /// only, and an experiment that works in a part of the band is lost (the resource scanner at 50–200 km over the Mun,
    /// whose low band starts at 12 km and is counted at 49).
    /// </summary>
    public static class Slices
    {
        /// <summary>How far inside a range's edges an orbit is held, m: on an edge the situation is the other side's
        /// (Kerbalism tests «above the threshold» strictly; the belts' edges are cut between samples, about 0.4 % of the
        /// radius apart — BodyModel.Bands): 0.5 % of the orbit's radius at <paramref name="altMin"/>, at least 1 km.</summary>
        public static double Margin(double radius, double altMin) => Math.Max(1000.0, 0.005 * (radius + altMin));

        /// <summary>The example height of a range: the geometric mean of a wide one (more than 4 times from bottom to top),
        /// the middle of a narrow one.</summary>
        public static double Rep(double altMin, double altMax) =>
            altMax / Math.Max(altMin, 1.0) > 4.0 ? Math.Sqrt(Math.Max(altMin, 1.0) * altMax) : 0.5 * (altMin + altMax);

        /// <summary>The height of a range nearest <paramref name="mid"/> (the middle of the current orbit's Pe and Ap):
        /// held <see cref="Margin"/> inside the edges; a range narrower than two margins — its middle.</summary>
        public static double Nearest(double altMin, double altMax, double mid, double radius)
        {
            double margin = Margin(radius, altMin);
            double lo = altMin + margin, hi = altMax - margin;
            if (lo > hi)
                return 0.5 * (altMin + altMax);
            return Math.Max(lo, Math.Min(hi, mid));
        }

        /// <summary>Pieces narrower than this, m, are not cut off (a limit a few metres from another or from the band's edge):
        /// such a sliver stays part of its neighbour — the neighbour's heights (<see cref="Nearest"/>, <see cref="Rep"/>) are
        /// at least a margin (1 km) from its edges, never in the sliver.</summary>
        public const double MinWidth = 100.0;

        /// <summary>
        /// The edges of the pieces of [<paramref name="altMin"/>, <paramref name="altMax"/>] cut at <paramref name="cuts"/>:
        /// the bottom, the cuts inside, the top, sorted. Every cut is kept, also one leaving a piece narrower than two margins
        /// (its height is then its middle, <see cref="Nearest"/>): a sliver joined to its neighbour would put the
        /// neighbour's height (a margin from its edge) on the wrong side of the limit — the scanner's 200 km under a band edge
        /// at 204 km: 201.75 km, where it gives nothing. Only pieces narrower than <see cref="MinWidth"/> are not cut off.
        /// No cut inside — just the two edges.
        /// </summary>
        public static List<double> Edges(double altMin, double altMax, IEnumerable<double> cuts)
        {
            var inside = new List<double>();
            foreach (double c in cuts)
                if (c > altMin && c < altMax && !double.IsNaN(c) && !inside.Contains(c))
                    inside.Add(c);
            inside.Sort();
            var edges = new List<double> { altMin };
            foreach (double c in inside)
            {
                double last = edges[edges.Count - 1];
                if (c - last >= MinWidth && altMax - c >= MinWidth)
                    edges.Add(c);
            }
            edges.Add(altMax);
            return edges;
        }
    }
}
