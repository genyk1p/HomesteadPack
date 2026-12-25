using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Ships.Core;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// The maintenance of a flown ship of the list on Kerbin (todo/eng-tz.md Э9а–в; todo/finance-module-tz.md Ф-12): what
    /// its copies cost and weigh and how worn their nodes are (<see cref="ServiceCopies"/>, for ShipMoney.KerbinService),
    /// the reset of every node when the maintenance is done (<see cref="ResetNodes"/>), and the cleaning of a craft taken
    /// from a flying vessel (<see cref="Sanitize"/>). Everything works on the craft node of the list: the ship is spawned
    /// from it at the launch, so its modules load these values.
    /// </summary>
    internal static partial class ShipCopies
    {
        /// <summary>Kerbalism's failure nodes: Reliability (any system) and KerbalismEngineFailures' EngineFailures (engines).</summary>
        internal const string ReliabilityModule = "Reliability", EngineFailuresModule = "EngineFailures";

        #region Wear and price (Э9б «Кербин»)
        /// <summary>The copies of a craft for its maintenance: price (own dry price, not below zero), dry mass, wear of its
        /// nodes, a critical failure, the mark «refit» without «flown» (such a copy pays only a share above the least one,
        /// ShipMoney.KerbinService; РЕД14, РК-К9). Items in containers are copies too, at the least share: their nodes do not
        /// run in a container and <see cref="ResetNodes"/> does not touch them, so their wear is not charged (an item out of
        /// an edit, then, pays nothing).</summary>
        public static List<ServiceCopy> ServiceCopies(ConfigNode craft)
        {
            var list = new List<ServiceCopy>();
            foreach (var pn in craft.GetNodes("PART"))
                AddService(list, FromNode(pn), 1, 0);
            return list;
        }

        static void AddService(List<ServiceCopy> list, Source s, int count, int depth)
        {
            var items = depth < MaxDepth ? ItemSources(s) : new List<KeyValuePair<int, Source>>();
            double cost = Math.Max(0, OwnDry(s, items));
            double mass = OwnMass(s, items);
            double wear = 0;
            bool critical = false, flown = false, refit = false;
            if (depth == 0) Wear(s, out wear, out critical);
            if (s.Record != null)
            {
                s.Record.TryGetValue("flown", ref flown);
                s.Record.TryGetValue(RefitKey, ref refit);
            }
            for (int i = 0; i < count; i++)
                list.Add(new ServiceCopy { Cost = cost, Mass = mass, Wear = wear, Critical = critical, AfterRefit = refit && !flown });
            foreach (var it in items)
                AddService(list, it.Value, (int)Math.Min((long)count * it.Key, MaxQuantity), depth + 1);
        }

        /// <summary>Dry mass with its items (a snapshot's saved «mass», else the prefab's mass + module mass), t.</summary>
        static double DryMass(Source s) =>
            !double.IsNaN(s.SavedMass) ? s.SavedMass : (s.Info?.partPrefab != null ? s.Info.partPrefab.mass : 0) + s.ModMass;

        /// <summary>Its own dry mass, its items left out (they are copies of their own; a container's module mass holds them
        /// with their resources), t.</summary>
        static double OwnMass(Source s, List<KeyValuePair<int, Source>> items)
        {
            double m = DryMass(s);
            foreach (var it in items) m -= it.Key * (DryMass(it.Value) + it.Value.ResMass);
            return Math.Max(0, m);
        }

        /// <summary>Wear of the copy's nodes with a resource, the largest (Э9б): an engine — the larger of ignitions and burn
        /// time over their effective limits (KB :38715-38727; a limit of 0 or less — none; ignitions of a KEF node over its bench
        /// life life_ignitions, not the per-flight passport — круг «ign», ИП5; its burn time over its bench life
        /// life_operation_duration, not the per-flight passport — круг «engmono», ВР6); a KSPIE beam generator — worn hours
        /// over its effective lifetime (BeamGeneratorWear.cs:51; the module is saved under its subclass's name, IsBeam); a
        /// KSPIE fusion engine's ignitors and a KSPIE telescope (ДВ10 A: the maintenance resets them, so their wear is paid —
        /// RepairRules.IgnitorWear, TelescopeWear). Calendar nodes — 0. <paramref name="critical"/> — a node of
        /// the copy failed critically.</summary>
        static void Wear(Source s, out double wear, out bool critical)
        {
            wear = 0;
            critical = false;
            if (s.Node == null || s.Info?.partConfig == null) return;
            var modules = s.Node.GetNodes("MODULE");
            foreach (var m in modules)
            {
                wear = Math.Max(wear, NodeWear(s.Info, m, modules, out bool node));
                critical |= node;
            }
            wear = Math.Min(1, Math.Max(0, wear));
        }

        /// <summary>The shares of a node's life used, by what wears it: ignitions, burn time, anything else (a beam generator's hours, a fusion engine's
        /// ignitors, a telescope). Ignitions and time — at most 1 each (RepairRules): a node past its life wears no more.</summary>
        internal struct NodeShares
        {
            public double Ignitions, Time, Other;
            public bool Critical;
        }

        /// <summary>The wear of one module of a copy with a resource (<see cref="Wear"/>; 0 — a calendar node, any other module), the largest of
        /// <see cref="Shares"/>; a beam generator's may be above 1.</summary>
        internal static double NodeWear(AvailablePart info, ConfigNode m, ConfigNode[] modules, out bool critical)
        {
            var s = Shares(info, m, modules);
            critical = s.Critical;
            return Math.Max(Math.Max(s.Ignitions, s.Time), s.Other);
        }

        /// <summary>A Kerbalism failure node of the part with rated ignitions or burn time: it wears, not only by the calendar.</summary>
        internal static bool HasLife(AvailablePart info, string type)
        {
            var c = info?.partConfig?.GetNodes("MODULE").FirstOrDefault(x => x.GetValue("name") == ReliabilityModule && x.GetValue("type") == type);
            return c != null && (D(c.GetValue("rated_ignitions"), -1) > 0 || D(c.GetValue("rated_operation_duration"), -1) > 0);
        }

        /// <summary>The wear of one module of a copy, by what wears it; <paramref name="m"/> — its saved values, <paramref name="modules"/> — those of the
        /// part (the node's «quality» of a beam generator is in another module). A live part gives the same values by <see cref="LiveValues"/>.</summary>
        internal static NodeShares Shares(AvailablePart info, ConfigNode m, ConfigNode[] modules)
        {
            var s = new NodeShares();
            var config = info?.partConfig?.GetNodes("MODULE");
            if (config == null) return s;
            string name = m.GetValue("name");
            if (name == ReliabilityModule || name == EngineFailuresModule)
            {
                s.Critical = Bool(m, "critical");
                string type = m.GetValue("type");
                var c = config.FirstOrDefault(x => x.GetValue("name") == name && (name != ReliabilityModule || x.GetValue("type") == type));
                if (c == null) return s;
                bool quality = Bool(m, "quality");
                int ratedIgn = (int)D(c.GetValue("rated_ignitions"), -1);
                double ratedDur = D(c.GetValue("rated_operation_duration"), -1);
                if (ratedIgn > 0)
                {
                    // круг «ign» (ИП5): KEF's rated_ignitions is the passport of one flight; the wear counts from the bench
                    // life life_ignitions of the part's config (the generator writes it; no field — the passport, as before).
                    // Kerbalism's Reliability has no such field.
                    if (name == EngineFailuresModule && RepairRules.IgnitionLife(c.GetValue("life_ignitions"), -1) < 0)
                        WarnNoLife(info.name, "life_ignitions");
                    int life = name == EngineFailuresModule ? RepairRules.IgnitionLife(c.GetValue("life_ignitions"), ratedIgn) : ratedIgn;
                    if (life > 0)
                        s.Ignitions = Math.Max(0, RepairRules.IgnitionWear((int)D(m.GetValue("ignitions"), 0), EffectiveIgnitions(quality, life)));
                }
                if (ratedDur > 0)
                {
                    // круг «engmono» (ЕМ1, ВР6): KEF's rated_operation_duration is the burn time of one flight; the wear
                    // counts from the bench life life_operation_duration of the part's config (no field — the passport, as
                    // before; 0 — no wear by time). Kerbalism's Reliability has no such field.
                    if (name == EngineFailuresModule && RepairRules.DurationLife(c.GetValue("life_operation_duration"), -1) < 0)
                        WarnNoLife(info.name, "life_operation_duration");
                    double life = name == EngineFailuresModule ? RepairRules.DurationLife(c.GetValue("life_operation_duration"), ratedDur) : ratedDur;
                    if (life > 0)
                        s.Time = Math.Max(0, RepairRules.DurationWear(D(m.GetValue("operation_duration"), 0), EffectiveDuration(quality, life)));
                }
            }
            else if (IsBeam(name))
            {
                var c = config.FirstOrDefault(x => x.GetValue("name") == name);
                double rated = D(c?.GetValue("ratedLifetimeHours"), 0);
                if (rated <= 0) return s;
                bool quality = modules.Any(x => x.GetValue("name") == ReliabilityModule && x.GetValue("type") == name && Bool(x, "quality"));
                double life = rated * (quality ? D(c.GetValue("qualityLifeMultiplier"), 2) : 1);
                s.Other = D(m.GetValue("wearHours"), 0) / life;
            }
            else if (name == IgnitorModule)   // ДВ10 A: ignitions used of a KSPIE fusion engine
                s.Other = RepairRules.IgnitorWear(D(m.GetValue("remainingIgnitions"), -1), D(m.GetValue("initialIgnitions"), -1));
            else if (name == TelescopeModule)   // ДВ10 A: performance a KSPIE telescope lost since its maintenance
                s.Other = RepairRules.TelescopeWear(Finance.FinanceScenario.Now(), D(m.GetValue("lastMaintained"), 0), TelescopeTimescale());
            return s;
        }

        /// <summary>The saved values of a live module as its node in a save holds them (its persistent fields and, for a failure
        /// node, its type), for <see cref="NodeWear"/>. The module's own OnSave is not called: other mods do work there.</summary>
        internal static ConfigNode LiveValues(PartModule pm)
        {
            var n = new ConfigNode("MODULE");
            n.AddValue("name", pm.moduleName);
            foreach (BaseField f in pm.Fields)
                if ((f.isPersistant || f.name == "type") && f.GetValue(pm) is object v)
                    n.AddValue(f.name, v is double d ? d.ToString("R", Inv) : v is float x ? x.ToString("R", Inv) : v.ToString());
            return n;
        }

        static readonly HashSet<string> warnedNoLife = new HashSet<string>();

        /// <summary>An engine without its bench life field (or not a number): its maintenance wear counts over the per-flight
        /// passport — dearer (круг «ign» up to 10x, «engmono» about 2x). Said once a part and field a session, here where the price
        /// is counted (the part info pass may not have run: review 2026-11-21).</summary>
        static void WarnNoLife(string part, string field)
        {
            if (warnedNoLife.Add(part + "|" + field))
                Debug.LogWarning($"[Homestead] ships: «{part}» has no valid {field} — its maintenance wear counts over the per-flight passport");
        }

        internal const string IgnitorModule = "FNSimpleEngineIgnatorFX", TelescopeModule = "InterstellarTelescope";
        static double? telescopeTimescale;

        /// <summary>KSPIE's GameConstants.telescopePerformanceTimescale (its own constant, read by name: the fork may change it);
        /// 0 when KSPIE or the constant is missing — then a telescope's wear is not charged (warned once).</summary>
        static double TelescopeTimescale()
        {
            if (telescopeTimescale.HasValue) return telescopeTimescale.Value;
            telescopeTimescale = 0;
            try
            {
                var t = AccessTools.TypeByName("FNPlugin.Constants.GameConstants");
                var f = t == null ? null : AccessTools.Field(t, "telescopePerformanceTimescale");
                if (f != null && f.IsStatic) telescopeTimescale = Convert.ToDouble(f.GetValue(null));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] ships: KSPIE's telescope timescale not read ({e.Message}) — a telescope's wear is not charged");
                return 0;
            }
            if (telescopeTimescale.Value <= 0)
                Debug.LogWarning("[Homestead] ships: no FNPlugin.Constants.GameConstants.telescopePerformanceTimescale — a telescope's wear is not charged");
            return telescopeTimescale.Value;
        }

        /// <summary>KSPIE's beam generator: BeamGenerator is the base class, parts carry IntegratedBeamGenerator or
        /// BeamGeneratorModule (FNPlugin/Beamedpower/BeamGenerator.cs).</summary>
        internal static bool IsBeam(string name) => name == "IntegratedBeamGenerator" || name == "BeamGeneratorModule";

        static Func<bool, int, int> effIgn;
        static Func<bool, double, double> effDur;
        static bool effLooked;

        /// <summary>Kerbalism's own limits with its «quality» (Reliability.EffectiveIgnitions / EffectiveDuration, which KEF
        /// uses too); without Kerbalism — the rated numbers.</summary>
        static void LookEffective()
        {
            if (effLooked) return;
            effLooked = true;
            try
            {
                var t = AccessTools.TypeByName("KERBALISM.Reliability");
                var mi = t == null ? null : AccessTools.Method(t, "EffectiveIgnitions", new[] { typeof(bool), typeof(int) });
                var md = t == null ? null : AccessTools.Method(t, "EffectiveDuration", new[] { typeof(bool), typeof(double) });
                if (mi != null) effIgn = (Func<bool, int, int>)Delegate.CreateDelegate(typeof(Func<bool, int, int>), mi);
                if (md != null) effDur = (Func<bool, double, double>)Delegate.CreateDelegate(typeof(Func<bool, double, double>), md);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] ships: Kerbalism's effective limits not found ({e.Message}) — wear counts the rated limits");
            }
            if (effIgn == null || effDur == null)
                Debug.LogWarning("[Homestead] ships: no KERBALISM.Reliability.EffectiveIgnitions/EffectiveDuration — wear counts the rated limits");
        }

        static int EffectiveIgnitions(bool quality, int rated)
        {
            LookEffective();
            return effIgn != null ? effIgn(quality, rated) : rated;
        }

        static double EffectiveDuration(bool quality, double rated)
        {
            LookEffective();
            return effDur != null ? effDur(quality, rated) : rated;
        }
        #endregion

        #region Reset of the nodes (Э9а, on the craft)
        /// <summary>
        /// The maintenance is done: every failure node of the craft's parts is as new (Э9а, the snapshot way): Kerbalism's
        /// Reliability and KEF's EngineFailures lose their wear, schedule and maintenance flags (Repair of the mods, KB
        /// :38474-38498, KEF.cs:563-591, plus the burn time and ignitions — an overhaul); a broken node is mended — its modules
        /// are switched back on in the craft (ModuleEngines* and ModuleAlternator for an engine node, else the modules named
        /// by its type) and the part's record asks for the mod's own Apply(false) once the ship is spawned (state the craft
        /// does not hold: radiators, processes, experiments). KSPIE: a beam generator's worn hours (and its wear rate, else
        /// the next load would add the time in the list, BeamGeneratorWear.CatchUpWear), a telescope's last maintenance, a
        /// fusion engine's ignitions. Items in containers are left as they are (their nodes do not run there, ServiceCopies
        /// does not charge their wear).
        /// Returns how many nodes were reset.
        /// </summary>
        public static int ResetNodes(ConfigNode craft, double now)
        {
            int n = 0;
            foreach (var pn in craft.GetNodes("PART"))
                n += ResetPart(pn, now, false);
            return n;
        }

        /// <summary>
        /// A ship queued new (todo/refit-tz.md Р3, rule РЕД21): the failure nodes of all its copies — the items in its containers
        /// at any depth too — as a new part's. A craft saved from an edit of a flown ship carries the wear of its parts and of
        /// its items' snapshots (the editor keeps the nodes' values); a new ship must not buy that wear at the full price, nor
        /// take Kerbalism's time of the next failure from the file. Returns how many nodes were reset.
        /// </summary>
        public static int ResetNew(ConfigNode craft)
        {
            int n = 0;
            foreach (var kv in PartNodes(craft))
                n += ResetPart(kv.Key, 0, true);
            return n;
        }

        /// <summary>
        /// One PART node (of a craft or of a stored item's snapshot) as new — the body of <see cref="ResetNodes"/>, also used for
        /// a ship queued new (<see cref="ResetNew"/>) and, later, for the copies an edit makes new (Р7). <paramref name="fresh"/>
        /// — a new part: time stamps 0 (as a part fresh from the editor saves them; a beam generator saves -1, read the same),
        /// so each mod sets its own at the start in flight
        /// (Kerbalism's last_inspection when it is 0 or less, KB :38223-38226 and KEF.cs:178; a KSPIE telescope's lastMaintained
        /// when it is 0; a beam generator adds no wear for the time before when its lastWearTime is not above 0); else
        /// <paramref name="now"/> — the maintenance was done then. Kerbalism's experiments get a full sample again
        /// (<see cref="FreshExperiments"/>), BatteryAging's battery is new (<see cref="FreshBattery"/>, Ф39 А); neither is
        /// counted. Returns how many nodes were reset.
        /// </summary>
        /// <param name="only">Null — the whole part (above); else only its failure nodes and KSPIE's of these names (the table's of the
        /// maintenance, Service/Core/ServiceTable: a Reliability's type, «EngineFailures», «BeamGenerator»…; the battery, counted too, when
        /// «ModuleBatteryAging» is among them), no experiments: the maintenance of a ship away from Kerbin (Э9г, Э9д, БТ15).</param>
        public static int ResetPart(ConfigNode pn, double now, bool fresh, Func<string, bool> only = null)
        {
            int n = 0;
            string nowText = fresh ? "0" : now.ToString("R", Inv);
            var modules = pn.GetNodes("MODULE");
            var repairs = new List<string>();
            foreach (var m in modules)
            {
                string name = m.GetValue("name");
                if (only != null && !only(name == ReliabilityModule ? m.GetValue("type") ?? "" : IsBeam(name) ? "BeamGenerator" : name ?? "")) continue;
                if (name == ReliabilityModule || name == EngineFailuresModule)
                {
                    Set(m, "needMaintenance", "False");
                    Set(m, "enforce_breakdown", "False");
                    Set(m, "last", "0");
                    Set(m, "next", "0");
                    Set(m, "last_inspection", nowText);
                    if (m.HasValue("operation_duration")) Set(m, "operation_duration", "0");
                    if (m.HasValue("ignitions")) Set(m, "ignitions", "0");
                    if (m.HasValue("fail_duration")) Set(m, "fail_duration", "0");
                    n++;
                    if (!Bool(m, "broken")) continue;
                    Set(m, "broken", "False");
                    Set(m, "critical", "False");
                    SwitchOn(modules, m);
                    repairs.Add(name + ":" + (m.GetValue("type") ?? ""));
                }
                else if (IsBeam(name))
                {
                    Set(m, "wearHours", "0");
                    Set(m, "wearRate", "0");
                    Set(m, "lastWearTime", nowText);
                    n++;
                }
                else if (name == "InterstellarTelescope")
                {
                    Set(m, "lastMaintained", nowText);
                    n++;
                }
                else if (name == "FNSimpleEngineIgnatorFX" && m.HasValue("initialIgnitions"))
                {
                    Set(m, "remainingIgnitions", m.GetValue("initialIgnitions"));
                    n++;
                }
            }
            if (only == null)
            {
                FreshExperiments(pn);   // not counted: the sample is not a failure node and costs nothing
                FreshBattery(pn, now, fresh);   // not counted either: Ф39 А, the price and work of the maintenance stay as they were
            }
            else if (only(BatteryModule) && modules.Any(m => m.GetValue("name") == BatteryModule))
            {
                FreshBattery(pn, now, fresh);   // a snapshot has no RESOURCE here: BatteryAging gives the capacity back within 6 h or at the load
                n++;
            }
            if (repairs.Count > 0)
            {
                var rec = modules.FirstOrDefault(x => x.GetValue("name") == ModuleName);
                if (rec != null)
                    rec.SetValue("repairOnStart", string.Join(";", repairs), true);
                else
                    Debug.LogWarning($"[Homestead] ships: {pn.GetValue("part") ?? pn.GetValue("name")}: mended nodes ({string.Join(", ", repairs)}) without the record " +
                                     "module — their mod does not re-apply its state at the launch");
            }
            return n;
        }

        /// <summary>The modules a failure node switched off, back on in the node (a mended node: the maintenance, or an edit that
        /// gives a part the record of a twin whose node is not broken): ModuleEngines* and ModuleAlternator for an engine node,
        /// else the modules named by its type; a process node's own «broken» too (ProcessController.ReliablityEvent keeps one —
        /// Apply(false) at the launch is then a second safety, not the only one). Kerbalism switches them off at the start only
        /// when the node is broken, so nobody else would switch them on.</summary>
        static void SwitchOn(ConfigNode[] modules, ConfigNode failure)
        {
            string name = failure.GetValue("name");
            string type = name == EngineFailuresModule ? "ModuleEngines" : failure.GetValue("type") ?? "";
            if (type == "ProcessController")
                foreach (var pc in modules.Where(x => x.GetValue("name") == "ProcessController"))
                    Set(pc, "broken", "False");
            foreach (var other in modules)
            {
                string on = other.GetValue("name") ?? "";
                bool its = type.StartsWith("ModuleEngines", StringComparison.Ordinal)
                    ? on.StartsWith("ModuleEngines", StringComparison.Ordinal) || on == "ModuleAlternator"
                    : on == type;
                if (its) Set(other, "isEnabled", "True");
            }
        }

        /// <summary>The mods' own Apply(false) for the nodes mended on Kerbin (<paramref name="repairs"/> as ResetNodes
        /// wrote it: «Module:type;…»), as their Repair does after it clears «broken» (KB :38474-38498, KEF.cs:563-591): the
        /// node's modules on, Apply(false), Kerbalism's Configure modules reconfigured. A node that is broken now (it failed
        /// again since) is left alone. Returns the entries that could not be applied (logged), empty when all were.</summary>
        public static List<string> ApplyRepairs(Part part, string repairs)
        {
            var failed = new List<string>();
            foreach (string r in repairs.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = r.IndexOf(':');
                string module = colon < 0 ? r : r.Substring(0, colon), type = colon < 0 ? "" : r.Substring(colon + 1);
                bool applied = false;
                foreach (PartModule pm in part.Modules)
                {
                    if (pm == null || pm.moduleName != module) continue;
                    var t = pm.GetType();
                    if (module == ReliabilityModule && (AccessTools.Field(t, "type")?.GetValue(pm) as string ?? "") != type) continue;
                    if (AccessTools.Field(t, "broken")?.GetValue(pm) is bool broken && broken)
                    {
                        applied = true;   // failed again since the maintenance: its own state stands
                        continue;
                    }
                    try
                    {
                        if (AccessTools.Field(t, "modules")?.GetValue(pm) is List<PartModule> list)
                            foreach (var x in list)
                                if (x != null)
                                {
                                    x.isEnabled = true;
                                    x.enabled = true;
                                }
                        var apply = AccessTools.Method(t, "Apply", new[] { typeof(bool) });
                        if (apply == null)
                        {
                            Debug.LogWarning($"[Homestead] ships: {part.partInfo?.name}: {module} has no Apply(bool) — its state after the mending is not re-applied");
                            continue;
                        }
                        apply.Invoke(pm, new object[] { false });
                        applied = true;
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] ships: {part.partInfo?.name}: {r} not re-applied: {e}");
                    }
                }
                if (!applied)
                {
                    failed.Add(r);
                    Debug.LogWarning($"[Homestead] ships: {part.partInfo?.name}: mended node {r} found no module to re-apply — " +
                                     "a radiator, process or experiment of it may stay off");
                }
            }
            Reconfigure(part);
            return failed;
        }

        /// <summary>Kerbalism's Configure modules of the part redone (DoConfigure), as its Repair does after a node is mended
        /// (KB :38495-38498, KEF.cs:588-591): a configured process or experiment of the node comes back. Failures logged; false —
        /// one of them was not redone.</summary>
        public static bool Reconfigure(Part part)
        {
            bool done = true;
            foreach (PartModule pm in part.Modules)
                if (pm != null && pm.moduleName == "Configure")
                    try
                    {
                        var configure = AccessTools.Method(pm.GetType(), "DoConfigure");
                        if (configure == null)
                        {
                            done = false;
                            Debug.LogWarning($"[Homestead] ships: {part.partInfo?.name}: Configure has no DoConfigure");
                        }
                        else configure.Invoke(pm, null);
                    }
                    catch (Exception e)
                    {
                        done = false;
                        Debug.LogError($"[Homestead] ships: {part.partInfo?.name}: Configure not redone after the mending: {e}");
                    }
            return done;
        }
        #endregion

        #region A craft from a flying vessel
        /// <summary>
        /// Cleans a craft taken from a flying vessel for the list (as Kerbal Construction Time's SanitizeShipNode does with
        /// its module templates, GPL-3 — GameData/Homestead/Finance/NOTICE.txt): engines not staged, not ignited, throttle 0;
        /// parachutes stowed and not staged; experiments operable and not deployed (the stock ones, and Kerbalism's with a
        /// full sample again, <see cref="FreshExperiments"/>); no science data in any module (the recovery credits it). The
        /// failure nodes are left to the maintenance (<see cref="ResetNodes"/>).
        /// </summary>
        public static void Sanitize(ConfigNode craft)
        {
            foreach (var pn in craft.GetNodes("PART"))
            {
                FreshExperiments(pn);
                string part = pn.GetValue("part") ?? "";
                foreach (var m in pn.GetNodes("MODULE"))
                {
                    RemoveScience(m);
                    string name = m.GetValue("name") ?? "";
                    if (name.StartsWith("ModuleEngines", StringComparison.Ordinal))
                    {
                        Set(m, "staged", "False");
                        Set(m, "flameout", "False");
                        Set(m, "EngineIgnited", "False");
                        Set(m, "engineShutdown", "False");
                        Set(m, "currentThrottle", "0");
                        Set(m, "manuallyOverridden", "False");
                    }
                    else if (name == "ScoopOrbitKeeping")
                    {
                        // a copy of a ship that keeps its orbit with a gas scoop is off: its record is of the other ship's parts
                        Set(m, "scoopState", "Off");
                        Set(m, "scoopKeeping", "False");
                        Set(m, "scoopTrialEngines", "");
                        Set(m, "scoopStopReason", "");
                    }
                    else if (name == "ModuleScienceExperiment")
                    {
                        Set(m, "Deployed", "False");
                        Set(m, "Inoperable", "False");
                    }
                    else if (name == "ModuleParachute")
                    {
                        Set(m, "staged", "False");
                        Set(m, "persistentState", "STOWED");
                    }
                    else if (name == "ModuleAnimateGeneric" && (part.StartsWith("GooExperiment_", StringComparison.Ordinal)
                                                                 || part.StartsWith("science.module_", StringComparison.Ordinal)))
                        Set(m, "animTime", "0");
                }
            }
        }

        /// <summary>The staging of each part as it stood on the launch site (its record's «launchStage»: istg, sqor, sidx,
        /// launch) back into a craft taken from a flying vessel — in flight the game pulls the numbers down as stages fire (see
        /// Homestead_PartRecord.launchStage). Only the parts of the root part's launch: a part of another launch (docked, put
        /// on in flight out of a container) holds the numbers of another rocket, and those keep the vessel's numbers, as a
        /// part without the record does (launched before it was kept). Returns how many parts got theirs back, and in
        /// <paramref name="kept"/> how many kept the vessel's.</summary>
        public static int RestoreLaunchStages(ConfigNode craft, out int kept)
        {
            int n = 0;
            kept = 0;
            string launch = null;
            bool first = true;
            foreach (var pn in craft.GetNodes("PART"))
            {
                var v = LaunchStage(pn);
                if (first)
                {
                    launch = v?[3];   // the root part is the craft's first PART
                    first = false;
                }
                if (v == null || launch == null || v[3] != launch
                    || !int.TryParse(v[0], NumberStyles.Integer, Inv, out int istg)
                    || !int.TryParse(v[1], NumberStyles.Integer, Inv, out int sqor)
                    || !int.TryParse(v[2], NumberStyles.Integer, Inv, out int sidx))
                {
                    kept++;
                    continue;
                }
                pn.SetValue("istg", istg.ToString(Inv), true);
                pn.SetValue("sqor", sqor.ToString(Inv), true);
                pn.SetValue("sidx", sidx.ToString(Inv), true);
                n++;
            }
            return n;
        }

        /// <summary>The record's «launchStage» of a PART node, split (5 fields), or null.</summary>
        static string[] LaunchStage(ConfigNode pn)
        {
            var rec = pn.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == ModuleName);
            var v = (rec?.GetValue("launchStage") ?? "").Split(',');
            return v.Length == 5 ? v : null;
        }

        /// <summary>
        /// Kerbalism's experiments (module «Experiment», told by its saved «remainingSampleMass») of a PART node as a part
        /// fresh from the editor saves them: a single-use sample (the goo, the materials bay) is filled only at the first start
        /// in flight — Experiment.FirstStart, when «firstStart» is set and «remainingSampleMass» is 0 (KB :31671-31685) — so a
        /// craft taken from a flown vessel carries «firstStart = False» and a used sample, and its experiment says «depleted»
        /// for good (player's report 2026-11-14, kerbalizm2: goo serviced in the VAB and still depleted). Also as Kerbalism's
        /// own Reset does (KB :32348-32350): no last situation, not prepared; the private drive id is set again at the start.
        /// A used-up sample comes back stopped (it would spend the new one by itself); one with a sample left keeps its running
        /// state; a broken one is mended by its failure node (ResetPart).
        /// </summary>
        static void FreshExperiments(ConfigNode pn)
        {
            foreach (var m in pn.GetNodes("MODULE"))
            {
                if (m.GetValue("name") != "Experiment" || !m.HasValue("remainingSampleMass")) continue;
                // A used-up sample is stored «running»: Kerbalism does not stop an experiment when its sample is gone, only
                // shows «depleted» (KB :31905). Refilled and still running, it would spend the new sample by itself in the
                // first new situation after the launch — so a used-up one comes back stopped, as a part fresh from the
                // editor (review of 0.8.34). One with a sample left keeps its state; a broken one — its failure node's.
                if (m.GetValue("firstStart") == "False" && D(m.GetValue("remainingSampleMass"), 0) <= 1e-12
                    && m.GetValue("expState") != "Broken")
                {
                    Set(m, "expState", "Stopped");
                    Set(m, "status", "Stopped");
                }
                Set(m, "firstStart", "True");
                Set(m, "remainingSampleMass", "0");
                Set(m, "situationId", "0");
                Set(m, "didPrepare", "False");
                Set(m, "privateHdId", "0");
            }
        }

        const string BatteryModule = "ModuleBatteryAging";

        /// <summary>
        /// The battery of our mod BatteryAging (module «ModuleBatteryAging») of a PART node as new (player's report 2026-11-15,
        /// kerbalizm2: a new capsule built from a craft file had 23.9 % capacity and 2 failed cells; decision Ф39 А: the
        /// maintenance puts in a new battery): no wear, no failed cells, the resource's capacity back to the base one the mod
        /// saved (it shrinks maxAmount itself; the amount is left — not a free charge). <paramref name="fresh"/> — a new copy,
        /// as a part fresh from the editor saves it (no base capacity and no time: the mod takes both at the first start in
        /// flight, ModuleBatteryAging.OnStart); else the maintenance at <paramref name="now"/> — the battery ages from then
        /// (the mod adds the time from «lastUT» at the start). A copy kept by an edit keeps its battery (CopyWear).
        /// </summary>
        static void FreshBattery(ConfigNode pn, double now, bool fresh)
        {
            foreach (var m in pn.GetNodes("MODULE"))
            {
                if (m.GetValue("name") != BatteryModule) continue;
                double baseCap = D(m.GetValue("baseCapacity"), -1);
                string res = AgedResource(pn, m, out bool known);
                if (baseCap > 0 && known)
                {
                    var r = pn.GetNodes("RESOURCE").FirstOrDefault(x => x.GetValue("name") == res);
                    if (r != null && D(r.GetValue("maxAmount"), baseCap) < baseCap)
                        r.SetValue("maxAmount", baseCap.ToString("R", Inv));
                }
                Set(m, "damage", "0");
                Set(m, "failures", "0");
                Set(m, "lastUT", fresh ? "-1" : now.ToString("R", Inv));
                if (!fresh) continue;
                Set(m, "baseCapacity", "-1");
                Set(m, "drainRate", "-1");
            }
        }

        /// <summary>
        /// The resource the battery module <paramref name="saved"/> of a PART node ages, as BatteryAging finds it for an unloaded ship: the
        /// saved «agedResource» (a B9PartSwitch subtype may change it); a node from before BatteryAging 0.2.0 has none — then «resourceName» of
        /// the part's own module config, ElectricCharge by default. <paramref name="capacityKnown"/> is false when the saved base
        /// capacity may be in the units of another resource: no saved resource on a part that takes its capacity from itself at every
        /// start («capacityFromPart») — it is left alone.
        /// </summary>
        static string AgedResource(ConfigNode pn, ConfigNode saved, out bool capacityKnown)
        {
            capacityKnown = true;
            string aged = saved.GetValue("agedResource");
            if (!string.IsNullOrEmpty(aged)) return aged;
            var config = FromNode(pn).Info?.partConfig;
            var m = config?.GetNodes("MODULE").FirstOrDefault(x => x.GetValue("name") == BatteryModule);
            capacityKnown = m == null || !Bool(m, "capacityFromPart");
            string res = m?.GetValue("resourceName");
            return string.IsNullOrEmpty(res) ? "ElectricCharge" : res;
        }

        static void RemoveScience(ConfigNode n)
        {
            n.RemoveNodes("ScienceData");
            foreach (ConfigNode c in n.nodes)
                RemoveScience(c);
        }
        #endregion

        /// <summary>Sets a value that the module saves (only when it is there: a missing one is not the module's field).</summary>
        static void Set(ConfigNode m, string key, string value)
        {
            if (m.HasValue(key)) m.SetValue(key, value);
        }

        static bool Bool(ConfigNode m, string key)
        {
            bool b = false;
            return m.TryGetValue(key, ref b) && b;
        }
    }
}
