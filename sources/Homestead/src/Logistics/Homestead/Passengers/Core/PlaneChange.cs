using System;

// Pure logic of the plane change of a passenger leg (passenger_proposals_r4.txt П14, П26; the model's passenger.py: lat_extra and
// «площадки Кербина -> экваториальная НОО»). No KSP or Unity types here: compiled into Homestead.Tests too.
namespace Homestead.Passengers.Core
{
    /// <summary>The plane change of one leg, m/s and days.</summary>
    public sealed class PlaneCost
    {
        /// <summary>Turned at the node's own low orbit: 2 v sin(φ/2).</summary>
        public double Direct;
        /// <summary>Bi-elliptically: up to the apoapsis, turned there, down again; +∞ — no apoapsis for the body.</summary>
        public double Bielliptic = double.PositiveInfinity;
        /// <summary>The cheaper of the two.</summary>
        public double Best;
        /// <summary>The days the best way adds to the leg: the ellipse's period when bi-elliptic, else 0.</summary>
        public double ExtraDays;
        public bool BiellipticBest => Best < Direct;
    }

    public static class PlaneChange
    {
        /// <summary>
        /// П26: a base at latitude <paramref name="latDeg"/> and its body's equatorial orbital node (an orbit of radius
        /// <paramref name="r"/>, m, round a body of <paramref name="mu"/>, m³/s²): any orbit through the base is tilted at least φ,
        /// so the leg turns its plane by φ each way, in addition to the landing or the ascent. Directly at the node's orbit — 2 v
        /// sin(φ/2), minutes; or bi-elliptically via the apoapsis radius <paramref name="apoR"/> (m; not above <paramref name="r"/>
        /// — none): 2 (v_p − v) + 2 v_a sin(φ/2), plus the ellipse's period. The cheaper one counts (the model's lat_extra).
        /// </summary>
        public static PlaneCost Base(double mu, double r, double apoR, double latDeg, double daySeconds)
        {
            var c = new PlaneCost();
            double phi = Math.Min(90, Math.Abs(latDeg));
            if (!(mu > 0) || !(r > 0) || !(phi > 0))
                return c;
            double v = Math.Sqrt(mu / r), s = Math.Sin(phi * Math.PI / 180 / 2);
            c.Direct = c.Best = 2 * v * s;
            if (apoR > r)
            {
                double vp = Math.Sqrt(mu * 2 * apoR / (r * (r + apoR))), va = vp * r / apoR;
                c.Bielliptic = 2 * (vp - v) + 2 * va * s;
                if (c.Bielliptic < c.Direct)
                {
                    c.Best = c.Bielliptic;
                    double a = (r + apoR) / 2;
                    c.ExtraDays = 2 * Math.PI * Math.Sqrt(a * a * a / mu) / (daySeconds > 0 ? daySeconds : 21600);
                }
            }
            return c;
        }

        /// <summary>
        /// П14: a site of the home world off the equator (an island, a desert) up to the equatorial low orbit node: the orbit it
        /// reaches is tilted by its latitude, the band takes <paramref name="bandDeg"/> of it, the rest is turned at the node's
        /// orbit — 2 v sin((φ − band)/2) (the model's «+X м/с до экваториальной НОО»).
        /// </summary>
        public static double HomeSite(double mu, double r, double latDeg, double bandDeg)
        {
            double need = Math.Max(0, Math.Min(90, Math.Abs(latDeg)) - Math.Max(0, bandDeg));
            if (!(mu > 0) || !(r > 0) || need <= 0)
                return 0;
            return 2 * Math.Sqrt(mu / r) * Math.Sin(need * Math.PI / 180 / 2);
        }
    }
}
