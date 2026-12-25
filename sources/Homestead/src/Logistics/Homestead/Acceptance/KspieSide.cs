using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Homestead.Acceptance
{
    /// <summary>A KSPIE reactor aboard: its part and module, what its own tanks hold, what it burns from the common ones.</summary>
    internal sealed class ReactorAboard
    {
        public Part Part;
        public PartModule Module;
        /// <summary>ПМ8 в: the resources of the part that are the reactor's own (its fuel, its products, the lithium).</summary>
        public readonly HashSet<string> Own = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Its fuels taken from the common tanks (consumeGlobal).</summary>
        public readonly HashSet<string> Common = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>It ran when the measurement began.</summary>
        public bool WasOn;
        /// <summary>The fuel mode it runs on (REACTOR_FUEL_MODE), and its name for the player.</summary>
        public string Mode, FuelTitle;
    }

    /// <summary>The keeping of a low orbit while a dish collects gas (KSPIE's ScoopOrbitKeeping, ours), as it stands on a ship.</summary>
    internal sealed class ScoopAboard
    {
        /// <summary>The fork is older than the mode: the dish has no module of it.</summary>
        public bool OldFork;
        public PartModule Module;
        /// <summary>«Off», «Working», «WaitFull», «WaitDocked».</summary>
        public string State = "Off";
        /// <summary>On: it works, or waits for room in the tanks.</summary>
        public bool Keeping;
        /// <summary>Why it stopped, a word of the player's language; what is docked to it.</summary>
        public string StopReason = "", Extra = "";
        /// <summary>The reason is of a trial that did not succeed: a whole sentence, the scoop never ran.</summary>
        public bool Refused;
        /// <summary>t of gas a day it collects, its engine's share too.</summary>
        public double GasT;
        /// <summary>The propellant of its engines, by the names of the node.</summary>
        public List<string> Eats = new List<string>();
        /// <summary>What the ship has tanks for, by the names of the node.</summary>
        public HashSet<string> Tanks = new HashSet<string>();
    }

    /// <summary>KSPIE for the acceptance of ships, by name: without it a ship simply has no reactors of its own.</summary>
    internal static class KspieSide
    {
        const string ReactorType = "FNPlugin.Reactors.InterstellarReactor", Lithium = "Lithium6";
        static Type reactor;
        static bool looked;
        static readonly HashSet<string> warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The share of <paramref name="resource"/> in a tank of the part that goes by itself, a second (KSPIE's FNRadioactiveDecay whose
        /// product is none or a bus, WasteHeat — a battery's own discharge; it takes from the tank past its arrow; tritium that becomes helium is not that). 0 — none.</summary>
        internal static double Fades(Part p, string resource)
        {
            double k = 0;
            foreach (PartModule pm in p.Modules)
            {
                if (pm == null || pm.moduleName != "ModuleElementRadioactiveDecay" && pm.moduleName != "FNRadioactiveDecay") continue;
                var t = pm.GetType();
                if (HarmonyLib.AccessTools.Field(t, "resourceName")?.GetValue(pm) as string == resource && (!(HarmonyLib.AccessTools.Field(t, "decayProduct")?.GetValue(pm) is string product) || product.Length == 0 || AcceptanceConfig.IsBus(product))
                    && HarmonyLib.AccessTools.Field(t, "decayConstant")?.GetValue(pm) is double c && c > 0) k += c;
            }
            return k;
        }

        internal static Type Reactor
        {
            get
            {
                if (!looked)
                {
                    looked = true;
                    reactor = AccessTools.TypeByName(ReactorType);
                    if (reactor == null && AccessTools.TypeByName("FNPlugin.PluginSettings") != null)
                        Debug.LogError($"[Homestead] acceptance: KSPIE without {ReactorType} (changed?) — the reactors of a ship are not seen");
                }
                return reactor;
            }
        }

        internal static List<ReactorAboard> Reactors(Vessel v)
        {
            var list = new List<ReactorAboard>();
            if (Reactor == null) return list;
            foreach (var p in v.parts)
                foreach (PartModule m in p.Modules)
                    if (Reactor.IsInstanceOfType(m)) list.Add(Read(p, m));
            return list;
        }

        static ReactorAboard Read(Part p, PartModule m)
        {
            var r = new ReactorAboard { Part = p, Module = m };
            r.Own.Add(Lithium);
            r.WasOn = On(m);
            r.Mode = Get(m, "fuel_mode_variant") as string;
            r.FuelTitle = Get(m, "fuel_mode_name") as string;
            try
            {
                // the field, not the property: that one sets a default fuel on a reactor without one
                var now = Get(m, "_currentFuelMode");
                if (!List(Get(m, "fuelModes")).Any() || now == null) throw new InvalidOperationException("no fuel modes");
                foreach (var type in List(Get(m, "fuelModes")))
                    foreach (var variant in List(Get(type, "Variants")))
                    {
                        foreach (var f in List(Get(variant, "ReactorFuels")))
                            if (!(bool)Get(f, "ConsumeGlobal")) r.Own.Add((string)Get(f, "ResourceName"));
                        foreach (var f in List(Get(variant, "ReactorProducts")))
                            if (!(bool)Get(f, "ProduceGlobal")) r.Own.Add((string)Get(f, "ResourceName"));
                    }
                foreach (var variant in List(Get(now, "Variants")))
                    foreach (var f in List(Get(variant, "ReactorFuels")))
                        if ((bool)Get(f, "ConsumeGlobal")) r.Common.Add((string)Get(f, "ResourceName"));
            }
            catch (Exception e)
            {
                // the whole part is then taken for the reactor's own: its tanks stay untouched
                foreach (PartResource res in p.Resources) r.Own.Add(res.resourceName);
                if (warned.Add(p.partInfo?.name ?? "?"))
                    Debug.LogError($"[Homestead] acceptance: the fuels of the reactor {p.partInfo?.name} not read (KSPIE changed?) — every tank of its part is left alone: {e}");
            }
            return r;
        }

        static IEnumerable<object> List(object o)
        {
            if (o is IEnumerable e)
                foreach (var x in e)
                    if (x != null) yield return x;
        }

        /// <summary>A field or a property by name, of any class up the line.</summary>
        internal static object Get(object o, string name)
        {
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                var f = t.GetField(name, Own);
                if (f != null) return f.GetValue(o);
                var p = t.GetProperty(name, Own);
                if (p != null && p.CanRead) return p.GetValue(o, null);
            }
            throw new MissingMemberException(o.GetType().FullName, name);
        }

        internal struct FuelNeed
        {
            public string Resource;
            public double Have, Need;
        }

        static double Number(object o, string name) => Convert.ToDouble(Get(o, name));

        /// <summary>
        /// ПМ4, ПМ-Ф11: the fuel <paramref name="r"/> burns in <paramref name="seconds"/> giving <paramref name="electricMW"/>, by the
        /// game's formula (InterstellarReactor.ConsumeReactorFuel): MJ × the fuel's use a MJ ÷ the part's fuel efficiency, at no less
        /// than its minimum power, with the margin — against what is there. Fuels the game only simulates are left out.
        /// </summary>
        internal static List<FuelNeed> FuelNeeds(ReactorAboard r, double electricMW, double seconds)
        {
            var needs = new List<FuelNeed>();
            double efficiency = Math.Max(Number(r.Module, "storedIsThermalEnergyGeneratorEfficiency"), Number(r.Module, "storedIsChargedEnergyGeneratorEfficiency"));
            if (!(efficiency > 0)) efficiency = 0.3;   // not connected yet: the lowest generators of the fork
            double mj = Math.Max(electricMW / efficiency, Number(r.Module, "MinimumPower")) * seconds;
            double perFuel = Number(r.Module, "FuelEfficiency");
            var variant = Get(r.Module, "CurrentFuelVariant");
            if (variant == null || !(perFuel > 0)) return needs;
            foreach (var f in List(Get(variant, "ReactorFuels")))
            {
                if ((bool)Get(f, "Simulate")) continue;
                string name = (string)Get(f, "ResourceName");
                double need = mj * Number(f, "AmountFuelUsePerMj") * Number(r.Module, "fuelUsePerMJMult") / perFuel * Core.AcceptNumbers.Margin;
                double have;
                if ((bool)Get(f, "ConsumeGlobal"))
                    r.Part.vessel.GetConnectedResourceTotals(PartResourceLibrary.Instance.GetDefinition(name)?.id ?? 0, out have, out _);
                else
                    have = r.Part.Resources.Get(name)?.amount ?? 0;
                needs.Add(new FuelNeed { Resource = name, Have = have, Need = need });
            }
            return needs;
        }

        /// <summary>ПМ-Ф6: the share of its power the reactor gives for its products piled up or its lithium run low (1 — all).</summary>
        internal static double PowerShare(ReactorAboard r)
        {
            double full = Number(r.Module, "NormalisedMaximumPower");
            return full > 0 ? Number(r.Module, "MaximumPower") / full : 1;
        }

        const string ScoopModule = "ScoopOrbitKeeping", ScoopDish = "kspieParticleScoop";

        /// <summary>The gas scoop of a ship: the module that is on, else the first one; null — no dish aboard. One place reads its fields: a fork without them
        /// is <see cref="ScoopAboard.OldFork"/>, not an error.</summary>
        internal static ScoopAboard Scoop(Vessel v)
        {
            ScoopAboard best = null;
            foreach (var p in v.parts)
            {
                var module = p.Modules.Cast<PartModule>().FirstOrDefault(m => m != null && m.moduleName == ScoopModule);
                if (module == null)
                {
                    if (p.partInfo?.name == ScoopDish) best = best ?? new ScoopAboard { OldFork = true };
                    continue;
                }
                ScoopAboard now;
                try
                {
                    now = new ScoopAboard
                    {
                        Module = module, State = (string)Get(module, "scoopState"), Keeping = (bool)Get(module, "scoopKeeping"),
                        StopReason = (string)Get(module, "scoopStopReason") ?? "", Refused = (bool)Get(module, "scoopRefused"), Extra = (string)Get(module, "scoopExtra") ?? "", GasT = Number(module, "scoopGasTPerDay"),
                    };
                    now.Eats = ((string)Get(module, "scoopPropellant") ?? "").Split(';').Select(x => x.Split('=')[0]).Where(x => x.Length > 0)
                        .Select(x => AcceptanceConfig.AliasOf(x) ?? x).ToList();
                    now.Tanks = new HashSet<string>(v.parts.SelectMany(q => q.Resources).Where(r => r.flowState && r.maxAmount > 0).Select(r => AcceptanceConfig.AliasOf(r.resourceName) ?? r.resourceName));
                }
                catch (MissingMemberException e)
                {
                    if (warned.Add(ScoopModule)) Debug.LogError($"[Homestead] acceptance: the gas scoop of KSPIE is not read (another version of the fork): {e.Message}");
                    now = new ScoopAboard { OldFork = true };
                }
                // the one that works, else the one that waits, else the one that says why it stopped
                int Weight(ScoopAboard s) => s == null ? -1 : s.OldFork ? 0 : s.Keeping ? 4 : s.State != "Off" ? 3 : s.StopReason.Length > 0 ? 2 : 1;
                if (Weight(now) > Weight(best)) best = now;
            }
            return best;
        }

        /// <summary>СГ14: tells every gas scoop of a ship how it is measured (KSPIE's ScoopMeasure): <paramref name="vent"/> — full tanks do not make it wait,
        /// <paramref name="judge"/> — a shortage of power stops it. Both starts its average anew.</summary>
        internal static void ScoopMeasure(Vessel v, bool vent, bool judge)
        {
            if (v == null) return;
            foreach (var p in v.parts)
                if (p != null)
                    foreach (PartModule m in p.Modules)
                        if (m != null && m.moduleName == ScoopModule)
                            (AccessTools.Method(m.GetType(), "ScoopMeasure", new[] { typeof(bool), typeof(bool) }) ?? throw new MissingMethodException(m.GetType().Name, "ScoopMeasure"))
                                .Invoke(m, new object[] { vent, judge });
        }

        /// <summary>The dish collects above the air by the refinery's process, with no engine (KSPIE's difficulty setting is off): no node takes that.</summary>
        internal static bool ScoopsFreely(Vessel v, ICollection<string> running) =>
            running.Contains("kspie:AtmosphereProcessor") && !v.LandedOrSplashed && v.mainBody.atmosphere && v.altitude > v.mainBody.atmosphereDepth;

        static Type refinery;
        static bool refineryLooked;
        static Type Refinery
        {
            get
            {
                if (!refineryLooked)
                {
                    refineryLooked = true;
                    refinery = AccessTools.TypeByName("FNPlugin.Refinery.InterstellarRefineryController");
                }
                return refinery;
            }
        }

        /// <summary>The processes of KSPIE and of the game running aboard (ПМ13), by the names of the config: «kspie:class»,
        /// «stock:name of the converter», «harvest:drill». Kerbalism's are read from its brokers.</summary>
        internal static void Running(Vessel v, HashSet<string> into)
        {
            if (Scoop(v)?.Keeping == true) into.Add(Core.JoinRules.Scoop);
            foreach (var p in v.parts)
                foreach (PartModule m in p.Modules)
                {
                    if (Refinery != null && Refinery.IsInstanceOfType(m))
                    {
                        if (Get(m, "refinery_is_enabled") is bool on && on && Get(m, "currentActivity") is object activity)
                            into.Add("kspie:" + activity.GetType().Name);
                    }
                    else if (m.moduleName == "UniversalCrustExtractor" || m.moduleName == "RegolithCollector")
                    {
                        if (Get(m, "bIsEnabled") is bool on && on) into.Add("kspie:" + m.moduleName);
                    }
                    else if (m.moduleName == "AntimatterFactory" || m.moduleName == "MetallicHydrogenFactory")
                    {
                        if (Get(m, "isActive") is bool on && on) into.Add("kspie:" + m.moduleName);
                    }
                    else if (m is ModuleResourceHarvester h)
                    {
                        if (h.IsActivated) into.Add(Harvest);
                    }
                    else if (m is ModuleResourceConverter c && c.IsActivated) into.Add("stock:" + KSP.Localization.Localizer.Format(c.ConverterName));
                }
        }

        /// <summary>The power KSPIE's refineries and the game's stock converters took in the last step, kW (В-acc-7): a plant whose product
        /// another one aboard ate is seen by it alone. A stock converter — by its recipe and its load (the bonus of an engineer, what it
        /// lacks): in Kerbalism's brokers it is one of «Others», and under time warp the game asks less charge for it than it works.</summary>
        internal static double PlantsKW(Vessel v)
        {
            double kW = 0;
            foreach (var p in v.parts)
                foreach (PartModule m in p.Modules)
                    if (Refinery != null && Refinery.IsInstanceOfType(m))
                    {
                        if (Get(m, "refinery_is_enabled") is bool on && on && Get(m, "currentActivity") != null)
                            kW += 1000 * Math.Max(0, Number(m, "consumedPowerMW"));
                    }
                    else if (m is ModuleResourceConverter c && c.IsActivated && c.inputList != null)
                        kW += c.inputList.Where(i => i.ResourceName == "ElectricCharge").Sum(i => i.Ratio) * Math.Max(0, Number(m, "lastTimeFactor"));
            return kW;
        }

        static string tanksTitle;
        /// <summary>The name KSPIE's tanks that turn a gas into liquid go by in Kerbalism's brokers (FuelSwitch/ConverterLoaded.cs).</summary>
        internal static string TanksTitle => tanksTitle ?? (tanksTitle =
            KSP.Localization.Localizer.TryGetStringByTag("#LOC_IFS_ResourceConverter_kerbalismTitle", out string text) && !string.IsNullOrEmpty(text)
                ? text : "Tank liquid/gas conversion");

        /// <summary>What KSPIE's universal drill put into the tanks in this step of <paramref name="elapsed"/> s, units by resource (its
        /// «production» goes on over a full tank), and what the game's stock drills dig — how much of it they do not tell (−1).</summary>
        internal static Dictionary<string, double> Mined(Vessel v, double elapsed)
        {
            var rates = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var p in v.parts)
                foreach (PartModule m in p.Modules)
                    if (m.moduleName == "UniversalCrustExtractor")
                    {
                        if (!(Get(m, "bIsEnabled") is bool on && on)) continue;
                        foreach (var r in List(Get(m, "localResources")))
                        {
                            string name = (string)Get(r, "ResourceName");
                            rates.TryGetValue(name, out double was);
                            rates[name] = Math.Max(0, was) + Math.Max(0, Math.Min(Number(r, "Production") * elapsed, Number(r, "SpareRoom")));
                        }
                    }
                    else if (m is ModuleResourceHarvester h && h.IsActivated && !string.IsNullOrEmpty(h.ResourceName) && !rates.ContainsKey(h.ResourceName))
                        rates[h.ResourceName] = -1;
            return rates;
        }

        internal const string Harvest = "harvest:drill";

        /// <summary>The reactor is running (its field IsEnabled).</summary>
        internal static bool On(PartModule m) => Get(m, "IsEnabled") is bool b && b;
    }
}
