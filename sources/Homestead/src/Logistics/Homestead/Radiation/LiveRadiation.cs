using System.Collections.Generic;
using Homestead.Radiation.Core;
using UnityEngine;

namespace Homestead.Radiation
{
    /// <summary>
    /// The radiation around a vessel now by parts (И1 with the live bodies): the copy of Kerbalism's formula at the bodies' places, turn
    /// and solar cycle of this moment. Storms and emitters are not in it. Used at every step of a vessel with walls (WallPatch), so
    /// the bodies' numbers (constant while the game runs) and Kerbalism's settings (read again each minute) are kept.
    /// Only where KerbalismRadiation.Missing() is null (WallPatch is not set otherwise) or after KerbalismRadiation.Available.
    /// </summary>
    public static class LiveRadiation
    {
        static readonly Dictionary<CelestialBody, RadBody> _bodies = new Dictionary<CelestialBody, RadBody>();
        static readonly Dictionary<RadBody, CelestialBody> _back = new Dictionary<RadBody, CelestialBody>();
        static readonly Geometry _geometry = new Geometry();
        static RadSettings _settings;
        static float _settingsAt = -1000;

        static RadSettings Settings
        {
            get
            {
                if (_settings == null || Time.realtimeSinceStartup - _settingsAt > 60)
                {
                    _settings = KerbalismRadiation.Settings();
                    _settingsAt = Time.realtimeSinceStartup;
                }
                return _settings;
            }
        }

        static RadBody Body(CelestialBody body)
        {
            if (_bodies.TryGetValue(body, out var known)) return known;
            // into a table of its own first: a body half read (an exception on the way) must not stay, without its belts, for good
            var read = new Dictionary<CelestialBody, RadBody>(_bodies);
            var b = KerbalismRadiation.Body(body, read);
            foreach (var kv in read)
            {
                _bodies[kv.Key] = kv.Value;
                _back[kv.Value] = kv.Key;
            }
            return b;
        }

        /// <summary>The parts at <paramref name="position"/> (the vessel's, in the world), rad/h, before the atmosphere.</summary>
        public static RadParts Parts(Vessel v, Vector3d position, out RadSettings settings)
        {
            settings = Settings;
            var main = Body(v.mainBody);
            // what may stand before another body: the vessel's own body and its planet (a moon's)
            var parent = v.mainBody.referenceBody;
            bool moon = parent != null && parent != v.mainBody && !KerbalismRadiation.IsSun(parent);
            bool Visible(RadBody target)
            {
                var t = _back[target];
                Vector3d dir = t.position - position;
                double dist = dir.magnitude - t.Radius;
                dir = dir.normalized;
                return !Blocks(v.mainBody, t, position, dir, dist) && !(moon && Blocks(parent, t, position, dir, dist));
            }
            return RadiationCopy.Parts(main, new V3(position.x, position.y, position.z), _geometry, Visible, settings);
        }

        static bool Blocks(CelestialBody o, CelestialBody target, Vector3d from, Vector3d dir, double dist)
        {
            if (o == target) return false;
            Vector3d to = o.position - from;
            double along = Vector3d.Dot(to, dir);
            return along >= 0 && along <= dist && (dir * along - to).magnitude <= o.Radius;
        }

        /// <summary>The live bodies as the copy's geometry.</summary>
        sealed class Geometry : IRadGeometry
        {
            public V3 Position(RadBody b)
            {
                Vector3d p = _back[b].position;
                return new V3(p.x, p.y, p.z);
            }

            public V3 RotationAxis(RadBody b)
            {
                Vector3d a = _back[b].RotationAxis;
                return new V3(a.x, a.y, a.z);
            }

            public V3 MagneticPole(RadBody b) => KerbalismRadiation.MagneticPole(_back[b]);
            public double Activity(RadBody b) => KerbalismRadiation.Activity(_back[b]);
        }
    }
}
