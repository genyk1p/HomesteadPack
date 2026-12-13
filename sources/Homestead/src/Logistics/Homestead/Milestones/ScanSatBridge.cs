using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Homestead.Milestones.Core;
using UnityEngine;

namespace Homestead.Milestones
{
    /// <summary>
    /// What the survey milestones read from SCANsat, by reflection (todo/scan-milestones-tz.md, СВ-3; Homestead does not
    /// depend on it): SCANsat's coverage of a body by one scan and the scanners' ceilings for the label «unavailable». SCANsat
    /// missing — one line in KSP.log, no milestones and no tab; SCANsat of another
    /// version (no SCANUtil.GetCoverage(int, CelestialBody)) — one warning, the same.
    /// </summary>
    public static class ScanSatBridge
    {
        static bool looked;
        static Func<int, CelestialBody, double> getCoverage;
        static Dictionary<int, double> ceilings;

        /// <summary>SCANsat is there and its coverage can be read: the milestones and the tab work.</summary>
        public static bool Found
        {
            get
            {
                Look();
                return getCoverage != null;
            }
        }

        static void Look()
        {
            if (looked) return;
            looked = true;
            try
            {
                var assembly = AssemblyLoader.loadedAssemblies.FirstOrDefault(a => a.name == "SCANsat")?.assembly;
                if (assembly == null)
                {
                    Debug.Log("[Homestead] milestones: SCANsat not found — no survey milestones");
                    return;
                }
                var method = assembly.GetType("SCANsat.SCANUtil")?.GetMethod("GetCoverage", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(int), typeof(CelestialBody) }, null);
                if (method == null || method.ReturnType != typeof(double))
                {
                    Debug.LogWarning("[Homestead] milestones: SCANsat of another version (no SCANUtil.GetCoverage(int, CelestialBody)) — no survey milestones");
                    return;
                }
                getCoverage = (Func<int, CelestialBody, double>)Delegate.CreateDelegate(typeof(Func<int, CelestialBody, double>), method);
                Debug.Log("[Homestead] milestones: SCANsat found, survey milestones on");
            }
            catch (Exception e)
            {
                getCoverage = null;
                Debug.LogWarning($"[Homestead] milestones: SCANsat not readable — no survey milestones: {e}");
            }
        }

        /// <summary>The body's coverage by one scan, % (SCANUtil.GetCoverage — the cached counters, cheap). A body SCANsat has not
        /// seen yet — 0. Each scan on its own: a combined type would give their mean (SCANUtil.cs:419-432).</summary>
        public static double Coverage(int scan, CelestialBody body) => getCoverage != null && body != null ? getCoverage(scan, body) : 0;

        /// <summary>The coverages of the milestone's scans, %.</summary>
        public static double[] Coverages(MilestoneKind kind, CelestialBody body) =>
            MilestoneMath.Scans(kind).Select(s => Coverage(s, body)).ToArray();

        /// <summary>
        /// The highest max_alt, m, of the scanners of each milestone scan (2, 8, 256) among the parts the player can get: not
        /// TechHidden, TechRequired a node of the game's tree; modules «SCANsat» and «ModuleSCANresourceScanner» (Kerbalism's
        /// KerbalismScansat has no max_alt), their fields sensorType and max_alt read by name. Counted once a session. Empty when
        /// no such module was found (SCANsat changed): then every milestone is available (СК11) — one warning.
        /// </summary>
        public static IReadOnlyDictionary<int, double> Ceilings
        {
            get
            {
                if (ceilings != null) return ceilings;
                ceilings = new Dictionary<int, double>();
                try
                {
                    var techs = new HashSet<string>((AssetBase.RnDTechTree?.GetTreeTechs() ?? new ProtoTechNode[0]).Select(t => t.techID));
                    foreach (var ap in PartLoader.LoadedPartsList)
                    {
                        if (ap == null || ap.TechHidden || ap.partPrefab == null || string.IsNullOrEmpty(ap.TechRequired) || !techs.Contains(ap.TechRequired))
                            continue;
                        foreach (PartModule pm in ap.partPrefab.Modules)
                        {
                            if (pm == null || (pm.moduleName != "SCANsat" && pm.moduleName != "ModuleSCANresourceScanner")) continue;
                            var type = pm.Fields["sensorType"]?.GetValue(pm);
                            var alt = pm.Fields["max_alt"]?.GetValue(pm);
                            if (type == null || alt == null) continue;
                            int bits = Convert.ToInt32(type);
                            double top = Convert.ToDouble(alt);
                            foreach (int scan in new[] { MilestoneMath.AltimetryHiRes, MilestoneMath.Biome, MilestoneMath.ResourceHiRes })
                                if ((bits & scan) != 0 && (!ceilings.TryGetValue(scan, out double was) || top > was))
                                    ceilings[scan] = top;
                        }
                    }
                }
                catch (Exception e)
                {
                    ceilings.Clear();
                    Debug.LogWarning($"[Homestead] milestones: the scanners' ceilings not counted — every milestone available: {e}");
                    return ceilings;
                }
                if (ceilings.Count == 0)
                    Debug.LogWarning("[Homestead] milestones: no SCANsat scanner with sensorType and max_alt found — every milestone available");
                else
                {
                    Debug.Log("[Homestead] milestones: scanners' ceilings, m: " + string.Join(", ", ceilings.Select(c => $"{c.Key} {c.Value:F0}")));
                    foreach (int scan in new[] { MilestoneMath.AltimetryHiRes, MilestoneMath.Biome, MilestoneMath.ResourceHiRes })
                        if (!ceilings.ContainsKey(scan))
                            Debug.LogWarning($"[Homestead] milestones: no researchable scanner of scan {scan} — its milestones are shown unavailable");
                }
                return ceilings;
            }
        }

        /// <summary>Can the milestone's scans reach this body (СК11): the label «unavailable» when not.</summary>
        public static bool Available(MilestoneKind kind, CelestialBody body) =>
            MilestoneMath.Available(body.atmosphere ? body.atmosphereDepth : 0, body.sphereOfInfluence - body.Radius, Ceilings,
                MilestoneMath.Scans(kind));

        /// <summary>The bodies of the milestones: every body with a surface (Kerbin too).</summary>
        public static IEnumerable<CelestialBody> Bodies() =>
            (FlightGlobals.Bodies ?? new List<CelestialBody>()).Where(b => b != null && b.pqsController != null);

        /// <summary>The body is known in this game (Homestead's discovery, Discovery/): a hidden one is not shown in the tab.</summary>
        public static bool Discovered(CelestialBody body) => !Discovery.Discoveries.Hidden(body);
    }
}
