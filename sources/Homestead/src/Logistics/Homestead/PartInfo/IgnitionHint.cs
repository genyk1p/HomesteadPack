using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Homestead.PartInfo.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.PartInfo
{
    /// <summary>
    /// Круг «ign» (todo/eng-tz.md Э2в): under the numbers of Kerbalism's engine failures (KEF, module EngineFailures) in an
    /// engine's «Reliability» info — the window of the VAB and the tech tree, <c>AvailablePart.moduleInfos</c> — what its
    /// passport of ignitions means now (IgnitionHintText); круг «engmono» (todo/engmono-tz.md Э2в-em): after it, what its burn
    /// time passport means (DurationHintText), with the numbers of the first save loaded this session (KEF's burn failure
    /// chance of its difficulty; no group when engine failures are off or the chance is 0). Appended once a session in the
    /// same pass and at the same moment as ConfigureRates (after Kerbalism rebuilt the infos on the first save load), each
    /// group once (found by its title). KEF is found by name: without it, or with its field changed, one line in KSP.log and
    /// the infos stay as they are.
    /// </summary>
    internal static class IgnitionHint
    {
        const string KefTypeName = "KERBALISM.EngineFailures.EngineFailures";
        const string PrefsTypeName = "KERBALISM.EngineFailures.PreferencesEngineFailures";

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_PartIgn_" + key, args);
        static string LD(string key, params object[] args) => Localizer.Format("#LOC_Homestead_PartDur_" + key, args);

        public static void Run()
        {
            try
            {
                var kef = HarmonyLib.AccessTools.TypeByName(KefTypeName);
                var rated = kef == null ? null : HarmonyLib.AccessTools.Field(kef, "rated_ignitions");
                if (kef == null || rated?.FieldType != typeof(int))
                {
                    Debug.Log($"[Homestead] part info: no Kerbalism engine failures ({KefTypeName}.rated_ignitions) — no ignition hint");
                    return;
                }
                if (!Localizer.TryGetStringByTag("#LOC_Homestead_PartIgn_Head", out _))
                {
                    Debug.LogWarning($"[Homestead] part info: no texts for the language {Localizer.CurrentLanguage}, no ignition hint");
                    return;
                }
                var effective = HarmonyLib.AccessTools.TypeByName("KERBALISM.Reliability") is Type rel
                    ? HarmonyLib.AccessTools.Method(rel, "EffectiveIgnitions", new[] { typeof(bool), typeof(int) }) : null;
                if (effective?.ReturnType != typeof(int))
                {
                    effective = null;
                    Debug.LogWarning("[Homestead] part info: no KERBALISM.Reliability.EffectiveIgnitions — the passport with «quality» shown as without");
                }
                string head = L("Head");
                // круг «engmono» (Э2в-em): the burn time group — its own field, the chance of the difficulty, its own title
                var ratedDur = HarmonyLib.AccessTools.Field(kef, "rated_operation_duration");
                if (ratedDur?.FieldType != typeof(double))
                {
                    ratedDur = null;
                    Debug.LogWarning($"[Homestead] part info: no {KefTypeName}.rated_operation_duration — no burn time hint");
                }
                double chance = ratedDur != null ? BurnFailureChance() : 0;
                var effectiveDur = HarmonyLib.AccessTools.TypeByName("KERBALISM.Reliability") is Type rel2
                    ? HarmonyLib.AccessTools.Method(rel2, "EffectiveDuration", new[] { typeof(bool), typeof(double) }) : null;
                if (ratedDur != null && effectiveDur?.ReturnType != typeof(double))
                {
                    effectiveDur = null;
                    Debug.LogWarning("[Homestead] part info: no KERBALISM.Reliability.EffectiveDuration — the burn time hint without its «quality» line");
                }
                bool durTexts = Localizer.TryGetStringByTag("#LOC_Homestead_PartDur_Head", out _);
                if (chance > 0 && !durTexts)
                    Debug.LogWarning($"[Homestead] part info: no burn time texts for the language {Localizer.CurrentLanguage} — no burn time hint");
                string durHead = LD("Head");
                bool comma = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
                int engines = 0, added = 0, durAdded = 0;
                var noLife = new System.Collections.Generic.List<string>();
                var noDurLife = new System.Collections.Generic.List<string>();
                foreach (var ap in PartLoader.LoadedPartsList)
                {
                    if (ap?.partPrefab == null || ap.moduleInfos == null) continue;
                    var module = ap.partPrefab.Modules.Cast<PartModule>().FirstOrDefault(m => kef.IsInstanceOfType(m));
                    if (module == null) continue;
                    double r = ratedDur != null ? (double)ratedDur.GetValue(module) : 0;
                    double durLife = DurationLife(ap);
                    if (r > 0 && durLife < 0) noDurLife.Add(ap.name);   // Э9б-em п. 5: its maintenance wear by the per-flight passport
                    int n = (int)rated.GetValue(module);
                    // both groups: engines with an ignitions passport (jets and ion engines have none). The prefab is the default
                    // variant: a part whose default has no limit and another variant has one would get no hint — none in the build
                    if (n <= 0) continue;
                    engines++;
                    int life = Life(ap);
                    if (life <= 0) noLife.Add(ap.name);
                    try
                    {
                        var info = ConfigureRates.InfoOf(ap, module);
                        if (info == null)
                        {
                            Debug.LogWarning($"[Homestead] part info: «{ap.name}»: the info of its engine failures not found, no ignition hint");
                            continue;
                        }
                        if (!(info.info ?? "").Contains(head))   // else already there
                        {
                            try
                            {
                                int Quality(int x) => effective?.Invoke(null, new object[] { true, x }) is int q ? q : x;
                                var variants = Variants(ap, n, Quality);
                                string text = IgnitionHintText.Build(n, life, Quality(n), (k, a) => L(k, a), variants);
                                if (text != null)
                                {
                                    info.info = (info.info ?? "").TrimEnd() + "\n\n" + text;
                                    added++;
                                }
                            }
                            catch (Exception e)
                            {
                                Debug.LogError($"[Homestead] part info: ignition hint of «{ap.name}» not added: {e}");
                            }
                        }
                        if (r > 0 && chance > 0 && durTexts && !(info.info ?? "").Contains(durHead))
                        {
                            try
                            {
                                double rq = effectiveDur?.Invoke(null, new object[] { true, r }) is double dq ? dq : r;
                                string text = DurationHintText.Build(r, chance, rq, durLife, n, comma, (k, a) => LD(k, a));
                                if (text != null)
                                {
                                    info.info = (info.info ?? "").TrimEnd() + "\n\n" + text;
                                    durAdded++;
                                }
                            }
                            catch (Exception e)
                            {
                                Debug.LogError($"[Homestead] part info: burn time hint of «{ap.name}» not added: {e}");
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] part info: hints of «{ap.name}» not added: {e}");
                    }
                }
                // an engine with a passport and no bench life: its maintenance wear counts over the per-flight passport (up to 10x
                // dearer) — a part outside the build's engine patch (a new engine mod) or an older patch
                if (noLife.Count > 0)
                    Debug.LogWarning($"[Homestead] part info: {noLife.Count} engines with a passport have no life_ignitions — their maintenance " +
                                     $"wear counts over the per-flight passport: {string.Join(", ", noLife.Take(20))}{(noLife.Count > 20 ? "…" : "")}");
                if (noDurLife.Count > 0)
                    Debug.LogWarning($"[Homestead] part info: {noDurLife.Count} engines with a burn time passport have no valid life_operation_duration (missing or not a number) — " +
                                     $"their maintenance wear counts over the per-flight passport: {string.Join(", ", noDurLife.Take(20))}{(noDurLife.Count > 20 ? "…" : "")}");
                string summary = $"[Homestead] part info: ignition hint added to {added} of {engines} engines with a passport";
                if (added < engines) Debug.LogWarning(summary);
                else Debug.Log(summary);
                Debug.Log(chance > 0
                    ? $"[Homestead] part info: burn time hint added to {durAdded} engines (burn failure chance {chance.ToString("0.###", CultureInfo.InvariantCulture)})"
                    : "[Homestead] part info: no burn time hint — engine failures off or the burn failure chance 0");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] part info: ignition hints not added: {e}");
            }
        }

        /// <summary>
        /// KEF's burn failure chance of the loaded game (PreferencesEngineFailures.Instance.engineOperationFailureChance, the
        /// difficulty settings); 0 when engine failures are off (engineFailures false) or KEF's settings are not found.
        /// </summary>
        static double BurnFailureChance()
        {
            try
            {
                var prefs = HarmonyLib.AccessTools.TypeByName(PrefsTypeName);
                var instance = prefs == null ? null : HarmonyLib.AccessTools.Property(prefs, "Instance");
                var on = prefs == null ? null : HarmonyLib.AccessTools.Field(prefs, "engineFailures");
                var chance = prefs == null ? null : HarmonyLib.AccessTools.Field(prefs, "engineOperationFailureChance");
                if (instance?.GetGetMethod(true)?.IsStatic != true || on?.FieldType != typeof(bool) || chance?.FieldType != typeof(float))
                {
                    Debug.LogWarning($"[Homestead] part info: no {PrefsTypeName} (static Instance, engineFailures, engineOperationFailureChance) — no burn time hint");
                    return 0;
                }
                object p = instance.GetValue(null, null);
                if (p == null || !prefs.IsInstanceOfType(p) || !(bool)on.GetValue(p)) return 0;
                return (float)chance.GetValue(p);
            }
            catch (Exception e)
            {
                // only the burn time group goes: the ignition hint does not depend on these settings
                Debug.LogWarning($"[Homestead] part info: {PrefsTypeName} not read — no burn time hint: {e.Message}");
                return 0;
            }
        }

        /// <summary>The bench life of the burn time the generator wrote (life_operation_duration of the part config's
        /// EngineFailures), s, read as RepairRules.DurationLife reads it for the wear; −1 when there is none or it is not a
        /// number (the wear then counts over the per-flight passport).</summary>
        static double DurationLife(AvailablePart ap)
        {
            var node = ap.partConfig?.GetNodes("MODULE").FirstOrDefault(x => x.GetValue("name") == "EngineFailures");
            return Homestead.Ships.Core.RepairRules.DurationLife(node?.GetValue("life_operation_duration"), -1);
        }

        /// <summary>
        /// The part's variants with a passport of their own (B9PartSwitch: a SUBTYPE whose MODULE with IDENTIFIER EngineFailures
        /// sets rated_ignitions in its DATA; a subtype without one keeps the part's <paramref name="own"/>), in the part's order,
        /// titled as its window shows them; null — no such variant (the passport is the part's for all). Read from the part's
        /// config: the info is built once from the prefab, which is the default variant.
        /// </summary>
        static List<IgnitionHintText.Variant> Variants(AvailablePart ap, int own, Func<int, int> quality)
        {
            List<IgnitionHintText.Variant> list = null;
            bool any = false;
            foreach (var sw in ap.partConfig?.GetNodes("MODULE") ?? new ConfigNode[0])
            {
                if (sw.GetValue("name") != "ModuleB9PartSwitch") continue;
                var subtypes = sw.GetNodes("SUBTYPE");
                var here = new List<IgnitionHintText.Variant>();
                bool sets = false;
                foreach (var st in subtypes)
                {
                    int rated = own;
                    foreach (var m in st.GetNodes("MODULE"))
                    {
                        if (m.GetNode("IDENTIFIER")?.GetValue("name") != "EngineFailures") continue;
                        string v = m.GetNode("DATA")?.GetValue("rated_ignitions");
                        if (v == null) continue;
                        if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out rated))
                        {
                            Debug.LogWarning($"[Homestead] part info: «{ap.name}», variant {st.GetValue("name")}: rated_ignitions «{v}» not a whole number — the part's own taken");
                            rated = own;
                            continue;
                        }
                        sets = true;
                    }
                    string title = st.GetValue("title");
                    title = string.IsNullOrEmpty(title) ? st.GetValue("name") ?? "?" : Localizer.Format(title);
                    here.Add(new IgnitionHintText.Variant(title, rated, rated > 0 ? quality(rated) : rated));
                }
                // the switch that sets the passport (a part may have several switches: tanks, shrouds)
                if (sets && !any)
                {
                    any = true;
                    list = here;
                }
                else if (sets)
                    Debug.LogWarning($"[Homestead] part info: «{ap.name}»: two variant switches set rated_ignitions — the hint lists the first one's");
            }
            return list;
        }

        /// <summary>The bench life the generator wrote (life_ignitions of the part config's EngineFailures); 0 when none.</summary>
        static int Life(AvailablePart ap)
        {
            var node = ap.partConfig?.GetNodes("MODULE").FirstOrDefault(x => x.GetValue("name") == "EngineFailures");
            string v = node?.GetValue("life_ignitions");
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0
                ? (int)Math.Min(int.MaxValue, Math.Round(d)) : 0;
        }
    }
}
