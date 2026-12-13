using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Homestead.KerbalismFixes.Core;
using UnityEngine;

namespace Homestead.KerbalismFixes
{
    /// <summary>
    /// A prefix on Kerbalism's ResourceRecipe.ExecuteRecipes that runs the same loop through <see cref="RecipeLoop"/>, with
    /// its jump over rounds repeated by recipes that exactly undo each other (KSPIE's KilowattHour ↔ ElectricCharge pair
    /// hung the game on an unloaded iHAL probe; todo/kerbalism-recipe-cycle.md). Kerbalism's own ExecuteRecipeStep does
    /// every step, called through a dynamic method (it is private); the recipes' left and the resources' amount and
    /// deferred are read and left lowered through dynamic methods as well; the recipe list, the resources and the vessel
    /// are Kerbalism's. Jumped rounds are not added to Kerbalism's per-broker totals (its resource tooltip and
    /// API.ResourceBrokers, display only): there the two converters of a jumped cycle show about 0 instead of their full
    /// to-and-fro flow, whose net is a hair.
    ///
    /// Kerbalism is found by name; its members are checked at the main menu, and a probe recipe goes through the dynamic
    /// methods of the recipe (step, left; the resources' amount and deferred are first called in a loop — a failure there
    /// is a failure of reading the levels, below). Missing or changed — one warning in KSP.log, nothing patched,
    /// Kerbalism's loop as it is. In a step:
    /// <list type="bullet">
    /// <item>Kerbalism's step throws — rethrown as it is, as Kerbalism's own loop would (it may have moved resources
    /// already; running it again would move them twice); counted in <see cref="StepErrors"/>, the first one told;</item>
    /// <item>our own code throws (between steps, nothing half done) — the guard is off for the session, told, and
    /// Kerbalism's loop finishes the step from the time left;</item>
    /// <item>reading the levels fails — that loop jumps over nothing, counted in <see cref="LevelFailures"/>, the first
    /// one of each vessel told; after <see cref="LevelFailuresMax"/> no levels are read any more (<see cref="LevelsOff"/>),
    /// told;</item>
    /// <item>a loop still running at <see cref="RecipeLoop.AlarmRound"/> rounds is told once per vessel with its
    /// resources, levels and lefts (<see cref="Alarms"/>) — not stopped.</item>
    /// </list>
    /// Every step with rounds jumped is counted (<see cref="Jumps"/>, <see cref="LastJump"/>); the first one of each
    /// vessel in a game session goes to KSP.log with the resources of its recipes. All the counters are public statics
    /// for MCP reflect_get.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class RecipeCycleGuard : MonoBehaviour
    {
        const string Log = "[Homestead] Kerbalism recipes: ";

        /// <summary>Failures of reading the levels after which no levels are read in this game session.</summary>
        public const int LevelFailuresMax = 10;

        /// <summary>The guard is patched in and on (false: not patched, or switched off by an error of ours).</summary>
        public static bool On;

        /// <summary>Steps with rounds jumped over since the game started.</summary>
        public static int Jumps;

        /// <summary>The last of them: the vessel's name, the rounds run and jumped over («» before the first).</summary>
        public static string LastJump = "";

        /// <summary>Exceptions of Kerbalism's own recipe step (rethrown).</summary>
        public static int StepErrors;

        /// <summary>Failures of reading the levels; <see cref="LevelsOff"/> — at the most, levels not read any more.</summary>
        public static int LevelFailures;

        public static bool LevelsOff;

        /// <summary>Loops told for running <see cref="RecipeLoop.AlarmRound"/> rounds.</summary>
        public static int Alarms;

        static Func<object, Vessel, object, bool> step;
        static Func<object, double> left;
        static Action<object, double> setLeft;
        static Func<object, double> amount, deferred;
        static FieldInfo inputsField, outputsField, curesField, onExecutedField, limiterField, callbackField, entryName;
        static MethodInfo getResource;
        static readonly HashSet<Guid> toldJump = new HashSet<Guid>(), toldLevels = new HashSet<Guid>(),
            toldAlarm = new HashSet<Guid>();
        static readonly KerbalismRecipes set = new KerbalismRecipes();

        void Start()
        {
            try
            {
                Assembly asm = null;
                foreach (var a in AssemblyLoader.loadedAssemblies)
                {
                    try
                    {
                        if (a.assembly.GetType("KERBALISM.ResourceRecipe", false) != null)
                        {
                            asm = a.assembly;
                            break;
                        }
                    }
                    catch (Exception)
                    {
                        // an assembly of another mod that cannot list its types: not Kerbalism
                    }
                }
                if (asm == null)
                {
                    Debug.LogWarning(Log + "no Kerbalism, nothing to guard");
                    return;
                }
                const BindingFlags Pub = BindingFlags.Public | BindingFlags.Instance, Priv = BindingFlags.NonPublic | BindingFlags.Instance;
                var recipe = asm.GetType("KERBALISM.ResourceRecipe", false);
                var resources = asm.GetType("KERBALISM.VesselResources", false);
                var info = asm.GetType("KERBALISM.ResourceInfo", false);
                var entry = recipe?.GetNestedType("Entry", BindingFlags.Public);
                MethodInfo execute = null, stepMethod = null;
                FieldInfo leftField = null;
                PropertyInfo amountProp = null, deferredProp = null;
                if (recipe != null && resources != null && info != null && entry != null)
                {
                    execute = recipe.GetMethod("ExecuteRecipes", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(Vessel), resources, typeof(List<>).MakeGenericType(recipe), typeof(int) }, null);
                    stepMethod = recipe.GetMethod("ExecuteRecipeStep", Priv, null, new[] { typeof(Vessel), resources }, null);
                    leftField = recipe.GetField("left", Pub);
                    inputsField = recipe.GetField("inputs", Pub);
                    outputsField = recipe.GetField("outputs", Pub);
                    curesField = recipe.GetField("cures", Pub);
                    onExecutedField = recipe.GetField("onExecuted", Pub);
                    limiterField = recipe.GetField("executionLimiter", Priv);
                    callbackField = recipe.GetField("executionCallback", Priv);
                    entryName = entry.GetField("name", Pub);
                    getResource = resources.GetMethod("GetResource", Pub, null, new[] { typeof(Vessel), typeof(string) }, null);
                    amountProp = info.GetProperty("Amount", Pub);
                    deferredProp = info.GetProperty("Deferred", Pub);
                }
                if (execute == null || stepMethod == null || stepMethod.ReturnType != typeof(bool) || leftField == null ||
                    leftField.FieldType != typeof(double) || inputsField == null || outputsField == null || curesField == null ||
                    onExecutedField == null || limiterField == null || callbackField == null || entryName == null ||
                    getResource == null || getResource.ReturnType != info || !IsDouble(amountProp) || !IsDouble(deferredProp))
                {
                    Debug.LogWarning(Log + "ResourceRecipe.ExecuteRecipes / ExecuteRecipeStep / left / inputs / outputs / cures / " +
                                     "onExecuted / executionLimiter / executionCallback, VesselResources.GetResource or " +
                                     "ResourceInfo.Amount / Deferred not found (Kerbalism changed?) — no guard, Kerbalism's loop " +
                                     "stays as it is");
                    return;
                }
                step = MakeStep(stepMethod, recipe, resources);
                left = MakeGetField(leftField, recipe, "Homestead_RecipeLeft");
                setLeft = MakeSetLeft(leftField, recipe);
                amount = MakeGetProperty(amountProp, info, "Homestead_ResourceAmount");
                deferred = MakeGetProperty(deferredProp, info, "Homestead_ResourceDeferred");

                // a probe recipe through the recipe's dynamic methods: an empty recipe with left 0 executes nothing and
                // touches neither the vessel nor the resources, so its step can be called with nulls (with time left it
                // would «execute» it — an empty recipe has nothing to stop it)
                object probe = Activator.CreateInstance(recipe, true);
                setLeft(probe, 0.25);
                if (left(probe) != 0.25)
                    throw new InvalidOperationException("the probe recipe's left read back wrong");
                setLeft(probe, 0);
                if (step(probe, null, null) || left(probe) != 0)
                    throw new InvalidOperationException("an empty recipe with no time left executed");

                new Harmony("Homestead.KerbalismFixes").Patch(execute,
                    prefix: new HarmonyMethod(typeof(RecipeCycleGuard), nameof(ExecuteRecipesPrefix)));
                On = true;
                Debug.Log(Log + "guard on ResourceRecipe.ExecuteRecipes (after round " + RecipeLoop.WatchFromRound + ", " +
                          RecipeLoop.Window + " rounds that repeat each other are jumped over to the end of the cycle)");
            }
            catch (Exception e)
            {
                On = false;
                Debug.LogError(Log + "guard not set, Kerbalism's loop stays as it is: " + e);
            }
        }

        static bool IsDouble(PropertyInfo p) => p != null && p.PropertyType == typeof(double) && p.GetGetMethod() != null;

        static Func<object, Vessel, object, bool> MakeStep(MethodInfo method, Type recipe, Type resources)
        {
            var dm = new DynamicMethod("Homestead_ExecuteRecipeStep", typeof(bool),
                new[] { typeof(object), typeof(Vessel), typeof(object) }, typeof(RecipeCycleGuard).Module, true);
            var il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, recipe);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Castclass, resources);
            il.Emit(OpCodes.Call, method);
            il.Emit(OpCodes.Ret);
            return (Func<object, Vessel, object, bool>)dm.CreateDelegate(typeof(Func<object, Vessel, object, bool>));
        }

        static Func<object, double> MakeGetField(FieldInfo field, Type owner, string name)
        {
            var dm = new DynamicMethod(name, typeof(double), new[] { typeof(object) }, typeof(RecipeCycleGuard).Module, true);
            var il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, owner);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ret);
            return (Func<object, double>)dm.CreateDelegate(typeof(Func<object, double>));
        }

        static Func<object, double> MakeGetProperty(PropertyInfo property, Type owner, string name)
        {
            var dm = new DynamicMethod(name, typeof(double), new[] { typeof(object) }, typeof(RecipeCycleGuard).Module, true);
            var il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, owner);
            il.Emit(OpCodes.Callvirt, property.GetGetMethod());
            il.Emit(OpCodes.Ret);
            return (Func<object, double>)dm.CreateDelegate(typeof(Func<object, double>));
        }

        static Action<object, double> MakeSetLeft(FieldInfo field, Type recipe)
        {
            var dm = new DynamicMethod("Homestead_RecipeSetLeft", typeof(void), new[] { typeof(object), typeof(double) },
                typeof(RecipeCycleGuard).Module, true);
            var il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, recipe);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Stfld, field);
            il.Emit(OpCodes.Ret);
            return (Action<object, double>)dm.CreateDelegate(typeof(Action<object, double>));
        }

        // Harmony binds the arguments by name: ExecuteRecipes(Vessel v, VesselResources resources,
        // List<ResourceRecipe> recipes, int count); Kerbalism's types are not referenced, so they come as object.
        static bool ExecuteRecipesPrefix(Vessel v, object resources, object recipes, int count)
        {
            if (!On || set.Busy || !(recipes is IList list))
                return true;
            set.Begin(v, resources, list, count);
            try
            {
                int rounds = RecipeLoop.Run(set, out double jumped);
                if (jumped > 0)
                    NoteJump(v, rounds, jumped);
                return false;
            }
            catch (Exception e) when (set.InStep)
            {
                // Kerbalism's own step threw, maybe after moving resources: thrown on as its own loop would throw it
                StepErrors++;
                if (StepErrors == 1)
                    Debug.LogError(Log + "Kerbalism's recipe step threw on " + NameOf(v) + ", thrown on as without the guard " +
                                   "(the first one told; count in RecipeCycleGuard.StepErrors): " + e);
                throw;
            }
            catch (Exception e)
            {
                // our own code, between steps (nothing half done): off for the session, Kerbalism finishes the step
                On = false;
                Debug.LogError(Log + "the guard failed on " + NameOf(v) + " and is OFF for this game session; Kerbalism's loop " +
                               "finishes the step: " + e);
                return true;
            }
            finally
            {
                set.End();
            }
        }

        static string NameOf(Vessel v) => v != null ? v.vesselName : "?";

        static void NoteJump(Vessel v, int rounds, double jumped)
        {
            Jumps++;
            LastJump = NameOf(v) + ", " + rounds + " rounds run, " + jumped.ToString("0", CultureInfo.InvariantCulture) + " jumped";
            if (v != null && !toldJump.Add(v.id))
                return;
            Debug.Log(Log + "on " + NameOf(v) + " the recipes repeated the same round (" + string.Join(", ", set.Names.ToArray()) +
                      "): " + jumped.ToString("0", CultureInfo.InvariantCulture) + " rounds jumped over, " + rounds +
                      " run (told once per vessel in a game session)");
        }

        /// <summary>One ExecuteRecipes call: Kerbalism's recipes, resources and vessel for <see cref="RecipeLoop"/>.</summary>
        sealed class KerbalismRecipes : IRecipeSet
        {
            Vessel vessel;
            object resources;
            IList list;
            int count;
            readonly object[] args = new object[2];
            internal readonly List<string> Names = new List<string>();
            readonly List<object> infos = new List<object>();
            bool levelsFailed;
            internal bool Busy, InStep;

            internal void Begin(Vessel v, object res, IList recipes, int n)
            {
                Busy = true;
                InStep = false;
                vessel = v;
                resources = res;
                list = recipes;
                count = Math.Max(0, Math.Min(n, recipes.Count));
                Names.Clear();
                infos.Clear();
                levelsFailed = false;
            }

            internal void End()
            {
                Busy = false;
                InStep = false;
                vessel = null;
                resources = null;
                list = null;
                infos.Clear();
            }

            public int Count => count;

            public double Left(int i) => left(list[i]);

            public void SetLeft(int i, double value) => setLeft(list[i], value);

            public bool Step(int i)
            {
                InStep = true;
                bool moved = step(list[i], vessel, resources);
                InStep = false;
                return moved;
            }

            public void Levels(List<double> levels, List<double> scales)
            {
                if (LevelsOff || levelsFailed)
                    return; // no levels: RecipeLoop jumps over nothing
                try
                {
                    if (Names.Count == 0)
                    {
                        // the names and Kerbalism's ResourceInfo of each, once per loop (the same objects all the loop)
                        for (int i = 0; i < count; i++)
                        {
                            AddNames(inputsField.GetValue(list[i]) as IList);
                            AddNames(outputsField.GetValue(list[i]) as IList);
                        }
                        args[0] = vessel;
                        foreach (string name in Names)
                        {
                            args[1] = name;
                            infos.Add(getResource.Invoke(resources, args));
                        }
                    }
                    foreach (object info in infos)
                    {
                        if (info == null)
                        {
                            levels.Add(double.NaN); // not finite: RecipeLoop jumps over nothing
                            scales.Add(0);
                            continue;
                        }
                        double a = amount(info), d = deferred(info);
                        levels.Add(a + d);
                        scales.Add(Math.Max(Math.Abs(a), Math.Abs(d)));
                    }
                }
                catch (Exception e)
                {
                    levelsFailed = true;
                    levels.Clear();
                    scales.Clear();
                    LevelFailures++;
                    if (LevelFailures >= LevelFailuresMax)
                    {
                        LevelsOff = true;
                        Debug.LogError(Log + "reading the levels failed " + LevelFailures + " times — no rounds are jumped " +
                                       "over from now on in this game session: " + e);
                    }
                    else if (vessel == null || toldLevels.Add(vessel.id))
                        Debug.LogError(Log + "reading the levels failed on " + NameOf(vessel) + ", that loop jumps over " +
                                       "nothing (the first one of the vessel told): " + e);
                }
            }

            public bool Plain(int i)
            {
                object r = list[i];
                return curesField.GetValue(r) is IList cures && cures.Count == 0 && onExecutedField.GetValue(r) == null &&
                       limiterField.GetValue(r) == null && callbackField.GetValue(r) == null;
            }

            public void Alarm(int rounds, double jumped)
            {
                Alarms++;
                if (vessel != null && !toldAlarm.Add(vessel.id))
                    return;
                var levels = new List<double>();
                var scales = new List<double>();
                Levels(levels, scales);
                var lefts = new List<string>();
                for (int i = 0; i < count; i++)
                    lefts.Add(Left(i).ToString("R", CultureInfo.InvariantCulture));
                Debug.LogError(Log + "on " + NameOf(vessel) + " a step has run " + rounds + " rounds (" +
                               jumped.ToString("0", CultureInfo.InvariantCulture) + " jumped) and goes on as Kerbalism's own " +
                               "loop — the game may stand. Resources " + string.Join(", ", Names.ToArray()) + ", levels " +
                               string.Join(", ", levels.Select(x => x.ToString("R", CultureInfo.InvariantCulture)).ToArray()) +
                               ", lefts of the recipes " + string.Join(", ", lefts.ToArray()) + (LevelsOff ? ", levels off" : "") +
                               " (told once per vessel)");
            }

            void AddNames(IList entries)
            {
                if (entries == null)
                    return;
                foreach (object e in entries)
                {
                    if (entryName.GetValue(e) is string n && !string.IsNullOrEmpty(n) && !Names.Contains(n))
                        Names.Add(n);
                }
            }
        }
    }
}
