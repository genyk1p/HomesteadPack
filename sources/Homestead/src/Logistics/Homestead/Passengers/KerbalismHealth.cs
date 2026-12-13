using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Homestead.Passengers
{
    /// <summary>
    /// A kerbal's Kerbalism data (dose, stress, every rule; sickbay; rescue) kept while Homestead looks after him outside a vessel —
    /// a route's crew on assignment (Routes.RouteCrew), a guest of a node (Guests): Kerbalism resets every kerbal outside a vessel
    /// whenever any vessel is destroyed (VesselDestroyed -> KillKerbal(reallyDead: false) -> Recover), so his health is taken at
    /// the start and put back when he sits in a vessel again (Б13 P13 B). Kerbalism is reached by reflection: without it (or
    /// changed) nothing is kept — logged once, and the kerbal has what Kerbalism gives him.
    /// </summary>
    public static class KerbalismHealth
    {
        static bool tried;
        static MethodInfo containsKerbal, kerbalData, kerbalSave, kerbalRecover;
        static FieldInfo kerbalsField, rescueField;
        static ConstructorInfo kerbalDataFromNode;

        public static bool Present => Find();

        static bool Find()
        {
            if (tried)
                return kerbalsField != null;
            tried = true;
            try
            {
                var db = AccessTools.TypeByName("KERBALISM.DB");
                var kd = AccessTools.TypeByName("KERBALISM.KerbalData");
                if (db == null || kd == null)
                {
                    Debug.Log("[Homestead] kerbal health: no Kerbalism — no copy of a kerbal's health is kept outside vessels");
                    return false;
                }
                containsKerbal = AccessTools.Method(db, "ContainsKerbal", new[] { typeof(string) });
                kerbalData = AccessTools.Method(db, "Kerbal", new[] { typeof(string) });
                kerbalSave = AccessTools.Method(kd, "Save", new[] { typeof(ConfigNode) });
                kerbalRecover = AccessTools.Method(kd, "Recover", Type.EmptyTypes);
                kerbalDataFromNode = AccessTools.Constructor(kd, new[] { typeof(ConfigNode) });
                kerbalsField = AccessTools.Field(db, "kerbals");
                rescueField = AccessTools.Field(kd, "rescue");
                if (containsKerbal?.ReturnType != typeof(bool) || kerbalData == null || kerbalSave == null || kerbalRecover == null
                    || kerbalDataFromNode == null || kerbalsField == null || rescueField?.FieldType != typeof(bool))
                {
                    kerbalsField = null;
                    Debug.LogError("[Homestead] kerbal health: Kerbalism's kerbal data (DB.ContainsKerbal, DB.Kerbal, DB.kerbals, " +
                                   "KerbalData(ConfigNode), Save, Recover, rescue) not as expected — no copy of a kerbal's health is kept");
                }
            }
            catch (Exception e)
            {
                kerbalsField = null;
                Debug.LogError($"[Homestead] kerbal health: Kerbalism's kerbal data not reachable — no copy of a kerbal's health is kept: {e}");
            }
            return kerbalsField != null;
        }

        // ------------------------------------------------------------ the rules (dose, stress …: порция 5-3, П22)

        static bool rulesTried;
        static FieldInfo profileRules, ruleName, ruleWarning, ruleDanger, ruleBreakdown, kerbalRules, ruleDataProblem;

        static bool FindRules()
        {
            if (rulesTried)
                return profileRules != null;
            rulesTried = true;
            if (!Find())
                return false;
            try
            {
                var profile = AccessTools.TypeByName("KERBALISM.Profile");
                var rule = AccessTools.TypeByName("KERBALISM.Rule");
                var kd = AccessTools.TypeByName("KERBALISM.KerbalData");
                var rd = AccessTools.TypeByName("KERBALISM.RuleData");
                profileRules = profile == null ? null : AccessTools.Field(profile, "rules");
                ruleName = rule == null ? null : AccessTools.Field(rule, "name");
                ruleWarning = rule == null ? null : AccessTools.Field(rule, "warning_threshold");
                ruleDanger = rule == null ? null : AccessTools.Field(rule, "danger_threshold");
                ruleBreakdown = rule == null ? null : AccessTools.Field(rule, "breakdown");
                kerbalRules = kd == null ? null : AccessTools.Field(kd, "rules");
                ruleDataProblem = rd == null ? null : AccessTools.Field(rd, "problem");
                // KerbalData.rules is Dictionary<string, RuleData> by rule name: another shape would read every rule as 0 — in order
                var rulesType = kerbalRules?.FieldType;
                bool byName = rulesType != null && typeof(System.Collections.IDictionary).IsAssignableFrom(rulesType)
                    && rulesType.IsGenericType && rulesType.GetGenericArguments().Length == 2
                    && rulesType.GetGenericArguments()[0] == typeof(string) && rulesType.GetGenericArguments()[1] == rd;
                if (profileRules == null || ruleName?.FieldType != typeof(string) || ruleWarning?.FieldType != typeof(double)
                    || ruleDanger?.FieldType != typeof(double) || ruleBreakdown?.FieldType != typeof(bool) || !byName
                    || ruleDataProblem?.FieldType != typeof(double))
                {
                    profileRules = null;
                    Debug.LogError("[Homestead] kerbal health: Kerbalism's rules (Profile.rules, Rule name / thresholds / breakdown, " +
                                   "KerbalData.rules, RuleData.problem) not as expected — passengers are checked only for being aboard");
                }
            }
            catch (Exception e)
            {
                profileRules = null;
                Debug.LogError($"[Homestead] kerbal health: Kerbalism's rules not reachable — passengers are checked only for being aboard: {e}");
            }
            return profileRules != null;
        }

        /// <summary>Kerbalism's rules can be read (<see cref="Rules"/>).</summary>
        public static bool RulesPresent => FindRules();

        /// <summary>
        /// Every Kerbalism rule of the kerbal now: its problem (0 — he has no data of it yet) and the rule's warning and danger
        /// thresholds; <paramref name="breakdownOnly"/> — only the rules that make breakdowns (stress). Null — Kerbalism or its rules
        /// are not there, or he has no data (<paramref name="failed"/>: reading failed, logged).
        /// </summary>
        public static List<Passengers.Core.RuleReading> Rules(string name, bool breakdownOnly, out bool failed)
        {
            failed = false;
            if (!FindRules())
                return null;
            try
            {
                if (!(bool)containsKerbal.Invoke(null, new object[] { name }))
                    return null;
                var data = kerbalData.Invoke(null, new object[] { name });
                var mine = kerbalRules.GetValue(data) as System.Collections.IDictionary;
                if (mine == null)
                    throw new InvalidOperationException("no rules dictionary in his data");
                var result = new List<Passengers.Core.RuleReading>();
                int found = 0;
                foreach (var rule in (System.Collections.IEnumerable)profileRules.GetValue(null))
                {
                    string rn = (string)ruleName.GetValue(rule);
                    object rd = rn != null && mine.Contains(rn) ? mine[rn] : null;
                    if (rd != null)
                        found++;
                    if (breakdownOnly && !(bool)ruleBreakdown.GetValue(rule))
                        continue;
                    result.Add(new Passengers.Core.RuleReading
                    {
                        Rule = rn,
                        Problem = rd == null ? 0 : (double)ruleDataProblem.GetValue(rd),
                        Warning = (double)ruleWarning.GetValue(rule),
                        Danger = (double)ruleDanger.GetValue(rule),
                        Breakdown = (bool)ruleBreakdown.GetValue(rule),
                    });
                }
                // his data has rules, but none of the profile's: their names changed — every rule would read 0, in order
                if (mine.Count > 0 && found == 0)
                    throw new InvalidOperationException($"his data has {mine.Count} rules, none of them the profile's");
                return result;
            }
            catch (Exception e)
            {
                failed = true;
                // the menu asks once a second (every frame under warp): the first failure is enough in the log
                if (!rulesFailedLogged)
                {
                    rulesFailedLogged = true;
                    Debug.LogError($"[Homestead] kerbal health: Kerbalism's rules of {name} not read (logged once): {e.InnerException ?? e}");
                }
                return null;
            }
        }

        static bool rulesFailedLogged;

        static bool varianceTried;
        static FieldInfo ruleVariance, ruleDataVarianceBase;
        static bool varianceFailedLogged;

        /// <summary>
        /// The kerbal's own multiplier of the radiation dose (Kerbalism's Rule.Variance: 1 + the rule's variance × his base −1…1, fixed
        /// by his courage and stupidity) — the storms of a passenger sample are corrected by it (И7). Not readable or not set yet — the
        /// strict end for the correction (<paramref name="raises"/>: the correction raises the dose — the most, 1 + variance; it lowers
        /// it — the least, 1 − variance; Kerbalism's profile variance 0,1).
        /// </summary>
        public static double RadiationVariance(string name, bool raises)
        {
            double spread = 0.1;
            double Worst() => raises ? 1 + spread : 1 - spread;
            if (!FindRules())
                return Worst();
            try
            {
                if (!varianceTried)
                {
                    varianceTried = true;
                    var rule = AccessTools.TypeByName("KERBALISM.Rule");
                    var rd = AccessTools.TypeByName("KERBALISM.RuleData");
                    ruleVariance = rule == null ? null : AccessTools.Field(rule, "variance");
                    ruleDataVarianceBase = rd == null ? null : AccessTools.Field(rd, "variance_base");
                    if (ruleVariance?.FieldType != typeof(double) || ruleDataVarianceBase?.FieldType != typeof(double))
                    {
                        ruleVariance = null;
                        Debug.LogError("[Homestead] kerbal health: Kerbalism's Rule.variance / RuleData.variance_base not as expected — the storms " +
                                       "of passenger samples are corrected with the worst variance");
                    }
                }
                if (ruleVariance == null)
                    return Worst();
                double variance = double.NaN;
                foreach (var rule in (System.Collections.IEnumerable)profileRules.GetValue(null))
                    if ((string)ruleName.GetValue(rule) == "radiation")
                        variance = (double)ruleVariance.GetValue(rule);
                if (double.IsNaN(variance))
                    return Worst();
                if (variance < double.Epsilon)
                    return 1;
                spread = variance;
                if (!(bool)containsKerbal.Invoke(null, new object[] { name }))
                    return Worst();
                var mine = kerbalRules.GetValue(kerbalData.Invoke(null, new object[] { name })) as System.Collections.IDictionary;
                object data = mine != null && mine.Contains("radiation") ? mine["radiation"] : null;
                double b = data == null ? double.NaN : (double)ruleDataVarianceBase.GetValue(data);
                return double.IsNaN(b) || b < -1 || b > 1 ? Worst() : 1 + variance * b;
            }
            catch (Exception e)
            {
                if (!varianceFailedLogged)
                {
                    varianceFailedLogged = true;
                    Debug.LogError($"[Homestead] kerbal health: the radiation variance of {name} not read (logged once) — the strict one: {e.InnerException ?? e}");
                }
                return Worst();
            }
        }

        /// <summary>
        /// The profile's rules with their thresholds and no kerbal (Problem 0) — to read a kept copy against (<see cref="KeptProblem"/>);
        /// null — Kerbalism or its rules are not there (logged once by <see cref="FindRules"/>).
        /// </summary>
        public static List<Passengers.Core.RuleReading> Profile()
        {
            if (!FindRules())
                return null;
            try
            {
                var result = new List<Passengers.Core.RuleReading>();
                foreach (var rule in (System.Collections.IEnumerable)profileRules.GetValue(null))
                    result.Add(new Passengers.Core.RuleReading
                    {
                        Rule = (string)ruleName.GetValue(rule),
                        Warning = (double)ruleWarning.GetValue(rule),
                        Danger = (double)ruleDanger.GetValue(rule),
                        Breakdown = (bool)ruleBreakdown.GetValue(rule),
                    });
                return result;
            }
            catch (Exception e)
            {
                // the window asks twice a second: the first failure is enough in the log
                if (!profileFailedLogged)
                {
                    profileFailedLogged = true;
                    Debug.LogError($"[Homestead] kerbal health: Kerbalism's profile rules not read (logged once): {e}");
                }
                return null;
            }
        }

        static bool profileFailedLogged, keptOtherShapeLogged;

        /// <summary>
        /// The kept copy can be read against the profile: it has a «rules» node, and when that has any rule at all, at least one
        /// of the profile's (as <see cref="Rules"/> checks the live data: names changed would read every rule as 0). A copy with
        /// no rules (a kerbal reset at home) is fine — every rule is 0. False — logged once.
        /// </summary>
        public static bool KeptMatches(ConfigNode kept, List<Passengers.Core.RuleReading> profile)
        {
            var rules = kept?.GetNode("rules");
            bool ok = rules != null && profile != null
                      && (rules.CountNodes == 0 || profile.Any(r => r.Rule != null && rules.HasNode(r.Rule.Replace(" ", "___"))));
            if (!ok && !keptOtherShapeLogged)
            {
                keptOtherShapeLogged = true;
                Debug.LogWarning("[Homestead] kerbal health: a kept copy of a kerbal's health is not of the shape expected (a «rules» node " +
                                 "with the profile's rules) — its numbers are not shown (logged once)");
            }
            return ok;
        }

        /// <summary>
        /// The problem of <paramref name="rule"/> in a copy kept by <see cref="Save(string)"/>: KerbalData.Save writes a «rules»
        /// node with a node a rule (its name with spaces as «___», Kerbalism's DB.To_safe_key) and its «problem». A rule the copy
        /// has no node of is 0, as Kerbalism reads a kerbal with no data of it yet (a kerbal reset at home has none); NaN — no
        /// «rules» node or an unreadable value: a copy of another shape.
        /// </summary>
        public static double KeptProblem(ConfigNode kept, string rule)
        {
            var rules = kept?.GetNode("rules");
            if (rules == null || rule == null)
                return double.NaN;
            var node = rules.GetNode(rule.Replace(" ", "___"));
            if (node == null)
                return 0;
            return double.TryParse(node.GetValue("problem"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
        }

        /// <summary>Tests: sets the problem of one of the kerbal's rules (made if he has none of it). «ok» or why not.</summary>
        public static string McpSetProblem(string name, string rule, double value)
        {
            if (!FindRules())
                return "no Kerbalism rules";
            try
            {
                var data = kerbalData.Invoke(null, new object[] { name });   // DB.Kerbal makes his data if there is none
                var rd = AccessTools.Method(data.GetType(), "Rule", new[] { typeof(string) })?.Invoke(data, new object[] { rule });
                if (rd == null)
                    return "no such rule data";
                ruleDataProblem.SetValue(rd, value);
                return "ok";
            }
            catch (Exception e)
            {
                return "failed: " + (e.InnerException ?? e).Message;
            }
        }

        /// <summary>The kerbal's data now, as a KERBALISM node (KerbalData.Save); null — Kerbalism has none of him or is not there.</summary>
        public static ConfigNode Save(string name) => Save(name, out _);

        /// <summary>As <see cref="Save(string)"/>; <paramref name="failed"/> — Kerbalism has data of him but it could not be taken
        /// (logged): a caller that promises to keep his health must refuse.</summary>
        public static ConfigNode Save(string name, out bool failed)
        {
            failed = false;
            if (!Find())
                return null;
            try
            {
                if (!(bool)containsKerbal.Invoke(null, new object[] { name }))
                    return null;
                var keep = new ConfigNode("KERBALISM");
                kerbalSave.Invoke(kerbalData.Invoke(null, new object[] { name }), new object[] { keep });
                return keep;
            }
            catch (Exception e)
            {
                failed = true;
                Debug.LogError($"[Homestead] kerbal health: Kerbalism's data of {name} not kept: {e.InnerException ?? e}");
                return null;
            }
        }

        /// <summary>
        /// Puts <paramref name="kept"/> back as the kerbal's data, never as a rescued kerbal (rescue = false: a vessel would get the
        /// rescue supplies for nothing — Kerbalism makes a new kerbal's data with rescue = true). <paramref name="recover"/> — then
        /// reset as at home (KerbalData.Recover: only lifetime rules stay). No <paramref name="kept"/> — his current data (made
        /// now if Kerbalism has none). False — not done (logged).
        /// </summary>
        public static bool Restore(string name, ConfigNode kept, bool recover)
        {
            if (!Find())
                return false;
            try
            {
                object data;
                if (kept != null)
                {
                    data = kerbalDataFromNode.Invoke(new object[] { kept });
                    ((System.Collections.IDictionary)kerbalsField.GetValue(null))[name] = data;
                }
                else
                    data = kerbalData.Invoke(null, new object[] { name });
                if (recover)
                    kerbalRecover.Invoke(data, null);
                rescueField.SetValue(data, false);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] kerbal health: Kerbalism's data of {name} not put back — he has what Kerbalism gives him: {e.InnerException ?? e}");
                return false;
            }
        }
    }
}
