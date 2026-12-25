using System;
using System.Collections.Generic;

namespace Homestead.Roads.Core
{
    /// <summary>
    /// What the map of the tab «Дороги» shows of a body, twice as wide as tall (todo/roads-tz.md, ДО-6). Zoom 0 — the whole body, longitude across and latitude up. Closer — the ground around
    /// the centre as it is seen from above it: every point at its true distance and bearing from the centre, so the poles are like any other place. Places on the map — u and v, 0–1 from
    /// the lower left corner. Pure.
    /// </summary>
    public sealed class GroundView
    {
        const double Deg = Math.PI / 180;

        public double RadiusKm;
        public int Zoom;
        /// <summary>The centre of a closer view (zoom 0 looks at 0, 0).</summary>
        public double Lat, Lon;

        /// <summary>How wide the ground of the view is, km.</summary>
        public double WidthKm => 2 * Math.PI * RadiusKm / Math.Pow(2, Zoom);

        /// <summary>The closest view that is still this wide.</summary>
        public static int MaxZoom(double radiusKm, double leastKm = 25) => Math.Max(1, (int)Math.Floor(Math.Log(2 * Math.PI * radiusKm / leastKm, 2)));

        /// <summary>Where a place of the ground is on the map; outside 0–1 — outside the view. False — the far side of a closer view.</summary>
        public bool Place(double lat, double lon, out double u, out double v)
        {
            if (Zoom <= 0)
            {
                u = (Turn(lon) + 180) / 360;
                v = (lat + 90) / 180;
                return true;
            }
            double a = Lat * Deg, b = lat * Deg, d = (lon - Lon) * Deg;
            double y = Math.Cos(a) * Math.Sin(b) - Math.Sin(a) * Math.Cos(b) * Math.Cos(d), x = Math.Sin(d) * Math.Cos(b);
            double cos = Math.Sin(a) * Math.Sin(b) + Math.Cos(a) * Math.Cos(b) * Math.Cos(d), sin = Math.Sqrt(x * x + y * y), arc = Math.Atan2(sin, cos);
            double k = sin > 1e-12 ? arc / sin * RadiusKm / WidthKm : 0;
            u = 0.5 + x * k;
            v = 0.5 + y * k * 2;
            return arc < 0.9 * Math.PI;
        }

        /// <summary>The place of the ground at a point of the map.</summary>
        public void At(double u, double v, out double lat, out double lon)
        {
            if (Zoom <= 0)
            {
                lat = v * 180 - 90;
                lon = u * 360 - 180;
                return;
            }
            double x = (u - 0.5) * WidthKm / RadiusKm, y = (v - 0.5) * WidthKm / 2 / RadiusKm, arc = Math.Sqrt(x * x + y * y), a = Lat * Deg;
            if (arc < 1e-12)
            {
                lat = Lat;
                lon = Lon;
                return;
            }
            double sin = Math.Sin(arc), cos = Math.Cos(arc);
            lat = Math.Asin(Math.Max(-1, Math.Min(1, cos * Math.Sin(a) + y * sin * Math.Cos(a) / arc))) / Deg;
            lon = Turn(Lon + Math.Atan2(x * sin, arc * Math.Cos(a) * cos - y * Math.Sin(a) * sin) / Deg);
        }

        /// <summary>−180…180.</summary>
        public static double Turn(double lon) => lon - 360 * Math.Floor((lon + 180) / 360);

        /// <summary>The closest view that has all the places with room around them (its middle eight tenths); the whole body — none is.</summary>
        public static GroundView Around(double radiusKm, IList<double[]> places, int most)
        {
            var whole = new GroundView { RadiusKm = radiusKm };
            if (places.Count == 0) return whole;
            double x = 0, y = 0, z = 0;
            foreach (var p in places)
            {
                x += Math.Cos(p[0] * Deg) * Math.Cos(p[1] * Deg);
                y += Math.Cos(p[0] * Deg) * Math.Sin(p[1] * Deg);
                z += Math.Sin(p[0] * Deg);
            }
            if (x * x + y * y + z * z < 1e-6) return whole;
            double lat = Math.Atan2(z, Math.Sqrt(x * x + y * y)) / Deg, lon = Math.Atan2(y, x) / Deg;
            for (int zoom = most; zoom >= 1; zoom--)
            {
                var view = new GroundView { RadiusKm = radiusKm, Zoom = zoom, Lat = lat, Lon = lon };
                bool all = true;
                foreach (var p in places)
                    all &= view.Place(p[0], p[1], out double u, out double v) && Math.Abs(u - 0.5) < 0.4 && Math.Abs(v - 0.5) < 0.4;
                if (all) return view;
            }
            return whole;
        }

        public GroundView Copy() => new GroundView { RadiusKm = RadiusKm, Zoom = Zoom, Lat = Lat, Lon = Lon };
    }
}
