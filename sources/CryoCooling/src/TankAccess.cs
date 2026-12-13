using System;
using System.Collections.Generic;
using HarmonyLib;

namespace CryoCooling
{
    /// <summary>
    /// The tanks the guard switches, found by name at run time (no build reference: a renamed module leaves the guard
    /// idle with a warning instead of breaking part loading). Two kinds, one per part:
    ///   - CryoTanks' ModuleCryoTank (SimpleBoiloff.dll): one bool CoolingEnabled; the cost is computed the way Kerbalism
    ///     bills it (CryoTankResourceSim.EstimateCoolingEcRate): (module CoolingCost + Σ CoolingCost of the fuels present)
    ///     × Σ amounts of those fuels / 1000, EC/s;
    ///   - KSPIE's cryostat (FNModuleCryostat and subclasses, our fork, todo/cooling-unification.md step 4): one module per
    ///     resource the tank may hold, each with its own isDisabled; only modules on the player's rule
    ///     (boiloffPercentPerHour > 0) whose resource is in the tank count, at the fork's own cost
    ///     (FNPlugin.Background.Core.CryostatRule.CoolingEcRate, called through a delegate: one formula for the guard
    ///     and the bill). A second cryostat of a part for the same resource is ignored, as the fork ignores it.
    ///     The guard switches those together; a mixed tank whose player kept one fuel's cooling off gets it back on
    ///     with the others after a shortage (a rare case, accepted).
    /// </summary>
    internal static class TankAccess
    {
        public const string ModuleName = "ModuleCryoTank";
        public const string UpdaterName = "CryoTankKerbalismUpdater";
        public const string CryostatTypeName = "FNPlugin.Storage.FNModuleCryostat";

        private static AccessTools.FieldRef<object, bool> _coolingEnabled;
        private static AccessTools.FieldRef<object, bool> _isDisabled;
        private static AccessTools.FieldRef<object, string> _resourceName;
        private static AccessTools.FieldRef<object, double> _boiloffRate;
        private static Func<double, double, double> _cryostatCost;

        /// <summary>Cooling cost of a cryostat at its rate (%/h) with this much fuel, EC/s (0 = nothing to cool).</summary>
        private static double CryostatCost(double ratePercentPerHour, double amount) => _cryostatCost(ratePercentPerHour, amount);

        /// <summary>CryoTanks' ModuleCryoTank, or null.</summary>
        public static Type ModuleType { get; private set; }

        /// <summary>KSPIE's FNModuleCryostat (fork with the player's rule), or null.</summary>
        public static Type CryostatType { get; private set; }

        public static bool Ready => _coolingEnabled != null || _isDisabled != null;

        public static void Init()
        {
            ModuleType = AccessTools.TypeByName("SimpleBoiloff.ModuleCryoTank");
            if (ModuleType == null)
                Log.Warning("SimpleBoiloff.ModuleCryoTank (CryoTanks) not found: the guard does not switch CryoTanks/BDB tanks");
            else
                try
                {
                    _coolingEnabled = AccessTools.FieldRefAccess<bool>(ModuleType, "CoolingEnabled");
                }
                catch (Exception e)
                {
                    ModuleType = null;
                    Log.Warning($"ModuleCryoTank.CoolingEnabled not found ({e.Message}): the guard does not switch CryoTanks/BDB tanks");
                }

            CryostatType = AccessTools.TypeByName(CryostatTypeName);
            if (CryostatType == null)
                Log.Info("KSPIE's FNModuleCryostat not found: the guard does not switch KSPIE cryostats");
            else
                try
                {
                    _isDisabled = AccessTools.FieldRefAccess<bool>(CryostatType, "isDisabled");
                    _resourceName = AccessTools.FieldRefAccess<string>(CryostatType, "resourceName");
                    _boiloffRate = AccessTools.FieldRefAccess<double>(CryostatType, "boiloffPercentPerHour");
                    var cost = AccessTools.Method("FNPlugin.Background.Core.CryostatRule:CoolingEcRate", new[] { typeof(double), typeof(double) });
                    if (cost == null)
                        throw new MissingMethodException("FNPlugin.Background.Core.CryostatRule.CoolingEcRate(double, double)");
                    _cryostatCost = (Func<double, double, double>)Delegate.CreateDelegate(typeof(Func<double, double, double>), cost);
                }
                catch (Exception e)
                {
                    CryostatType = null;
                    _isDisabled = null;
                    Log.Warning($"FNModuleCryostat without the fork's rule ({e.Message}): the guard does not switch KSPIE cryostats");
                }
        }

        // ---------------------------------------------------------------- CryoTanks' ModuleCryoTank (also Patches)

        public static bool GetCooling(PartModule tank) => _coolingEnabled(tank);

        public static void SetCooling(PartModule tank, bool value) => _coolingEnabled(tank) = value;

        private static bool IsCryostat(string moduleName) => moduleName == "FNModuleCryostat" || moduleName == "ModuleStorageCryostat";

        // ---------------------------------------------------------------- loaded part

        /// <summary>The part's tank for the guard, or null (no tank of a known kind).</summary>
        public static Tank Find(Part part)
        {
            if (part == null)
                return null;
            List<PartModule> cryostats = null;
            var seen = new HashSet<string>();
            for (int i = 0; i < part.Modules.Count; i++)
            {
                PartModule m = part.Modules[i];
                if (ModuleType != null && ModuleType.IsInstanceOfType(m))
                    return new Tank(part, m, null);
                // a part's second cryostat for a resource is inert in the fork: skip it here too
                if (CryostatType != null && CryostatType.IsInstanceOfType(m) && seen.Add(_resourceName(m) ?? "") && _boiloffRate(m) > 0)
                    (cryostats ?? (cryostats = new List<PartModule>())).Add(m);
            }
            return cryostats != null ? new Tank(part, null, cryostats) : null;
        }

        /// <summary>A loaded part's tank: switch and cost, whatever the kind.</summary>
        internal sealed class Tank
        {
            private readonly Part _part;
            private readonly PartModule _cryoTank;
            private readonly List<PartModule> _cryostats;

            public Tank(Part part, PartModule cryoTank, List<PartModule> cryostats)
            {
                _part = part;
                _cryoTank = cryoTank;
                _cryostats = cryostats;
            }

            /// <summary>Cooling cost of one cryostat now (0: its fuel is not in the tank).</summary>
            private double Cost(PartModule cryostat)
            {
                PartResource r = _part.Resources.Get(_resourceName(cryostat));
                return r != null ? CryostatCost(_boiloffRate(cryostat), r.amount) : 0;
            }

            /// <summary>Cooling on (a cryostat: any of the fuels in the tank cooled).</summary>
            public bool IsOn
            {
                get
                {
                    if (_cryoTank != null)
                        return _coolingEnabled(_cryoTank);
                    foreach (PartModule c in _cryostats)
                        if (!_isDisabled(c) && Cost(c) > 0)
                            return true;
                    return false;
                }
            }

            /// <summary>
            /// Switch the cooling; true if anything changed. A cryostat whose fuel is not in the tank is left as it is, so
            /// a tank emptied while switched off for a shortage keeps its mark and is switched on once it holds fuel again.
            /// </summary>
            public bool Set(bool on)
            {
                if (_cryoTank != null)
                {
                    bool was = _coolingEnabled(_cryoTank);
                    _coolingEnabled(_cryoTank) = on;
                    return was != on;
                }
                bool changed = false;
                foreach (PartModule c in _cryostats)
                    if (Cost(c) > 0 && _isDisabled(c) == on)
                    {
                        _isDisabled(c) = !on;
                        changed = true;
                    }
                return changed;
            }

            /// <summary>A CryoTanks ModuleCryoTank tank (its window lines are CryoPowerGuard's); false for KSPIE cryostats.</summary>
            public bool IsCryoTank => _cryoTank != null;

            /// <summary>What cooling costs now, EC/s, on or off (0: nothing cryogenic in the tank).</summary>
            public double Rate
            {
                get
                {
                    if (_cryoTank != null)
                        return CoolingRate(_part);
                    double rate = 0;
                    foreach (PartModule c in _cryostats)
                        rate += Cost(c);
                    return rate;
                }
            }
        }

        // ---------------------------------------------------------------- unloaded part (snapshot)

        /// <summary>The snapshot's tank for the guard, or null.</summary>
        public static ProtoTank Find(ProtoPartSnapshot part)
        {
            if (part == null)
                return null;
            List<ProtoPartModuleSnapshot> cryostats = null;
            for (int i = 0; i < part.modules.Count; i++)
            {
                ProtoPartModuleSnapshot m = part.modules[i];
                if (m.moduleName == ModuleName)
                    return ModuleType != null ? new ProtoTank(part, m, null, null) : null;
                if (IsCryostat(m.moduleName))
                    (cryostats ?? (cryostats = new List<ProtoPartModuleSnapshot>())).Add(m);
            }
            if (cryostats == null || CryostatType == null)
                return null;
            CryostatSpec[] spec = CryostatSpecFor(part.partInfo);
            if (spec == null)
                return null;
            if (spec.Length != cryostats.Count)
            {
                Log.ErrorOnce("cryostat count " + part.partName, $"{part.partName}: {cryostats.Count} cryostat modules in the save, {spec.Length} on the part: its cooling is not guarded in the background");
                return null;
            }
            return new ProtoTank(part, null, cryostats, spec);
        }

        internal sealed class ProtoTank
        {
            private readonly ProtoPartSnapshot _part;
            private readonly ProtoPartModuleSnapshot _cryoTank;
            private readonly List<ProtoPartModuleSnapshot> _cryostats;
            private readonly CryostatSpec[] _spec;

            public ProtoTank(ProtoPartSnapshot part, ProtoPartModuleSnapshot cryoTank, List<ProtoPartModuleSnapshot> cryostats, CryostatSpec[] spec)
            {
                _part = part;
                _cryoTank = cryoTank;
                _cryostats = cryostats;
                _spec = spec;
            }

            private double Amount(string resource)
            {
                for (int i = 0; i < _part.resources.Count; i++)
                    if (_part.resources[i].resourceName == resource)
                        return _part.resources[i].amount;
                return 0;
            }

            private double Cost(int i) => _spec[i].Rate > 0 ? CryostatCost(_spec[i].Rate, Amount(_spec[i].Resource)) : 0;

            // A missing isDisabled reads as off, the default of a rule cryostat (the fork's BackgroundUpdate reads it so).
            private bool Disabled(int i) => GetBool(_cryostats[i], "isDisabled", true);

            public bool IsOn
            {
                get
                {
                    if (_cryoTank != null)
                        return GetBool(_cryoTank, "CoolingEnabled", false);
                    for (int i = 0; i < _cryostats.Count; i++)
                        if (Cost(i) > 0 && !Disabled(i))
                            return true;
                    return false;
                }
            }

            /// <summary>Switch the cooling in the snapshot; true if anything changed (see Tank.Set).</summary>
            public bool Set(bool on)
            {
                if (_cryoTank != null)
                {
                    bool was = GetBool(_cryoTank, "CoolingEnabled", false);
                    _cryoTank.moduleValues.SetValue("CoolingEnabled", on ? "True" : "False", true);
                    return was != on;
                }
                bool changed = false;
                for (int i = 0; i < _cryostats.Count; i++)
                    if (Cost(i) > 0 && Disabled(i) == on)
                    {
                        _cryostats[i].moduleValues.SetValue("isDisabled", on ? "False" : "True", true);
                        changed = true;
                    }
                return changed;
            }

            public double Rate
            {
                get
                {
                    if (_cryoTank != null)
                        return CoolingRate(_part);
                    double rate = 0;
                    for (int i = 0; i < _cryostats.Count; i++)
                        rate += Cost(i);
                    return rate;
                }
            }

            private static bool GetBool(ProtoPartModuleSnapshot m, string key, bool missing) =>
                bool.TryParse(m.moduleValues.GetValue(key), out bool b) ? b : missing;
        }

        internal struct CryostatSpec
        {
            public string Resource;
            public double Rate;
        }

        private static readonly Dictionary<string, CryostatSpec[]> CryostatSpecs = new Dictionary<string, CryostatSpec[]>();

        /// <summary>
        /// The part's cryostats in module order, from the prefab (the save has the switches, the prefab the resource and
        /// the rate). Snapshot modules keep the prefab's order of same-named modules, so they pair up by position. A second
        /// cryostat for a resource gets rate 0: the fork leaves it inert.
        /// </summary>
        private static CryostatSpec[] CryostatSpecFor(AvailablePart info)
        {
            if (info == null || info.partPrefab == null)
                return null;
            if (CryostatSpecs.TryGetValue(info.name, out CryostatSpec[] spec))
                return spec;
            var list = new List<CryostatSpec>();
            var seen = new HashSet<string>();
            foreach (PartModule m in info.partPrefab.Modules)
                if (CryostatType.IsInstanceOfType(m))
                {
                    string resource = _resourceName(m);
                    list.Add(new CryostatSpec { Resource = resource, Rate = seen.Add(resource ?? "") ? _boiloffRate(m) : 0 });
                }
            spec = list.ToArray();
            CryostatSpecs[info.name] = spec;
            return spec;
        }

        // ---------------------------------------------------------------- ModuleCryoTank cost (Kerbalism's formula)

        /// <summary>Cooling cost of a loaded ModuleCryoTank tank, EC/s, as Kerbalism bills it.</summary>
        public static double CoolingRate(Part part)
        {
            Spec spec = SpecFor(part.partInfo);
            if (spec == null)
                return 0;
            double costs = spec.ModuleCost, amount = 0;
            for (int i = 0; i < spec.Fuels.Length; i++)
            {
                PartResource r = part.Resources.Get(spec.Fuels[i]);
                if (r == null || r.amount <= double.Epsilon)
                    continue;
                costs += spec.Costs[i];
                amount += r.amount;
            }
            return costs > 0 ? costs * amount * 0.001 : 0;
        }

        /// <summary>
        /// What a loaded ModuleCryoTank tank boils off without cooling: units per hour (Σ BoiloffRate % × amount of the
        /// fuels present, as Kerbalism's CryoUtils.ApplyBoiloffAmount over an hour, to first order) and that as a share of
        /// its fuel, % per hour.
        /// </summary>
        public static void Boiloff(Part part, out double unitsPerHour, out double percentPerHour)
        {
            unitsPerHour = 0;
            percentPerHour = 0;
            Spec spec = SpecFor(part.partInfo);
            if (spec == null)
                return;
            double amount = 0;
            for (int i = 0; i < spec.Fuels.Length; i++)
            {
                PartResource r = part.Resources.Get(spec.Fuels[i]);
                if (r == null || r.amount <= double.Epsilon)
                    continue;
                unitsPerHour += spec.Rates[i] * 0.01 * r.amount;
                amount += r.amount;
            }
            percentPerHour = amount > 0 ? unitsPerHour / amount * 100 : 0;
        }

        /// <summary>Cooling cost of an unloaded ModuleCryoTank tank from its snapshot, EC/s.</summary>
        public static double CoolingRate(ProtoPartSnapshot part)
        {
            Spec spec = SpecFor(part.partInfo);
            if (spec == null)
                return 0;
            double costs = spec.ModuleCost, amount = 0;
            for (int i = 0; i < spec.Fuels.Length; i++)
            {
                for (int j = 0; j < part.resources.Count; j++)
                {
                    ProtoPartResourceSnapshot r = part.resources[j];
                    if (r.resourceName != spec.Fuels[i] || r.amount <= double.Epsilon)
                        continue;
                    costs += spec.Costs[i];
                    amount += r.amount;
                    break;
                }
            }
            return costs > 0 ? costs * amount * 0.001 : 0;
        }

        private sealed class Spec
        {
            public float ModuleCost;
            public string[] Fuels;
            public float[] Costs;
            /// <summary>BoiloffRate of each fuel, % per hour.</summary>
            public float[] Rates;
        }

        private static readonly Dictionary<string, Spec> Specs = new Dictionary<string, Spec>();

        /// <summary>The part's first ModuleCryoTank as configured (Kerbalism also uses the first one).</summary>
        private static Spec SpecFor(AvailablePart info)
        {
            if (info == null)
                return null;
            if (Specs.TryGetValue(info.name, out Spec spec))
                return spec;
            ConfigNode module = null;
            if (info.partConfig != null)
                foreach (ConfigNode m in info.partConfig.GetNodes("MODULE"))
                    if (m.GetValue("name") == ModuleName)
                    {
                        module = m;
                        break;
                    }
            if (module != null)
            {
                var fuels = new List<string>();
                var costs = new List<float>();
                var rates = new List<float>();
                foreach (ConfigNode fuel in module.GetNodes("BOILOFFCONFIG"))
                {
                    string name = fuel.GetValue("FuelName");
                    if (string.IsNullOrEmpty(name))
                        continue;
                    float.TryParse(fuel.GetValue("CoolingCost"), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float cost);
                    if (!float.TryParse(fuel.GetValue("BoiloffRate"), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float rate))
                        Log.WarningOnce("rate " + info.name + " " + name,
                            $"{info.name}: {name} has no readable BoiloffRate ('{fuel.GetValue("BoiloffRate")}'): its boiloff line counts it as 0");
                    fuels.Add(name);
                    costs.Add(cost);
                    rates.Add(rate);
                }
                float.TryParse(module.GetValue("CoolingCost"), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out float moduleCost);
                spec = new Spec { ModuleCost = moduleCost, Fuels = fuels.ToArray(), Costs = costs.ToArray(), Rates = rates.ToArray() };
            }
            if (spec == null && module == null)
                Log.Warning($"{info.name}: no MODULE[{ModuleName}] in the part config: its cooling cost is 0 for the guard and it has no boiloff line");
            Specs[info.name] = spec;
            return spec;
        }
    }
}
