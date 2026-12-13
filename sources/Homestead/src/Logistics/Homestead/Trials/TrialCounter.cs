using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using Homestead.Trials.Core;
using UnityEngine;

namespace Homestead.Trials
{
    /// <summary>
    /// Т5 а (todo/trials-tz.md): the counter of the groups passed by Kerbalism's processes and greenhouses. Kerbalism moves a
    /// vessel's resources once a step — for a loaded vessel and an unloaded one alike — in VesselResources.Sync: the recipes
    /// first, then ResourceInfo.Sync of each resource, which applies what the step produced (Deferred) clamped to the tanks.
    /// A prefix on ResourceInfo.Sync reads, before the clamp, what each broker (a process is a broker named as the process,
    /// the greenhouses share «Greenhouse») put into the resource and what the clamp will throw away; the postfix on
    /// VesselResources.Sync gives each tried group its kg of the step (TrialStep.CreditKg) where the vessel is (ПИ6).
    /// Kerbalism is found by name: without it (or a member the counter needs) nothing is patched, with a line in KSP.log, and
    /// groups open only by seeding. Nothing is read while no group is tried (FieldTrials.Tried).
    /// Т5 в: a stock converter (ModuleResourceConverter — KSPIE's «Переработка гидратов», «ExoticMinerals Processing»…) Kerbalism
    /// runs only on an unloaded vessel (Background.ProcessConverter), all under one broker «StockConverter»; a postfix there gives
    /// the converter's recipe a broker of its own, «StockConverter:&lt;ConverterName&gt;», while a group counts that converter —
    /// so two converters making silicon are told apart. A loaded vessel's stock converters are not counted (the ТЗ allows it).
    /// Т5 б: KSPIE's refinery activities and factories — the fork counts what they stored (FNPlugin.Refinery.TrialOutput, found
    /// by name; a loaded vessel's in the modules, an unloaded one's in its snapshot, the background step included); the
    /// postfix on VesselResources.Sync takes it (TrialOutput.Drain) into the step as a broker «kspie:&lt;class&gt;» before the
    /// place is asked — so what was made on Kerbin's surface is taken and dropped, not kept for later; so is what is made while
    /// nothing is tried (trials off, every group open). Without the fork's counter those processes count nothing (a line).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class TrialCounter : MonoBehaviour
    {
        public static bool Patched { get; private set; }

        /// <summary>Т5 в: the stock converters' own brokers are patched in (false — groups of stock converters count nothing; the
        /// window says so).</summary>
        internal static bool ConvertersPatched { get; private set; }

        /// <summary>The fork's «does the counter count this process» (TrialOutput.Counts); null — KSPIE without the counter.</summary>
        internal static Func<string, bool> KspieCounts { get; private set; }
        // TrialOutput.Drain(Vessel, Action<process, resource, units>)
        static Action<Vessel, Action<string, string, double>> kspieDrain;
        static readonly Action<string, string, double> kspieSink = KspieSink;

        static Func<object, string> resourceName;
        static Func<object, double> deferred;
        static Func<object, object> pts;
        static Func<object, double> ptsAmount, ptsMax;
        static Action<object, TrialStep, string, HashSet<string>> scanBrokers;
        // Т5 в: the recipe a stock converter just added and its broker
        static Func<object, int> activeRecipes;
        static Func<object, System.Collections.IList> recipesOf;
        static Action<object, object> setBroker;
        static Func<string, object> brokerOf;
        static readonly Dictionary<string, object> converterBrokers = new Dictionary<string, object>(StringComparer.Ordinal);

        // the step being read: one vessel at a time (VesselResources.Sync is not re-entered)
        static Vessel stepVessel;
        static readonly TrialStep step = new TrialStep();
        static HashSet<string> stepResources;
        static HashSet<string> stepProcesses;
        static List<TrialGroup> stepGroups;

        void Awake()
        {
            try
            {
                var info = AccessTools.TypeByName("KERBALISM.ResourceInfo");
                var resources = AccessTools.TypeByName("KERBALISM.VesselResources");
                var vesselData = AccessTools.TypeByName("KERBALISM.VesselData");
                var broker = AccessTools.TypeByName("KERBALISM.ResourceBroker");
                if (info == null || resources == null || vesselData == null || broker == null)
                {
                    Debug.LogWarning("[Homestead] trials: Kerbalism not found — groups open only by seeding (no production counter)");
                    Destroy(this);
                    return;
                }
                var args = new[] { typeof(Vessel), vesselData, typeof(double) };
                var infoSync = AccessTools.Method(info, "Sync", args) ?? throw new MissingMethodException(info.FullName, "Sync");
                var resSync = AccessTools.Method(resources, "Sync", args) ?? throw new MissingMethodException(resources.FullName, "Sync");
                resourceName = Getter<string>(info, "ResourceName");
                deferred = Getter<double>(info, "Deferred");
                pts = Getter<object>(info, "pts");
                var ptsType = AccessTools.Field(info, "pts")?.FieldType ?? throw new MissingFieldException(info.FullName, "pts");
                ptsAmount = Getter<double>(ptsType, "amount");
                ptsMax = Getter<double>(ptsType, "maxAmount");
                var brokers = AccessTools.Field(info, "brokersResourceAmounts")
                              ?? throw new MissingFieldException(info.FullName, "brokersResourceAmounts");
                if (brokers.FieldType != typeof(Dictionary<,>).MakeGenericType(broker, typeof(double)))
                    throw new MissingFieldException(info.FullName, "brokersResourceAmounts as Dictionary<ResourceBroker, double>");
                BrokerId.Read = Getter<string>(broker, "Id");
                var scan = typeof(TrialCounter).GetMethod(nameof(Scan), BindingFlags.NonPublic | BindingFlags.Static)
                    .MakeGenericMethod(broker);
                var brokersOf = Getter<object>(info, "brokersResourceAmounts");
                var typed = (Action<object, TrialStep, string, HashSet<string>>)Delegate.CreateDelegate(
                    typeof(Action<object, TrialStep, string, HashSet<string>>), scan);
                scanBrokers = (i, s, r, p) => typed(brokersOf(i), s, r, p);

                var harmony = new Harmony("Homestead.Trials");
                harmony.Patch(resSync, prefix: new HarmonyMethod(typeof(TrialCounter), nameof(StepPrefix)),
                    postfix: new HarmonyMethod(typeof(TrialCounter), nameof(StepPostfix)));
                try
                {
                    harmony.Patch(infoSync, prefix: new HarmonyMethod(typeof(TrialCounter), nameof(ResourcePrefix)));
                }
                catch
                {
                    harmony.Unpatch(resSync, HarmonyPatchType.All, harmony.Id);
                    throw;
                }
                Patched = true;
                Debug.Log("[Homestead] trials: Kerbalism's resource step patched — the processes of the groups count (Т5)");
                PatchConverters(harmony, resources, broker);
                FindKspieCounter();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] trials: Kerbalism not patched — groups open only by seeding (no production counter): {e}");
            }
            Destroy(this);
        }

        /// <summary>Т5 в: the stock converters' own brokers; failing — those groups count nothing (a line), the rest does.</summary>
        static void PatchConverters(Harmony harmony, Type resources, Type broker)
        {
            try
            {
                var background = AccessTools.TypeByName("KERBALISM.Background") ?? throw new TypeLoadException("KERBALISM.Background");
                var process = AccessTools.Method(background, "ProcessConverter")
                              ?? throw new MissingMethodException(background.FullName, "ProcessConverter");
                var recipe = AccessTools.TypeByName("KERBALISM.ResourceRecipe") ?? throw new TypeLoadException("KERBALISM.ResourceRecipe");
                activeRecipes = Getter<int>(resources, "activeRecipes");
                recipesOf = Getter<System.Collections.IList>(resources, "recipes");
                var field = AccessTools.Field(recipe, "broker") ?? throw new MissingFieldException(recipe.FullName, "broker");
                var r = Expression.Parameter(typeof(object), "r");
                var b = Expression.Parameter(typeof(object), "b");
                setBroker = Expression.Lambda<Action<object, object>>(
                    Expression.Assign(Expression.Field(Expression.Convert(r, recipe), field), Expression.Convert(b, broker)), r, b).Compile();
                var getOrCreate = AccessTools.Method(broker, "GetOrCreate", new[] { typeof(string) })
                                  ?? throw new MissingMethodException(broker.FullName, "GetOrCreate(string)");
                brokerOf = id => getOrCreate.Invoke(null, new object[] { id });
                harmony.Patch(process, prefix: new HarmonyMethod(typeof(TrialCounter), nameof(ConverterPrefix)),
                    postfix: new HarmonyMethod(typeof(TrialCounter), nameof(ConverterPostfix)));
                ConvertersPatched = true;
                Debug.Log("[Homestead] trials: Kerbalism's background stock converters patched — a broker each while tried (Т5 в)");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] trials: Kerbalism's stock converters not patched — groups of stock converters count nothing: {e}");
            }
        }

        /// <summary>Т5 б: the fork's counter of KSPIE production (static methods with KSP types only: plain delegates). Missing —
        /// the KSPIE processes of the groups count nothing (a line; FieldTrials.CheckProcesses names the groups).</summary>
        static void FindKspieCounter()
        {
            try
            {
                var output = AccessTools.TypeByName("FNPlugin.Refinery.TrialOutput");
                if (output == null)
                {
                    Debug.Log("[Homestead] trials: KSPIE's trial counter not found (FNPlugin.Refinery.TrialOutput) — KSPIE processes count nothing");
                    return;
                }
                var drain = AccessTools.Method(output, "Drain", new[] { typeof(Vessel), typeof(Action<string, string, double>) })
                            ?? throw new MissingMethodException(output.FullName, "Drain(Vessel, Action<string, string, double>)");
                var counts = AccessTools.Method(output, "Counts", new[] { typeof(string) })
                             ?? throw new MissingMethodException(output.FullName, "Counts(string)");
                kspieDrain = (Action<Vessel, Action<string, string, double>>)Delegate.CreateDelegate(
                    typeof(Action<Vessel, Action<string, string, double>>), drain);
                KspieCounts = (Func<string, bool>)Delegate.CreateDelegate(typeof(Func<string, bool>), counts);
                Debug.Log("[Homestead] trials: KSPIE's trial counter found — its refinery activities and factories count (Т5 б)");
            }
            catch (Exception e)
            {
                kspieDrain = null;
                KspieCounts = null;
                Debug.LogError($"[Homestead] trials: KSPIE's trial counter not usable — KSPIE processes count nothing: {e}");
            }
        }

        /// <summary>What the fork's counter gives: a tried process's units go into the step as its broker «kspie:&lt;class&gt;»;
        /// any other process's are dropped.</summary>
        static void KspieSink(string process, string resource, double units)
        {
            if (process != null && resource != null && FieldTrials.TriedKspie.TryGetValue(process, out var broker))
                step.AddBroker(resource, broker, units);
        }

        // a vessel whose KSPIE output is taken and dropped in this step (StepPrefix: the trials count nothing now)
        static Vessel dropVessel;
        static bool dropLogged;
        static readonly Action<string, string, double> dropSink = DropSink;

        static void DropSink(string process, string resource, double units)
        {
            if (dropLogged || !(units > 0))
                return;
            dropLogged = true;
            Debug.Log($"[Homestead] trials: KSPIE output made while no group is tried (trials off, a sandbox or every group open) is " +
                      $"dropped, not kept for later — first: {units:0.###} {resource} by {process} (once a session)");
        }

        static void ConverterPrefix(object resources, out int __state)
        {
            __state = -1;
            if (failed)
                return;
            try
            {
                __state = activeRecipes(resources);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        static void ConverterPostfix(object resources, ModuleResourceConverter converter, int __state)
        {
            if (__state < 0 || failed || converter == null)
                return;
            try
            {
                if (activeRecipes(resources) != __state + 1)
                    return;   // the converter added no recipe (off, or its outputs full)
                if (!FieldTrials.Tried(out _, out var processes, out _))
                    return;
                var id = TrialProcess.StockBrokerPrefix + converter.ConverterName;
                if (!processes.Contains(id))
                    return;   // no group counts this converter: Kerbalism's own broker stays
                if (!converterBrokers.TryGetValue(id, out var own))
                    converterBrokers[id] = own = brokerOf(id);
                setBroker(recipesOf(resources)[__state], own);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>A compiled getter of a field or property of a type known only by name (a call per resource and step: no
        /// reflection on the way).</summary>
        static Func<object, T> Getter<T>(Type type, string member)
        {
            var o = Expression.Parameter(typeof(object), "o");
            var cast = Expression.Convert(o, type);
            MemberExpression access;
            var prop = AccessTools.Property(type, member);
            if (prop != null)
                access = Expression.Property(cast, prop);
            else
            {
                var field = AccessTools.Field(type, member) ?? throw new MissingMemberException(type.FullName, member);
                access = Expression.Field(cast, field);
            }
            Expression body = access.Type == typeof(T) ? (Expression)access : Expression.Convert(access, typeof(T));
            return Expression.Lambda<Func<object, T>>(body, o).Compile();
        }

        static class BrokerId
        {
            internal static Func<object, string> Read;
        }

        /// <summary>Every broker of a resource that put something in and is a tried process (allocation free: the
        /// dictionary's own struct enumerator).</summary>
        static void Scan<TBroker>(object brokers, TrialStep s, string resource, HashSet<string> processes)
        {
            if (!(brokers is Dictionary<TBroker, double> d))
                return;
            foreach (var kv in d)
            {
                if (!(kv.Value > 0))
                    continue;
                var id = BrokerId.Read(kv.Key);
                if (id != null && processes.Contains(id))
                    s.AddBroker(resource, id, kv.Value);
            }
        }

        static void StepPrefix(Vessel v)
        {
            stepVessel = null;
            dropVessel = null;
            try
            {
                if (failed || v == null)
                    return;
                if (FieldTrials.Tried(out stepGroups, out stepProcesses, out stepResources))
                {
                    step.Clear();
                    stepVessel = v;
                }
                // Т5 б: the save's trials are loaded but nothing is tried (trials off, a sandbox, every group open) — what KSPIE
                // stores is still taken, and dropped: else it would wait in the save and be credited at once, wherever the vessel
                // is then, when the trials count again. Not while the save's trials are not loaded (a scene being built: the
                // catch-up of vessels just loaded waits for them)
                else if (kspieDrain != null && FieldTrials.ScenarioLoaded)
                    dropVessel = v;
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        static void ResourcePrefix(object __instance, Vessel v)
        {
            if (stepVessel == null || !ReferenceEquals(v, stepVessel))
                return;
            try
            {
                var name = resourceName(__instance);
                scanBrokers(__instance, step, name, stepProcesses);
                if (!stepResources.Contains(name))
                    return;
                // the clamp of ResourceInfo.Sync: Deferred is cut to [−amount, maxAmount − amount] — the rest is thrown away
                var tanks = pts(__instance);
                double amount = ptsAmount(tanks), max = ptsMax(tanks), d = deferred(__instance);
                var kept = Math.Max(-amount, Math.Min(d, max - amount));
                step.AddThrown(name, d - kept);
                step.SetRoom(name, max - amount - kept, max);   // Т9: «the tank is full in …», «the tank is full»
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        // Т9: the processes a group of mode «all» waits for, as a step says (reused: no allocation a step)
        static readonly List<TrialProcess> missing = new List<TrialProcess>();
        static readonly Func<string, double> kgPerUnit = FieldTrials.KgPerUnit;   // one delegate, not one a call
        static bool observeFailed;

        /// <summary>Т9: the window's record of a step, apart from the counter — a failure in it costs the window's lines (one
        /// error in KSP.log, then nothing more is recorded this session), never the trials' production.</summary>
        static void Observe(TrialGroup g, Vessel v, double seconds, TrialOutcome outcome, double madeKg, double kg, double roomKg)
        {
            if (observeFailed)
                return;
            try
            {
                FieldTrials.Observe(g, v, seconds, outcome, madeKg, kg, roomKg, missing);
            }
            catch (Exception e)
            {
                observeFailed = true;
                Debug.LogError($"[Homestead] trials: the window's record of the vessels stops for this session (the counting goes on): {e}");
            }
        }

        static void StepPostfix(Vessel v, double elapsed_s)
        {
            if (dropVessel != null && ReferenceEquals(v, dropVessel))
            {
                dropVessel = null;
                try
                {
                    kspieDrain(v, dropSink);
                }
                catch (Exception e)
                {
                    Fail(e);
                }
                return;
            }
            if (stepVessel == null || !ReferenceEquals(v, stepVessel))
                return;
            stepVessel = null;
            try
            {
                // Т5 б: what KSPIE stored since the vessel's last step — taken always: the sink keeps a tried process's
                // output, the rest is dropped, and so is everything where nothing counts (below)
                if (kspieDrain != null)
                    kspieDrain(v, kspieSink);
                var here = FieldTrials.CountsHere(v);
                // Credit may open a group: the list is rebuilt at the next step (FieldTrials.Invalidate), not now
                foreach (var g in stepGroups)
                {
                    var outcome = step.Explain(g, kgPerUnit, missing, out var madeKg, out var kg, out var roomKg);
                    if (!here)
                    {
                        // made, or a mode «all» group partly made, where nothing counts: the place is the reason; a full tank or
                        // nothing made stays what it is (moving the vessel would not help)
                        if (outcome == TrialOutcome.Counted || outcome == TrialOutcome.Thrown || outcome == TrialOutcome.NotAll)
                            outcome = TrialOutcome.WrongPlace;
                        kg = 0;
                    }
                    // Т9: what the window says of this vessel (the reason when time stands still)
                    Observe(g, v, elapsed_s, outcome, madeKg, kg, roomKg);
                    if (kg > 0)
                        FieldTrials.Credit(g, kg, v.vesselName);
                }
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        static bool failed;

        /// <summary>A failure inside Kerbalism's step must not stop it: logged once, the counter stops for the session.</summary>
        static void Fail(Exception e)
        {
            stepVessel = null;
            if (failed)
                return;
            failed = true;
            Patched = false;   // the counter is off (a window asking it must not show it working)
            Debug.LogError($"[Homestead] trials: the production counter failed and stops for this session (groups open only by seeding): {e}");
        }
    }
}
