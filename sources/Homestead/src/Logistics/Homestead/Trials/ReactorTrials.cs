using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Trials.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Trials
{
    /// <summary>
    /// Т6 (todo/trials-tz.md; ПИ11–ПИ15): the reactor licenses in flight. A Harmony postfix of its own on Kerbalism's per-vessel
    /// resource step (VesselResources.Sync — loaded and unloaded vessels alike; ReactorTrialEvents) asks <see cref="Step"/>: every
    /// reactor part of a license still closed is read — a loaded one from its KSPIE module (fuel_mode_variant,
    /// ongoing_total_power_generated, IsEnabled), an unloaded one from what the fork's background step wrote into its snapshot
    /// this step (bgReactor, fuel_mode_variant, IsEnabled, bgThermalMWNow + bgChargedMWNow at bgPowerTime; Т6-0) — and checked
    /// (ReactorCheck: fuel mode, place, power, the generators' output at a minimum throttle). The first vessel where it holds is
    /// the license's tester (ПИ13, by the reactor part); while it holds, the time goes and the license's Kerbalism experiment runs
    /// (loaded — the module's State; unloaded — expState of its snapshot, read by Kerbalism at the next step), else it is stopped.
    /// The license's progress is the data that came home — Σ PercentRetrieved of the experiment's subjects (one a body; size =
    /// the trial's volume) — read every few seconds; its science goes to the science department as it comes (ПИ15), at 100 % the
    /// license passes. Kerbalism's members are read by name: one missing stops the reactor trials for the session (a line in
    /// KSP.log); a KSPIE field missing on a part reads as «off» with a line in KSP.log once per part.
    /// </summary>
    internal static class ReactorTrials
    {
        /// <summary>ПИ15: science is given for each this share of the trial at least (no queue line for every megabyte).</summary>
        const double ScienceStep = 0.01;
        /// <summary>Real seconds between readings of the licenses' progress and between looks for lost testers.</summary>
        const float ProgressEvery = 2f, LostEvery = 10f;
        const string ExperimentModule = "Experiment", ExperimentId = "experiment_id", ExpState = "expState";
        const string Running = "Running", Stopped = "Stopped", Forced = "Forced", Broken = "Broken";

        static bool failed, kerbalismRead, swept, inactiveStopped;
        static int tableVersion = -1;
        static readonly List<TrialLicense> tried = new List<TrialLicense>();
        static float nextProgress, nextLost;
        static readonly LostTesters lost = new LostTesters();
        /// <summary>ПИ13, «снять с испытания»: the part released from a license; it takes the license again only after its
        /// reactor stopped holding the power (this session).</summary>
        static readonly Dictionary<string, uint> released = new Dictionary<string, uint>(StringComparer.Ordinal);
        static readonly HashSet<string> warned = new HashSet<string>(StringComparer.Ordinal);
        static string seenFolder;

        // Kerbalism: Experiment.State (RunningState), ScienceDB.GetExperimentInfo, the subjects of an experiment
        static PropertyInfo experimentState;
        static Type runningState;
        static MethodInfo getExperimentInfo;
        static FieldInfo subjectsByExperiment;
        static PropertyInfo percentRetrieved;

        /// <summary>The postfix on Kerbalism's step is in (ReactorTrialEvents).</summary>
        internal static bool Hooked;
        static bool hookTried;

        /// <summary>The reactor trials do not run in this session (a failure, or Kerbalism's step not patched): the window says so.</summary>
        internal static bool Failed => failed || (hookTried && !Hooked);

        /// <summary>Т9: per license, per vessel, the last step seen (kept while the same save folder is played).</summary>
        static readonly Dictionary<string, Dictionary<Guid, ReactorSeen>> seen =
            new Dictionary<string, Dictionary<Guid, ReactorSeen>>(StringComparer.Ordinal);
        /// <summary>The licenses' progress (share of the trial home) as last read; NaN — not readable.</summary>
        static readonly Dictionary<string, double> progressRead = new Dictionary<string, double>(StringComparer.Ordinal);

        internal sealed class ReactorSeen
        {
            public string Vessel;
            public ReactorOutcome Outcome;
            public double PowerMW, ElectricMW;
            public string Mode;
            /// <summary>What the license's Kerbalism experiment says is wrong (no storage, no link…); empty — nothing.</summary>
            public string Issue;
            public double UT;
            public float Real;
        }

        internal static void Hook(Harmony harmony)
        {
            hookTried = true;
            try
            {
                var resources = AccessTools.TypeByName("KERBALISM.VesselResources");
                var vesselData = AccessTools.TypeByName("KERBALISM.VesselData");
                if (resources == null || vesselData == null)
                {
                    Debug.LogWarning("[Homestead] trials: Kerbalism not found — reactor licenses are not tried (their recipes stay closed; " +
                                     "the switch in the difficulty settings opens them)");
                    return;
                }
                var sync = AccessTools.Method(resources, "Sync", new[] { typeof(Vessel), vesselData, typeof(double) })
                           ?? throw new MissingMethodException(resources.FullName, "Sync");
                harmony.Patch(sync, postfix: new HarmonyMethod(typeof(ReactorTrials), nameof(StepPostfix)));
                Hooked = true;
                Debug.Log("[Homestead] trials: Kerbalism's resource step patched — reactor licenses are tried (Т6)");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] trials: Kerbalism's step not patched — reactor licenses are not tried (their recipes stay " +
                               $"closed; the switch in the difficulty settings opens them): {e}");
            }
        }

        static void StepPostfix(Vessel v, double elapsed_s) => Step(v, elapsed_s);

        /// <summary>A step of vessel <paramref name="v"/> (Kerbalism's, after its resources moved): its license reactors.</summary>
        internal static void Step(Vessel v, double elapsed)
        {
            if (failed || v == null || !(elapsed > 0))
                return;
            try
            {
                if (!Tried(out var s))
                    return;
                var real = Time.realtimeSinceStartup;
                if (real >= nextProgress)
                {
                    nextProgress = real + ProgressEvery;
                    UpdateProgress(s);
                    if (tried.Count == 0)
                        return;
                }
                if (real >= nextLost)
                {
                    nextLost = real + LostEvery;
                    DropLostTesters(s);
                }
                VesselStep(s, v, elapsed);
            }
            catch (Exception e)
            {
                Fail(e);
            }
        }

        /// <summary>The licenses still closed in this game (the trials active, the save's trials loaded and seeded); false — none.
        /// The trials switched off: the experiments Homestead runs are stopped once (else they would keep making data that
        /// would count when the trials are on again).</summary>
        static bool Tried(out TrialsScenario s)
        {
            s = TrialsScenario.Instance;
            if (s == null || !s.Loaded)
                return false;
            var table = FieldTrials.Table;
            if (table == null || table.Licenses.Count == 0)
                return false;
            if (!FieldTrials.Active)
            {
                if (!inactiveStopped && kerbalismRead)
                {
                    inactiveStopped = true;
                    StopTesters(s, "the trials are switched off");
                }
                return false;
            }
            inactiveStopped = false;
            if (tableVersion != FieldTrials.Version)
            {
                tableVersion = FieldTrials.Version;
                var state = FieldTrials.SeededState();
                tried.Clear();
                if (state != null)
                    tried.AddRange(table.Licenses.Where(l => !state.IsLicenseOpen(l)));
                if (tried.Count > 0 && !kerbalismRead)
                    ReadKerbalism(table);
            }
            if (!swept && kerbalismRead)
            {
                swept = true;
                Sweep(s, table);
            }
            return tried.Count > 0;
        }

        static void ReadKerbalism(TrialTable table)
        {
            var exp = AccessTools.TypeByName("KERBALISM.Experiment") ?? throw new TypeLoadException("KERBALISM.Experiment");
            experimentState = AccessTools.Property(exp, "State") ?? throw new MissingMemberException(exp.FullName, "State");
            runningState = experimentState.PropertyType;
            var db = AccessTools.TypeByName("KERBALISM.ScienceDB") ?? throw new TypeLoadException("KERBALISM.ScienceDB");
            getExperimentInfo = AccessTools.Method(db, "GetExperimentInfo", new[] { typeof(string) })
                                ?? throw new MissingMethodException(db.FullName, "GetExperimentInfo(string)");
            subjectsByExperiment = AccessTools.Field(db, "subjectByExpThenSituationId")
                                   ?? throw new MissingFieldException(db.FullName, "subjectByExpThenSituationId");
            var subject = AccessTools.TypeByName("KERBALISM.SubjectData") ?? throw new TypeLoadException("KERBALISM.SubjectData");
            percentRetrieved = AccessTools.Property(subject, "PercentRetrieved")
                               ?? throw new MissingMemberException(subject.FullName, "PercentRetrieved");
            kerbalismRead = true;
            // every license (passed ones too: their parts carry the module): its experiment and its parts must be the game's
            foreach (var l in table.Licenses)
            {
                if (getExperimentInfo.Invoke(null, new object[] { l.Experiment }) == null)
                    Debug.LogError($"[Homestead] trials: reactor license {l.Key}: Kerbalism has no experiment {l.Experiment} " +
                                   "(Trials/Experiments.cfg not applied?) — it can never pass");
                foreach (var p in l.Parts)
                    if (PartLoader.getPartInfoByName(p) == null && PartLoader.getPartInfoByName(p.Replace('_', '.')) == null)
                        Debug.LogError($"[Homestead] trials: reactor license {l.Key}: no part {p} in the game — it is not tried on it");
            }
            Debug.Log($"[Homestead] trials: reactor licenses tried — {string.Join(", ", tried.Select(l => l.Key).ToArray())} (Т6)");
        }

        // ------------------------------------------------------------------ a vessel's step

        struct Candidate
        {
            public TrialLicense License;
            public uint Part;
            public ReactorReading Reading;
            public PartModule Module;              // loaded: the experiment module
            public ProtoPartModuleSnapshot Proto;  // unloaded: its snapshot
        }

        static readonly List<Candidate> candidates = new List<Candidate>();

        static void VesselStep(TrialsScenario s, Vessel v, double elapsed)
        {
            candidates.Clear();
            var place = FieldTrials.CountsHere(v);
            if (v.loaded)
            {
                foreach (var p in v.parts)
                    foreach (var l in tried)
                        if (l.HasPart(p.partInfo?.name))
                        {
                            var m = ExperimentOf(p, l);
                            var r = ReadLoaded(v, p, l, place);
                            r.HasExperiment = m != null;
                            candidates.Add(new Candidate { License = l, Part = p.persistentId, Module = m, Reading = r });
                        }
            }
            else if (v.protoVessel != null)
            {
                var now = Planetarium.GetUniversalTime();
                foreach (var pp in v.protoVessel.protoPartSnapshots)
                    foreach (var l in tried)
                        if (l.HasPart(pp.partName))
                        {
                            var m = ExperimentOf(pp, l);
                            var r = ReadUnloaded(v, pp, l, place, now, elapsed);
                            r.HasExperiment = m != null;
                            candidates.Add(new Candidate { License = l, Part = pp.persistentId, Proto = m, Reading = r });
                        }
            }
            if (candidates.Count == 0)
                return;
            foreach (var l in tried)
            {
                Candidate? going = null, best = null;
                var bestOutcome = ReactorOutcome.OtherTester;
                s.State.Testers.TryGetValue(l.Key, out var tester);
                foreach (var c in candidates)
                {
                    if (c.License != l)
                        continue;
                    var outcome = ReactorCheck.Evaluate(l, c.Reading, tester != null && tester.Part != c.Part);
                    // ПИ13, «снять с испытания»: the released part does not take the license back while it holds the power.
                    // It is the tester again (a save from before the release loaded) — the release is forgotten
                    if (released.TryGetValue(l.Key, out var r) && r == c.Part)
                    {
                        if (tester != null && tester.Part == c.Part)
                            released.Remove(l.Key);
                        else if (outcome == ReactorOutcome.Going)
                            outcome = ReactorOutcome.Released;
                        else
                            released.Remove(l.Key);
                    }
                    if (best == null || ReactorCheck.Better(outcome, bestOutcome))
                    {
                        best = c;
                        bestOutcome = outcome;
                    }
                    if (outcome == ReactorOutcome.Going && going == null)
                        going = c;
                    if (tester != null && tester.Part == c.Part)
                        tester.Vessel = v.vesselName;
                }
                if (best == null)
                    continue;
                if (going != null)
                {
                    if (tester == null)
                    {
                        tester = s.State.Testers[l.Key] = new ReactorTester { Part = going.Value.Part, Vessel = v.vesselName };
                        Debug.Log($"[Homestead] trials: reactor license {l.Key} — {v.vesselName} tests it (part {going.Value.Part})");
                    }
                    tester.Seconds += elapsed;
                }
                foreach (var c in candidates)
                    if (c.License == l)
                        SetExperiment(c, going != null && c.Part == going.Value.Part);
                Record(l, v, bestOutcome, best.Value);
            }
        }

        /// <summary>Т9: the window's line of this vessel — the outcome and the reading of its best part (going first).</summary>
        static void Record(TrialLicense l, Vessel v, ReactorOutcome outcome, Candidate c)
        {
            if (HighLogic.SaveFolder != seenFolder)
            {
                seen.Clear();
                progressRead.Clear();
                seenFolder = HighLogic.SaveFolder;
            }
            if (!seen.TryGetValue(l.Key, out var byVessel))
                seen[l.Key] = byVessel = new Dictionary<Guid, ReactorSeen>();
            if (!byVessel.TryGetValue(v.id, out var s))
                byVessel[v.id] = s = new ReactorSeen();
            s.Vessel = v.vesselName;
            s.Outcome = outcome;
            s.PowerMW = c.Reading.PowerMW;
            s.ElectricMW = c.Reading.ElectricMW;
            s.Mode = c.Reading.Mode;
            s.Issue = outcome == ReactorOutcome.Going ? IssueOf(c) : "";
            s.UT = Planetarium.GetUniversalTime();
            s.Real = Time.realtimeSinceStartup;
        }

        /// <summary>What the experiment says is wrong while it runs (Kerbalism's «issue»: no storage, no link, …).</summary>
        static string IssueOf(Candidate c)
        {
            if (c.Module != null)
                return c.Module.Fields["issue"]?.GetValue(c.Module) as string ?? "";
            return c.Proto?.moduleValues?.GetValue("issue") ?? "";
        }

        // ------------------------------------------------------------------ reading a reactor

        /// <summary>A loaded reactor: the KSPIE module with fuel_mode_variant, ongoing_total_power_generated and IsEnabled
        /// (InterstellarReactor and its subclasses, found by their fields); none — off, with a line once per part.</summary>
        static ReactorReading ReadLoaded(Vessel v, Part p, TrialLicense l, bool place)
        {
            var r = new ReactorReading { PlaceCounts = place, ElectricMW = double.NaN };
            foreach (var m in p.Modules)
            {
                var mode = m.Fields["fuel_mode_variant"];
                var power = m.Fields["ongoing_total_power_generated"];
                var enabled = m.Fields["IsEnabled"];
                if (mode == null || power == null || enabled == null)
                    continue;
                r.Mode = mode.GetValue(m) as string;
                r.PowerMW = Convert.ToDouble(power.GetValue(m), CultureInfo.InvariantCulture);
                r.Running = enabled.GetValue(m) is bool on && on;
                if (l.MinimumThrottle)
                    r.ElectricMW = GeneratorsOf(v, m);
                return r;
            }
            Warn("reactor:" + p.partInfo?.name, $"reactor license {l.Key}: part {p.partInfo?.name} has no KSPIE reactor module " +
                 "(fuel_mode_variant, ongoing_total_power_generated, IsEnabled) — read as off");
            return r;
        }

        static readonly Dictionary<Type, (PropertyInfo source, FieldInfo output, FieldInfo made)> generators =
            new Dictionary<Type, (PropertyInfo, FieldInfo, FieldInfo)>();

        /// <summary>ИС-К8, loaded: the electric MW the KSPIE generators attached to <paramref name="reactor"/> give — FNGenerator's
        /// _outputPower (negative when it supplies), but not more than its _electricPowerPerSecond: a generator switched off or
        /// short of radiators keeps its last _outputPower and zeroes the other.</summary>
        static double GeneratorsOf(Vessel v, PartModule reactor)
        {
            var sum = 0.0;
            foreach (var p in v.parts)
                foreach (var m in p.Modules)
                {
                    var t = m.GetType();
                    if (!generators.TryGetValue(t, out var g))
                    {
                        var src = AccessTools.Property(t, "AttachedPowerSource");
                        var output = src == null ? null : AccessTools.Field(t, "_outputPower");
                        var made = src == null ? null : AccessTools.Field(t, "_electricPowerPerSecond");
                        var ok = output != null && made != null && output.FieldType == typeof(double) && made.FieldType == typeof(double);
                        if (src != null && !ok)
                            Warn("generator:" + t.FullName, $"reactor licenses: {t.FullName} has AttachedPowerSource but not _outputPower / " +
                                 "_electricPowerPerSecond (KSPIE changed?) — its output is not counted (minimum-throttle licenses stand)");
                        generators[t] = g = ok ? (src, output, made) : (null, null, null);
                    }
                    if (g.source == null || !ReferenceEquals(g.source.GetValue(m, null), reactor))
                        continue;
                    var supplied = -(double)g.output.GetValue(m);
                    var produced = (double)g.made.GetValue(m);
                    sum += Math.Max(0, Math.Min(supplied, produced));
                }
            return sum;
        }

        /// <summary>An unloaded reactor: its snapshot as the fork's background step wrote it this step (bgThermalMWNow +
        /// bgChargedMWNow at bgPowerTime; a reactor the model did not run has none — off); at a minimum throttle the vessel's
        /// bgElectricMW of the same step. A part without the fork's marker bgReactor — off, with a line once per part.</summary>
        static ReactorReading ReadUnloaded(Vessel v, ProtoPartSnapshot pp, TrialLicense l, bool place, double now, double elapsed)
        {
            var r = new ReactorReading { PlaceCounts = place, ElectricMW = double.NaN };
            foreach (var m in pp.modules)
            {
                var values = m.moduleValues;
                if (values == null || values.GetValue("bgReactor") != "True")
                    continue;
                r.Mode = values.GetValue("fuel_mode_variant");
                var time = Number(values.GetValue("bgPowerTime"));
                var fresh = !double.IsNaN(time) && now - time <= elapsed + 1;
                var power = fresh ? Number(values.GetValue("bgThermalMWNow")) + Number(values.GetValue("bgChargedMWNow")) : 0;
                r.PowerMW = double.IsNaN(power) ? 0 : power;
                r.Running = fresh && values.GetValue("IsEnabled") == "True";
                if (l.MinimumThrottle && fresh)
                    r.ElectricMW = ElectricOf(v, time);
                return r;
            }
            Warn("proto:" + pp.partName, $"reactor license {l.Key}: unloaded part {pp.partName} has no reactor snapshot of the KSPIE " +
                 "fork (bgReactor; saved by another KSPIE?) — read as off until the vessel is loaded once");
            return r;
        }

        /// <summary>The vessel's bgElectricMW of the background step at <paramref name="time"/> (the fork writes it into the
        /// snapshot of the module that ran the step, with bgLastTime — the same text as bgPowerTime); NaN — not found.</summary>
        static double ElectricOf(Vessel v, double time)
        {
            foreach (var pp in v.protoVessel.protoPartSnapshots)
                foreach (var m in pp.modules)
                {
                    var values = m.moduleValues;
                    if (values == null || !values.HasValue("bgElectricMW"))
                        continue;
                    if (Number(values.GetValue("bgLastTime")) == time)
                        return Number(values.GetValue("bgElectricMW"));
                }
            return double.NaN;
        }

        static double Number(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;

        static void Warn(string key, string text)
        {
            if (warned.Add(key))
                Debug.LogWarning("[Homestead] trials: " + text);
        }

        // ------------------------------------------------------------------ the experiment

        /// <summary>The loaded part's Experiment module of the license (null — the part's prefab has none: Trials/Experiments.cfg
        /// did not apply, or Kerbalism is missing).</summary>
        static PartModule ExperimentOf(Part p, TrialLicense l)
        {
            foreach (var m in p.Modules)
                if (m.moduleName == ExperimentModule && m.Fields[ExperimentId]?.GetValue(m) as string == l.Experiment)
                    return m;
            return null;
        }

        /// <summary>The unloaded part's snapshot of the license's Experiment module: the n-th «Experiment» of the snapshot is the
        /// n-th of the part's prefab (as Kerbalism maps them); null — none (a vessel saved before the part got it).</summary>
        static ProtoPartModuleSnapshot ExperimentOf(ProtoPartSnapshot pp, TrialLicense l)
        {
            var prefab = pp.partInfo?.partPrefab;
            if (prefab == null)
                return null;
            var n = 0;
            PartModule nth = null;
            foreach (var m in pp.modules)
            {
                if (m.moduleName != ExperimentModule)
                    continue;
                nth = NthExperiment(prefab, n++);
                if (nth != null && nth.Fields[ExperimentId]?.GetValue(nth) as string == l.Experiment)
                    return m;
            }
            return null;
        }

        static PartModule NthExperiment(Part prefab, int n)
        {
            foreach (var m in prefab.Modules)
                if (m.moduleName == ExperimentModule && n-- == 0)
                    return m;
            return null;
        }

        /// <summary>Runs or stops the license's experiment on a candidate part — only when it is not so already (a loaded module
        /// tells Kerbalism's listeners of every change). A broken experiment (Kerbalism's failures) is left as it is; a stop
        /// also stops one the player forced.</summary>
        static void SetExperiment(Candidate c, bool run)
        {
            var want = run ? Running : Stopped;
            if (c.Module != null)
            {
                var now = experimentState.GetValue(c.Module, null)?.ToString();
                if (now == want || now == Broken || (!run && now != Running && now != Forced))
                    return;
                experimentState.SetValue(c.Module, Enum.Parse(runningState, want), null);
            }
            else if (c.Proto?.moduleValues != null)
            {
                var now = c.Proto.moduleValues.GetValue(ExpState) ?? Stopped;
                if (now == want || now == Broken || (!run && now != Running && now != Forced))
                    return;
                c.Proto.moduleValues.SetValue(ExpState, want, true);
            }
        }

        /// <summary>Stops the experiments of <paramref name="licenses"/> on every part of every vessel but
        /// <paramref name="keep"/> (license key → its tester's part, kept running).</summary>
        static void StopExperiments(IEnumerable<TrialLicense> licenses, Func<TrialLicense, uint> keep)
        {
            var list = licenses.ToList();
            foreach (var v in FlightGlobals.Vessels)
            {
                if (v == null)
                    continue;
                if (v.loaded)
                {
                    foreach (var p in v.parts)
                        foreach (var l in list)
                            if (l.HasPart(p.partInfo?.name) && p.persistentId != keep(l) && ExperimentOf(p, l) is PartModule m)
                                SetExperiment(new Candidate { License = l, Part = p.persistentId, Module = m }, false);
                }
                else if (v.protoVessel != null)
                {
                    foreach (var pp in v.protoVessel.protoPartSnapshots)
                        foreach (var l in list)
                            if (l.HasPart(pp.partName) && pp.persistentId != keep(l) && ExperimentOf(pp, l) is ProtoPartModuleSnapshot m)
                                SetExperiment(new Candidate { License = l, Part = pp.persistentId, Proto = m }, false);
                }
            }
        }

        /// <summary>Once a load: a license's experiment running anywhere but on its tester (Homestead stopped short — a failure,
        /// the trials switched off in an earlier session; the player's own toggle; a passed license) is stopped, so it makes no
        /// data that would count without the trial.</summary>
        static void Sweep(TrialsScenario s, TrialTable table)
        {
            try
            {
                StopExperiments(table.Licenses, l => s.State.Testers.TryGetValue(l.Key, out var t) && !s.State.IsLicenseOpen(l) ? t.Part : 0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] trials: the license experiments not checked at load (one may run without its trial): {e}");
            }
        }

        /// <summary>Stops every tester's experiment (the reactor trials stop looking), best effort, with a line.</summary>
        static void StopTesters(TrialsScenario s, string why)
        {
            try
            {
                var table = FieldTrials.Table;
                if (s == null || table == null || experimentState == null || s.State.Testers.Count == 0)
                    return;
                StopExperiments(table.Licenses.Where(l => s.State.Testers.ContainsKey(l.Key)), l => 0);
                Debug.Log($"[Homestead] trials: the reactor license experiments stopped — {why}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] trials: the reactor license experiments not stopped ({why}): {e}");
            }
        }

        // ------------------------------------------------------------------ progress, science, the license

        /// <summary>ПИ14: the shares home of the license's experiment subjects (null — the experiment is not Kerbalism's).</summary>
        static List<double> Shares(TrialLicense l)
        {
            var dict = subjectsByExperiment.GetValue(null) as IDictionary
                       ?? throw new InvalidOperationException("KERBALISM.ScienceDB.subjectByExpThenSituationId is not a dictionary");
            var info = getExperimentInfo.Invoke(null, new object[] { l.Experiment });
            if (info == null)
                return null;
            var shares = new List<double>();
            if (dict[info] is IDictionary subjects)
                foreach (var subject in subjects.Values)
                    if (subject != null && percentRetrieved.GetValue(subject, null) is double share)
                        shares.Add(share);
            return shares;
        }

        /// <summary>ПИ14: the share of each tried license's trial home; ПИ15: its science as it comes; at 100 % it passes.</summary>
        static void UpdateProgress(TrialsScenario s)
        {
            foreach (var l in tried.ToList())
            {
                var shares = Shares(l);
                if (shares == null)
                {
                    progressRead[l.Key] = double.NaN;   // logged at ReadKerbalism
                    continue;
                }
                s.State.Credited.TryGetValue(l.Key, out var credited);
                var science = ReactorCheck.Advance(l.Science, credited, shares, ScienceStep, out var progress, out var newCredited,
                    out var passed);
                progressRead[l.Key] = progress;
                if (science > 0)
                {
                    s.State.Credited[l.Key] = newCredited;
                    FieldTrials.GiveScience(FieldTrials.LicenseScienceId(l), Localizer.Format("#LOC_Homestead_LICENSE_SCIENCE_TITLE",
                        FieldTrials.RecipeTitle(l.Key)), science);
                }
                if (passed)
                    Pass(s, l);
            }
        }

        static void Pass(TrialsScenario s, TrialLicense l)
        {
            s.State.Testers.TryGetValue(l.Key, out var tester);
            s.State.Open(l);
            tried.Remove(l);
            released.Remove(l.Key);
            FieldTrials.Invalidate();
            StopExperiments(new[] { l }, x => 0);
            Debug.Log($"[Homestead] trials: reactor license {l.Key} passed (by {tester?.Vessel ?? "?"}, {tester?.Seconds ?? 0:0} s at " +
                      $"power) — open: {l.Key}; science {l.Science}");
            try
            {
                Autopause.Autopauses.Event(Autopause.Core.AutopauseKind.TrialPassed, Localizer.Format("#LOC_Homestead_LICENSE_PASSED_MESSAGE",
                    FieldTrials.RecipeTitle(l.Key), UI.Core.NumberFormat.Number(l.Science, 0,
                        Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru"))));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] trials: license {l.Key} passed, its message not shown: {e}");
            }
        }

        /// <summary>ПИ13: a tester whose reactor part is in no vessel Kerbalism steps (lost, recovered, turned to debris) is
        /// dropped — the data home stays, the next vessel goes on from it. Twice missing, LostEvery apart, in the same scene
        /// (a scene being built lists no vessels).</summary>
        static void DropLostTesters(TrialsScenario s)
        {
            if (s.State.Testers.Count == 0)
                return;
            var scene = HighLogic.LoadedScene;
            if ((scene != GameScenes.FLIGHT && scene != GameScenes.SPACECENTER && scene != GameScenes.TRACKSTATION)
                || FlightGlobals.Vessels == null || FlightGlobals.Vessels.Count == 0)
                return;
            var parts = new HashSet<uint>();
            foreach (var v in FlightGlobals.Vessels)
            {
                if (v == null || v.vesselType == VesselType.Debris)
                    continue;
                if (v.loaded)
                    foreach (var p in v.parts)
                        parts.Add(p.persistentId);
                else if (v.protoVessel != null)
                    foreach (var pp in v.protoVessel.protoPartSnapshots)
                        parts.Add(pp.persistentId);
            }
            foreach (var key in lost.Look(s.State.Testers, parts))
            {
                var t = s.State.Testers[key];
                s.State.Testers.Remove(key);
                var l = FieldTrials.LicenseOf(key);
                if (l != null)
                    StopExperiments(new[] { l }, x => 0);
                Debug.Log($"[Homestead] trials: reactor license {key} — its tester {t.Vessel} (part {t.Part}) is gone or debris; the next " +
                          "vessel holding the power goes on from the data home");
            }
        }

        // ------------------------------------------------------------------ the window

        /// <summary>ПИ13: «снять с испытания» — the license has no tester; its experiment stops; the data home stays; the released
        /// part takes the license again only after its reactor stopped holding the power.</summary>
        internal static void Release(string licenseKey)
        {
            try
            {
                var s = TrialsScenario.Instance;
                var l = FieldTrials.LicenseOf(licenseKey);
                if (s == null || !s.Loaded || l == null || !s.State.Testers.TryGetValue(licenseKey, out var tester))
                    return;
                s.State.Testers.Remove(licenseKey);
                released[licenseKey] = tester.Part;
                if (!kerbalismRead && FieldTrials.Table != null)
                    ReadKerbalism(FieldTrials.Table);
                StopExperiments(new[] { l }, x => 0);
                Debug.Log($"[Homestead] trials: reactor license {licenseKey} — {tester.Vessel} released from its trial by the player");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] trials: reactor license {licenseKey} not released: {e}");
            }
        }

        /// <summary>Т9: the license's share of the trial home as last read; NaN — not read (no step yet in this save, or not
        /// readable). In the editor no vessel steps: it is read here then.</summary>
        internal static double ProgressOf(TrialLicense l)
        {
            if (HighLogic.SaveFolder == seenFolder && progressRead.TryGetValue(l.Key, out var p))
                return p;
            try
            {
                if (!kerbalismRead || failed)
                    return double.NaN;
                var shares = Shares(l);
                if (shares == null)
                    return double.NaN;
                ReactorCheck.Advance(0, 0, shares, ScienceStep, out var progress, out _, out _);
                return progress;
            }
            catch (Exception)
            {
                return double.NaN;
            }
        }

        /// <summary>Т9: the vessels seen with a reactor of the license in this save folder's play.</summary>
        internal static IReadOnlyCollection<ReactorSeen> SeenOf(string key) =>
            HighLogic.SaveFolder == seenFolder && seen.TryGetValue(key, out var byVessel)
                ? (IReadOnlyCollection<ReactorSeen>)byVessel.Values.ToList() : new ReactorSeen[0];

        static Dictionary<string, string> fuelTitles;

        /// <summary>A fuel mode's name for the player: its REACTOR_FUEL_MODE DisplayName (localized), else GUIName, else the cfg name.</summary>
        internal static string FuelTitle(string mode)
        {
            if (string.IsNullOrEmpty(mode))
                return "";
            if (fuelTitles == null)
            {
                fuelTitles = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var n in GameDatabase.Instance?.GetConfigNodes("REACTOR_FUEL_MODE") ?? new ConfigNode[0])
                {
                    var name = n.GetValue("name");
                    if (string.IsNullOrEmpty(name) || fuelTitles.ContainsKey(name))
                        continue;
                    var title = n.GetValue("DisplayName");
                    fuelTitles[name] = !string.IsNullOrEmpty(title) ? Localizer.Format(title) : n.GetValue("GUIName") ?? name;
                }
            }
            return fuelTitles.TryGetValue(mode, out var t) ? t : mode;
        }

        /// <summary>The license's fuel modes by their names for the player, each once.</summary>
        internal static string[] FuelTitles(TrialLicense l) => l.Modes.Select(FuelTitle).Distinct().ToArray();

        // ------------------------------------------------------------------ bookkeeping

        /// <summary>Docking can give a part a new persistentId (two parts had the same): the tester follows its part.</summary>
        internal static void PartIdChanged(uint oldId, uint newId)
        {
            var s = TrialsScenario.Instance;
            if (s == null || !s.Loaded)
                return;
            foreach (var t in s.State.Testers.Values)
                if (t.Part == oldId)
                    t.Part = newId;
            foreach (var key in released.Keys.ToList())
                if (released[key] == oldId)
                    released[key] = newId;
        }

        /// <summary>The save's trials were loaded (every scene change): the list of tried licenses and the stray experiments are
        /// looked at again; the window's record is dropped only when another save folder is played (Record).</summary>
        internal static void OnScenarioLoaded()
        {
            lost.Clear();
            tableVersion = -1;
            swept = false;
            if (HighLogic.SaveFolder != seenFolder)
                released.Clear();
        }

        static void Fail(Exception e)
        {
            if (failed)
                return;
            failed = true;
            Debug.LogError($"[Homestead] trials: the reactor licenses stop for this session (their recipes stay closed; the switch in " +
                           $"the difficulty settings opens them): {e}");
            StopTesters(TrialsScenario.Instance, "the reactor trials failed");
        }
    }

    /// <summary>Т6: the reactor trials' hook on Kerbalism's step and the game's events they follow (instance handlers: a static
    /// one breaks GameEvents).</summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class ReactorTrialEvents : MonoBehaviour
    {
        void Awake()
        {
            DontDestroyOnLoad(this);
            ReactorTrials.Hook(new Harmony("Homestead.Trials.Reactors"));
            GameEvents.onPartPersistentIdChanged.Add(OnPartIdChanged);
        }

        void OnDestroy() => GameEvents.onPartPersistentIdChanged.Remove(OnPartIdChanged);

        void OnPartIdChanged(uint vessel, uint oldId, uint newId) => ReactorTrials.PartIdChanged(oldId, newId);
    }
}
