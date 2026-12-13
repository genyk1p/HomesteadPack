using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Homestead.PartInfo.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.PartInfo
{
    /// <summary>
    /// 10в (todo/dev-next-2026-11-15.md; player's screenshots of a fuel cell: no power, no hydrogen and oxygen in the editor's
    /// tooltip): a part with modes (Kerbalism's Configure: a fuel cell, an ISRU, a greenhouse) shows in its info only the names
    /// of the modes — Configure.GetInfo lists them, and the process controllers it drives write nothing (ProcessController.GetInfo
    /// is empty once Misc.PartPrefabsTweaks has called their ModuleIsConfigured, ~56348 and ~37986); the numbers are in its
    /// «Настроить» window alone. This appends to the info of every Configure module a block per mode with its process rates
    /// (ProcessRates), for the tooltip «подробнее» of the editor and the tech tree.
    /// When: Kerbalism rebuilds the infos of these parts itself, on the first load of a save in a session (Kerbalism.OnLoad ->
    /// Misc.PartPrefabsTweaks: moduleInfos cleared and compiled again, ~56336), so a pass at the main menu would be wiped. The
    /// pass runs once per session, in the first scene after Kerbalism.IsCoreGameInitDone, and never appends twice.
    /// Kerbalism is found by name (no reference): without it, or with its members changed, one line in KSP.log and the infos
    /// stay as they are. Kerbalism itself is not changed.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class ConfigureRates : MonoBehaviour
    {
        static bool done;
        static Kerbalism kerbalism;
        static bool kerbalismTried;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_PartRates_" + key, args);

        void Start()
        {
            if (done) Destroy(this);
        }

        void Update()
        {
            if (done)
            {
                Destroy(this);
                return;
            }
            try
            {
                if (!kerbalismTried)
                {
                    kerbalismTried = true;
                    kerbalism = Kerbalism.Find();
                }
                if (kerbalism == null)
                {
                    done = true;   // logged by Find
                    Debug.LogWarning("[Homestead] part info: Kerbalism's members for the rates not found — the ignition hint of engines skipped too (it waits for Kerbalism's rebuild of the infos)");
                    PieceInfo.Run();   // todo/pieces-tz.md П3: needs no Kerbalism
                    StrayGenderTags.Run();   // needs no Kerbalism: the infos as the game built them
                    return;
                }
                if (!kerbalism.CoreInitDone()) return;   // its own rebuild of the infos is still to come
                done = true;
                try
                {
                    Run(kerbalism);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] part info: rates of Kerbalism process modes not added: {e}");
                }
                IgnitionHint.Run();   // круг «ign», Э2в: the same moment — after Kerbalism's rebuild of the infos; its own log lines
                EngineVariants.Run();   // todo/engine-variants-tooltip-tz.md: the same moment; its own log lines
                PieceInfo.Run();   // todo/pieces-tz.md П3: the same moment; its own log lines
                StrayGenderTags.Run();   // todo/ru-sickbay-gender-tz.md: after every text of the infos is written
            }
            catch (Exception e)
            {
                done = true;
                Debug.LogError($"[Homestead] part info: rates of Kerbalism process modes and the ignition hint not added: {e}");
            }
        }

        static void Run(Kerbalism k)
        {
            // a language without our texts (Kerbalism has 9, Homestead ru and en) would show raw keys in the tooltips
            if (!Localizer.TryGetStringByTag("#LOC_Homestead_PartRates_Header", out _) ||
                !Localizer.TryGetStringByTag("#LOC_Homestead_PartRates_PerSecond", out _) ||
                !Localizer.TryGetStringByTag("#LOC_Homestead_PartRates_PerHour", out _) ||
                !Localizer.TryGetStringByTag("#LOC_Homestead_PartRates_In", out _) ||
                !Localizer.TryGetStringByTag("#LOC_Homestead_PartRates_Out", out _))
            {
                Debug.LogWarning($"[Homestead] part info: no texts for the language {Localizer.CurrentLanguage}, rates of process modes not added");
                return;
            }
            int configured = 0, parts = 0, modes = 0;
            var failed = new List<string>();
            foreach (var ap in PartLoader.LoadedPartsList)
            {
                if (ap?.partPrefab == null || ap.moduleInfos == null) continue;
                if (!ap.partPrefab.Modules.Cast<PartModule>().Any(m => k.Configure.IsInstanceOfType(m))) continue;
                configured++;
                try
                {
                    int added = AddTo(k, ap);
                    if (added > 0)
                    {
                        parts++;
                        modes += added;
                    }
                }
                catch (Exception e)
                {
                    failed.Add(ap.name);
                    Debug.LogError($"[Homestead] part info: rates of process modes of «{ap.name}» not added: {e}");
                    if (e is TargetException || e is TargetParameterCountException || e is ArgumentException || e is InvalidCastException)
                    {
                        Debug.LogWarning("[Homestead] part info: Kerbalism's members do not work as expected, the pass is stopped");
                        break;
                    }
                }
            }
            string summary = $"[Homestead] part info: rates of Kerbalism process modes added to {parts} of {configured} parts with modes " +
                             $"({modes} modes){(failed.Count > 0 ? ", failed: " + string.Join(", ", failed) : "")}";
            if (failed.Count > 0 || (configured > 0 && modes == 0)) Debug.LogWarning(summary);
            else Debug.Log(summary);
        }

        /// <summary>The lines of every Configure module of the part, appended to its info; the number of modes with a line.</summary>
        static int AddTo(Kerbalism k, AvailablePart ap)
        {
            int added = 0;
            bool comma = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            string header = L("Header"), inLabel = L("In"), outLabel = L("Out");
            foreach (var module in ap.partPrefab.Modules.Cast<PartModule>().Where(m => k.Configure.IsInstanceOfType(m)))
            {
                var setups = k.Setups.GetValue(module) as IEnumerable;
                if (setups == null)
                {
                    Debug.LogWarning($"[Homestead] part info: «{ap.name}»: Kerbalism Configure without its setups, rates not added");
                    continue;
                }
                var lines = new List<string>();
                foreach (var setup in setups)
                {
                    string title = Localizer.Format((string)k.SetupTitle.GetValue(setup) ?? "").LocalizeRemoveGender();
                    var ins = new List<string>();
                    var outs = new List<string>();
                    var modeIns = new Dictionary<string, double>();
                    var modeOuts = new Dictionary<string, double>();
                    foreach (var cm in (IEnumerable)k.SetupModules.GetValue(setup) ?? new object[0])
                    {
                        var target = k.FindModule.Invoke(module, new[] { cm }) as PartModule;
                        if (target == null)
                        {
                            Debug.LogWarning($"[Homestead] part info: «{ap.name}», mode «{title}»: a module of the mode is not on the part — no rates for it");
                            continue;
                        }
                        if (!k.Controller.IsInstanceOfType(target)) continue;   // an experiment, a harvester...: no process rates
                        k.Rates(ap.name, title, target, comma, ins, outs, modeIns, modeOuts);
                    }
                    string line = ProcessRates.Block(title, ins, outs, inLabel, outLabel);
                    if (line == null) continue;
                    // круг «engmono», Б-1: a fuel cell mode taking oxygen — its use at full power and the pod's oxygen time
                    string cell = FuelCellHint(k, ap, title, modeIns, modeOuts, comma);
                    lines.Add(cell == null ? line : line + "\n\n" + cell);
                }
                if (lines.Count == 0) continue;
                var info = InfoOf(ap, module);
                if (info == null)
                {
                    Debug.LogWarning($"[Homestead] part info: «{ap.name}»: the info of its Kerbalism Configure module not found, rates not added");
                    continue;
                }
                if ((info.info ?? "").Contains(header)) continue;   // already there
                // 10г: a block a mode, an empty line between them
                info.info = (info.info ?? "").TrimEnd() + "\n\n" + header + "\n\n" + string.Join("\n\n", lines);
                added += lines.Count;
            }
            return added;
        }

        const string Oxygen = "Oxygen", Mono = "MonoPropellant", Charge = "ElectricCharge";
        /// <summary>The pod whose MonoPropellant the hint counts with when the part has none of its own (a FuelCell on a probe).</summary>
        const string Mk1Pod = "mk1pod.v2";

        /// <summary>
        /// Круг «engmono», Б-1 (todo/engmono-tz.md): the groups under a mode whose process takes Oxygen (FuelCellHintText) — its
        /// rates a second at full power (<paramref name="ins"/>, <paramref name="outs"/>: the process × capacity); null for any other
        /// mode. The pod's oxygen a seat — Kerbalism's Supply Oxygen on_pod (none found — the line without the time); the
        /// MonoPropellant at hand — the part's own, else the Mk1 pod's.
        /// </summary>
        static string FuelCellHint(Kerbalism k, AvailablePart ap, string mode, Dictionary<string, double> ins, Dictionary<string, double> outs, bool comma)
        {
            if (fuelCellFailed || !IsFuelCell(ins, outs)) return null;
            double oxygen = ins[Oxygen];
            try
            {
                outs.TryGetValue(Charge, out double kW);
                ins.TryGetValue(Mono, out double mono);
                double stock = 0;
                bool own = false;
                if (mono > 0)
                {
                    stock = MaxAmount(ap, Mono);
                    own = stock > 0;
                    if (!own) stock = MaxAmount(PartLoader.getPartInfoByName(Mk1Pod), Mono);
                }
                return FuelCellHintText.Build(kW, oxygen, k.PodSupply(Oxygen), KSPUtil.dateTimeFormatter.Day, mono, stock, own, comma,
                    (key, a) => L(key, a));
            }
            catch (Exception e)
            {
                fuelCellFailed = true;   // the same failure would repeat for every part: off for the session, logged once
                Debug.LogError($"[Homestead] part info: «{ap.name}», mode «{mode}»: fuel cell hint failed — off for this session: {e}");
                return null;
            }
        }

        static bool fuelCellFailed;
        static readonly HashSet<string> FuelCellInputs = new HashSet<string> { Oxygen, "Hydrogen", "LqdHydrogen", Mono };

        /// <summary>A fuel cell's mode (H2 + O2, liquid H2 + O2, monopropellant + O2): it takes oxygen and a fuel and nothing else,
        /// and gives electric charge. Other Kerbalism modes taking oxygen (the chemical plant's anthraquinone process and selective
        /// catalytic oxidation, the waste incinerator, the sickbay's detox) are not cells and get no hint (review 2026-11-21).</summary>
        static bool IsFuelCell(Dictionary<string, double> ins, Dictionary<string, double> outs)
        {
            if (!ins.TryGetValue(Oxygen, out double oxygen) || !(oxygen > 0)) return false;
            if (!outs.TryGetValue(Charge, out double charge) || !(charge > 0)) return false;
            return ins.Keys.All(FuelCellInputs.Contains) && ins.Keys.Any(r => r != Oxygen);
        }

        static double MaxAmount(AvailablePart ap, string resource)
        {
            var r = ap?.partPrefab?.Resources?.Get(resource);
            return r != null ? r.maxAmount : 0;
        }

        /// <summary>The part's info entry of this module: the game names it by the module's GetModuleTitle() and fills it with its
        /// GetInfo() (PartLoader.CompilePartInfo).</summary>
        internal static AvailablePart.ModuleInfo InfoOf(AvailablePart ap, PartModule module)
        {
            if (!(module is IModuleInfo mi)) return null;
            string title = mi.GetModuleTitle();
            string start = (module.GetInfo() ?? "").Trim();
            var same = ap.moduleInfos.Where(x => x.moduleName == title).ToList();
            return same.FirstOrDefault(x => start.Length > 0 && (x.info ?? "").StartsWith(start, StringComparison.Ordinal))
                   ?? (same.Count == 1 ? same[0] : null);
        }

        /// <summary>Kerbalism's members this needs (KERBALISM namespace; Kerbalism 3.43), checked with their types.</summary>
        class Kerbalism
        {
            public Type Configure, Controller;
            public FieldInfo Setups, SetupTitle, SetupModules, Resource, Capacity, Processes, Modifiers, Inputs, Outputs;
            public MethodInfo FindModule;
            PropertyInfo coreInitDone;
            // круг «engmono», Б-1 — optional: without them the fuel cell hint has no pod oxygen time
            FieldInfo supplies, supplyResource, supplyOnPod;
            bool suppliesWarned;

            /// <summary>Kerbalism's supply of <paramref name="resource"/> put in a pod for each seat (Profile.supplies, Supply.on_pod;
            /// KB :43935, :44387-44391); 0 when Kerbalism has none or its members changed (one warning).</summary>
            public double PodSupply(string resource)
            {
                if (supplies == null || supplyResource?.FieldType != typeof(string) || supplyOnPod?.FieldType != typeof(double))
                {
                    if (!suppliesWarned)
                        Debug.LogWarning("[Homestead] part info: no Kerbalism Profile.supplies (Supply.resource, Supply.on_pod) — the fuel cell hint without the pod's oxygen time");
                    suppliesWarned = true;
                    return 0;
                }
                foreach (var s in (IEnumerable)supplies.GetValue(null) ?? new object[0])
                    if ((string)supplyResource.GetValue(s) == resource)
                        return (double)supplyOnPod.GetValue(s);
                return 0;
            }

            public bool CoreInitDone() => (bool)coreInitDone.GetValue(null, null);

            public static Kerbalism Find()
            {
                var asm = AssemblyLoader.loadedAssemblies
                    .FirstOrDefault(a => a.assembly.GetType("KERBALISM.Configure", false) != null)?.assembly;
                if (asm == null)
                {
                    Debug.LogWarning("[Homestead] part info: no Kerbalism, rates of process modes not added");
                    return null;
                }
                const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                const BindingFlags anyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                var k = new Kerbalism
                {
                    Configure = asm.GetType("KERBALISM.Configure", false),
                    Controller = asm.GetType("KERBALISM.ProcessController", false),
                };
                var setupType = asm.GetType("KERBALISM.ConfigureSetup", false);
                var moduleType = asm.GetType("KERBALISM.ConfigureModule", false);
                var processType = asm.GetType("KERBALISM.Process", false);
                k.Setups = k.Configure?.GetField("setups", any);
                k.FindModule = moduleType == null ? null : k.Configure?.GetMethod("Find_module", any, null, new[] { moduleType }, null);
                k.SetupTitle = setupType?.GetField("title", any);
                k.SetupModules = setupType?.GetField("modules", any);
                k.Resource = k.Controller?.GetField("resource", any);
                k.Capacity = k.Controller?.GetField("capacity", any);
                k.Processes = asm.GetType("KERBALISM.Profile", false)?.GetField("processes", anyStatic);
                k.Modifiers = processType?.GetField("modifiers", any);
                k.Inputs = processType?.GetField("inputs", any);
                k.Outputs = processType?.GetField("outputs", any);
                k.coreInitDone = asm.GetType("KERBALISM.Kerbalism", false)?.GetProperty("IsCoreGameInitDone", anyStatic);
                var supplyType = asm.GetType("KERBALISM.Supply", false);
                k.supplies = asm.GetType("KERBALISM.Profile", false)?.GetField("supplies", anyStatic);
                if (k.supplies != null && !typeof(IEnumerable).IsAssignableFrom(k.supplies.FieldType)) k.supplies = null;
                k.supplyResource = supplyType?.GetField("resource", any);
                k.supplyOnPod = supplyType?.GetField("on_pod", any);
                bool Is<T>(FieldInfo f) => f != null && typeof(T).IsAssignableFrom(f.FieldType);
                var missing = new[]
                {
                    ("Configure", k.Configure != null), ("ProcessController", k.Controller != null),
                    ("Configure.setups", Is<IEnumerable>(k.Setups)),
                    ("Configure.Find_module(ConfigureModule)", k.FindModule != null && typeof(PartModule).IsAssignableFrom(k.FindModule.ReturnType)),
                    ("ConfigureSetup.title", k.SetupTitle?.FieldType == typeof(string)), ("ConfigureSetup.modules", Is<IEnumerable>(k.SetupModules)),
                    ("ProcessController.resource", k.Resource?.FieldType == typeof(string)), ("ProcessController.capacity", k.Capacity?.FieldType == typeof(double)),
                    ("Profile.processes", Is<IEnumerable>(k.Processes)), ("Process.modifiers", Is<IList<string>>(k.Modifiers)),
                    ("Process.inputs", Is<IDictionary<string, double>>(k.Inputs)), ("Process.outputs", Is<IDictionary<string, double>>(k.Outputs)),
                    ("Kerbalism.IsCoreGameInitDone", k.coreInitDone?.PropertyType == typeof(bool)),
                }.Where(x => !x.Item2).Select(x => x.Item1).ToList();
                if (missing.Count > 0)
                {
                    Debug.LogWarning("[Homestead] part info: Kerbalism changed (not found or of another type: " + string.Join(", ", missing) +
                                     "), rates of process modes not added");
                    return null;
                }
                return k;
            }

            /// <summary>The controller's process: inputs (not its modifier — the controller's own pseudo-resource) and outputs a
            /// second × capacity, as ProcessController.Specs() counts them (Kerbalism.decompiled.cs ~38004). A controller whose
            /// process Kerbalism does not have (a mode of another mod's config made for an older Kerbalism) gets a warning: the
            /// mode does nothing in the game either. <paramref name="insPerSecond"/>, <paramref name="outsPerSecond"/> — the same rates
            /// as numbers, summed by resource over the mode's controllers (круг «engmono», Б-1: the fuel cell hint).</summary>
            public void Rates(string part, string mode, PartModule controller, bool comma, List<string> ins, List<string> outs,
                              Dictionary<string, double> insPerSecond, Dictionary<string, double> outsPerSecond)
            {
                string resource = (string)Resource.GetValue(controller);
                double capacity = (double)Capacity.GetValue(controller);
                if (string.IsNullOrEmpty(resource)) return;
                object process = ((IEnumerable)Processes.GetValue(null))?.Cast<object>()
                    .FirstOrDefault(p => ((IList<string>)Modifiers.GetValue(p))?.Contains(resource) == true);
                if (process == null)
                {
                    Debug.LogWarning($"[Homestead] part info: «{part}», mode «{mode}»: no Kerbalism process with modifier {resource} — " +
                                     "no rates (the mode does nothing)");
                    return;
                }
                var modifiers = (IList<string>)Modifiers.GetValue(process) ?? new List<string>();
                foreach (var kv in (IDictionary<string, double>)Inputs.GetValue(process) ?? new Dictionary<string, double>())
                    if (!modifiers.Contains(kv.Key))
                    {
                        Add(ins, part, kv.Key, kv.Value * capacity, comma);
                        Sum(insPerSecond, kv.Key, kv.Value * capacity);
                    }
                foreach (var kv in (IDictionary<string, double>)Outputs.GetValue(process) ?? new Dictionary<string, double>())
                {
                    Add(outs, part, kv.Key, kv.Value * capacity, comma);
                    Sum(outsPerSecond, kv.Key, kv.Value * capacity);
                }
            }

            static void Sum(Dictionary<string, double> to, string resource, double perSecond)
            {
                if (to == null || double.IsNaN(perSecond) || double.IsInfinity(perSecond)) return;
                to.TryGetValue(resource, out double was);
                to[resource] = was + perSecond;
            }

            static void Add(List<string> to, string part, string resource, double perSecond, bool comma)
            {
                string rate = ProcessRates.Rate(perSecond, comma, n => L("PerSecond", n), n => L("PerHour", n));
                if (rate == null)
                {
                    Debug.LogWarning($"[Homestead] part info: «{part}»: rate of {resource} is not a number ({perSecond}) — left out");
                    return;
                }
                to.Add(Name(resource) + " " + rate);
            }

            static string Name(string resource)
            {
                var def = PartResourceLibrary.Instance?.GetDefinition(resource);
                return def != null && !string.IsNullOrEmpty(def.displayName) ? Localizer.Format(def.displayName).LocalizeRemoveGender() : resource;
            }
        }
    }
}
