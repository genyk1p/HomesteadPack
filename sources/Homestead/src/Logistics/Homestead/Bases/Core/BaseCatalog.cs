using System;
using System.Collections.Generic;
using System.Linq;

// Pure logic of bases with coordinates (roadmap item 1). No KSP or Unity types here: these files are also
// compiled into Homestead.Tests and tested without the game.
namespace Homestead.Bases.Core
{
    /// <summary>A base: a point on a body with a radius. Its name is what the depot code uses as the depot's "biome".</summary>
    public class BaseSite
    {
        public string Body;
        public string Biome;
        public string Name;
        public double Latitude;
        public double Longitude;
        public double Radius;
        /// <summary>The radiation level of the place (этап 8.2, И3): counted once when the base is founded and kept; null — a base of
        /// an older version, counted at the next scene with Kerbalism (Radiation/RadiationSites.CatchUp).</summary>
        public Homestead.Radiation.Core.SiteRadiation Radiation;
        /// <summary>The light of the place for solar stations (этап 5, Д2–Д5): counted once after the founding (the horizon of the
        /// relief over some frames) and kept; null — not yet (a base of an older version — queued at the next scene,
        /// Solar/SolarSites.CatchUp).</summary>
        public Homestead.Solar.Core.SiteSolar Solar;

        public override string ToString() => $"{Body}:{Name} ({Latitude:F4}, {Longitude:F4}, r {Radius:F0} m)";
    }

    public static class BaseGeometry
    {
        /// <summary>Distance along the surface of a sphere (haversine), in the units of <paramref name="bodyRadius"/>.</summary>
        public static double SurfaceDistance(double lat1, double lon1, double lat2, double lon2, double bodyRadius)
        {
            const double toRad = Math.PI / 180d;
            var dLat = (lat2 - lat1) * toRad;
            var dLon = (lon2 - lon1) * toRad;
            var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(lat1 * toRad) * Math.Cos(lat2 * toRad) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0d, 1 - a)));
            return bodyRadius * c;
        }
    }

    /// <summary>All bases of the game. A depot belongs to the base whose circle the vessel is in.</summary>
    public class BaseCatalog
    {
        public const string NAME_SEPARATOR = " #";

        private readonly List<BaseSite> _bases = new List<BaseSite>();

        public IReadOnlyList<BaseSite> Bases => _bases;

        public void Add(BaseSite site)
        {
            if (site == null)
                throw new ArgumentNullException(nameof(site));
            if (_bases.Any(b => b.Body == site.Body && b.Name == site.Name))
                throw new InvalidOperationException($"Base {site.Body}:{site.Name} already exists");
            _bases.Add(site);
        }

        public void Clear() => _bases.Clear();

        public bool IsBaseName(string body, string name) => _bases.Any(b => b.Body == body && b.Name == name);

        public BaseSite Get(string body, string name) => _bases.FirstOrDefault(b => b.Body == body && b.Name == name);

        /// <summary>The base whose circle contains the point (the nearest one if circles touch), or null.</summary>
        public BaseSite FindAt(string body, double latitude, double longitude, double bodyRadius)
        {
            BaseSite best = null;
            var bestDistance = double.MaxValue;
            foreach (var site in _bases)
            {
                if (site.Body != body)
                    continue;
                var distance = BaseGeometry.SurfaceDistance(latitude, longitude, site.Latitude, site.Longitude, bodyRadius);
                if (distance <= site.Radius && distance < bestDistance)
                {
                    best = site;
                    bestDistance = distance;
                }
            }
            return best;
        }

        /// <summary>
        /// Why a new base of this radius can't be founded here (its circle would overlap another base), or null.
        /// </summary>
        public BaseSite Overlapping(string body, double latitude, double longitude, double radius, double bodyRadius)
        {
            return _bases
                .Where(b => b.Body == body)
                .Select(b => new { Site = b, Distance = BaseGeometry.SurfaceDistance(latitude, longitude, b.Latitude, b.Longitude, bodyRadius) })
                .Where(x => x.Distance < x.Site.Radius + radius)
                .OrderBy(x => x.Distance)
                .Select(x => x.Site)
                .FirstOrDefault();
        }

        /// <summary>Name for the next base in a biome: "Highlands #1", "Highlands #2", ... (never reused).</summary>
        public string NextName(string body, string biome)
        {
            var prefix = biome + NAME_SEPARATOR;
            var highest = 0;
            foreach (var site in _bases.Where(b => b.Body == body && b.Name.StartsWith(prefix)))
            {
                if (int.TryParse(site.Name.Substring(prefix.Length), out var n) && n > highest)
                    highest = n;
            }
            return prefix + (highest + 1);
        }

        /// <summary>
        /// A new base for this point, not added yet (add it once the depot is really founded), or null with the base
        /// it would overlap.
        /// </summary>
        public BaseSite Plan(string body, string biome, double latitude, double longitude, double radius, double bodyRadius, out BaseSite overlapping)
        {
            overlapping = Overlapping(body, latitude, longitude, radius, bodyRadius);
            if (overlapping != null)
                return null;
            return new BaseSite
            {
                Body = body,
                Biome = biome,
                Name = NextName(body, biome),
                Latitude = latitude,
                Longitude = longitude,
                Radius = radius,
            };
        }

        /// <summary>Plans and adds the base, or returns null with the base it would overlap.</summary>
        public BaseSite Found(string body, string biome, double latitude, double longitude, double radius, double bodyRadius, out BaseSite overlapping)
        {
            var site = Plan(body, biome, latitude, longitude, radius, bodyRadius, out overlapping);
            if (site != null)
                Add(site);
            return site;
        }
    }
}
