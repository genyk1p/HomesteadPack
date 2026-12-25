using System;
using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;

namespace BatteryAging
{
    /// <summary>
    /// Ages the batteries of vessels that are not loaded, in their saved modules and resources, every few game hours:
    /// a satellite left alone for years wears like one that is watched. Kerbalism's background simulation then
    /// works with the reduced capacity. Loaded vessels are left to ModuleBatteryAging.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class BackgroundAging : MonoBehaviour
    {
        /// <summary>Game seconds between passes.</summary>
        private const double Interval = 6 * 3600;

        private double _lastPass = -1;
        private float _nextCheck;

        private void Start() => Chemistry.Load();

        private void Update()
        {
            GameScenes scene = HighLogic.LoadedScene;
            if (scene != GameScenes.FLIGHT && scene != GameScenes.SPACECENTER && scene != GameScenes.TRACKSTATION)
                return;
            if (Time.time < _nextCheck || FlightGlobals.Vessels == null)
                return;
            _nextCheck = Time.time + 0.5f;
            double now = Planetarium.GetUniversalTime();
            if (_lastPass >= 0 && now - _lastPass < Interval)
                return;
            _lastPass = now;
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || v.loaded || v.protoVessel == null)
                    continue;
                try
                {
                    AgeVessel(v, now);
                }
                catch (Exception e)
                {
                    Log.Error($"{v.vesselName}: {e}");
                }
            }
        }

        private class Battery
        {
            public ProtoPartSnapshot Part;
            public ProtoPartModuleSnapshot Module;
            public ProtoPartResourceSnapshot Resource;
            public Chemistry Chem;
            /// <summary>The saved base capacity is this resource's (see <see cref="ResourceNameOf"/>).</summary>
            public bool CapacityKnown;
        }

        private static void AgeVessel(Vessel v, double now)
        {
            var batteries = new List<Battery>();
            var storage = new Dictionary<string, double>();
            bool solar = false, other = false;
            foreach (ProtoPartSnapshot p in v.protoVessel.protoPartSnapshots)
            {
                if (!other && Aging.HasOtherPower(p.partInfo?.partPrefab))
                    other = true;
                foreach (ProtoPartResourceSnapshot r in p.resources)
                    storage[r.resourceName] = (storage.TryGetValue(r.resourceName, out double s) ? s : 0) + r.maxAmount;
                foreach (ProtoPartModuleSnapshot m in p.modules)
                {
                    if (m.moduleName == "ModuleDeployableSolarPanel" || m.moduleName == "SolarPanelFixer")
                        solar = true;
                    if (m.moduleName != nameof(ModuleBatteryAging))
                        continue;
                    string chemName = m.moduleValues.GetValue("chemistryName");
                    if (string.IsNullOrEmpty(chemName) || !Chemistry.All.TryGetValue(chemName, out Chemistry chem))
                        continue;
                    string resource = ResourceNameOf(p, m, out bool known);
                    ProtoPartResourceSnapshot res = p.resources.Find(r => r.resourceName == resource);
                    if (res != null)
                        batteries.Add(new Battery { Part = p, Module = m, Resource = res, Chem = chem, CapacityKnown = known });
                }
            }
            foreach (Battery b in batteries)
            {
                ConfigNode values = b.Module.moduleValues;
                double lastUT = Get(values, "lastUT", -1);
                double baseCapacity = Get(values, "baseCapacity", -1);
                if (lastUT < 0 || baseCapacity <= 0 || now <= lastUT)
                    continue;
                double damage = Get(values, "damage", 0);
                int failures = (int)Get(values, "failures", 0);
                double drain = Get(values, "drainRate", -1);
                bool solarPowered = values.GetValue("solarPowered") is string sp ? sp == "True" : solar;
                bool otherPower = values.GetValue("otherPower") is string op ? op == "True" : other;
                double rate = Aging.CycleDamageRate(v, b.Chem, storage.TryGetValue(b.Resource.resourceName, out double st) ? st : 0,
                    drain, solarPowered, otherPower, out _);
                int failed = Aging.Advance(b.Chem, now - lastUT, rate, ref damage);
                failures += failed;
                values.SetValue("damage", damage.ToString("R"), true);
                values.SetValue("failures", failures.ToString(), true);
                values.SetValue("lastUT", now.ToString("R"), true);

                if (b.CapacityKnown)
                {
                    double max = baseCapacity * Aging.CapacityFactor(b.Chem, damage, failures);
                    b.Resource.maxAmount = max;
                    if (b.Resource.amount > max)
                        b.Resource.amount = max;
                }
                if (failed > 0)
                {
                    ScreenMessages.PostScreenMessage(Localizer.Format("#BatteryAging_CellFailed", v.GetDisplayName(), b.Part.partInfo?.title ?? b.Part.partName),
                        8f, ScreenMessageStyle.UPPER_CENTER);
                    Log.Info($"{v.vesselName} (unloaded): {b.Part.partName} lost {failed} cell(s), {failures} in total");
                }
            }
        }

        /// <summary>
        /// The resource this copy ages: the one it saved (a B9PartSwitch subtype may change it), else — a save before 0.2.0 — the
        /// config's. A part that takes its capacity from the part and has not saved the resource has a base capacity of unknown
        /// units (Interstellar's dome saved 2 800 of its charge and ages its kWh now): then <paramref name="capacityKnown"/> is
        /// false, the wear grows and the capacity is left to the next start in flight.
        /// </summary>
        private static string ResourceNameOf(ProtoPartSnapshot p, ProtoPartModuleSnapshot saved, out bool capacityKnown)
        {
            capacityKnown = true;
            string aged = saved.moduleValues.GetValue("agedResource");
            if (!string.IsNullOrEmpty(aged))
                return aged;
            Part prefab = p.partInfo?.partPrefab;
            ModuleBatteryAging m = prefab != null ? prefab.FindModuleImplementing<ModuleBatteryAging>() : null;
            if (m == null)
                return "ElectricCharge";
            capacityKnown = !m.capacityFromPart;
            return m.resourceName;
        }

        private static double Get(ConfigNode n, string key, double fallback)
        {
            string s = n.GetValue(key);
            return s != null && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) ? d : fallback;
        }
    }
}
