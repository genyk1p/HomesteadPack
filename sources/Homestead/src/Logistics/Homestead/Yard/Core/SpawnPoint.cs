using System;
using System.Collections.Generic;

namespace Homestead.Yard.Core
{
    /// <summary>
    /// Where on the node's orbit a ship of the yard appears (РС26, РС27; todo/shipyard-roster-tz.md, Y-1, Y-9 step 6): the circular
    /// equatorial prograde orbit of the anchor's radius; candidates at equal angles; for each the nearest other vessel over the
    /// sampled times (two turns ahead: the vessels whose orbits reach into the node's band); the candidate whose nearest vessel is
    /// farthest wins, if it is at least the unload distance (2,5 km, VesselRanges.orbit). No other vessel — the first candidate.
    /// The game uses <see cref="PickIndex"/>: YardSpawner samples the candidates and the vessels with the game's own orbits, all in
    /// one frame, whatever it is. <see cref="Pick"/> makes the candidates itself on a circle in the x–y plane — the same choice for
    /// the tests. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class SpawnPoint
    {
        /// <summary>The position at <paramref name="t"/> of a point that was at <paramref name="angle"/> (rad) at
        /// <paramref name="t0"/> on the circle of radius <paramref name="r"/> going prograde with the period <paramref name="period"/>.</summary>
        public static void OnCircle(double r, double period, double angle, double t0, double t, out double x, out double y)
        {
            double a = angle + 2 * Math.PI * (t - t0) / period;
            x = r * Math.Cos(a);
            y = r * Math.Sin(a);
        }

        /// <summary>
        /// The angle (rad, at <paramref name="t0"/>) to appear at, or null when no candidate keeps <paramref name="minDistance"/>
        /// from every vessel. <paramref name="others"/>[i][k] — vessel i at <paramref name="times"/>[k], {x, y, z} in metres.
        /// <paramref name="nearest"/> — the winner's nearest distance (infinity with no others).
        /// </summary>
        public static double? Pick(double r, double period, double t0, IList<double> times, IList<IList<double[]>> others,
                                   int candidates, double minDistance, out double nearest)
        {
            nearest = double.PositiveInfinity;
            if (!(r > 0) || !(period > 0) || candidates < 1)
                return null;
            if (others == null || others.Count == 0 || times == null || times.Count == 0)
                return 0;
            var tracks = new List<IList<double[]>>();
            for (int j = 0; j < candidates; j++)
            {
                double angle = 2 * Math.PI * j / candidates;
                var track = new List<double[]>();
                for (int k = 0; k < times.Count; k++)
                {
                    OnCircle(r, period, angle, t0, times[k], out double x, out double y);
                    track.Add(new[] { x, y, 0.0 });
                }
                tracks.Add(track);
            }
            int? at = PickIndex(tracks, others, minDistance, out nearest);
            return at.HasValue ? 2 * Math.PI * at.Value / candidates : (double?)null;
        }

        /// <summary>
        /// The same choice with the candidates' tracks given — the game samples the candidates with orbits of its own, in the
        /// frame it samples the other vessels in (YardSpawner): the index of the candidate whose nearest vessel is farthest, or
        /// null when even that one is nearer than <paramref name="minDistance"/>; no others — 0.
        /// <paramref name="candidates"/>[j][k] and <paramref name="others"/>[i][k] — {x, y, z} in metres at the k-th sample time.
        /// <paramref name="nearest"/> — the winner's nearest distance (infinity with no others).
        /// </summary>
        public static int? PickIndex(IList<IList<double[]>> candidates, IList<IList<double[]>> others, double minDistance, out double nearest)
        {
            nearest = double.PositiveInfinity;
            if (candidates == null || candidates.Count == 0)
                return null;
            if (others == null || others.Count == 0)
                return 0;
            double best = -1;
            int? bestAt = null;
            for (int j = 0; j < candidates.Count; j++)
            {
                var c = candidates[j];
                if (c == null) continue;
                double near = double.PositiveInfinity;
                for (int k = 0; k < c.Count; k++)
                {
                    var p = c[k];
                    if (p == null || p.Length < 3) continue;
                    foreach (var v in others)
                    {
                        if (v == null || k >= v.Count || v[k] == null || v[k].Length < 3) continue;
                        double dx = v[k][0] - p[0], dy = v[k][1] - p[1], dz = v[k][2] - p[2];
                        double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        if (double.IsNaN(d)) continue;   // a broken sample must not make every candidate «too near»
                        near = Math.Min(near, d);
                    }
                }
                if (near > best)
                {
                    best = near;
                    bestAt = j;
                }
            }
            nearest = best;
            return best >= minDistance ? bestAt : null;
        }

        /// <summary>The sample times: <paramref name="turns"/> turns of <paramref name="period"/> from <paramref name="t0"/>,
        /// <paramref name="perTurn"/> samples a turn (the first at t0).</summary>
        public static List<double> Times(double t0, double period, int turns, int perTurn)
        {
            var list = new List<double>();
            int n = Math.Max(1, turns) * Math.Max(1, perTurn);
            for (int k = 0; k < n; k++)
                list.Add(t0 + period * k / Math.Max(1, perTurn));
            return list;
        }
    }
}
