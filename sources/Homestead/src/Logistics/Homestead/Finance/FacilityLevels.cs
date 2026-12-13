using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Upgradeables;

namespace Homestead.Finance
{
    /// <summary>
    /// Building levels in any scene (todo/finance-module-tz.md, Ф-3; moved from BureaucracyFix 0.3.0, MIT, see
    /// Finance/NOTICE.txt). Buildings are loaded only in the Space Center: elsewhere KSP knows each building's level only as
    /// a fraction of the way (0 = first level, 1 = last), and turning it into a level number needs the number of levels,
    /// which KSP tells only while the building is loaded. So it is learned in the Space Center and kept in
    /// GameData/Homestead/PluginData/FacilityLevels.cfg (it does not change during a game; deleting the file resets it).
    /// A building whose count is not known yet counts as level 1 with a warning in KSP.log.
    /// </summary>
    internal static class FacilityLevels
    {
        static readonly Dictionary<string, int> LevelCounts = new Dictionary<string, int>();
        static readonly HashSet<string> Warned = new HashSet<string>();
        static bool _loaded;

        static string CachePath =>
            Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "Homestead", "PluginData", "FacilityLevels.cfg");

        /// <summary>1-based level of a building by its short name (Administration, VehicleAssemblyBuilding...):
        /// the facility whose id contains the name, as Bureaucracy looked it up. 1 when the building is unknown.</summary>
        public static int Level(string name)
        {
            Load();
            foreach (var entry in ScenarioUpgradeableFacilities.protoUpgradeables)
            {
                if (!entry.Key.Contains(name))
                    continue;
                var proto = entry.Value;
                if (proto.facilityRefs.Count > 0)
                {
                    UpgradeableFacility facility = proto.facilityRefs[0];
                    Remember(entry.Key, facility.MaxLevel + 1);
                    return facility.FacilityLevel + 1;
                }
                if (!LevelCounts.TryGetValue(entry.Key, out int count))
                {
                    if (Warned.Add(entry.Key))
                        Debug.LogWarning($"[Homestead] finance: {entry.Key}: number of levels not known yet (visit the Space Center once), counted as level 1");
                    return 1;
                }
                return Mathf.RoundToInt(proto.GetLevel() * (count - 1)) + 1;
            }
            return 1;
        }

        /// <summary>Is there a facility whose id contains the name? A name that
        /// matches nothing is reported once.</summary>
        public static bool Exists(string name)
        {
            foreach (var key in ScenarioUpgradeableFacilities.protoUpgradeables.Keys)
                if (key.Contains(name)) return true;
            if (ScenarioUpgradeableFacilities.protoUpgradeables.Count > 0 && Warned.Add("missing:" + name))
                Debug.LogWarning($"[Homestead] finance: no building {name} in this game — no upkeep for it");
            return false;
        }

        /// <summary>Records the number of levels of every building loaded right now; returns how many were loaded.</summary>
        public static int LearnLoaded()
        {
            Load();
            int loaded = 0;
            foreach (var entry in ScenarioUpgradeableFacilities.protoUpgradeables)
            {
                if (entry.Value.facilityRefs.Count == 0)
                    continue;
                Remember(entry.Key, entry.Value.facilityRefs[0].MaxLevel + 1);
                loaded++;
            }
            return loaded;
        }

        static void Remember(string facilityId, int count)
        {
            if (LevelCounts.TryGetValue(facilityId, out int known) && known == count)
                return;
            LevelCounts[facilityId] = count;
            Debug.Log($"[Homestead] finance: {facilityId}: {count} levels");
            Save();
        }

        static void Load()
        {
            if (_loaded)
                return;
            _loaded = true;
            if (!File.Exists(CachePath))
                return;
            ConfigNode root = ConfigNode.Load(CachePath);
            if (root == null)
            {
                Debug.LogWarning($"[Homestead] finance: cannot read {CachePath}, building levels are learned again");
                return;
            }
            foreach (ConfigNode node in root.GetNodes("FACILITY"))
            {
                int count = 0;
                string id = node.GetValue("id");
                if (!string.IsNullOrEmpty(id) && node.TryGetValue("levels", ref count) && count >= 1)
                    LevelCounts[id] = count;
            }
        }

        static void Save()
        {
            try
            {
                var root = new ConfigNode();
                foreach (var entry in LevelCounts)
                {
                    ConfigNode node = root.AddNode("FACILITY");
                    node.AddValue("id", entry.Key);
                    node.AddValue("levels", entry.Value);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath));
                root.Save(CachePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] finance: cannot save {CachePath}: {e.Message}");
            }
        }
    }

    /// <summary>
    /// In the Space Center, once the buildings have spawned, remembers how many levels each one has (see
    /// <see cref="FacilityLevels"/>). Buildings appear a moment after the scene starts, so it retries for a few seconds.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.SpaceCentre, false)]
    public class FacilityLevelsLearner : MonoBehaviour
    {
        IEnumerator Start()
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                yield return new WaitForSeconds(0.5f);
                if (FacilityLevels.LearnLoaded() > 0)
                {
                    yield return new WaitForSeconds(2f);   // once more for buildings that spawned a little later
                    FacilityLevels.LearnLoaded();
                    yield break;
                }
            }
            Debug.LogWarning("[Homestead] finance: no Space Center buildings loaded after 10 s, building levels not learned this visit");
        }
    }
}
