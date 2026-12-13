using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Ships.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// Repair in flight (todo/eng-tz.md Э6б, Э6в; rules ДВ1, ДП15, ДП16, ДП20). Kerbalism's failure nodes — Reliability and
    /// its engine failures (KEF, EngineFailures) — have a «Repair» button that resets the node as new, and on a node not
    /// broken it is «Service» that resets it for free. Harmony replaces both Repair methods whole (a prefix that returns
    /// false; the button and Kerbalism's API.Repair both go through them) and the button's visibility (a postfix on the
    /// PAW refresh):
    /// <list type="bullet">
    /// <item>only a broken node, not a critical one («только верфь или Кербин»), whose «repair» field allows it, with the
    /// crew it asks («true» — an engineer, <see cref="RepairRules.CrewSpec"/>), and whose resource is not used up
    /// (<see cref="RepairRules"/>) — the rest is the maintenance: in flight (Service/), on Kerbin or at a yard (Э9);</item>
    /// <item>repair kits by the stock rule, from the EVA kerbal's pack and every inventory of the ship (only when
    /// Kerbalism's «require repair kits» is on); short — nothing is taken or changed;</item>
    /// <item>the breakdown comes off, the wear stays (ignitions, running time, «last»), the next failure is drawn again from
    /// what is left.</item>
    /// </list>
    /// Kerbalism and KEF are found by name: without them (or a member the repair needs) the type is not patched, with a line
    /// in KSP.log. A failure during the checks changes nothing and says so; once the kits are taken the repair is done, and
    /// a later step that fails (the mods' Apply, Configure) is said on screen as a partial repair.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class FlightRepair : MonoBehaviour
    {
        const string KefTypeName = "KERBALISM.EngineFailures.EngineFailures", ReliabilityTypeName = "KERBALISM.Reliability";
        public const string KitPart = "evaRepairKit";
        /// <summary>balance.toml ship_service.repair.true_means: «true» in a node's repair field.</summary>
        const string TrueMeans = "Engineer";

        public static bool Patched { get; private set; }
        static readonly System.Random random = new System.Random();

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Repair_" + key, args);

        void Awake()
        {
            var harmony = new Harmony("Homestead.Repair");
            foreach (string typeName in new[] { KefTypeName, ReliabilityTypeName })
            {
                try
                {
                    var t = AccessTools.TypeByName(typeName);
                    if (t == null)
                    {
                        Debug.LogWarning($"[Homestead] repair: {typeName} not found — its repair in flight stays the mod's own");
                        continue;
                    }
                    var repair = AccessTools.Method(t, "Repair", Type.EmptyTypes);
                    var paw = AccessTools.Method(t, "RefreshFlightPAW", Type.EmptyTypes);
                    if (repair == null || paw == null)
                        throw new MissingMethodException(typeName, "Repair() or RefreshFlightPAW()");
                    // Every member the repair needs, now: a missing one throws here, not at the first repair.
                    Nodes.Of(t);
                    Crew.Resolve();
                    // The button first, then the repair; a type is patched whole or not at all.
                    harmony.Patch(paw, postfix: new HarmonyMethod(typeof(FlightRepair), nameof(PawPostfix)));
                    try
                    {
                        harmony.Patch(repair, prefix: new HarmonyMethod(typeof(FlightRepair), nameof(RepairPrefix)));
                    }
                    catch
                    {
                        harmony.Unpatch(paw, HarmonyPatchType.Postfix, harmony.Id);
                        throw;
                    }
                    Patched = true;
                    Debug.Log($"[Homestead] repair: {typeName}.Repair replaced (Э6: a broken node only, wear kept, kits from the ship)");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] repair: {typeName} not patched — its repair in flight stays the mod's own (resets " +
                                   $"the node as new, services it for free): {e}");
                }
            }
            Destroy(this);
        }

        // ------------------------------------------------------------------ the button

        /// <summary>Returns false: the mod's own Repair never runs. Repair itself catches the steps after the kits are
        /// taken; an error here is one before anything changed.</summary>
        static bool RepairPrefix(PartModule __instance)
        {
            try
            {
                Repair(__instance);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] repair: {__instance?.part?.partInfo?.name} not repaired, the checks failed (nothing changed): {e}");
                Say(L("Failed"));
            }
            return false;
        }

        static readonly HashSet<Type> pawFailed = new HashSet<Type>();

        /// <summary>«Починить» only where Repair will repair (Э6в); a broken node it will not repair says why in its status
        /// line (critical, worn out, not repaired in flight).</summary>
        static void PawPostfix(PartModule __instance)
        {
            try
            {
                var n = Nodes.Of(__instance.GetType());
                bool broken = n.Bool(__instance, n.Broken), critical = n.Bool(__instance, n.Critical);
                bool never = RepairRules.CrewSpec(n.Repair.GetValue(__instance) as string, TrueMeans) == null;
                bool spent = broken && !critical && !never && Spent(__instance, n) != null;
                bool show = broken && !critical && !never && !spent;
                var ev = __instance.Events["Repair"];
                if (ev != null)
                {
                    if (ev.active != show) ev.active = show;
                    if (show)
                    {
                        string name = L("Button", "<b>" + n.Title(__instance) + "</b>");
                        if (ev.guiName != name) ev.guiName = name;
                    }
                }
                string status = !broken || n.Status == null ? null
                    : critical ? L("CriticalStatus") : spent ? L("SpentStatus") : never ? L("NeverStatus") : null;
                if (status != null && n.Status.GetValue(__instance) as string != status) n.Status.SetValue(__instance, status);
            }
            catch (Exception e)
            {
                if (pawFailed.Add(__instance.GetType()))
                    Debug.LogError($"[Homestead] repair: the repair button of {__instance.GetType().Name} not refreshed: {e}");
            }
        }

        // ------------------------------------------------------------------ the repair

        static void Repair(PartModule m)
        {
            var active = FlightGlobals.ActiveVessel;
            if (active == null || m == null || m.part == null) return;
            var n = Nodes.Of(m.GetType());
            string title = n.Title(m);
            if (!n.Bool(m, n.Broken))
            {
                // Not broken: maintenance only (ДВ1 п. 2). The button is hidden, but the mod's «Service» may show while the
                // button postfix is off, and Kerbalism's API.Repair reaches here too.
                Say(L("NotBroken", title));
                return;
            }
            if (n.Bool(m, n.Critical))
            {
                Say(L("Critical", title));
                return;
            }
            string spec = RepairRules.CrewSpec(n.Repair.GetValue(m) as string, TrueMeans);
            if (spec == null)
            {
                Say(L("Never", title));
                return;
            }
            if (!Crew.Check(spec, active, out string who))
            {
                Say(L("Crew", title, who));
                return;
            }
            string spent = Spent(m, n);
            if (spent != null)
            {
                Say(L("Spent", title));
                Debug.Log($"[Homestead] repair: {m.part.partInfo?.name} {title}: resource used up ({spent}) — maintenance only");
                return;
            }
            int kits = RepairRules.KitsNeeded(m.part.mass, GameSettings.PART_REPAIR_MASS_PER_KIT, GameSettings.PART_REPAIR_MAX_KIT_AMOUNT);
            bool require = Kerbalism.RequireKits();
            var inventories = Kits.Inventories(active, m.part.vessel);
            int have = inventories.Sum(Kits.In);
            if (require && have < kits)
            {
                Say(L("Kits", title, kits, have));
                return;
            }

            // The new term of failure, counted before anything changes (reads only).
            double now = Planetarium.GetUniversalTime(), v = random.NextDouble(), newNext;
            string redraw;
            if (n.Kef)
            {
                double run = n.Double(m, n.OperationDuration), fail = n.Double(m, n.FailDuration);
                double wear = RepairRules.KefWearScale(Kerbalism.EffectiveDuration(n.Bool(m, n.Quality), n.Double(m, n.RatedDuration)),
                    Kerbalism.OperationFailureChance());
                newNext = n.Double(m, n.RatedDuration) > 0 ? RepairRules.KefNextWear(fail, run, wear, v) : fail;   // fail_duration
                redraw = $"fail_duration {fail:F0} -> {newNext:F0} s of running (run {run:F0})";
            }
            else
            {
                double mtbf = n.Double(m, n.Mtbf), last = n.Double(m, n.Last);
                // 0: the mod draws it again from now (a node never scheduled)
                newNext = mtbf > 0 && last > 0 ? RepairRules.MtbfNext(now, last, mtbf, Kerbalism.Q(n.Bool(m, n.Quality)), v) : 0;
                redraw = $"next failure at {newNext:F0} (now {now:F0}, last {last:F0}, mtbf {mtbf:F0})";
            }

            // Everything checked: from here the repair is done whatever fails; each later step is caught on its own and
            // said, so the player is never told «nothing changed» after the kits are gone.
            int taken = 0;
            var failedSteps = new List<string>();
            if (require)
            {
                try
                {
                    taken = Kits.Take(inventories, kits);
                }
                catch (Exception e)
                {
                    failedSteps.Add("kits");
                    Debug.LogError($"[Homestead] repair: the kits were not taken cleanly — repaired anyway: {e}");
                }
                if (taken < kits)
                    Debug.LogError($"[Homestead] repair: {taken} of {kits} kits taken (counted {have}) — repaired anyway");
            }
            if (n.Kef)
            {
                n.FailDuration.SetValue(m, newNext);
                n.Next.SetValue(m, 0.0);   // KEF breaks in Update while next > 0 and the time is past it
                n.Last.SetValue(m, 0.0);
                n.LastRunningCheck.SetValue(m, 0.0);
            }
            else
                n.Next.SetValue(m, newNext);
            n.EnforceBreakdown.SetValue(m, false);
            n.NeedMaintenance.SetValue(m, false);
            Mend(m, n, title, failedSteps);
            Say(failedSteps.Count == 0 ? L("Done", title, taken) : L("DonePartly", title, taken));
            Debug.Log($"[Homestead] repair: {m.part.partInfo?.name} {title} repaired by {active.vesselName}, kits {taken} of {(require ? kits : 0)} " +
                      $"(had {have}); {redraw}" + (failedSteps.Count > 0 ? "; failed: " + string.Join(", ", failedSteps) : ""));
        }

        /// <summary>
        /// The breakdown off a live node (the repair; the maintenance in flight of a broken node — Service/LiveNode.Reset): its modules on,
        /// the mods' own after-repair steps (KEF.cs:582-591, KB :38489-38498). Apply(false) tells other mods through Kerbalism's
        /// API.Failure.Notify without a catch: one of them failing must not undo or hide the repair — each step that failed is
        /// named in <paramref name="failedSteps"/> and logged. Never for a node that is not broken: Apply(false) switches a
        /// working radiator off and clears an experiment's data.
        /// </summary>
        internal static void Mend(PartModule m, Nodes n, string title, List<string> failedSteps)
        {
            n.Broken.SetValue(m, false);
            n.Critical.SetValue(m, false);
            if (n.Modules.GetValue(m) is List<PartModule> modules)
                foreach (var x in modules)
                    if (x != null)
                    {
                        x.isEnabled = true;
                        x.enabled = true;
                    }
            void Step(string name, Action a)
            {
                try
                {
                    a();
                }
                catch (Exception e)
                {
                    failedSteps.Add(name);
                    Debug.LogError($"[Homestead] repair: {m.part.partInfo?.name} {title} mended, but {name} failed: {e}");
                }
            }
            Step("Apply(false)", () => n.Apply.Invoke(m, new object[] { false }));
            if (!ShipCopies.Reconfigure(m.part)) failedSteps.Add("Configure");   // logged there
            Step("reliability status", () => Kerbalism.ResetReliabilityStatus(m.vessel));
        }

        /// <summary>Why the node's resource is used up (maintenance only, ДП16 r4), or null. Only limits that exist count.</summary>
        static string Spent(PartModule m, Nodes n)
        {
            bool quality = n.Bool(m, n.Quality);
            if (n.Kef)
            {
                double rated = n.Double(m, n.RatedDuration);
                if (rated > 0)
                {
                    double wear = RepairRules.KefWearScale(Kerbalism.EffectiveDuration(quality, rated), Kerbalism.OperationFailureChance());
                    if (RepairRules.KefDurationSpent(n.Double(m, n.OperationDuration), wear)) return "running time";
                }
                int ratedIgn = n.Int(m, n.RatedIgnitions);
                if (ratedIgn > 0 && RepairRules.KefIgnitionsSpent(n.Int(m, n.Ignitions), Kerbalism.EffectiveIgnitions(quality, ratedIgn),
                        Kerbalism.Q(quality), Kerbalism.IgnitionFailureChance()))
                    return "ignitions";
                return null;
            }
            double mtbf = n.Double(m, n.Mtbf), last = n.Double(m, n.Last);
            if (mtbf > 0 && last > 0 && RepairRules.MtbfSpent(Planetarium.GetUniversalTime(), last, mtbf, Kerbalism.Q(quality)))
                return "time since the last maintenance";
            return null;
        }

        static void Say(string text) => ScreenMessages.PostScreenMessage(text, 8f, ScreenMessageStyle.UPPER_CENTER);

        // ------------------------------------------------------------------ the node's fields

        /// <summary>The fields of a failure node class (KEF or Kerbalism's Reliability), found once.</summary>
        internal sealed class Nodes
        {
            public readonly bool Kef;
            public readonly FieldInfo Broken, Critical, Quality, Repair, TitleField, LocalizedTitle, Next, Last, NeedMaintenance,
                EnforceBreakdown, Modules, Status, OperationDuration, FailDuration, Ignitions, RatedIgnitions, RatedDuration,
                LastRunningCheck, Mtbf, LastInspection, TypeField;
            public readonly MethodInfo Apply;
            static readonly Dictionary<Type, Nodes> cache = new Dictionary<Type, Nodes>();

            public static Nodes Of(Type t)
            {
                if (!cache.TryGetValue(t, out var n)) cache[t] = n = new Nodes(t);
                return n;
            }

            Nodes(Type t)
            {
                Kef = t.FullName == KefTypeName || (t.BaseType != null && t.BaseType.FullName == KefTypeName);
                FieldInfo F(string name)
                {
                    var f = AccessTools.Field(t, name);
                    if (f == null) throw new MissingFieldException(t.FullName, name);
                    return f;
                }
                Broken = F("broken");
                Critical = F("critical");
                Quality = F("quality");
                Repair = F("repair");
                TitleField = F("title");
                LocalizedTitle = AccessTools.Field(t, "localizedTitle");
                Next = F("next");
                Last = F("last");
                NeedMaintenance = F("needMaintenance");
                EnforceBreakdown = F("enforce_breakdown");
                Modules = F("modules");
                Status = AccessTools.Field(t, "Status");
                LastInspection = AccessTools.Field(t, "last_inspection");
                Apply = AccessTools.Method(t, "Apply", new[] { typeof(bool) }) ?? throw new MissingMethodException(t.FullName, "Apply(bool)");
                if (Kef)
                {
                    OperationDuration = F("operation_duration");
                    FailDuration = F("fail_duration");
                    Ignitions = F("ignitions");
                    RatedIgnitions = F("rated_ignitions");
                    RatedDuration = F("rated_operation_duration");
                    LastRunningCheck = F("lastRunningCheck");
                }
                else
                {
                    Mtbf = F("mtbf");
                    TypeField = F("type");
                }
            }

            public bool Bool(object m, FieldInfo f) => f.GetValue(m) is bool b && b;
            public double Double(object m, FieldInfo f) => f.GetValue(m) is double d ? d : 0;
            public int Int(object m, FieldInfo f) => f.GetValue(m) is int i ? i : 0;

            public string Title(object m)
            {
                string s = LocalizedTitle?.GetValue(m) as string;
                return string.IsNullOrEmpty(s) ? TitleField.GetValue(m) as string ?? "" : s;
            }
        }

        // ------------------------------------------------------------------ Kerbalism by name

        internal static class Kerbalism
        {
            static bool looked;
            static FieldInfo qualityScale, requireKits, ignitionChance, operationChance;
            static Type prefReliability, prefEngines;
            static MethodInfo effIgnitions, effDuration, kerbalismData, resetStatus;

            static void Look()
            {
                if (looked) return;
                looked = true;
                var settings = AccessTools.TypeByName("KERBALISM.Settings");
                qualityScale = settings == null ? null : AccessTools.Field(settings, "QualityScale");
                prefReliability = AccessTools.TypeByName("KERBALISM.PreferencesReliability");
                requireKits = prefReliability == null ? null : AccessTools.Field(prefReliability, "requireRepairKits");
                prefEngines = AccessTools.TypeByName("KERBALISM.EngineFailures.PreferencesEngineFailures");
                ignitionChance = prefEngines == null ? null : AccessTools.Field(prefEngines, "ignitionFailureChance");
                operationChance = prefEngines == null ? null : AccessTools.Field(prefEngines, "engineOperationFailureChance");
                var rel = AccessTools.TypeByName(ReliabilityTypeName);
                effIgnitions = rel == null ? null : AccessTools.Method(rel, "EffectiveIgnitions", new[] { typeof(bool), typeof(int) });
                effDuration = rel == null ? null : AccessTools.Method(rel, "EffectiveDuration", new[] { typeof(bool), typeof(double) });
                var db = AccessTools.TypeByName("KERBALISM.DB");
                kerbalismData = db == null ? null : AccessTools.Method(db, "KerbalismData", new[] { typeof(Vessel) });
                var vd = AccessTools.TypeByName("KERBALISM.VesselData");
                resetStatus = vd == null ? null : AccessTools.Method(vd, "ResetReliabilityStatus");
                var missing = new List<string>();
                if (qualityScale == null) missing.Add("Settings.QualityScale");
                if (requireKits == null) missing.Add("PreferencesReliability.requireRepairKits");
                if (ignitionChance == null || operationChance == null) missing.Add("PreferencesEngineFailures chances");
                if (effIgnitions == null || effDuration == null) missing.Add("Reliability.EffectiveIgnitions/EffectiveDuration");
                if (kerbalismData == null || resetStatus == null) missing.Add("VesselData.ResetReliabilityStatus");
                if (missing.Count > 0)
                    Debug.LogWarning("[Homestead] repair: Kerbalism without " + string.Join(", ", missing) +
                                     " — quality counts 1, kits are required, failure chances 1, the vessel's status refreshes later");
            }

            static object Pref(Type t) => t == null ? null : HighLogic.CurrentGame?.Parameters?.CustomParams(t);

            public static double Q(bool quality)
            {
                Look();
                return quality && qualityScale?.GetValue(null) is double q && q > 0 ? q : 1;
            }

            /// <summary>Kerbalism's «require repair kits» of this game (Э6а); unknown — required.</summary>
            public static bool RequireKits()
            {
                Look();
                var p = Pref(prefReliability);
                return p == null || requireKits == null || !(requireKits.GetValue(p) is bool b) || b;
            }

            public static bool? RequireKitsSetting()
            {
                Look();
                var p = Pref(prefReliability);
                return p != null && requireKits?.GetValue(p) is bool b ? b : (bool?)null;
            }

            /// <summary>Set Kerbalism's «require repair kits» of this game (the start window's «Fix», Ф-22); false — the game
            /// has no such setting.</summary>
            public static bool SetRequireKits(bool on)
            {
                Look();
                var p = Pref(prefReliability);
                if (p == null || requireKits == null) return false;
                requireKits.SetValue(p, on);
                return true;
            }

            public static double IgnitionFailureChance()
            {
                Look();
                var p = Pref(prefEngines);
                return p != null && ignitionChance?.GetValue(p) is float f ? f : 1;
            }

            public static double OperationFailureChance()
            {
                Look();
                var p = Pref(prefEngines);
                return p != null && operationChance?.GetValue(p) is float f ? f : 1;
            }

            public static int EffectiveIgnitions(bool quality, int rated)
            {
                Look();
                return effIgnitions?.Invoke(null, new object[] { quality, rated }) is int i ? i : rated;
            }

            public static double EffectiveDuration(bool quality, double rated)
            {
                Look();
                return effDuration?.Invoke(null, new object[] { quality, rated }) is double d ? d : rated;
            }

            public static void ResetReliabilityStatus(Vessel v)
            {
                Look();
                if (v == null || kerbalismData == null || resetStatus == null) return;
                var data = kerbalismData.Invoke(null, new object[] { v });
                if (data != null) resetStatus.Invoke(data, null);
            }
        }

        /// <summary>Kerbalism's CrewSpecs by name: «Engineer@1», «Mechanic,Technician@1»; the check on the active vessel —
        /// the EVA kerbal (CrewSpecs.Check(Vessel)).</summary>
        internal static class Crew
        {
            static Type t;
            static MethodInfo check, checkList, warning;

            /// <summary>Found at patch time: missing, the repair is not patched at all.</summary>
            public static void Resolve()
            {
                if (t != null) return;
                var type = AccessTools.TypeByName("KERBALISM.CrewSpecs") ?? throw new TypeLoadException("KERBALISM.CrewSpecs");
                if (AccessTools.Constructor(type, new[] { typeof(string) }) == null) throw new MissingMethodException("CrewSpecs(string)");
                var c = AccessTools.Method(type, "Check", new[] { typeof(Vessel) }) ?? throw new MissingMethodException("CrewSpecs.Check(Vessel)");
                checkList = AccessTools.Method(type, "Check", new[] { typeof(List<ProtoCrewMember>) })
                            ?? throw new MissingMethodException("CrewSpecs.Check(List<ProtoCrewMember>)");
                warning = AccessTools.Method(type, "Warning");
                check = c;
                t = type;
            }

            public static bool Check(string spec, Vessel v, out string who)
            {
                who = spec;
                Resolve();
                var cs = Activator.CreateInstance(t, spec);
                if (check.Invoke(cs, new object[] { v }) is bool ok && ok) return true;
                if (warning?.Invoke(cs, null) is string w && w.Length > 0) who = w;
                return false;
            }

            /// <summary>Is one of <paramref name="crew"/> such a kerbal.</summary>
            public static bool Check(string spec, List<ProtoCrewMember> crew)
            {
                Resolve();
                return checkList.Invoke(Activator.CreateInstance(t, spec), new object[] { crew }) is bool ok && ok;
            }
        }

        /// <summary>Repair kits (Э6б, the same count as the maintenance in flight Э9е): the EVA kerbal's pack and every
        /// inventory of the ship the part belongs to.</summary>
        internal static class Kits
        {
            public static List<ModuleInventoryPart> Inventories(Vessel active, Vessel owner)
            {
                var list = new List<ModuleInventoryPart>();
                var pack = active != null && active.isEVA ? active.evaController?.ModuleInventoryPartReference : null;
                if (pack != null) list.Add(pack);
                if (owner != null)
                    foreach (var p in owner.parts)
                        foreach (var inv in p.FindModulesImplementing<ModuleInventoryPart>())
                            if (inv != null && !list.Contains(inv))
                                list.Add(inv);
                return list;
            }

            /// <summary>Kits stored in one inventory (stacks counted; the stock count is −1 when there are none).</summary>
            public static int In(ModuleInventoryPart inv)
            {
                int n = 0;
                if (inv?.storedParts == null) return 0;
                foreach (var sp in inv.storedParts.Values)
                    if (sp != null && sp.partName == KitPart)
                        n += Math.Max(0, sp.quantity);
                return n;
            }

            /// <summary>Take n kits, inventory by inventory, each not more than it has (the stock remove refuses a whole
            /// inventory short of n). Returns how many were taken, counted in the inventories before and after.</summary>
            public static int Take(List<ModuleInventoryPart> inventories, int n)
            {
                int taken = 0;
                foreach (var inv in inventories)
                {
                    if (taken >= n) break;
                    int before = In(inv), k = Math.Min(n - taken, before);
                    if (k <= 0) continue;
                    inv.RemoveNPartsFromInventory(KitPart, k, false);
                    taken += Math.Max(0, before - In(inv));
                }
                return taken;
            }
        }

        // Э6а's message «require repair kits is off» at a load is now one line of the start window's check (Finance/StartWindow.cs,
        // Ф-22): every setting of the new game, named in one message.
    }
}
