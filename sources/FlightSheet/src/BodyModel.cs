using System;
using System.Collections.Generic;
using KERBALISM;
using KSP.Localization;
using UnityEngine;

namespace FlightSheet
{
    /// <summary>A range of circular orbit altitudes where Kerbalism sees the same situation and belts on the magnetic equator.</summary>
    internal sealed class Band
    {
        public double AltMin, AltMax, AltRep;
        /// <summary>Above the body's spaceAltitudeThreshold: InSpaceHigh, else InSpaceLow.</summary>
        public bool High;
        public bool Inner, Outer, Magneto;
    }

    /// <summary>One point of a ground track: where the vessel is over the body.</summary>
    internal struct TrackPoint
    {
        public double Lat, Lon;
        public int Biome;
        /// <summary>Sine of the magnetic latitude (Kerbalism's tilted belt frame).</summary>
        public float SinMagLat;
    }

    /// <summary>
    /// What the planner needs to know about a body: biomes under a ground track, radiation belts and magnetopause
    /// (Kerbalism's own belt shapes), safe altitudes for orbits.
    /// </summary>
    internal sealed class BodyModel
    {
        public readonly CelestialBody Body;
        public readonly int Index;
        public readonly double Radius;
        public readonly int BiomeCount;
        /// <summary>Lowest safe circular orbit (above the atmosphere and the highest terrain, with a margin), m.</summary>
        public readonly double LowMin;
        public readonly double Threshold;
        /// <summary>Highest orbit worth proposing (a bit inside the sphere of influence), m.</summary>
        public readonly double HighMax;

        private readonly RadiationModel _model;
        private readonly Vector3 _pole;
        private readonly bool _isSun;
        private readonly Dictionary<int, TrackPoint[]> _tracks = new Dictionary<int, TrackPoint[]>();
        /// <summary>Keys of <see cref="_tracks"/> in the order they were made (the oldest goes first when it is full).</summary>
        private readonly Queue<int> _trackOrder = new Queue<int>();
        private const int MaxTracks = 24;

        public BodyModel(CelestialBody body)
        {
            Body = body;
            Index = body.flightGlobalsIndex;
            Radius = body.Radius;
            BiomeCount = body.BiomeMap != null ? body.BiomeMap.Attributes.Length : 0;
            _isSun = Lib.IsSun(body);

            double terrain = body.pqsController != null ? Math.Max(body.pqsController.mapMaxHeight, 0.0) : 0.0;
            double floor = Math.Max(body.atmosphere ? body.atmosphereDepth : 0.0, terrain);
            LowMin = floor + Math.Max(floor * 0.1, 2000.0);
            Threshold = body.scienceValues.spaceAltitudeThreshold;
            HighMax = double.IsInfinity(body.sphereOfInfluence) ? LowMin * 100.0 : body.sphereOfInfluence * 0.9 - Radius;

            RadiationBody rb = Radiation.Info(body);
            if (Features.Radiation && rb != null && rb.model != null && rb.model.Has_field())
            {
                _model = rb.model;
                _pole = rb.geomagnetic_pole;
            }
        }

        public bool HasBiomes => BiomeCount > 1;

        public string BiomeTitle(int index)
        {
            if (index < 0 || index >= BiomeCount)
                return string.Empty;
            // the game's grammar mark of a Russian name («полюса^pm») off, as the game shows biome names
            return Body.BiomeMap.Attributes[index].displayname.LocalizeRemoveGender();
        }

        /// <summary>Biome index under a point, exactly as Kerbalism finds it for a vessel (VesselSituations.GetBiomeIndex).</summary>
        public int BiomeAt(double latDeg, double lonDeg)
        {
            CBAttributeMapSO map = Body.BiomeMap;
            if (map == null)
                return -1;
            double lat = ((latDeg + 180.0 + 90.0) % 180.0 - 90.0) * (Math.PI / 180.0);
            double lon = ((lonDeg + 360.0 + 180.0) % 360.0 - 180.0) * (Math.PI / 180.0);
            CBAttributeMapSO.MapAttribute att = map.GetAtt(lat, lon);
            for (int i = map.Attributes.Length - 1; i >= 0; i--)
                if (map.Attributes[i] == att)
                    return i;
            return -1;
        }

        public float SinMagneticLatitude(double latDeg, double lonDeg)
        {
            if (_model == null)
                return 0f;
            double lat = latDeg * Math.PI / 180.0, lon = lonDeg * Math.PI / 180.0;
            var n = new Vector3((float)(Math.Cos(lat) * Math.Cos(lon)), (float)Math.Sin(lat), (float)(Math.Cos(lat) * Math.Sin(lon)));
            return Vector3.Dot(n, _pole);
        }

        /// <summary>
        /// Belts and magnetopause at a distance (body radii from the centre), with Kerbalism's own shape functions.
        /// The point is taken on the dawn/dusk side (no day/night squeeze of the field), which is the average case.
        /// </summary>
        public void Field(double rRadii, float sinMagLat, double sinLat, out bool inner, out bool outer, out bool magneto)
        {
            inner = outer = magneto = false;
            if (_model == null)
                return;
            float r = (float)rRadii;
            float cosMag = Mathf.Sqrt(Mathf.Max(0f, 1f - sinMagLat * sinMagLat));
            var tilted = new Vector3(0f, r * sinMagLat, r * cosMag);
            if (_model.has_inner)
                inner = _model.Inner_func(tilted) < 0f;
            if (_model.has_outer)
                outer = _model.Outer_func(tilted) < 0f;
            if (_model.has_pause && !_isSun)
            {
                float sl = (float)sinLat, cl = Mathf.Sqrt(Mathf.Max(0f, 1f - sl * sl));
                magneto = _model.Pause_func(new Vector3(0f, r * sl, r * cl)) < 0f;
            }
        }

        /// <summary>Fraction of a circular orbit spent in the body's shadow (sun in the orbit plane: the longest case).</summary>
        public double ShadowFraction(double altitude)
        {
            double r = Radius + altitude;
            return Math.Asin(Math.Min(1.0, Radius / r)) / Math.PI;
        }

        public TrackPoint Point(double lat, double lon) => new TrackPoint
        {
            Lat = lat,
            Lon = lon,
            Biome = HasBiomes ? BiomeAt(lat, lon) : -1,
            SinMagLat = SinMagneticLatitude(lat, lon),
        };

        /// <summary>
        /// Ground track of a circular orbit, long run: points evenly along the orbit, repeated over evenly shifted
        /// longitudes (the body turns under the orbit), so each point is an equal share of time.
        /// </summary>
        public TrackPoint[] Track(double inclinationDeg)
        {
            int key = (int)Math.Round(inclinationDeg * 10.0);
            if (_tracks.TryGetValue(key, out TrackPoint[] cached))
                return cached;
            // Each vessel's own inclination is one more track (≈ 80 KB at 72 × 48), and it drifts in a plane-change burn:
            // the oldest track goes when the cache is full (not all of them: 0°, 90°, 180° are wanted by every count).
            if (_tracks.Count >= MaxTracks && _trackOrder.Count > 0)
                _tracks.Remove(_trackOrder.Dequeue());
            int along = Settings.TrackPointsAlong, across = Settings.TrackPointsAcross;
            var points = new TrackPoint[along * across];
            double inc = inclinationDeg * Math.PI / 180.0;
            int n = 0;
            for (int k = 0; k < along; k++)
            {
                double u = 2.0 * Math.PI * (k + 0.5) / along;
                double lat = Math.Asin(Math.Sin(inc) * Math.Sin(u)) * 180.0 / Math.PI;
                double lonTrack = Math.Atan2(Math.Cos(inc) * Math.Sin(u), Math.Cos(u)) * 180.0 / Math.PI;
                for (int j = 0; j < across; j++)
                {
                    double lon = lonTrack + 360.0 * (j + 0.5) / across;
                    lon = (lon + 540.0) % 360.0 - 180.0;
                    points[n++] = Point(lat, lon);
                }
            }
            _tracks[key] = points;
            _trackOrder.Enqueue(key);
            return points;
        }

        /// <summary>
        /// Orbit altitude ranges between the lowest safe orbit and the edge of the sphere of influence, split where the
        /// situation changes (low/high space) and where belts and the magnetopause begin and end on the magnetic equator.
        /// </summary>
        public List<Band> Bands()
        {
            var cuts = new List<double> { LowMin, HighMax };
            if (Threshold > LowMin && Threshold < HighMax)
                cuts.Add(Threshold);
            if (_model != null && HighMax > LowMin)
            {
                const int steps = 800;
                double a = Math.Log(Radius + LowMin), b = Math.Log(Radius + HighMax);
                bool pi = false, po = false, pm = false;
                double prevAlt = LowMin;
                for (int s = 0; s <= steps; s++)
                {
                    double alt = Math.Exp(a + (b - a) * s / steps) - Radius;
                    Field((Radius + alt) / Radius, 0f, 0.0, out bool i, out bool o, out bool m);
                    if (s > 0 && (i != pi || o != po || m != pm))
                        cuts.Add(0.5 * (alt + prevAlt));
                    pi = i; po = o; pm = m;
                    prevAlt = alt;
                }
            }
            cuts.Sort();

            var bands = new List<Band>();
            for (int c = 0; c + 1 < cuts.Count; c++)
            {
                double lo = cuts[c], hi = cuts[c + 1];
                if (hi - lo < 1.0)
                    continue;
                double rep = Core.Slices.Rep(lo, hi);
                Field((Radius + rep) / Radius, 0f, 0.0, out bool inner, out bool outer, out bool magneto);
                var band = new Band { AltMin = lo, AltMax = hi, AltRep = rep, High = rep > Threshold, Inner = inner, Outer = outer, Magneto = magneto };
                Band last = bands.Count > 0 ? bands[bands.Count - 1] : null;
                if (last != null && last.High == band.High && last.Inner == band.Inner && last.Outer == band.Outer && last.Magneto == band.Magneto)
                {
                    last.AltMax = hi;
                    last.AltRep = Core.Slices.Rep(last.AltMin, last.AltMax);
                }
                else
                    bands.Add(band);
            }
            return bands;
        }
    }
}
