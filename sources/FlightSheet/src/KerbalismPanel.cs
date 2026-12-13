using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using FlightSheet.Core;
using FlightSheet.UI.Core;
using HarmonyLib;
using KERBALISM;
using KSP.Localization;
using UnityEngine;

namespace FlightSheet
{
    /// <summary>
    /// Section «НАУКА НА ОРБИТЕ» in Kerbalism's vessel panel (todo/flightsheet-kerbalism-panel-tz.md): what the vessel still
    /// collects on its orbit and whether to move to another one — for any vessel the panel shows, loaded or not, in flight, in
    /// the space centre and in the tracking station. A Harmony postfix after <c>Telemetry.Render_science</c> (the «ПЕРЕДАЧА»
    /// section) adds the rows; Kerbalism is not changed. The panel is drawn every frame, the count is heavy (a plan over the
    /// whole ground track for each band and inclination): it is counted per vessel, spread over frames (steps go on while a
    /// frame has had less than <see cref="FrameBudgetMs"/> of them; a step is not split), and counted again (<see cref="NeedsCount"/>):
    /// at once on another body or another number of parts; on an orbit or science-left change not sooner than
    /// <see cref="MinPause"/> after the last count (a burn moves the orbit every frame); anyway every <see cref="RecountEvery"/>.
    /// A change of the vessel's Δv only re-weighs the advice (no count). Until the first count is done the section says
    /// «считаю…»; a failed count shows only «ошибка расчёта» (no stale advice), goes to KSP.log once per vessel and is tried
    /// again on the same triggers.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class KerbalismPanel : MonoBehaviour
    {
        /// <summary>Steps of the counts go on while a frame has had less than this of them, ms.</summary>
        private const double FrameBudgetMs = 3.0;
        /// <summary>How often the science left and the vessel's Δv are checked, s of real time.</summary>
        private const float CheckEvery = 2f;
        /// <summary>A count again on an orbit or science-left change, but not sooner than this after the last one, s.</summary>
        private const float MinPause = 10f;
        /// <summary>A count again anyway after this long (experiments that broke, ran out of samples...), s.</summary>
        private const float RecountEvery = 60f;
        /// <summary>A vessel the panel stopped showing: its count stops after this; its entry is dropped after 10 times this, s.</summary>
        private const float Unseen = 5f;

        private static KerbalismPanel _instance;
        private static bool _renderFailed;

        private readonly Dictionary<Guid, Entry> _entries = new Dictionary<Guid, Entry>();
        private readonly Dictionary<int, BodyModel> _models = new Dictionary<int, BodyModel>();
        private readonly List<Entry> _running = new List<Entry>();

        private static string L(string key, params object[] args) => Localizer.Format("#FlightSheet_Panel_" + key, args);

        // ------------------------------------------------------------------ setup

        public void Start()
        {
            DontDestroyOnLoad(this);
            Settings.Load();
            if (!Settings.KerbalismPanel)
            {
                Log.Info("Kerbalism panel: off (setting KerbalismPanel)");
                return;
            }
            try
            {
                var method = AccessTools.Method(typeof(Telemetry), "Render_science", new[] { typeof(Panel), typeof(Vessel), typeof(VesselData) });
                if (method == null)
                {
                    Log.Warning("Kerbalism panel: Telemetry.Render_science(Panel, Vessel, VesselData) not found (Kerbalism changed?) — no section «Orbit science»");
                    return;
                }
                new Harmony("FlightSheet.KerbalismPanel").Patch(method, postfix: new HarmonyMethod(typeof(KerbalismPanel), nameof(RenderSciencePostfix)));
                _instance = this;
                GameEvents.onGameSceneLoadRequested.Add(OnSceneLoad);
                GameEvents.onGameStateLoad.Add(OnGameLoad);
                Log.Info("Kerbalism panel: section «Orbit science» after «Transmission»");
            }
            catch (Exception e)
            {
                Log.Error($"Kerbalism panel: not patched, no section: {e}");
            }
        }

        public void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneLoad);
            GameEvents.onGameStateLoad.Remove(OnGameLoad);
            if (_instance == this)
                _instance = null;
        }

        /// <summary>Vessels and their parts are made anew in each scene: the counts start over.</summary>
        private void OnSceneLoad(GameScenes scene) => Forget();

        private void OnGameLoad(ConfigNode node) => Forget();

        private void Forget()
        {
            _entries.Clear();
            _running.Clear();
            _models.Clear();
        }

        private static void RenderSciencePostfix(Panel p, Vessel v)
        {
            if (_instance == null || _renderFailed || p == null || v == null)
                return;
            try
            {
                _instance.Render(p, v);
            }
            catch (Exception e)
            {
                _renderFailed = true;   // drawn every frame: once in the log, and the panel keeps working without the section
                Log.Error($"Kerbalism panel: section not drawn (off until the game restarts): {e}");
            }
        }

        // ------------------------------------------------------------------ the section

        private sealed class Entry
        {
            public Vessel Vessel;
            public string Name;
            // what the last count was made for
            public int Body = -1;
            public double Pe, Ap, Inc;
            public int Parts;
            // the count
            public IEnumerator<bool> Job;
            public int JobFrames;
            /// <summary>Time of the count over all its frames and its longest step (a step is not split: it is what a frame
            /// can get at worst), ms.</summary>
            public double JobMs, JobMaxStepMs;
            public Result Result;
            public bool Failed;
            public float SeenAt, CheckAt, FinishedAt;
            /// <summary>Science left of every subject the last count saw: a change means data was collected.</summary>
            public double Stamp;
            public readonly List<SubjectData> Subjects = new List<SubjectData>();
            /// <summary>The advice last written to KSP.log (kind, reason, target): a line only when it changes.</summary>
            public string LastLogKey;
            public string PendingLog, PendingLogKey;
        }

        private sealed class Result
        {
            /// <summary>No usable Kerbalism experiment on board works in space (broken, out of samples or without its crew
            /// counts as none — decided by the developer, the TZ «есть эксперимент, который работает в космосе»): no section.</summary>
            public bool NoSpaceExperiments;
            /// <summary>The body the count was made at (a result of another body is not shown while the next count runs).</summary>
            public int Body = -1;
            public Plan Current;
            public List<OrbitOption> Options;
            public double ShipDv = double.NaN, ShipDvUT = double.NaN;
            public AdviceResult Advice;
            /// <summary>The rows were made for the active vessel in flight (a click opens the window, the hint says so).</summary>
            public bool Clickable;
            /// <summary>The vessel's Δv is unknown because the game's count does not see its engines (KSPIE), not because it
            /// was never counted: switching to it would not help.</summary>
            public bool DvNotSeen;
            public readonly List<Row> Rows = new List<Row>();
        }

        private struct Row
        {
            public string Label, Value, Tooltip;
            public bool Click;
        }

        private void Render(Panel p, Vessel v)
        {
            if (v.isEVA || !InSpace(v))
            {
                _entries.Remove(v.id);
                return;
            }
            float now = UnityEngine.Time.unscaledTime;
            if (!_entries.TryGetValue(v.id, out Entry e))
                _entries[v.id] = e = new Entry();
            e.Vessel = v;
            e.Name = v.vesselName;
            e.SeenAt = now;

            if (e.Job == null)
            {
                if (NeedsCount(e, v, now))
                    StartCount(e, v, now);
                else if (e.Result != null && !e.Result.NoSpaceExperiments && now >= e.CheckAt)
                {
                    e.CheckAt = now + CheckEvery;
                    double dv = ShipDv.Get(v, out double ut);
                    if (DvChanged(e.Result.ShipDv, dv))
                    {
                        Advise(e, v, out string key, out string text);
                        LogAdvice(e, key, text, false);
                    }
                    else if (!double.IsNaN(dv))
                        e.Result.ShipDvUT = ut;
                }
            }

            Result r = e.Result;
            if (r != null && r.Body != v.mainBody.flightGlobalsIndex)
                r = null;   // left that body's sphere of influence: «считаю…» until the count for this one is done
            if (r == null)
            {
                if (e.Job == null && !e.Failed)
                    return;
                p.AddSection(L("Title"));
                p.AddContent("<i>" + L(e.Failed ? "Error" : "Counting") + "</i>");
                return;
            }
            if (r.NoSpaceExperiments)
                return;
            // A click opens the flight sheet of the active vessel in flight; its hint says so only there.
            bool clickable = Clickable(v);
            if (r.Advice != null && clickable != r.Clickable)
                Advise(e, v, out _, out _);
            p.AddSection(L("Title"));
            foreach (Row row in r.Rows)
                p.AddContent(row.Label, row.Value, row.Tooltip, row.Click && clickable ? OpenWindow : null);
        }

        private static readonly Action OpenWindow = FlightSheetWindow.OpenFromPanel;

        private static bool Clickable(Vessel v) => HighLogic.LoadedSceneIsFlight && v == FlightGlobals.ActiveVessel;

        /// <summary>The window's «current orbit» (FlightSheetWindow.RecomputeCurrent, state Ok): a closed orbit of a body that is
        /// not the Sun, the periapsis above the atmosphere.</summary>
        private static bool InSpace(Vessel v)
        {
            Vessel.Situations sit = v.situation;
            if (sit != Vessel.Situations.ORBITING && sit != Vessel.Situations.SUB_ORBITAL && sit != Vessel.Situations.ESCAPING)
                return false;
            CelestialBody body = v.mainBody;
            Orbit orbit = v.orbit;
            if (body == null || orbit == null || Lib.IsSun(body) || !(orbit.eccentricity < 1.0) || !(orbit.semiMajorAxis > 0.0))
                return false;
            return orbit.PeA >= (body.atmosphere ? body.atmosphereDepth : 0.0);
        }

        private static int PartCount(Vessel v) =>
            v.loaded ? v.parts.Count : v.protoVessel != null ? v.protoVessel.protoPartSnapshots.Count : 0;

        /// <summary>
        /// Whether to count again (the fields of the entry are those of the last count started):
        /// - nothing counted and nothing failed yet (the first count, or one dropped unfinished) — now;
        /// - another body or another number of parts (docking, decoupling) — now;
        /// - otherwise not sooner than <see cref="MinPause"/> after the last count: the periapsis or apoapsis moved more than
        ///   1 km + 1 % of the orbit's radius, or the inclination more than 0.5°; the science left changed (checked every
        ///   <see cref="CheckEvery"/>; not for a failed count or a vessel without space experiments);
        /// - anyway <see cref="RecountEvery"/> after the last count.
        /// A failed count (only «ошибка расчёта» shown) is tried again on the same triggers, never every frame: its fields were
        /// set when it started.
        /// </summary>
        private bool NeedsCount(Entry e, Vessel v, float now)
        {
            if (e.Result == null && !e.Failed)
                return true;
            if (e.Body != v.mainBody.flightGlobalsIndex || PartCount(v) != e.Parts)
                return true;
            float since = now - e.FinishedAt;
            if (since > RecountEvery)
                return true;
            if (since < MinPause)
                return false;
            Orbit o = v.orbit;
            double r = v.mainBody.Radius;
            if (Math.Abs(o.PeA - e.Pe) > 1000.0 + 0.01 * (r + Math.Abs(e.Pe))
                || Math.Abs(o.ApA - e.Ap) > 1000.0 + 0.01 * (r + Math.Abs(e.Ap))
                || Math.Abs(o.inclination - e.Inc) > 0.5)
                return true;
            if (e.Failed || e.Result == null || e.Result.NoSpaceExperiments || now < e.CheckAt)
                return false;
            return Math.Abs(Stamp(e.Subjects) - e.Stamp) > 0.05;
        }

        private static double Stamp(List<SubjectData> subjects)
        {
            double sum = 0.0;
            foreach (SubjectData s in subjects)
                sum += s.ScienceRemainingToCollect;
            return sum;
        }

        private static bool DvChanged(double was, double now)
        {
            if (double.IsNaN(was) || double.IsNaN(now))
                return double.IsNaN(was) != double.IsNaN(now);
            return Math.Abs(now - was) > Math.Max(1.0, 0.01 * Math.Abs(was));
        }

        private BodyModel Model(CelestialBody body)
        {
            if (_models.TryGetValue(body.flightGlobalsIndex, out BodyModel model))
                return model;
            if (_models.Count >= 4)
                _models.Clear();
            return _models[body.flightGlobalsIndex] = new BodyModel(body);
        }

        // ------------------------------------------------------------------ counting

        /// <summary>The experiments are read now (a pass over the parts; no section at all if none works in space), the plans
        /// later, a few each frame.</summary>
        private void StartCount(Entry e, Vessel v, float now)
        {
            CelestialBody body = v.mainBody;
            Orbit orbit = v.orbit;
            if (e.Result != null && e.Result.Body != body.flightGlobalsIndex)
                e.Result = null;   // «считаю…» rather than the advice for the body left behind
            e.Body = body.flightGlobalsIndex;
            e.Pe = orbit.PeA;
            e.Ap = orbit.ApA;
            e.Inc = orbit.inclination;
            e.Parts = PartCount(v);
            e.CheckAt = now + CheckEvery;
            try
            {
                var exps = new List<ShipExperiment>();
                ShipExperiments.Collect(v, body, exps, new List<UnavailableExperiment>());
                bool space = false;
                foreach (ShipExperiment exp in exps)
                    space |= WorksInSpace(exp.Info);
                if (!space)
                {
                    e.Result = new Result { NoSpaceExperiments = true, Body = e.Body };
                    e.Failed = false;
                    e.FinishedAt = now;
                    return;
                }
                e.Job = Count(e, v, Model(body), exps, orbit).GetEnumerator();
                e.JobFrames = 0;
                e.JobMs = 0.0;
                e.JobMaxStepMs = 0.0;
                _running.Add(e);
            }
            catch (Exception ex)
            {
                Fail(e, ex);
            }
        }

        private static bool WorksInSpace(ExperimentInfo info) =>
            ScienceSituation.InSpaceLow.IsAvailableForExperiment(info) || ScienceSituation.InSpaceHigh.IsAvailableForExperiment(info)
            || ScienceSituation.Space.IsAvailableForExperiment(info) || ScienceSituation.BodyGlobal.IsAvailableForExperiment(info);

        private IEnumerable<bool> Count(Entry e, Vessel v, BodyModel model, List<ShipExperiment> exps, Orbit orbit)
        {
            var result = new Result { Current = Planner.Current(model, orbit, exps) };
            yield return true;
            if (result.Current == null)
            {
                // an escape after all (InSpace saw a closed orbit): no section, not a count again every frame
                e.Result = new Result { NoSpaceExperiments = true, Body = model.Index };
                e.Failed = false;
                e.FinishedAt = UnityEngine.Time.unscaledTime;
                yield break;
            }
            var options = new List<OrbitOption>();
            foreach (bool step in Planner.OptionsSteps(model, exps, orbit, result.Current, options))
                yield return step;
            result.Options = options;
            result.Body = model.Index;
            e.Result = result;
            e.Failed = false;
            e.Subjects.Clear();
            var seen = new HashSet<SubjectData>();
            foreach (SubjectData s in result.Current.Subjects.Keys)
                if (seen.Add(s))
                    e.Subjects.Add(s);
            foreach (OrbitOption o in options)
                foreach (SubjectData s in o.Plan.Subjects.Keys)
                    if (seen.Add(s))
                        e.Subjects.Add(s);
            e.Stamp = Stamp(e.Subjects);
            e.FinishedAt = UnityEngine.Time.unscaledTime;
            Advise(e, v, out e.PendingLogKey, out e.PendingLog);   // logged with the time of the count when it is done
        }

        private float _cleanAt;

        public void Update()
        {
            float now = UnityEngine.Time.unscaledTime;
            if (now >= _cleanAt)
            {
                // vessels the panel has not shown for long: dropped (they are counted anew when shown)
                _cleanAt = now + Unseen;
                List<Guid> drop = null;
                foreach (KeyValuePair<Guid, Entry> pair in _entries)
                    if (now - pair.Value.SeenAt > Unseen * 10f && pair.Value.Job == null)
                        (drop ?? (drop = new List<Guid>())).Add(pair.Key);
                if (drop != null)
                    foreach (Guid id in drop)
                        _entries.Remove(id);
            }
            if (_running.Count == 0)
                return;
            var watch = Stopwatch.StartNew();
            for (int i = _running.Count - 1; i >= 0; i--)
            {
                Entry e = _running[i];
                // A vessel gone (destroyed, the scene changed) or no longer shown: its count stops, and starts anew when the
                // vessel is shown again (Body -1: «another body» for NeedsCount; the last result stays on screen till then).
                if (e.Job == null || e.Vessel == null || now - e.SeenAt > Unseen)
                {
                    if (e.Job != null)
                        e.Body = -1;
                    e.Job = null;
                    _running.RemoveAt(i);
                    continue;
                }
                double start = watch.Elapsed.TotalMilliseconds;
                bool done = false;
                try
                {
                    while (watch.Elapsed.TotalMilliseconds < FrameBudgetMs)
                    {
                        double step = watch.Elapsed.TotalMilliseconds;
                        bool more = e.Job.MoveNext();
                        e.JobMaxStepMs = Math.Max(e.JobMaxStepMs, watch.Elapsed.TotalMilliseconds - step);
                        if (!more)
                        {
                            done = true;
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Fail(e, ex);
                    done = true;
                }
                e.JobFrames++;
                e.JobMs += watch.Elapsed.TotalMilliseconds - start;
                if (done)
                {
                    e.Job = null;
                    _running.RemoveAt(i);
                    LogAdvice(e, e.PendingLogKey, e.PendingLog, true);
                    e.PendingLog = e.PendingLogKey = null;
                }
                if (watch.Elapsed.TotalMilliseconds >= FrameBudgetMs)
                    break;
            }
        }

        /// <summary>A count failed: the section shows only «ошибка расчёта» (no advice of an older count as if it were now),
        /// KSP.log gets the error once per vessel (until a count succeeds), NeedsCount tries again on its triggers.</summary>
        private static void Fail(Entry e, Exception ex)
        {
            e.Job = null;
            e.Result = null;
            e.FinishedAt = UnityEngine.Time.unscaledTime;
            if (!e.Failed)
                Log.Error($"Kerbalism panel: count for {e.Name} failed: {ex}");
            e.Failed = true;
        }

        // ------------------------------------------------------------------ the advice and the rows

        /// <summary>The advice and the rows from the counted plans and the vessel's Δv now. For the log: the summary and its key
        /// (the kind, the reason, the target — not the numbers that move in a burn); both null when nothing is counted.</summary>
        private static void Advise(Entry e, Vessel v, out string key, out string text)
        {
            key = text = null;
            Result r = e.Result;
            if (r == null || r.Current == null || r.Options == null)
                return;
            r.ShipDv = ShipDv.Get(v, out r.ShipDvUT);
            var choices = new List<OrbitChoice>(r.Options.Count);
            foreach (OrbitOption o in r.Options)
                choices.Add(new OrbitChoice(o.NewScience, o.Dv));
            r.Advice = Core.Advice.Choose(choices, Settings.MinGain, Settings.DvReserve, r.ShipDv);
            r.Clickable = Clickable(v);
            r.DvNotSeen = double.IsNaN(r.ShipDv) && ShipDv.NotSeen(v);
            r.Rows.Clear();
            Rows(r, v.loaded);

            var log = new StringBuilder();
            log.Append($"Kerbalism panel: {e.Name} at {v.mainBody.bodyName}: left {r.Current.Science:0.##}, {r.Options.Count} options, " +
                       $"advice {r.Advice.Kind}{(r.Advice.Kind == AdviceKind.No ? " (" + r.Advice.Why + ")" : "")}");
            OrbitOption named = Named(r);
            if (named != null)
                log.Append($" -> {named.Altitude / 1000.0:0.#} km {named.Inclination:0.#}°, +{named.NewScience:0.##}, Δv {named.Dv:0} m/s");
            log.Append($", ship Δv {(double.IsNaN(r.ShipDv) ? "unknown" : r.ShipDv.ToString("0"))}");
            text = log.ToString();
            key = $"{v.mainBody.bodyName} {r.Advice.Kind} {r.Advice.Why}" +
                  (named != null ? $" {named.Altitude / 1000.0:0} {named.Inclination:0}" : "");
        }

        /// <summary>One line in KSP.log when the advice of a vessel changed — its kind, reason or target, not just the numbers
        /// (a burn moves them every count); after a count with its time.</summary>
        private static void LogAdvice(Entry e, string key, string text, bool counted)
        {
            if (key == null || key == e.LastLogKey)
                return;
            e.LastLogKey = key;
            Log.Info(counted ? $"{text}; counted in {e.JobFrames} frames, {e.JobMs:0.#} ms, the longest step {e.JobMaxStepMs:0.#} ms" : text);
        }

        /// <summary>The option the rows name: the advised one, else the cheapest worth it («not enough Δv», «unknown»).</summary>
        private static OrbitOption Named(Result r)
        {
            AdviceResult a = r.Advice;
            int i = a.Kind == AdviceKind.Yes ? a.Chosen : a.Cheapest;
            return i >= 0 && i < r.Options.Count ? r.Options[i] : null;
        }

        private static void Rows(Result r, bool loaded)
        {
            Plan cur = r.Current;
            AdviceResult a = r.Advice;
            OrbitOption named = Named(r);
            double need = named != null ? Core.Advice.WithReserve(named.Dv, Settings.DvReserve) : double.NaN;

            // 1. left on this orbit
            string left;
            if (cur.Science < 0.01)
                left = Localizer.Format("#FlightSheet_None");
            else if (cur.T90 > 0.0 && !double.IsInfinity(cur.T90) && !double.IsNaN(cur.T90))
                left = L("LeftValue", Sci(cur.Science), Lib.HumanReadableDuration(cur.T90));
            else
                left = L("LeftInstant", Sci(cur.Science));
            Add(r, L("Left"), left, CurrentTip(cur));

            // 2–5. the advice
            string tip = AdviceTip(r, named, need, loaded);
            bool click = r.Clickable;
            switch (a.Kind)
            {
                case AdviceKind.Yes:
                    Add(r, L("Change"), L("Yes", Sci(named.NewScience)), tip, click);
                    Add(r, L("Where"), L("WhereValue", Km(named.Altitude), Deg(named.Inclination)), tip, click);
                    Add(r, L("Dv"), L("DvValue", Whole(need), Whole(r.ShipDv)), tip, click);
                    break;
                case AdviceKind.No:
                    Add(r, L("Change"), L("No"), tip, click);
                    if (a.Why == AdviceWhy.NotEnoughDv && named != null)
                        Add(r, L("Dv"), L("DvValue", Whole(need), Whole(r.ShipDv)), tip, click);
                    Add(r, L("Why"), WhyShort(r), tip, click);
                    break;
                default:
                    Add(r, L("Change"), L("Unknown"), tip, click);
                    if (named != null)
                        Add(r, L("Dv"), L("DvNeed", Whole(need)), tip, click);
                    Add(r, L("Why"), L("WhyUnknown"), tip, click);
                    break;
            }
        }

        private static void Add(Result r, string label, string value, string tooltip, bool click = false) =>
            r.Rows.Add(new Row { Label = label, Value = value, Tooltip = tooltip, Click = click });

        private static string WhyShort(Result r)
        {
            switch (r.Advice.Why)
            {
                case AdviceWhy.NoEngines: return L("WhyEngines");
                case AdviceWhy.NotEnoughDv: return L("WhyDv");
                default:
                    return r.Advice.MaxNewScience > 0.005
                        ? L("WhyLittle", Sci(r.Advice.MaxNewScience))
                        : L("WhyNothing");
            }
        }

        /// <summary>Kerbalism's tooltip is centred unless it starts with this.</summary>
        private const string LeftAlign = "<align=left />";

        /// <summary>One step of indent in a tooltip (the game's config trims the spaces of a text, so they are added here).</summary>
        private const string Step = "  ";

        private static string CurrentTip(Plan cur)
        {
            var sb = new StringBuilder(LeftAlign);
            if (cur.Science < 0.01)
            {
                sb.Append(L("TipNothingLeft"));
                return sb.ToString();
            }
            sb.Append(L("TipLeftHead", Sci(cur.Science)));
            foreach (PlanLine line in cur.Lines)
                sb.Append('\n').Append(Step).Append(L("TipLine", line.Exp.Title, Sci(line.Science)));
            if (cur.TAll > 0.0)
                sb.Append("\n\n").Append(L("TipTime", Dur(cur.T90), Dur(cur.TAll)));
            return sb.ToString();
        }

        private static string AdviceTip(Result r, OrbitOption named, double need, bool loaded)
        {
            AdviceResult a = r.Advice;
            var sb = new StringBuilder(LeftAlign);
            switch (a.Kind)
            {
                case AdviceKind.Yes:
                    sb.Append(L("TipGo"));
                    Target(sb, named, r.Current);
                    sb.Append("\n\n").Append(L("TipMove"));
                    sb.Append('\n').Append(Step).Append(L("TipNeed", Whole(need), Whole(Settings.DvReserve)));
                    ShipLine(sb, r, loaded);
                    if (a.Better >= 0 && a.Better < r.Options.Count)
                    {
                        OrbitOption b = r.Options[a.Better];
                        sb.Append("\n\n").Append(L("TipBetter", Km(b.Altitude), Deg(b.Inclination), Sci(b.NewScience),
                            Whole(Core.Advice.WithReserve(b.Dv, Settings.DvReserve))));
                    }
                    break;
                case AdviceKind.No:
                    sb.Append(L("TipNo", WhyLong(r, need)));
                    if (a.Why == AdviceWhy.NotEnoughDv && named != null)
                    {
                        sb.Append("\n\n").Append(L("TipCheapest"));
                        Target(sb, named, r.Current);
                    }
                    break;
                default:
                    // the game's count does not see the engines (KSPIE) — switching to the vessel would not help
                    sb.Append(L("TipUnknown")).Append('\n').Append(L(r.DvNotSeen ? "TipNotSeen" : "TipSwitch"));
                    if (named != null)
                    {
                        sb.Append("\n\n").Append(L("TipCheapest"));
                        Target(sb, named, r.Current);
                        sb.Append('\n').Append(Step).Append(L("TipNeed", Whole(need), Whole(Settings.DvReserve)));
                    }
                    break;
            }

            Plan cur = r.Current;
            if (cur.Science >= 0.01)
            {
                sb.Append("\n\n").Append(cur.T90 > 0.0 && !double.IsNaN(cur.T90) && !double.IsInfinity(cur.T90)
                    ? L("TipCurrent", Sci(cur.Science), Dur(cur.T90))
                    : L("TipCurrentNoTime", Sci(cur.Science)));
                // what the new orbit does not collect: worth taking before the move
                if (a.Kind == AdviceKind.Yes && named != null)
                {
                    var keep = new Dictionary<SubjectData, double>();
                    double sum = 0.0;
                    foreach (KeyValuePair<SubjectData, double> pair in cur.Subjects)
                        if (!named.Plan.Subjects.ContainsKey(pair.Key))
                        {
                            keep[pair.Key] = pair.Value;
                            sum += pair.Value;
                        }
                    if (sum >= 0.05)
                    {
                        sb.Append('\n').Append(L("TipKeep", Sci(sum)));
                        ByExperiment(sb, keep, "TipLine", 1);
                    }
                }
            }
            if (r.Clickable)
                sb.Append("\n\n").Append(L("TipClick"));
            return sb.ToString();
        }

        /// <summary>The target orbit, the new science by experiment and the time to 90 % there.</summary>
        private static void Target(StringBuilder sb, OrbitOption o, Plan current)
        {
            bool sameInc = Math.Abs(o.Inclination - current.Inclination) < 0.05;
            sb.Append('\n').Append(Step).Append(sameInc ? L("TipTargetSame", Km(o.Altitude), Deg(o.Inclination)) : L("TipTarget", Km(o.Altitude), Deg(o.Inclination)));
            if (o.Band != null)
                sb.Append('\n').Append(Step).Append(L("TipBand", Km(o.Band.AltMin), Km(o.Band.AltMax)));
            sb.Append('\n').Append(Step).Append(L("TipNew", Sci(o.NewScience)));
            var fresh = new Dictionary<SubjectData, double>();
            foreach (KeyValuePair<SubjectData, double> pair in o.Plan.Subjects)
                if (!current.Subjects.ContainsKey(pair.Key))
                    fresh[pair.Key] = pair.Value;
            ByExperiment(sb, fresh, "TipNewLine", 2);
            if (o.Plan.T90 > 0.0 && !double.IsNaN(o.Plan.T90) && !double.IsInfinity(o.Plan.T90))
                sb.Append('\n').Append(Step).Append(L("Tip90", Dur(o.Plan.T90)));
        }

        /// <summary>Science of subjects summed by experiment, the most first: a line each, <paramref name="steps"/> steps in.</summary>
        private static void ByExperiment(StringBuilder sb, Dictionary<SubjectData, double> subjects, string key, int steps)
        {
            var byExp = new Dictionary<string, double>();
            foreach (KeyValuePair<SubjectData, double> pair in subjects)
            {
                string title = pair.Key.ExpInfo != null ? pair.Key.ExpInfo.Title : "?";
                byExp[title] = (byExp.TryGetValue(title, out double had) ? had : 0.0) + pair.Value;
            }
            var list = new List<KeyValuePair<string, double>>(byExp);
            list.Sort((x, y) => y.Value.CompareTo(x.Value));
            foreach (KeyValuePair<string, double> pair in list)
            {
                sb.Append('\n');
                for (int i = 0; i < steps; i++)
                    sb.Append(Step);
                sb.Append(L(key, pair.Key, Sci(pair.Value)));
            }
        }

        private static void ShipLine(StringBuilder sb, Result r, bool loaded)
        {
            if (double.IsNaN(r.ShipDv))
                return;
            sb.Append('\n').Append(Step).Append(loaded || double.IsNaN(r.ShipDvUT)
                ? L("TipShip", Whole(r.ShipDv))
                : L("TipShipAt", Whole(r.ShipDv), KSPUtil.PrintDate(r.ShipDvUT, false)));
        }

        private static string WhyLong(Result r, double need)
        {
            switch (r.Advice.Why)
            {
                case AdviceWhy.NoEngines: return L("TipNoEngines");
                case AdviceWhy.NotEnoughDv: return L("TipNoDv", Whole(need), Whole(r.ShipDv));
                default:
                    return r.Advice.MaxNewScience > 0.005
                        ? L("TipNoLittle", Sci(r.Advice.MaxNewScience), Sci(Settings.MinGain))
                        : L("TipNoNothing");
            }
        }

        // ------------------------------------------------------------------ numbers as the panel writes them

        /// <summary>Science with a point, as Kerbalism's own rows («285.4»).</summary>
        private static string Sci(double v) => NumberFormat.Number(v, 1, false) ?? "?";

        private static string Whole(double v) => NumberFormat.Number(v, 0, false) ?? "?";

        private static string Km(double metres)
        {
            double km = metres / 1000.0;
            return NumberFormat.Number(km, km < 10.0 ? 1 : 0, false) ?? "?";
        }

        private static string Deg(double deg) => NumberFormat.Number(deg, 0, false) ?? "?";

        private static string Dur(double seconds) =>
            double.IsNaN(seconds) || double.IsInfinity(seconds) ? "?" : Lib.HumanReadableDuration(seconds);
    }
}
