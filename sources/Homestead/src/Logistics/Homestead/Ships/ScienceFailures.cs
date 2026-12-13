using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Homestead.Ships.Core;
using KSP.Localization;
using UnityEngine;
using Node = Homestead.Ships.Core.ScienceFailureRules.Node;

namespace Homestead.Ships
{
    /// <summary>
    /// Science instrument failures (todo/science-instrument-failures.md, СФ-Т2): the handler of the failure nodes the local
    /// modification GameData/zzz_ScienceFailures puts on instruments and probe cores (Kerbalism Reliability; a node of
    /// ours has a redundancy label starting with «Sci», <see cref="ScienceFailureRules"/>). Kerbalism switches off the
    /// node's own modules; this does what it does not:
    /// <list type="bullet">
    /// <item>a loaded vessel (Kerbalism's API.Failure, told on every failure, on every load of a broken node and on the
    /// repair): the modules the node lists in <c>sciLinked</c> go off with it (their Kerbalism experiments broken too),
    /// SCANsat scanning stops and stays stopped (a prefix on SCANsat.startScan) — the player starts it again after the
    /// repair; Kerbalism's SCANsat wrapper forgets its «resume when there is power / space» marks; on the repair the linked
    /// modules come back, except those Kerbalism's Configure switches (its DoConfigure after the repair does);</item>
    /// <item>an unloaded vessel (a postfix on Reliability.ProtoBreak, when the node has just broken): the same in the save,
    /// experiments «Broken», the scanner taken off SCANsat's controller with its own prefab's numbers;</item>
    /// <item>both: SCANsat's controller keeps identical sensors of a vessel as one record, so taking one off takes its
    /// twin's bits too — every other scanning module of the vessel is registered again; Kerbalism's vessel caches are
    /// dropped (its background list of modules and its device window are built once and would keep the broken
    /// instrument working);</item>
    /// <item>Kerbalism's Configure switching slot experiments on again (labs; onConfigure) — the broken node's linked
    /// modules go off again;</item>
    /// <item>the redundancy bonus of an unloaded vessel (a prefix on Reliability.Incentive_redundancy): Kerbalism compares
    /// the label written in the save, which is always empty there; our labels are taken from the prefab
    /// (<see cref="ScienceFailureRules.Extends"/>). Drop the prefix when Kerbalism fixes it (Kerbalism PR #1251,
    /// todo/kerbalism-redundancy-persist-tz.md п. 4);</item>
    /// <item>the label in the part's tooltip and Kerbalism's windows (<see cref="ScienceFailureLabels"/>).</item>
    /// </list>
    /// Kerbalism and SCANsat are found by name; whatever is missing is told once in KSP.log and that piece does nothing
    /// (no Kerbalism or no zzz_ScienceFailures — nothing at all). No switch of its own: the nodes come and go with the
    /// folder and with Kerbalism's failure settings.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class ScienceFailures : MonoBehaviour
    {
        internal const string Log = "[Homestead] science failures: ";
        const string ReliabilityName = "Reliability";
        static readonly Handler handler = new Handler();
        static Kb kb;
        static Sc sc;

        void Awake()
        {
            try
            {
                Install();
            }
            catch (Exception e)
            {
                Debug.LogError(Log + "not installed: " + e);
            }
            Destroy(this);
        }

        static void Install()
        {
            kb = Kb.Find();
            if (kb == null) return;
            sc = Sc.Find();
            var harmony = new Harmony("Homestead.ScienceFailures");
            var done = new List<string>();
            void Step(string what, Action a)
            {
                try
                {
                    a();
                    done.Add(what);
                }
                catch (Exception e)
                {
                    Debug.LogError(Log + what + " not installed — that part of the failures stays Kerbalism's own: " + e);
                }
            }
            Step("API.Failure", () =>
            {
                var failure = AccessTools.Field(AccessTools.TypeByName("KERBALISM.API"), "Failure")?.GetValue(null)
                              ?? throw new MissingFieldException("KERBALISM.API", "Failure");
                var add = AccessTools.Method(failure.GetType(), "Add", new[] { typeof(Action<Part, string, bool>) })
                          ?? throw new MissingMethodException(failure.GetType().FullName, "Add(Action<Part, string, bool>)");
                add.Invoke(failure, new object[] { new Action<Part, string, bool>(handler.OnFailure) });
            });
            Step("Callbacks.onConfigure", () =>
            {
                var ev = AccessTools.Field(AccessTools.TypeByName("KERBALISM.Callbacks"), "onConfigure")?.GetValue(null)
                         ?? throw new MissingFieldException("KERBALISM.Callbacks", "onConfigure");
                // EventData<Part, Configure>.Add(OnEvent): a method of (Part, PartModule) binds to OnEvent (Configure is a
                // PartModule); an instance method — a static one breaks EventData.Add.
                MethodInfo add = null;
                foreach (var m in ev.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    var ps = m.GetParameters();
                    if (m.Name == "Add" && ps.Length == 1 && typeof(Delegate).IsAssignableFrom(ps[0].ParameterType)) add = m;
                }
                if (add == null) throw new MissingMethodException(ev.GetType().FullName, "Add(OnEvent)");
                var target = typeof(Handler).GetMethod(nameof(Handler.OnConfigure));
                var d = Delegate.CreateDelegate(add.GetParameters()[0].ParameterType, handler, target);
                add.Invoke(ev, new object[] { d });
            });
            Step("Reliability.ProtoBreak", () =>
            {
                var m = AccessTools.Method(kb.Reliability, "ProtoBreak", new[] { typeof(Vessel), typeof(ProtoPartSnapshot), typeof(ProtoPartModuleSnapshot) })
                        ?? throw new MissingMethodException(kb.Reliability.FullName, "ProtoBreak");
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(ScienceFailures), nameof(ProtoBreakPrefix)),
                    postfix: new HarmonyMethod(typeof(ScienceFailures), nameof(ProtoBreakPostfix)));
            });
            Step("Reliability.Incentive_redundancy", () =>
            {
                var m = AccessTools.Method(kb.Reliability, "Incentive_redundancy", new[] { typeof(Vessel), typeof(string) })
                        ?? throw new MissingMethodException(kb.Reliability.FullName, "Incentive_redundancy");
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(ScienceFailures), nameof(IncentivePrefix)));
            });
            if (sc != null)
                Step("SCANsat.startScan", () =>
                    harmony.Patch(sc.StartScan, prefix: new HarmonyMethod(typeof(ScienceFailures), nameof(StartScanPrefix))));
            Debug.Log(Log + "installed: " + string.Join(", ", done) + (sc == null ? " (no SCANsat: scanners not handled)" : ""));
        }

        // ------------------------------------------------------------------ what a node of ours is

        static readonly Dictionary<string, Dictionary<string, Node>> nodes = new Dictionary<string, Dictionary<string, Node>>();
        static readonly Dictionary<string, List<ScienceFailureRules.SetupModule>> setups =
            new Dictionary<string, List<ScienceFailureRules.SetupModule>>();
        static readonly Dictionary<string, Node> none = new Dictionary<string, Node>();

        /// <summary>The part's nodes of ours by type, from its final config (the same the prefab was made of).</summary>
        internal static Dictionary<string, Node> NodesOf(AvailablePart ap)
        {
            if (ap == null) return none;
            if (nodes.TryGetValue(ap.name, out var d)) return d;
            d = new Dictionary<string, Node>();
            if (ap.partConfig != null)
                foreach (var m in ap.partConfig.GetNodes("MODULE"))
                {
                    if (m.GetValue("name") != ReliabilityName) continue;
                    string type = m.GetValue("type"), label = m.GetValue("redundancy");
                    if (!string.IsNullOrEmpty(type) && ScienceFailureRules.IsOurs(label) && !d.ContainsKey(type))
                        d[type] = new Node { Type = type, Label = label, Linked = ScienceFailureRules.Linked(m.GetValue("sciLinked")) };
                }
            nodes[ap.name] = d;
            return d;
        }

        /// <summary>The module entries of the part's Kerbalism Configure setups (the modules Configure switches).</summary>
        static List<ScienceFailureRules.SetupModule> SetupOf(AvailablePart ap)
        {
            var list = new List<ScienceFailureRules.SetupModule>();
            if (ap == null) return list;
            if (setups.TryGetValue(ap.name, out var cached)) return cached;
            if (ap.partConfig != null)
                foreach (var m in ap.partConfig.GetNodes("MODULE"))
                    if (m.GetValue("name") == "Configure")
                        foreach (var s in m.GetNodes("SETUP"))
                            foreach (var e in s.GetNodes("MODULE"))
                                list.Add(new ScienceFailureRules.SetupModule
                                {
                                    Type = e.GetValue("type"), IdField = e.GetValue("id_field"), IdValue = e.GetValue("id_value"),
                                    IdIndex = int.TryParse(e.GetValue("id_index"), out int index) ? index : 0,   // Kerbalism's default
                                });
            setups[ap.name] = list;
            return list;
        }

        // ------------------------------------------------------------------ unloaded vessels

        static void ProtoBreakPrefix(ProtoPartModuleSnapshot m, out bool __state) => __state = m != null && GetBool(m, "broken");

        /// <summary>After Kerbalism's ProtoBreak: only when the node has just broken (not a «safe mode», not one broken
        /// before).</summary>
        static void ProtoBreakPostfix(Vessel v, ProtoPartSnapshot p, ProtoPartModuleSnapshot m, bool __state)
        {
            try
            {
                if (__state || v == null || p == null || m == null || !GetBool(m, "broken")) return;
                if (!NodesOf(p.partInfo).TryGetValue(m.moduleValues.GetValue("type") ?? "", out var node)) return;
                handler.ProtoBroke(v, p, node);
            }
            catch (Exception e)
            {
                Debug.LogError(Log + $"{p?.partName} on {v?.vesselName}: the broken node not handled in the save (its linked modules, scans, Kerbalism's caches may stay as they were): {e}");
            }
        }

        /// <summary>The redundancy bonus of an unloaded vessel (НП15): Kerbalism's own loop with our labels from the prefab.
        /// A loaded vessel — Kerbalism's own (the label is on the module there).</summary>
        static bool IncentivePrefix(Vessel v, string redundancy)
        {
            try
            {
                if (v == null || v.loaded || v.protoVessel == null) return true;
                // Every change counted first: a failure on the way leaves the save as it was and Kerbalism's own runs.
                var changes = new List<KeyValuePair<ProtoPartModuleSnapshot, double>>();
                foreach (var p in v.protoVessel.protoPartSnapshots)
                {
                    var prefab = PartLoader.getPartInfoByName(p.partName)?.partPrefab;
                    if (prefab == null) continue;
                    var labels = new List<string>();
                    foreach (PartModule pm in prefab.Modules)
                        if (pm != null && pm.moduleName == ReliabilityName) labels.Add(kb.RelRedundancy.GetValue(pm) as string ?? "");
                    var saved = new List<ProtoPartModuleSnapshot>();
                    var rows = new List<ScienceFailureRules.SavedNode>();
                    foreach (var m in p.modules)
                        if (m.moduleName == ReliabilityName)
                        {
                            saved.Add(m);
                            rows.Add(new ScienceFailureRules.SavedNode
                                { SavedLabel = m.moduleValues.GetValue("redundancy"), Last = GetDouble(m, "last"), Next = GetDouble(m, "next") });
                        }
                    foreach (var b in ScienceFailureRules.Bonus(labels, rows, redundancy))
                        changes.Add(new KeyValuePair<ProtoPartModuleSnapshot, double>(saved[b.Key], b.Value));
                }
                foreach (var c in changes)
                    SetValue(c.Key, "next", c.Value.ToString("R", CultureInfo.InvariantCulture));
                if (changes.Count > 0)
                    Debug.Log(Log + $"redundancy «{redundancy}» on {v.vesselName} (unloaded): {changes.Count} node(s) got the bonus");
                return false;
            }
            catch (Exception e)
            {
                Debug.LogError(Log + $"redundancy bonus of {v?.vesselName} not counted by the prefab labels — Kerbalism's own: {e}");
                return true;
            }
        }

        // ------------------------------------------------------------------ SCANsat

        static readonly HashSet<string> refused = new HashSet<string>();

        /// <summary>A scanner of a broken node does not start (a button, an action group, Kerbalism's device window or
        /// its «resume»).</summary>
        static bool StartScanPrefix(PartModule __instance)
        {
            try
            {
                if (__instance?.part == null || !BrokenFor(__instance)) return true;
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Repair_NoScan", __instance.part.partInfo?.title ?? ""),
                    6f, ScreenMessageStyle.UPPER_CENTER);
                if (refused.Add(__instance.part.flightID + "/" + __instance.moduleName))
                    Debug.Log(Log + $"{__instance.part.partInfo?.name} {__instance.moduleName}: scanning refused, the instrument is broken");
                return false;
            }
            catch (Exception e)
            {
                Debug.LogError(Log + "start of a scan not checked: " + e);
                return true;
            }
        }

        /// <summary>The broken nodes of ours on a loaded part, but <paramref name="except"/>.</summary>
        static List<Node> BrokenNodes(Part part, Node except = null)
        {
            var list = new List<Node>();
            var ours = NodesOf(part.partInfo);
            if (ours.Count == 0) return list;
            foreach (PartModule r in part.Modules)
                if (r != null && kb.Reliability.IsInstanceOfType(r) && kb.RelBroken.GetValue(r) is bool b && b
                    && ours.TryGetValue(kb.RelType.GetValue(r) as string ?? "", out var node) && node != except)
                    list.Add(node);
            return list;
        }

        /// <summary><see cref="BrokenNodes"/> in the save.</summary>
        static List<Node> SavedBrokenNodes(ProtoPartSnapshot p)
        {
            var list = new List<Node>();
            var ours = NodesOf(p.partInfo);
            if (ours.Count == 0) return list;
            foreach (var r in p.modules)
                if (r.moduleName == ReliabilityName && GetBool(r, "broken") && ours.TryGetValue(r.moduleValues.GetValue("type") ?? "", out var node))
                    list.Add(node);
            return list;
        }

        /// <summary>Is the module switched off by a broken node of ours on its part.</summary>
        static bool BrokenFor(PartModule pm) => ScienceFailureRules.HeldOff(pm.moduleName, BrokenNodes(pm.part));

        /// <summary>For our own modules' buttons and actions (an action group runs a switched-off module too): is the module
        /// held off by a broken science instrument node. No Kerbalism or an error — not held.</summary>
        public static bool HeldOff(PartModule pm)
        {
            try
            {
                return kb != null && pm?.part != null && BrokenFor(pm);
            }
            catch (Exception e)
            {
                Debug.LogError(Log + $"{pm?.part?.partInfo?.name} {pm?.moduleName}: broken or not not told: {e}");
                return false;
            }
        }

        /// <summary>
        /// What a linked module keeps doing when switched off, and how the handler stops it at a failure (the player starts it
        /// again after the repair): persistent fields set false, live and in the save, and a method called live.
        /// <list type="bullet">
        /// <item>Kerbalism's sentinel of the infrared telescope: the stock sentinel counts a loaded vessel's telescope by its
        /// saved isTracking alone; Kerbalism's own isTrackingEnabled drives its background.</item>
        /// <item>KSPIE's seismometer: «recording» lives in KSPIE's own file, not in the module, and its impacts read it for
        /// every vessel — DeactivateProbe writes it. In the background it stays until the vessel loads (then the failure is
        /// told again and the probe stopped).</item>
        /// </list>
        /// </summary>
        static readonly Dictionary<string, KeyValuePair<string[], string>> stops = new Dictionary<string, KeyValuePair<string[], string>>
        {
            ["KerbalismSentinel"] = new KeyValuePair<string[], string>(new[] { "isTracking", "isTrackingEnabled" }, null),
            ["FNSeismicProbe"] = new KeyValuePair<string[], string>(new string[0], "DeactivateProbe"),
        };

        /// <summary>Stop what a loaded linked module keeps doing (<see cref="stops"/>).</summary>
        static void StopLive(PartModule pm)
        {
            if (!stops.TryGetValue(pm.moduleName, out var stop)) return;
            var t = pm.GetType();
            foreach (string f in stop.Key)
            {
                var field = AccessTools.Field(t, f) ?? throw new MissingFieldException(t.FullName, f);
                field.SetValue(pm, false);
            }
            if (stop.Value != null)
                (AccessTools.Method(t, stop.Value, Type.EmptyTypes) ?? throw new MissingMethodException(t.FullName, stop.Value)).Invoke(pm, null);
        }

        /// <summary><see cref="StopLive"/> in the save: the fields only.</summary>
        static void StopSaved(ProtoPartModuleSnapshot m)
        {
            if (!stops.TryGetValue(m.moduleName, out var stop)) return;
            foreach (string f in stop.Key)
                if (m.moduleValues.HasValue(f)) SetValue(m, f, "False");
        }

        // ------------------------------------------------------------------ the save

        internal static bool GetBool(ProtoPartModuleSnapshot m, string name, bool def = false)
            => bool.TryParse(m.moduleValues.GetValue(name), out bool b) ? b : def;

        internal static double GetDouble(ProtoPartModuleSnapshot m, string name)
            => double.TryParse(m.moduleValues.GetValue(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)
               && !double.IsNaN(d) && !double.IsInfinity(d) ? d : 0;

        internal static void SetValue(ProtoPartModuleSnapshot m, string name, string value) => m.moduleValues.SetValue(name, value, true);

        /// <summary>The prefab module of a saved one: the same name at the same place among the modules of that name.</summary>
        internal static PartModule PrefabModule(Part prefab, string name, int ordinal)
        {
            if (prefab == null) return null;
            int n = 0;
            foreach (PartModule pm in prefab.Modules)
                if (pm != null && pm.moduleName == name && n++ == ordinal) return pm;
            return null;
        }

        // ------------------------------------------------------------------ Kerbalism and SCANsat by name

        internal sealed class Kb
        {
            public Type Reliability, Experiment, Scansat;
            public FieldInfo RelType, RelBroken, RelRedundancy, PowerDisabled, StorageDisabled;
            public MethodInfo Purge, ExpEvent;
            public PropertyInfo ExpBroken;

            public static Kb Find()
            {
                var k = new Kb { Reliability = AccessTools.TypeByName("KERBALISM.Reliability") };
                if (k.Reliability == null)
                {
                    Debug.Log(Log + "no Kerbalism — nothing to handle");
                    return null;
                }
                k.RelType = AccessTools.Field(k.Reliability, "type");
                k.RelBroken = AccessTools.Field(k.Reliability, "broken");
                k.RelRedundancy = AccessTools.Field(k.Reliability, "redundancy");
                var cache = AccessTools.TypeByName("KERBALISM.Cache");
                k.Purge = cache == null ? null : AccessTools.Method(cache, "PurgeVesselCaches", new[] { typeof(Vessel) });
                k.Experiment = AccessTools.TypeByName("KERBALISM.Experiment");
                k.ExpEvent = k.Experiment == null ? null : AccessTools.Method(k.Experiment, "ReliablityEvent", new[] { typeof(bool) });
                k.ExpBroken = k.Experiment == null ? null : AccessTools.Property(k.Experiment, "Broken");
                k.Scansat = AccessTools.TypeByName("KERBALISM.KerbalismScansat");
                k.PowerDisabled = k.Scansat == null ? null : AccessTools.Field(k.Scansat, "power_disabled");
                k.StorageDisabled = k.Scansat == null ? null : AccessTools.Field(k.Scansat, "storage_disabled");
                if (k.RelType == null || k.RelBroken == null || k.RelRedundancy == null)
                {
                    Debug.LogError(Log + "Kerbalism's Reliability has no type / broken / redundancy — nothing handled");
                    return null;
                }
                var missing = new List<string>();
                if (k.Purge == null) missing.Add("Cache.PurgeVesselCaches (a broken instrument works on in the background until a scene change)");
                if (k.ExpEvent == null || k.ExpBroken == null) missing.Add("Experiment.ReliablityEvent / Broken (linked experiments only switched off)");
                if (k.Scansat != null && (k.PowerDisabled == null || k.StorageDisabled == null))
                    missing.Add("KerbalismScansat power_disabled / storage_disabled (it may resume a broken scanner)");
                if (missing.Count > 0) Debug.LogWarning(Log + "Kerbalism without " + string.Join("; ", missing));
                if (k.ExpEvent == null || k.ExpBroken == null) k.ExpEvent = null;   // used together: one missing — neither
                return k;
            }

            public void PurgeCaches(Vessel v)
            {
                if (v == null || Purge == null) return;
                try
                {
                    Purge.Invoke(null, new object[] { v });
                }
                catch (Exception e)
                {
                    Debug.LogError(Log + $"Kerbalism's caches of {v.vesselName} not dropped: {e}");
                }
            }
        }

        internal sealed class Sc
        {
            public Type Module, ScanType;
            public FieldInfo Scanning, SensorType, Fov, MinAlt, MaxAlt, BestAlt, RequireLight;
            public MethodInfo StartScan, StopScan, Register, Unregister;
            public PropertyInfo Controller;

            public static Sc Find()
            {
                var t = AccessTools.TypeByName("SCANsat.SCAN_PartModules.SCANsat");
                if (t == null) return null;
                var s = new Sc
                {
                    Module = t,
                    Scanning = AccessTools.Field(t, "scanning"),
                    SensorType = AccessTools.Field(t, "sensorType"),
                    Fov = AccessTools.Field(t, "fov"),
                    MinAlt = AccessTools.Field(t, "min_alt"),
                    MaxAlt = AccessTools.Field(t, "max_alt"),
                    BestAlt = AccessTools.Field(t, "best_alt"),
                    RequireLight = AccessTools.Field(t, "requireLight"),
                    StartScan = AccessTools.Method(t, "startScan", Type.EmptyTypes),
                    StopScan = AccessTools.Method(t, "stopScan", Type.EmptyTypes),
                    ScanType = AccessTools.TypeByName("SCANsat.SCAN_Data.SCANtype"),
                };
                var controller = AccessTools.TypeByName("SCANsat.SCANcontroller");
                s.Controller = controller == null ? null : AccessTools.Property(controller, "controller");
                if (controller != null && s.ScanType != null)
                {
                    var args = new[] { typeof(Vessel), s.ScanType, typeof(double), typeof(double), typeof(double), typeof(double), typeof(bool) };
                    s.Register = AccessTools.Method(controller, "registerSensor", args);
                    s.Unregister = AccessTools.Method(controller, "unregisterSensor", args);
                }
                if (s.Scanning == null || s.SensorType == null || s.Fov == null || s.MinAlt == null || s.MaxAlt == null || s.BestAlt == null
                    || s.RequireLight == null || s.StartScan == null || s.StopScan == null || s.Controller == null || s.Register == null
                    || s.Unregister == null)
                {
                    Debug.LogError(Log + "SCANsat without the scanner's fields, start/stop or the controller's (un)registerSensor — " +
                                   "a broken scanner keeps scanning");
                    return null;
                }
                return s;
            }

            /// <summary>Take the sensor of <paramref name="numbers"/> (a scanner module: live or the prefab of a saved one) on or
            /// off SCANsat's controller for <paramref name="v"/>, as the module itself does.</summary>
            public void Sensor(bool on, Vessel v, PartModule numbers)
            {
                int type = Convert.ToInt32(SensorType.GetValue(numbers));
                var controller = Controller.GetValue(null, null);
                if (type <= 0 || controller == null) return;
                (on ? Register : Unregister).Invoke(controller, new object[]
                {
                    v, Enum.ToObject(ScanType, (short)type), Convert.ToDouble(Fov.GetValue(numbers)), Convert.ToDouble(MinAlt.GetValue(numbers)),
                    Convert.ToDouble(MaxAlt.GetValue(numbers)), Convert.ToDouble(BestAlt.GetValue(numbers)), (bool)RequireLight.GetValue(numbers)
                });
            }
        }

        // ------------------------------------------------------------------ the handler

        /// <summary>An instance: Kerbalism's and KSP's events keep it (EventData.Add breaks on a static method). Every step
        /// on its own: a failing module never stops the others, and every failure is a line in KSP.log (events are rare).</summary>
        internal sealed class Handler
        {
            /// <summary>Kerbalism's API.Failure: a node of a loaded part broke (also on each load of a broken one) or was
            /// repaired. Kerbalism calls it without a catch: nothing may escape from here.</summary>
            public void OnFailure(Part part, string type, bool failure)
            {
                try
                {
                    if (part == null || type == null || !NodesOf(part.partInfo).TryGetValue(type, out var node)) return;
                    if (failure) Broke(part, node);
                    else Mended(part, node);
                }
                catch (Exception e)
                {
                    Debug.LogError(Log + $"{part?.partInfo?.name} {type} on {part?.vessel?.vesselName}: " +
                                   $"{(failure ? "failure" : "repair")} not handled: {e}");
                    if (!failure) SayPartly(part);
                }
            }

            /// <summary>One step of a module: its failure is told and the next module goes on.</summary>
            static bool Step(List<string> failed, string what, Action a)
            {
                try
                {
                    a();
                    return true;
                }
                catch (Exception e)
                {
                    failed.Add(what);
                    Debug.LogError(Log + what + ": " + e);
                    return false;
                }
            }

            /// <summary>The player paid for a repair: not everything of the instrument came back — say so on screen.</summary>
            static void SayPartly(Part part)
            {
                try
                {
                    ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Repair_SciPartly", part?.partInfo?.title ?? ""),
                        8f, ScreenMessageStyle.UPPER_CENTER);
                }
                catch (Exception e)
                {
                    Debug.LogError(Log + "the message of a partial repair not shown: " + e);
                }
            }

            void Broke(Part part, Node node)
            {
                var off = new List<string>();
                var failed = new List<string>();
                int stopped = 0, again = 0;
                string where = $"{part.partInfo?.name} {node.Type} broken on {part.vessel?.vesselName}";
                try
                {
                    foreach (PartModule pm in part.Modules)
                    {
                        if (pm == null || !node.Has(pm.moduleName)) continue;
                        var module = pm;
                        bool linked = node.Linked.Contains(pm.moduleName);
                        // The scan first: a scanner stays on SCANsat's controller until stopScan takes it off.
                        if (sc != null && sc.Module.IsInstanceOfType(pm) && sc.Scanning.GetValue(pm) is bool scanning && scanning
                            && Step(failed, $"{where}: {pm.moduleName} scan not stopped", () => sc.StopScan.Invoke(module, null)))
                            stopped++;
                        if (linked && (pm.isEnabled || pm.enabled))
                        {
                            pm.isEnabled = false;
                            pm.enabled = false;
                            off.Add(pm.moduleName);
                        }
                        if (linked)
                            Step(failed, $"{where}: {pm.moduleName} not stopped", () => StopLive(module));
                        if (linked && kb.ExpEvent != null && kb.Experiment.IsInstanceOfType(pm) && !(kb.ExpBroken.GetValue(pm, null) is bool broken && broken))
                            Step(failed, $"{where}: {pm.moduleName} experiment not set broken", () => kb.ExpEvent.Invoke(module, new object[] { true }));
                        if (kb.Scansat != null && kb.Scansat.IsInstanceOfType(pm) && kb.PowerDisabled != null && kb.StorageDisabled != null)
                            Step(failed, $"{where}: KerbalismScansat resume marks not cleared", () =>
                            {
                                kb.PowerDisabled.SetValue(module, false);
                                kb.StorageDisabled.SetValue(module, false);
                            });
                    }
                    if (stopped > 0)
                        Step(failed, $"{where}: the vessel's other scanners not registered again — a twin of the broken one stops mapping",
                            () => again = RegisterOthers(part.vessel));
                }
                finally
                {
                    kb.PurgeCaches(part.vessel);
                }
                if (off.Count > 0 || stopped > 0 || failed.Count > 0)
                    Debug.Log(Log + $"{where}: off {string.Join(" ", off)}" +
                              (stopped > 0 ? $"; scans stopped {stopped}, other scanners registered again {again}" : "") +
                              (failed.Count > 0 ? $"; FAILED {failed.Count} step(s), see above" : ""));
            }

            void Mended(Part part, Node node)
            {
                var setup = SetupOf(part.partInfo);
                var others = BrokenNodes(part, node);   // another broken node of ours on the part keeps its modules off
                var names = new List<string>();
                foreach (PartModule pm in part.Modules) names.Add(pm?.moduleName);
                var on = new List<string>();
                var failed = new List<string>();
                string where = $"{part.partInfo?.name} {node.Type} repaired on {part.vessel?.vesselName}";
                try
                {
                    for (int i = 0; i < part.Modules.Count; i++)
                    {
                        var pm = part.Modules[i];
                        if (pm == null || !node.Linked.Contains(pm.moduleName) || ScienceFailureRules.HeldOff(pm.moduleName, others)) continue;
                        int ordinal = ScienceFailureRules.Ordinal(names, i);
                        Step(failed, $"{where}: {pm.moduleName} not switched on", () =>
                        {
                            if (!ScienceFailureRules.ByConfigure(pm.moduleName, ordinal, f => pm.Fields.GetValue(f)?.ToString(), setup))
                            {
                                pm.isEnabled = true;
                                pm.enabled = true;
                                on.Add(pm.moduleName);
                            }
                        });
                        if (kb.ExpEvent != null && kb.Experiment.IsInstanceOfType(pm) && kb.ExpBroken.GetValue(pm, null) is bool broken && broken)
                            Step(failed, $"{where}: {pm.moduleName} experiment not set stopped", () => kb.ExpEvent.Invoke(pm, new object[] { false }));
                    }
                }
                finally
                {
                    kb.PurgeCaches(part.vessel);
                }
                Debug.Log(Log + $"{where}: on {string.Join(" ", on)} (Configure's own modules — by its DoConfigure; scanning — by the player)" +
                          (failed.Count > 0 ? $"; FAILED {failed.Count} step(s), see above" : ""));
                if (failed.Count > 0) SayPartly(part);
            }

            /// <summary>Kerbalism's Callbacks.onConfigure: Configure has switched its modules — a broken node's linked
            /// ones go off again (a lab's slot experiments; on the load of a broken lab, after repairing another node of the
            /// part, at the rollout after maintenance).</summary>
            public void OnConfigure(Part part, PartModule configure)
            {
                try
                {
                    if (part == null) return;
                    foreach (var node in BrokenNodes(part))
                        foreach (PartModule pm in part.Modules)
                            if (pm != null && node.Linked.Contains(pm.moduleName) && (pm.isEnabled || pm.enabled))
                            {
                                pm.isEnabled = false;
                                pm.enabled = false;
                            }
                }
                catch (Exception e)
                {
                    Debug.LogError(Log + $"{part?.partInfo?.name} on {part?.vessel?.vesselName}: after Configure the broken node's modules " +
                                   $"not switched off: {e}");
                }
            }

            /// <summary>Every scanning module of the loaded vessel on SCANsat's controller again (identical sensors are one
            /// record there: taking one off took its twin's bits), except those of a broken node of ours. «Scanning», not
            /// isEnabled: SCANsat scans by its controller's record whether the module is enabled or not. Returns how many.</summary>
            int RegisterOthers(Vessel v)
            {
                if (v == null || sc == null) return 0;
                int n = 0;
                foreach (var p in v.parts)
                    foreach (PartModule pm in p.Modules)
                        if (pm != null && sc.Module.IsInstanceOfType(pm) && sc.Scanning.GetValue(pm) is bool s && s && !BrokenFor(pm))
                        {
                            sc.Sensor(true, v, pm);
                            n++;
                        }
                return n;
            }

            /// <summary>The node of an unloaded vessel has just broken (Kerbalism has switched off its own modules in the
            /// save): the same as <see cref="Broke"/>, in the save. A scanner is taken off SCANsat's controller first and
            /// marked «not scanning» only then: the other way round a failure would leave it mapping for good with the save
            /// saying it stopped.</summary>
            public void ProtoBroke(Vessel v, ProtoPartSnapshot p, Node node)
            {
                var prefab = p.partInfo?.partPrefab;
                var names = new List<string>();
                foreach (var m in p.modules) names.Add(m.moduleName);
                var off = new List<string>();
                var failed = new List<string>();
                int stopped = 0, again = 0;
                string where = $"{p.partName} {node.Type} broken on {v.vesselName} (unloaded)";
                try
                {
                    for (int i = 0; i < p.modules.Count; i++)
                    {
                        var m = p.modules[i];
                        if (!node.Has(m.moduleName)) continue;
                        var pf = PrefabModule(prefab, m.moduleName, ScienceFailureRules.Ordinal(names, i));
                        if (pf != null && sc != null && sc.Module.IsInstanceOfType(pf) && GetBool(m, "scanning")
                            && Step(failed, $"{where}: {m.moduleName} not taken off SCANsat's controller", () =>
                            {
                                sc.Sensor(false, v, pf);
                                SetValue(m, "scanning", "False");
                            }))
                            stopped++;
                        if (node.Linked.Contains(m.moduleName) && GetBool(m, "isEnabled", true)
                            && Step(failed, $"{where}: {m.moduleName} not switched off in the save", () => SetValue(m, "isEnabled", "False")))
                            off.Add(m.moduleName);
                        if (node.Linked.Contains(m.moduleName))
                            Step(failed, $"{where}: {m.moduleName} not stopped in the save", () => StopSaved(m));
                        if (pf != null && kb.Experiment != null && kb.Experiment.IsInstanceOfType(pf))
                            Step(failed, $"{where}: {m.moduleName} experiment not set broken in the save", () =>
                            {
                                SetValue(m, "expState", "Broken");   // Experiment.RunningState, as its ReliablityEvent sets it live
                                SetValue(m, "status", "Broken");     // Experiment.ExpStatus of that state
                            });
                        if (pf != null && kb.Scansat != null && kb.Scansat.IsInstanceOfType(pf))
                            Step(failed, $"{where}: KerbalismScansat resume marks not cleared in the save", () =>
                            {
                                SetValue(m, "power_disabled", "False");
                                SetValue(m, "storage_disabled", "False");
                            });
                    }
                    if (stopped > 0)
                        Step(failed, $"{where}: the vessel's other scanners not registered again — a twin of the broken one stops mapping",
                            () => again = RegisterOthersSaved(v));
                }
                finally
                {
                    kb.PurgeCaches(v);
                }
                Debug.Log(Log + $"{where}: off {string.Join(" ", off)}" +
                          (stopped > 0 ? $"; scans stopped {stopped}, other scanners registered again {again}" : "") +
                          (failed.Count > 0 ? $"; FAILED {failed.Count} step(s), see above" : ""));
            }

            /// <summary><see cref="RegisterOthers"/> for an unloaded vessel: each saved scanning module with its prefab's
            /// numbers.</summary>
            int RegisterOthersSaved(Vessel v)
            {
                if (v?.protoVessel == null || sc == null) return 0;
                int n = 0;
                foreach (var p in v.protoVessel.protoPartSnapshots)
                {
                    var names = new List<string>();
                    foreach (var m in p.modules) names.Add(m.moduleName);
                    var broken = SavedBrokenNodes(p);
                    for (int i = 0; i < p.modules.Count; i++)
                    {
                        var m = p.modules[i];
                        if (!GetBool(m, "scanning") || ScienceFailureRules.HeldOff(m.moduleName, broken)) continue;
                        var pf = PrefabModule(p.partInfo?.partPrefab, m.moduleName, ScienceFailureRules.Ordinal(names, i));
                        if (pf == null || !sc.Module.IsInstanceOfType(pf)) continue;
                        sc.Sensor(true, v, pf);
                        n++;
                    }
                }
                return n;
            }
        }
    }

    /// <summary>
    /// The redundancy labels of our failure nodes in the part's tooltip and Kerbalism's windows (НП15): a postfix on
    /// Reliability.LocalizeRedundancyGroup. Put before the parts load — the editor tooltip is made then.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class ScienceFailureLabels : MonoBehaviour
    {
        static Dictionary<string, string> configTitles;

        void Awake()
        {
            try
            {
                var rel = AccessTools.TypeByName("KERBALISM.Reliability");
                var m = rel == null ? null : AccessTools.Method(rel, "LocalizeRedundancyGroup", new[] { typeof(string) });
                if (m == null)
                {
                    if (rel != null) Debug.LogWarning(ScienceFailures.Log + "Kerbalism has no Reliability.LocalizeRedundancyGroup — the labels stay as written");
                }
                else
                    new Harmony("Homestead.ScienceFailures.Labels").Patch(m, postfix: new HarmonyMethod(typeof(ScienceFailureLabels), nameof(Postfix)));
            }
            catch (Exception e)
            {
                Debug.LogError(ScienceFailures.Log + "labels not installed: " + e);
            }
            Destroy(this);
        }

        static readonly HashSet<string> failed = new HashSet<string>();

        static void Postfix(string group, ref string __result)
        {
            try
            {
                string label = ScienceFailureRules.Label(group, Loc, PartTitle);
                if (label != null) __result = label;
            }
            catch (Exception e)
            {
                if (failed.Add(group ?? ""))
                    Debug.LogError(ScienceFailures.Log + $"label «{group}» not made: {e}");
            }
        }

        static string Loc(string key)
        {
            string s = Localizer.Format(key);
            return string.IsNullOrEmpty(s) || s == key ? null : s;
        }

        /// <summary>A part's title by its config name: the loaded part (its name has «.» for «_»), or while the parts are
        /// still loading — the title in its config.</summary>
        static string PartTitle(string name)
        {
            var ap = PartLoader.getPartInfoByName(name.Replace('_', '.'));
            if (ap != null && !string.IsNullOrEmpty(ap.title)) return ap.title;
            if (configTitles == null)
            {
                var titles = new Dictionary<string, string>();
                foreach (var n in GameDatabase.Instance?.GetConfigNodes("PART") ?? new ConfigNode[0])
                {
                    string nm = n.GetValue("name"), t = n.GetValue("title");
                    if (!string.IsNullOrEmpty(nm) && !string.IsNullOrEmpty(t) && !titles.ContainsKey(nm))
                        titles[nm] = t;
                }
                if (titles.Count == 0) return null;   // the database not loaded yet: ask again next time
                configTitles = titles;
            }
            return configTitles.TryGetValue(name, out string title) ? Localizer.Format(title) : null;
        }
    }
}
