using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Homestead.PartInfo.Core;
using KSP.Localization;
using KSP.UI.Screens.Editor;
using UnityEngine;

namespace Homestead.PartInfo
{
    /// <summary>
    /// The engine's variants in the part's tooltip — the VAB and SPH part list, the R&amp;D tech tree (todo/engine-variants-tooltip-tz.md,
    /// the player's word 2026-11-28): an info of its own, «Варианты двигателя», right after the engine's, for every part whose
    /// B9PartSwitch subtypes change its engine (maxThrust, atmosphereCurve, propellants; Bluedog mostly). The numbers come from the
    /// part's config as the game loaded it (the engine MODULE the subtype's IDENTIFIER names, its DATA over it), so a mod update
    /// cannot leave the tooltip behind. Which variants are open — B9PartSwitch's own PartSubtype.IsUnlocked (as its part menu
    /// has them; in sandbox all); the default — the one a new part gets, chosen by B9PartSwitch's own FindBestSubtype among the
    /// open ones (the highest defaultSubtypePriority; with tanks — by the part's resources), so it moves as variants open. The
    /// panel «Двигатель» is the engine as the config has it (B9PartSwitch switches placed parts only, never the prefab the panel
    /// is built from), so the block says which variant's numbers the panel shows when they are not the default's (RS-68: placed
    /// as SSR-68A, 889.7 kN; the panel's 842.5 kN are SSR-68's). <see cref="Run"/> adds the infos once a session, at the moment of
    /// ConfigureRates (after Kerbalism rebuilt the infos: an info added before that would be wiped); <see cref="Refresh"/> rewrites their text when the open variants may
    /// change (<see cref="EngineVariantsRefresh"/>). B9PartSwitch is found by name: without it, or with its members changed, one
    /// line in KSP.log and the infos stay as they are.
    /// </summary>
    internal static class EngineVariants
    {
        const string SwitchTypeName = "B9PartSwitch.ModuleB9PartSwitch";

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_PartVar_" + key, args);

        sealed class Variant
        {
            public string Name;
            public string Upgrade;
            public object Subtype;   // B9PartSwitch.PartSubtype of the prefab; null — not found, the upgrade decides
            /// <summary>defaultSubtypePriority: a new part gets the open variant of the highest (B9PartSwitch).</summary>
            public float Priority;
            /// <summary>Its propellants' titles; the row shows them only when they are not the default's.</summary>
            public string Fuel;
            /// <summary>Its numbers are the engine's as the config has it — what the panel «Двигатель» shows.</summary>
            public bool Base;
            public EngineVariantsText.Row Row;
        }

        sealed class Entry
        {
            public AvailablePart Part;
            public AvailablePart.ModuleInfo Info;
            public List<Variant> Variants;
            /// <summary>Of the last refresh, for McpInfo.</summary>
            public EngineVariantsText.Panel Panel;
            public string Default;
            /// <summary>The resources a new part has (the prefab's) — B9PartSwitch's rule for a switch with tanks reads them.</summary>
            public string[] Resources;
            /// <summary>The prefab's switch of the variants and its other B9PartSwitch modules (their default subtypes add their
            /// mass too); the mass of the prefab's resources no switch manages (todo/srb-mass-tooltip-tz.md).</summary>
            public PartModule Switch;
            public List<PartModule> Others = new List<PartModule>();
            public double Unmanaged;
        }

        static readonly List<Entry> entries = new List<Entry>();
        static MethodInfo isUnlocked;
        /// <summary>ModuleB9PartSwitch.GetDryMass / GetWetMass(PartSubtype): the mass its subtype adds to the part's config mass,
        /// without and with its tank's resources (the dry one is what B9 adds to a placed part, GetModuleMass); null — not found,
        /// no masses shown.</summary>
        static MethodInfo dryMassOf, wetMassOf;
        static FieldInfo subtypesOf;
        static PropertyInfo resourceNamesOf;
        static bool massWarned;

        /// <summary>The line «Масса» of the part list tooltip (todo/srb-mass-tooltip-tz.md, item 1): the stock one shows the config
        /// mass and the prefab's resources — for a booster whose fuel a B9 variant gives, its bare dry mass («Selene» 13,34 t,
        /// 71,3 t with fuel). The stock line is the public static delegate PartListTooltip.GetPartStats: wrapped (only when it is
        /// the stock one), the parts of <see cref="fullMass"/> get the stock text with their mass with the default variant's fuel.
        /// Not wrapped — the block says the line is without fuel (<see cref="statsNote"/>).</summary>
        static readonly Dictionary<string, double> fullMass = new Dictionary<string, double>();
        static PartListTooltip.PartStatsDelegate stockStats;
        static MethodInfo generateStats;
        static bool statsHooked, statsNote, statsWarned;
        /// <summary>B9PartSwitch's own choice for a new part (BestSubtypeDeterminator.FindBestSubtype) and the list type it takes;
        /// null — not found, <see cref="EngineVariantsText.DefaultOf"/> (its rule for a switch without tanks) instead.</summary>
        static MethodInfo findBest;
        static object determinator;
        static Type subtypeListType;
        static bool choiceWarned;
        static string otherColor;

        /// <summary>Once a session (ConfigureRates calls it): finds the parts, adds their infos, fills them.</summary>
        public static void Run()
        {
            try
            {
                entries.Clear();
                var b9 = HarmonyLib.AccessTools.TypeByName(SwitchTypeName);
                if (b9 == null)
                {
                    Debug.Log($"[Homestead] part info: no B9PartSwitch ({SwitchTypeName}) — no engine variants in the tooltips");
                    return;
                }
                if (!Localizer.TryGetStringByTag("#LOC_Homestead_PartVar_Name", out _))
                {
                    Debug.LogWarning($"[Homestead] part info: no texts for the language {Localizer.CurrentLanguage}, no engine variants");
                    return;
                }
                var subtypesField = HarmonyLib.AccessTools.Field(b9, "subtypes");
                var moduleIdField = HarmonyLib.AccessTools.Field(b9, "moduleID");   // B9's own data, not a KSPField
                var subtypeType = HarmonyLib.AccessTools.TypeByName("B9PartSwitch.PartSubtype");
                var subtypeName = subtypeType == null ? null : HarmonyLib.AccessTools.Field(subtypeType, "subtypeName");
                isUnlocked = subtypeType == null ? null : HarmonyLib.AccessTools.Method(subtypeType, "IsUnlocked", Type.EmptyTypes);
                findBest = null;
                determinator = null;
                subtypeListType = null;
                var best = HarmonyLib.AccessTools.TypeByName("B9PartSwitch.BestSubtypeDeterminator");
                if (best != null && subtypeType != null)
                {
                    var listType = typeof(List<>).MakeGenericType(subtypeType);
                    var m = HarmonyLib.AccessTools.Method(best, "FindBestSubtype",
                        new[] { typeof(IEnumerable<>).MakeGenericType(subtypeType), typeof(IEnumerable<string>) });
                    if (m != null && m.ReturnType == subtypeType && best.GetConstructor(Type.EmptyTypes) != null)
                    {
                        findBest = m;
                        determinator = Activator.CreateInstance(best);
                        subtypeListType = listType;
                    }
                }
                if (findBest == null)
                    Debug.LogWarning("[Homestead] part info: no B9PartSwitch.BestSubtypeDeterminator.FindBestSubtype — the default variant " +
                                     "told by defaultSubtypePriority only (wrong for a switch with tanks)");
                if (subtypesField == null || moduleIdField?.FieldType != typeof(string) || subtypeName?.FieldType != typeof(string) ||
                    isUnlocked?.ReturnType != typeof(bool))
                {
                    isUnlocked = null;
                    Debug.LogWarning("[Homestead] part info: B9PartSwitch's members (subtypes, moduleID, PartSubtype.subtypeName, IsUnlocked) " +
                                     "not found — open variants told by their upgrades");
                }
                subtypesOf = subtypesField;
                dryMassOf = subtypeType == null ? null : HarmonyLib.AccessTools.Method(b9, "GetDryMass", new[] { subtypeType });
                wetMassOf = subtypeType == null ? null : HarmonyLib.AccessTools.Method(b9, "GetWetMass", new[] { subtypeType });
                resourceNamesOf = subtypeType == null ? null : HarmonyLib.AccessTools.Property(subtypeType, "ResourceNames");
                if (dryMassOf?.ReturnType != typeof(float) || wetMassOf?.ReturnType != typeof(float) || subtypesField == null ||
                    resourceNamesOf == null || !typeof(IEnumerable<string>).IsAssignableFrom(resourceNamesOf.PropertyType))
                {
                    dryMassOf = wetMassOf = null;
                    Debug.LogWarning("[Homestead] part info: B9PartSwitch's GetDryMass / GetWetMass / PartSubtype.ResourceNames not found — " +
                                     "no variant masses, the line «Масса» as the game has it");
                }
                else HookStats();
                otherColor = "#" + ColorUtility.ToHtmlStringRGB(UI.HsStyle.Lichen);
                string title = L("Name");
                int parts = 0;
                foreach (var ap in PartLoader.LoadedPartsList)
                {
                    if (ap?.partPrefab == null || ap.partConfig == null || ap.moduleInfos == null) continue;
                    try
                    {
                        var e = Read(ap, b9, subtypesField, moduleIdField, subtypeName);
                        if (e == null) continue;
                        if (ap.moduleInfos.Any(x => x.moduleName == title)) continue;   // already there
                        e.Info = new AvailablePart.ModuleInfo { moduleName = title, moduleDisplayName = title, info = "", primaryInfo = "" };
                        int at = EngineInfoIndex(ap);
                        if (at >= 0) ap.moduleInfos.Insert(at + 1, e.Info);
                        else ap.moduleInfos.Add(e.Info);
                        entries.Add(e);
                        parts++;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"[Homestead] part info: engine variants of «{ap.name}» not added: {ex}");
                    }
                }
                Refresh();
                Debug.Log($"[Homestead] part info: engine variants added to {parts} parts");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] part info: engine variants not added: {e}");
            }
        }

        /// <summary>Rewrites the infos by what is open now (in sandbox — all; with no game loaded — nothing to tell, kept).</summary>
        public static void Refresh()
        {
            if (entries.Count == 0) return;
            var game = HighLogic.CurrentGame;
            if (game == null) return;
            bool all = game.Mode == Game.Modes.SANDBOX;
            bool comma = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            int failed = 0;
            foreach (var e in entries)
            {
                try
                {
                    var vs = e.Variants;
                    var isOpen = vs.Select(v => all || Open(v)).ToList();
                    // the default as B9PartSwitch picks it for a new part now (it depends on what is open); none open — the first
                    int def = DefaultOf(e, isOpen);
                    if (def < 0) def = 0;
                    isOpen[def] = true;
                    var open = new List<EngineVariantsText.Row>();
                    var rows = new List<EngineVariantsText.Row>();
                    int locked = 0;
                    // a new part's mass with each variant: the config mass + what B9PartSwitch adds for the variant and for the
                    // default subtypes of the part's other switches + the prefab's resources no switch manages
                    bool massKnown = OthersMass(e, all, out double otherDry, out double otherWet);
                    double baseMass = e.Part.partPrefab.mass;
                    for (int i = 0; i < vs.Count; i++)
                    {
                        var row = vs[i].Row;
                        row.Default = i == def;
                        row.Fuel = i == def || vs[i].Fuel == vs[def].Fuel ? null : vs[i].Fuel;
                        if (massKnown && vs[i].Subtype != null && e.Switch != null)
                        {
                            double ownDry = Added(dryMassOf, e.Switch, vs[i].Subtype), ownWet = Added(wetMassOf, e.Switch, vs[i].Subtype);
                            row.DryMass = baseMass + otherDry + ownDry;
                            row.WetMass = baseMass + otherWet + ownWet + e.Unmanaged;
                            row.OwnFuel = ownWet - ownDry >= 0.005;
                            row.HasMass = true;
                        }
                        rows.Add(row);
                        if (isOpen[i]) open.Add(row);
                        else locked++;
                    }
                    if (rows[def].HasMass && EngineVariantsText.ShowMasses(rows)) fullMass[e.Part.name] = rows[def].WetMass;
                    else fullMass.Remove(e.Part.name);
                    e.Panel = EngineVariantsText.PanelOf(def, vs.Select(v => v.Base).ToList(), out int other);
                    e.Default = vs[def].Name;
                    e.Info.info = EngineVariantsText.Build(open, locked, (k, a) => L(k, a), otherColor, comma, e.Panel,
                                                           other >= 0 ? vs[other].Row.Title : null, statsNote) ?? "";
                }
                catch (Exception ex)
                {
                    if (failed++ == 0)
                        Debug.LogError($"[Homestead] part info: engine variants of «{e.Part?.name}» not refreshed: {ex}");
                }
            }
            if (failed > 1)
                Debug.LogError($"[Homestead] part info: engine variants of {failed} parts not refreshed (the first one logged)");
        }

        /// <summary>
        /// For checks through MCP (reflect_invoke static:Homestead.PartInfo.EngineVariants McpInfo): the block of the part named
        /// <paramref name="partName"/> (AvailablePart.name — dots for underscores), with its place in the part's infos; or why none.
        /// </summary>
        internal static string McpInfo(string partName)
        {
            var e = entries.FirstOrDefault(x => x.Part?.name == partName);
            if (e == null)
                return entries.Count == 0 ? "no engine variants added this session" : "no engine variants for " + partName;
            int at = e.Part.moduleInfos.IndexOf(e.Info);
            string before = at > 0 ? e.Part.moduleInfos[at - 1].moduleName : "-";
            return $"[info {at} of {e.Part.moduleInfos.Count}, after «{before}»; variants {e.Variants.Count}; default {e.Default}; panel {e.Panel}]\n{e.Info.info}";
        }

        /// <summary>
        /// The variant a new part gets now: B9PartSwitch's own FindBestSubtype over the open subtypes and the part's resources
        /// (a part placed in the editor is a copy of the prefab, which B9 never switched); without it or the subtypes — the
        /// highest defaultSubtypePriority (its rule without tanks). −1 — none open.
        /// </summary>
        static int DefaultOf(Entry e, IList<bool> isOpen)
        {
            var vs = e.Variants;
            if (findBest != null && vs.All(v => v.Subtype != null))
            {
                try
                {
                    var list = (System.Collections.IList)Activator.CreateInstance(subtypeListType);
                    for (int i = 0; i < vs.Count; i++)
                        if (isOpen[i]) list.Add(vs[i].Subtype);
                    if (list.Count == 0) return -1;
                    object chosen = findBest.Invoke(determinator, new object[] { list, e.Resources ?? new string[0] });
                    int at = vs.FindIndex(v => ReferenceEquals(v.Subtype, chosen));
                    if (at >= 0) return at;
                    if (!choiceWarned)
                        Debug.LogWarning($"[Homestead] part info: «{e.Part?.name}»: B9PartSwitch chose a variant not among the part's — by priority (logged once)");
                    choiceWarned = true;
                }
                catch (Exception ex)
                {
                    if (!choiceWarned)
                        Debug.LogWarning($"[Homestead] part info: «{e.Part?.name}»: B9PartSwitch's choice of the default failed — by priority (logged once): {ex}");
                    choiceWarned = true;
                }
            }
            return EngineVariantsText.DefaultOf(vs.Select(v => v.Priority).ToList(), isOpen);
        }

        static bool Open(Variant v)
        {
            if (isUnlocked != null && v.Subtype != null)
                return (bool)isUnlocked.Invoke(v.Subtype, null);
            return string.IsNullOrEmpty(v.Upgrade) || PartUpgradeManager.Handler == null || PartUpgradeManager.Handler.IsUnlocked(v.Upgrade);
        }

        // ------------------------------------------------------------------ masses (todo/srb-mass-tooltip-tz.md)

        /// <summary>The mass B9PartSwitch adds to the part for <paramref name="subtype"/> of <paramref name="sw"/> (its own
        /// GetDryMass / GetWetMass).</summary>
        static double Added(MethodInfo method, PartModule sw, object subtype) => (float)method.Invoke(sw, new[] { subtype });

        /// <summary>What the part's other switches add with the subtype each gives a new part (B9PartSwitch's own choice among the
        /// open ones, as for the variants); false — the masses are not known (B9's members missing, a switch without subtypes),
        /// none shown.</summary>
        static bool OthersMass(Entry e, bool all, out double dry, out double wet)
        {
            dry = wet = 0;
            if (dryMassOf == null || wetMassOf == null) return false;
            try
            {
                foreach (var sw in e.Others)
                {
                    var subtypes = (subtypesOf.GetValue(sw) as System.Collections.IEnumerable)?.Cast<object>().Where(o => o != null).ToList();
                    if (subtypes == null || subtypes.Count == 0) return false;
                    object chosen = DefaultSubtype(subtypes, all, e.Resources);
                    dry += Added(dryMassOf, sw, chosen);
                    wet += Added(wetMassOf, sw, chosen);
                }
                return true;
            }
            catch (Exception ex)
            {
                if (!massWarned)
                    Debug.LogWarning($"[Homestead] part info: «{e.Part?.name}»: the variant masses not counted (logged once): {ex}");
                massWarned = true;
                return false;
            }
        }

        /// <summary>The subtype a new part gets of a switch: B9PartSwitch's FindBestSubtype among the open ones; without it the
        /// open one of the highest defaultSubtypePriority (its rule without tanks; the first on a tie); none open — the first.</summary>
        static object DefaultSubtype(List<object> subtypes, bool all, string[] resources)
        {
            var open = subtypes.Where(s => all || isUnlocked == null || (bool)isUnlocked.Invoke(s, null)).ToList();
            if (open.Count == 0) return subtypes[0];
            if (findBest != null)
            {
                var list = (System.Collections.IList)Activator.CreateInstance(subtypeListType);
                foreach (var s in open) list.Add(s);
                object chosen = findBest.Invoke(determinator, new object[] { list, resources ?? new string[0] });
                if (chosen != null) return chosen;
            }
            var priority = HarmonyLib.AccessTools.Field(open[0].GetType(), "defaultSubtypePriority");
            if (priority?.FieldType != typeof(float)) return open[0];
            object best = open[0];
            foreach (var s in open)
                if ((float)priority.GetValue(s) > (float)priority.GetValue(best)) best = s;
            return best;
        }

        /// <summary>The mass of the prefab's resources no B9PartSwitch of the part manages (a switch with tanks puts its own on a
        /// placed part instead of the config's: AJ260's 18 900 SolidFuel are its length switch's).</summary>
        static double UnmanagedMass(Part prefab, List<PartModule> switches)
        {
            var managed = new HashSet<string>();
            if (subtypesOf != null && resourceNamesOf != null)
                foreach (var sw in switches)
                    if (subtypesOf.GetValue(sw) is System.Collections.IEnumerable list)
                        foreach (var o in list)
                            if (o != null && resourceNamesOf.GetValue(o, null) is IEnumerable<string> names)
                                managed.UnionWith(names);
            double mass = 0;
            foreach (PartResource r in prefab.Resources)
                if (!managed.Contains(r.resourceName))
                    mass += r.amount * (r.info?.density ?? 0);
            return mass;
        }

        /// <summary>Wraps the line «Масса» of the part list tooltip, when it is the stock one (another mod's own is left as it
        /// is: the block then says the line is without fuel).</summary>
        static void HookStats()
        {
            if (statsHooked) return;
            var current = PartListTooltip.GetPartStats;
            generateStats = HarmonyLib.AccessTools.Method(typeof(PartListTooltip), "_GenerateStatsText", new[] { typeof(Part), typeof(bool), typeof(float) });
            if (current == null || current.Method.Name != "_GetPartStats" || current.Method.DeclaringType != typeof(PartListTooltip) ||
                generateStats?.ReturnType != typeof(string))
            {
                statsNote = true;
                Debug.LogWarning($"[Homestead] part info: the tooltip's line «Масса» not set right — PartListTooltip.GetPartStats is " +
                                 $"{current?.Method.DeclaringType?.FullName}.{current?.Method.Name} (not the stock one) or _GenerateStatsText " +
                                 "not found; the variants block says the line is without fuel");
                return;
            }
            stockStats = current;
            PartListTooltip.GetPartStats = Stats;
            statsHooked = true;
            Debug.Log("[Homestead] part info: the tooltip's line «Масса» shows boosters with their default variant's fuel");
        }

        static string Stats(Part p, bool showUpgradesAvail)
        {
            try
            {
                // only the part list's prefab: a placed part (another caller of the delegate) has its own variant and fuel
                if (p?.partInfo != null && ReferenceEquals(p, p.partInfo.partPrefab) && fullMass.TryGetValue(p.partInfo.name, out double full))
                    return (string)generateStats.Invoke(null, new object[] { p, showUpgradesAvail, (float)(full - p.GetResourceMass()) });
            }
            catch (Exception e)
            {
                if (!statsWarned) Debug.LogError($"[Homestead] part info: the tooltip's mass of «{p?.partInfo?.name}» not set (logged once): {e}");
                statsWarned = true;
            }
            return stockStats(p, showUpgradesAvail);
        }

        /// <summary>For checks through MCP: the tooltip's stats text of the part (as the VAB part list shows it) and the mass
        /// this block gives it.</summary>
        internal static string McpStats(string partName)
        {
            var ap = PartLoader.getPartInfoByName(partName);
            if (ap?.partPrefab == null) return "no part " + partName;
            string full = fullMass.TryGetValue(ap.name, out double m) ? m.ToString("0.###", CultureInfo.InvariantCulture) : "-";
            return $"[hooked {statsHooked}, note {statsNote}, full {full}, config {ap.partPrefab.mass.ToString("0.###", CultureInfo.InvariantCulture)}]\n" +
                   PartListTooltip.GetPartStats(ap.partPrefab, true);
        }

        /// <summary>Where the engine's own info is in the part's list (the block goes right after it); −1 — not found.</summary>
        static int EngineInfoIndex(AvailablePart ap)
        {
            var engine = ap.partPrefab.Modules.OfType<ModuleEngines>().FirstOrDefault();
            var info = engine == null ? null : ConfigureRates.InfoOf(ap, engine);
            return info == null ? -1 : ap.moduleInfos.IndexOf(info);
        }

        /// <summary>
        /// The part's engine variants: the first B9PartSwitch module with two or more subtypes changing an engine MODULE (its
        /// DATA); when it changes several engines, the part's first one. Null — no such switch.
        /// </summary>
        static Entry Read(AvailablePart ap, Type b9, FieldInfo subtypesField, FieldInfo moduleIdField, FieldInfo subtypeName)
        {
            var modules = ap.partConfig.GetNodes("MODULE");
            var switches = modules.Where(m => m.GetValue("name") == "ModuleB9PartSwitch").ToList();
            if (switches.Count == 0) return null;
            var prefabSwitches = ap.partPrefab.Modules.Cast<PartModule>().Where(m => b9.IsInstanceOfType(m)).ToList();
            for (int si = 0; si < switches.Count; si++)
            {
                var sw = switches[si];
                var subtypes = sw.GetNodes("SUBTYPE");
                if (subtypes.Length < 2) continue;
                var identifiers = new List<ConfigNode>();
                foreach (var st in subtypes)
                    foreach (var m in st.GetNodes("MODULE"))
                    {
                        var id = m.GetNode("IDENTIFIER");
                        if (id == null || !(id.GetValue("name") ?? "").StartsWith("ModuleEngines", StringComparison.Ordinal)) continue;
                        if (m.GetNode("DATA") == null) continue;
                        if (!identifiers.Any(x => SameIdentifier(x, id))) identifiers.Add(id);
                    }
                if (identifiers.Count == 0) continue;
                // a switch changing two engines of the part (UA120: the nozzle and the abort nozzle; XLR129: its two modes) — the
                // first engine of the part, the one the panel «Двигатель» shows first
                var firstEngine = modules.FirstOrDefault(m => (m.GetValue("name") ?? "").StartsWith("ModuleEngines", StringComparison.Ordinal));
                ConfigNode identifier = identifiers.FirstOrDefault(id => firstEngine != null && Matches(firstEngine, id)) ?? identifiers[0];
                var engineNode = modules.FirstOrDefault(m => Matches(m, identifier));
                if (engineNode == null)
                {
                    Debug.LogWarning($"[Homestead] part info: «{ap.name}»: the engine its variants change ({identifier.GetValue("name")}) " +
                                     "not found in the part — no engine variants");
                    return null;
                }

                // the prefab's switch of this config node (its subtypes answer IsUnlocked): by moduleID, else by its place
                string moduleId = sw.GetValue("moduleID");
                PartModule prefab = moduleId != null && moduleIdField != null
                    ? prefabSwitches.FirstOrDefault(m => moduleIdField.GetValue(m) as string == moduleId)
                    : si < prefabSwitches.Count ? prefabSwitches[si] : null;
                var prefabSubtypes = new Dictionary<string, object>();
                if (prefab != null && isUnlocked != null && subtypesField.GetValue(prefab) is System.Collections.IEnumerable list)
                    foreach (var o in list)
                        if (o != null && subtypeName.GetValue(o) is string n && !prefabSubtypes.ContainsKey(n))
                            prefabSubtypes[n] = o;

                // the panel «Двигатель» is the engine as the config has it (B9PartSwitch switches placed parts, not the prefab the
                // panel is built from)
                var panelRow = Numbers(engineNode, null);
                var variants = new List<Variant>();
                foreach (var st in subtypes)
                {
                    var data = st.GetNodes("MODULE").Where(m => m.GetNode("IDENTIFIER") is ConfigNode id && SameIdentifier(identifier, id))
                                 .Select(m => m.GetNode("DATA")).FirstOrDefault(d => d != null);
                    string name = st.GetValue("name") ?? "";
                    string title = st.GetValue("title");
                    var row = Numbers(engineNode, data);
                    row.Title = string.IsNullOrEmpty(title) ? name : Localizer.Format(title);
                    float priority = 0;
                    string p = st.GetValue("defaultSubtypePriority");
                    if (p != null && !float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out priority))
                        Debug.LogWarning($"[Homestead] part info: «{ap.name}», variant {name}: defaultSubtypePriority «{p}» not a number — 0 taken");
                    prefabSubtypes.TryGetValue(name, out object subtype);
                    variants.Add(new Variant
                    {
                        Name = name, Upgrade = st.GetValue("upgradeRequired"), Subtype = subtype, Priority = priority,
                        Fuel = row.Fuel, Base = SameNumbers(row, panelRow), Row = row,
                    });
                }
                if (isUnlocked != null && prefabSubtypes.Count == 0)
                    Debug.LogWarning($"[Homestead] part info: «{ap.name}»: the variant switch {moduleId ?? "#" + si} not found on the part — open variants told by their upgrades");
                // a switch whose variants only move the engine (AJ260: inline or radial — its thrust transform) is not the
                // engine's variants: the next switch may be (AJ260's length doubles the thrust)
                if (variants.All(v => SameNumbers(v.Row, variants[0].Row)))
                    continue;
                return new Entry
                {
                    Part = ap, Variants = variants,
                    Resources = ap.partPrefab.Resources.Cast<PartResource>().Select(r => r.resourceName).ToArray(),
                    Switch = prefab,
                    Others = prefabSwitches.Where(m => m != prefab).ToList(),
                    Unmanaged = UnmanagedMass(ap.partPrefab, prefabSwitches),
                };
            }
            return null;
        }

        /// <summary>The engine of <paramref name="engine"/> with the variant's <paramref name="data"/> over it (null — the engine
        /// as it is): Isp at 1 and 0 atm, maxThrust, the propellants (their names, for the fuel line).</summary>
        static EngineVariantsText.Row Numbers(ConfigNode engine, ConfigNode data)
        {
            string thrust = data?.GetValue("maxThrust") ?? engine.GetValue("maxThrust");
            var curveNode = data?.GetNode("atmosphereCurve") ?? engine.GetNode("atmosphereCurve");
            var propellants = data != null && data.HasNode("PROPELLANT") ? data.GetNodes("PROPELLANT") : engine.GetNodes("PROPELLANT");
            var row = new EngineVariantsText.Row();
            double.TryParse(thrust, NumberStyles.Float, CultureInfo.InvariantCulture, out row.ThrustVac);
            if (curveNode != null)
            {
                var curve = new FloatCurve();
                curve.Load(curveNode);
                row.IspVac = curve.Evaluate(0f);
                row.IspSl = curve.Evaluate(1f);
            }
            row.Fuel = string.Join(", ", propellants.Select(p => p.GetValue("name")).Where(n => !string.IsNullOrEmpty(n))
                                                    .Select(ResourceTitle).ToArray());
            return row;
        }

        /// <summary>The same thrust, Isp and propellants (as the tooltip rounds them: a tenth of a kN, a second).</summary>
        static bool SameNumbers(EngineVariantsText.Row a, EngineVariantsText.Row b) =>
            Math.Abs(a.ThrustVac - b.ThrustVac) < 0.05 && Math.Abs(a.IspVac - b.IspVac) < 0.5 && Math.Abs(a.IspSl - b.IspSl) < 0.5 &&
            a.Fuel == b.Fuel;

        static string ResourceTitle(string name)
        {
            var def = PartResourceLibrary.Instance?.GetDefinition(name);
            return def == null ? name : Localizer.Format(def.displayName).LocalizeRemoveGender();
        }

        /// <summary>The MODULE node matches the IDENTIFIER: every value of the IDENTIFIER is the node's (B9PartSwitch's way).</summary>
        static bool Matches(ConfigNode module, ConfigNode identifier) =>
            identifier.values.Cast<ConfigNode.Value>().All(v => module.GetValue(v.name) == v.value);

        static bool SameIdentifier(ConfigNode a, ConfigNode b) =>
            a.values.Count == b.values.Count && Matches(a, b);
    }

    /// <summary>
    /// Rewrites the engine variants in the tooltips when the open ones may change: a tech node researched, an upgrade bought,
    /// a scene loaded (another save, sandbox or career), the R&amp;D opened — a frame later, so the game has unlocked the upgrades of
    /// the node first. Instance handlers (a static one breaks GameEvents.Add).
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class EngineVariantsRefresh : MonoBehaviour
    {
        bool pending;

        void Awake() => DontDestroyOnLoad(this);

        void Start()
        {
            GameEvents.OnTechnologyResearched.Add(OnTech);
            GameEvents.OnPartUpgradePurchased.Add(OnUpgrade);
            GameEvents.onLevelWasLoadedGUIReady.Add(OnScene);
            GameEvents.onGUIRnDComplexSpawn.Add(OnRnD);
        }

        void OnDestroy()
        {
            GameEvents.OnTechnologyResearched.Remove(OnTech);
            GameEvents.OnPartUpgradePurchased.Remove(OnUpgrade);
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnScene);
            GameEvents.onGUIRnDComplexSpawn.Remove(OnRnD);
        }

        void OnTech(GameEvents.HostTargetAction<RDTech, RDTech.OperationResult> data) => pending = true;
        void OnUpgrade(PartUpgradeHandler.Upgrade upgrade) => pending = true;
        void OnScene(GameScenes scene) => pending = true;
        void OnRnD() => pending = true;

        void Update()
        {
            if (!pending) return;
            pending = false;
            try
            {
                EngineVariants.Refresh();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] part info: engine variants not refreshed: {e}");
            }
        }
    }
}
