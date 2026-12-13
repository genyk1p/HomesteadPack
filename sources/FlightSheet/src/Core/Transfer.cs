using System;

// No KSP or Unity types: compiled into FlightSheet.Tests too (tests/FlightSheet.Tests).
namespace FlightSheet.Core
{
    /// <summary>
    /// Δv of a move from the vessel's orbit to a circular orbit (todo/flightsheet-kerbalism-panel-tz.md, «Как считать», п. 4):
    /// an estimate (±10–15 %, covered by the reserve the caller adds). The node of the target plane is taken as reachable:
    /// for science the longitude of the node does not matter (the body turns under the orbit, as in Planner).
    /// </summary>
    public static class Transfer
    {
        /// <summary>
        /// Δv, m/s, from an orbit with periapsis and apoapsis radii <paramref name="rp"/>, <paramref name="ra"/> (m from the
        /// body's centre), inclination <paramref name="i1Deg"/> and argument of periapsis <paramref name="argPeDeg"/> to the
        /// circular orbit of radius <paramref name="rt"/> and inclination <paramref name="i2Deg"/>. Two impulses at an apsis
        /// (Hohmann; an apsis already at the target height — one); the plane turned in the first impulse, in the second, or
        /// apart where the speed is lowest — the least of them. A turn of 60° and more also tries «raise the apoapsis, turn
        /// there, come down» when the apoapsis fits in <paramref name="soi"/> (sphere of influence, m; not finite — not tried).
        /// A turn at an apsis of an ellipse is the turn of the heading at its latitude (<see cref="TurnAt"/>): an apsis off
        /// the line of nodes needs more, or cannot reach the plane at all; the final circular orbit turns at its node (Δi).
        /// </summary>
        public static double DeltaV(double mu, double rp, double ra, double rt, double i1Deg, double i2Deg, double argPeDeg,
                                    double soi)
        {
            if (!(mu > 0) || !(rp > 0) || !(ra >= rp) || !(rt > 0))
                return double.NaN;
            const double deg = Math.PI / 180.0;
            double i1 = i1Deg * deg, i2 = i2Deg * deg;
            double di = Math.Abs(i2 - i1);
            bool round = ra - rp < 1.0;
            // A circular orbit burns anywhere: at its node. An ellipse burns at its apsides: their latitude (the same for both).
            double latApsis = round ? 0.0 : Math.Asin(Math.Sin(i1) * Math.Sin(argPeDeg * deg));
            double turnApsis = TurnAt(i1, i2, latApsis);   // NaN — that plane cannot be reached there
            double a1 = 0.5 * (rp + ra);
            double vc = Math.Sqrt(mu / rt);
            double vSlowCurrent = Vis(mu, ra, a1);
            bool far = Math.Abs(i2Deg - i1Deg) >= 60.0 && !double.IsInfinity(soi) && !double.IsNaN(soi);
            double best = double.PositiveInfinity;

            foreach (double rb in round ? new[] { rp } : new[] { rp, ra })
            {
                double v1 = Vis(mu, rb, a1);
                if (Math.Abs(rb - rt) < 1.0)
                {
                    // At the target height already: one impulse rounds the orbit there, the turn in it or apart.
                    best = Math.Min(best, Law(v1, vc, turnApsis));
                    best = Math.Min(best, Math.Abs(vc - v1) + Math.Min(Turn(vc, di), Turn(vSlowCurrent, turnApsis)));
                }
                else
                {
                    double at = 0.5 * (rb + rt);
                    double vt1 = Vis(mu, rb, at), vt2 = Vis(mu, rt, at);
                    double burn1 = Math.Abs(vt1 - v1), burn2 = Math.Abs(vc - vt2);
                    best = Math.Min(best, Law(v1, vt1, turnApsis) + burn2);
                    best = Math.Min(best, burn1 + Law(vt2, vc, turnApsis));
                    double apart = Math.Min(Turn(vc, di), Turn(Math.Min(vSlowCurrent, Math.Min(vt1, vt2)), turnApsis));
                    best = Math.Min(best, burn1 + burn2 + apart);
                }
                if (far)
                    best = Math.Min(best, HighTurn(mu, rb, v1, rt, vc, turnApsis, soi));
            }
            return best;
        }

        /// <summary>
        /// The angle the velocity has to turn at latitude <paramref name="lat"/> (rad) to go from inclination
        /// <paramref name="i1"/> to <paramref name="i2"/> (rad): the headings there satisfy cos i = cos lat · sin heading. On
        /// the line of nodes (lat 0) it is |i2 - i1|; NaN when the plane i2 does not pass that latitude (cos i2 > cos lat).
        /// </summary>
        public static double TurnAt(double i1, double i2, double lat)
        {
            double c = Math.Cos(lat);
            double s1 = Math.Cos(i1) / c, s2 = Math.Cos(i2) / c;
            if (Math.Abs(s1) > 1.0 + 1e-9 || Math.Abs(s2) > 1.0 + 1e-9)
                return double.NaN;
            return Math.Abs(Math.Asin(Clamp(s1)) - Math.Asin(Clamp(s2)));
        }

        /// <summary>Raise the apoapsis to rh from rb, turn the plane at rh and set the periapsis to rt there, round at rt.
        /// A few heights up to 0.9 of the sphere of influence; the least.</summary>
        static double HighTurn(double mu, double rb, double v1, double rt, double vc, double turn, double soi)
        {
            double low = Math.Max(rb, rt) * 1.5, high = 0.9 * soi;
            if (!(high > low) || double.IsNaN(turn))
                return double.PositiveInfinity;
            double best = double.PositiveInfinity;
            const int steps = 8;
            for (int k = 0; k <= steps; k++)
            {
                double rh = low * Math.Pow(high / low, k / (double)steps);
                double aUp = 0.5 * (rb + rh), aDown = 0.5 * (rt + rh);
                double dv = Math.Abs(Vis(mu, rb, aUp) - v1)
                            + Law(Vis(mu, rh, aUp), Vis(mu, rh, aDown), turn)
                            + Math.Abs(vc - Vis(mu, rt, aDown));
                best = Math.Min(best, dv);
            }
            return best;
        }

        /// <summary>Speed at radius r on an orbit of semi-major axis a (vis-viva).</summary>
        public static double Vis(double mu, double r, double a) => Math.Sqrt(Math.Max(0.0, mu * (2.0 / r - 1.0 / a)));

        /// <summary>One impulse from speed u to speed w with the direction turned by di (law of cosines); +∞ for NaN (no
        /// such turn there).</summary>
        static double Law(double u, double w, double di) =>
            double.IsNaN(di) ? double.PositiveInfinity : Math.Sqrt(Math.Max(0.0, u * u + w * w - 2.0 * u * w * Math.Cos(di)));

        /// <summary>A turn of the plane alone at speed v; +∞ for NaN.</summary>
        static double Turn(double v, double di) => double.IsNaN(di) ? double.PositiveInfinity : 2.0 * v * Math.Sin(di / 2.0);

        static double Clamp(double x) => Math.Max(-1.0, Math.Min(1.0, x));
    }
}
