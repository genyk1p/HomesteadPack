using System;
using System.Linq;
using System.Reflection;
using Homestead.Bases.Core;
using UnityEngine;

namespace Homestead.Bases
{
    /// <summary>Game side of the flat site search: terrain heights, water, biome of a point.</summary>
    public static class Terrain
    {
        /// <summary>Height above datum, metres (negative under the sea).</summary>
        public static Func<double, double, double> Height(CelestialBody body)
        {
            return (lat, lon) => body.TerrainAltitude(lat, lon, true);
        }

        /// <summary>Dry ground in the biome.</summary>
        public static Func<double, double, bool> Usable(CelestialBody body, string biome)
        {
            return (lat, lon) =>
                (!body.ocean || body.TerrainAltitude(lat, lon, true) >= 1d)
                && ScienceUtil.GetExperimentBiome(body, lat, lon) == biome;
        }

        /// <summary>Radius of a new base at a point: the flat area there, at least 200 m, at most the setting.</summary>
        public static double BaseRadius(CelestialBody body, double latitude, double longitude)
        {
            var max = BasesOptions.Radius;
            try
            {
                var flat = FlatSites.FlatRadius(Height(body), latitude, longitude, body.Radius, BasesOptions.MaxSlope, max);
                return Math.Max(BasesOptions.MinRadius, Math.Min(max, flat));
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] bases: flat area measure failed, default radius used: " + e.Message);
                return max;
            }
        }
    }

    /// <summary>MechJeb landing target, by reflection (Homestead does not depend on MechJeb).</summary>
    public static class MechJebBridge
    {
        private static bool _looked;
        private static MethodInfo _getMasterMechJeb;

        /// <summary>Null if the target was set, else why not.</summary>
        public static string SetLandingTarget(Vessel vessel, CelestialBody body, double latitude, double longitude)
        {
            try
            {
                if (!_looked)
                {
                    _looked = true;
                    var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "MechJeb2")?.assembly;
                    _getMasterMechJeb = assembly?.GetType("MuMech.VesselExtensions")?.GetMethod("GetMasterMechJeb",
                        BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Vessel) }, null);
                }
                if (_getMasterMechJeb == null || vessel == null)
                    return Homestead.Loc.T("#LOC_Homestead_Sites_NoMechJeb");
                var core = _getMasterMechJeb.Invoke(null, new object[] { vessel });
                if (core == null)
                    return Homestead.Loc.T("#LOC_Homestead_Sites_NoMechJeb");
                var coreType = core.GetType();
                var target = coreType.GetField("Target")?.GetValue(core) ?? coreType.GetProperty("Target")?.GetValue(core);
                var set = target?.GetType().GetMethod("SetPositionTarget", new[] { typeof(CelestialBody), typeof(double), typeof(double) });
                if (set == null)
                    return Homestead.Loc.T("#LOC_Homestead_Sites_NoMechJeb");
                set.Invoke(target, new object[] { body, latitude, longitude });
                Debug.Log($"[Homestead] bases: MechJeb landing target {body.name} {latitude:F4}, {longitude:F4}");
                return null;
            }
            catch (Exception e)
            {
                Debug.LogError("[Homestead] bases: MechJeb target failed: " + e);
                return Homestead.Loc.T("#LOC_Homestead_Sites_NoMechJeb");
            }
        }
    }
}
