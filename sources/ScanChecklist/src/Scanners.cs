using System;
using System.Collections.Generic;
using System.Linq;

namespace ScanChecklist
{
    /// <summary>One scanner module of a part: its SCANsat scan bits and altitudes, m (its cfg's min_alt, max_alt, best_alt;
    /// NaN when the module has no such field).</summary>
    public sealed class ScannerModule
    {
        public AvailablePart Part;
        public int Bits;
        public double MinAlt, MaxAlt, BestAlt;
    }

    /// <summary>
    /// The scanners of the game and of the vessel in the editor. A scanner is a part module «SCANsat» or
    /// «ModuleSCANresourceScanner» (SCANsat's stock-scanner module: M700, M4435) whose field sensorType has the scan's bit;
    /// read by module name and field name, not by a list of parts — parts of later mods come in by themselves. One module may
    /// carry several scans (MS-R: 140 = resources low res + biomes + images low res); a part may have several modules
    /// (the iHAL probe of KSP Interstellar: 24 and 1). Kerbalism's KerbalismScansat sits beside SCANsat's module and has no
    /// sensorType of its own.
    /// </summary>
    public static class Scanners
    {
        static List<ScannerModule> all;
        static bool noSensorTypeLogged;
        static readonly HashSet<string> failLogged = new HashSet<string>();

        /// <summary>Every scanner module of every loaded part, from the prefabs; read once a game (they never change). Built
        /// whole before it is kept: a part that fails is left out with a warning, the rest still count.</summary>
        public static IReadOnlyList<ScannerModule> All
        {
            get
            {
                if (all != null) return all;
                var list = new List<ScannerModule>();
                foreach (var ap in PartLoader.LoadedPartsList)
                {
                    try
                    {
                        if (ap?.partPrefab == null) continue;
                        foreach (PartModule pm in ap.partPrefab.Modules)
                        {
                            var m = Read(pm, ap.name);
                            if (m == null) continue;
                            m.Part = ap;
                            list.Add(m);
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Warning($"part {ap?.name} not read for scanners: {e}");
                    }
                }
                all = list;
                Log.Info($"{all.Count} scanner modules on {all.Select(m => m.Part).Distinct().Count()} parts");
                return all;
            }
        }

        /// <summary>
        /// The module's scan bits and altitudes, or null when it is no scanner. A module of a scanner's name without
        /// sensorType (SCANsat changed) — one warning a game: then no scanner is found and the window says so, rather
        /// than «nothing unlocked». A module that fails to read — one warning per part and module, the part counts as
        /// no scanner (a red cross, never a false green).
        /// </summary>
        static ScannerModule Read(PartModule pm, string partName)
        {
            if (pm == null || (pm.moduleName != "SCANsat" && pm.moduleName != "ModuleSCANresourceScanner")) return null;
            try
            {
                var field = pm.Fields["sensorType"];
                if (field == null)
                {
                    if (!noSensorTypeLogged)
                    {
                        noSensorTypeLogged = true;
                        Log.Warning($"{pm.moduleName} of {partName} has no field sensorType (SCANsat of another version?) — its scans are not known");
                    }
                    return null;
                }
                var type = field.GetValue(pm);
                if (type == null) return null;
                int bits = Convert.ToInt32(type);
                if (bits == 0) return null;   // SCAN MapTraq: no scan
                return new ScannerModule
                {
                    Bits = bits,
                    MinAlt = Number(pm, "min_alt"),
                    MaxAlt = Number(pm, "max_alt"),
                    BestAlt = Number(pm, "best_alt"),
                };
            }
            catch (Exception e)
            {
                if (failLogged.Add(partName + "|" + pm.moduleName))
                    Log.Warning($"scanner {partName} ({pm.moduleName}) not read: {e}");
                return null;
            }
        }

        static double Number(PartModule pm, string field)
        {
            var v = pm.Fields[field]?.GetValue(pm);
            return v == null ? double.NaN : Convert.ToDouble(v);
        }

        /// <summary>
        /// The part can be put on a vessel in this editor, as the parts list would offer it: not hidden (TechHidden, or
        /// category «none» — that is how mods and this build's zzz_HideParts hide a part), and in a game with research its
        /// node researched and the part bought (or it is an experimental part of a contract). A sandbox has no R&amp;D: every
        /// part not hidden.
        /// </summary>
        public static bool Unlocked(AvailablePart ap)
        {
            if (ap == null || ap.TechHidden || ap.category == PartCategories.none) return false;
            if (ResearchAndDevelopment.Instance == null) return true;
            return (ResearchAndDevelopment.PartTechAvailable(ap) && ResearchAndDevelopment.PartModelPurchased(ap))
                   || ResearchAndDevelopment.IsExperimentalPart(ap);
        }

        /// <summary>The unlocked scanner modules of one scan.</summary>
        public static List<ScannerModule> UnlockedOf(int type) => All.Where(m => (m.Bits & type) != 0 && Unlocked(m.Part)).ToList();

        /// <summary>The vessel in the editor: its parts with a scanner and the scan bits of all their scanner modules.</summary>
        public static List<KeyValuePair<Part, int>> OnShip(ShipConstruct ship)
        {
            var found = new List<KeyValuePair<Part, int>>();
            if (ship?.parts == null) return found;
            foreach (var p in ship.parts)
            {
                if (p == null) continue;
                int bits = 0;
                foreach (PartModule pm in p.Modules)
                    bits |= Read(pm, p.partInfo?.name ?? p.name)?.Bits ?? 0;
                if (bits != 0) found.Add(new KeyValuePair<Part, int>(p, bits));
            }
            return found;
        }
    }
}
