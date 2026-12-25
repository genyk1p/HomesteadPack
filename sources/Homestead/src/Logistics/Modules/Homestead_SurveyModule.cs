using System;
using System.Collections.Generic;
using Homestead.Construction.Core;
using Homestead.Surveys;
using Homestead.Surveys.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead
{
    /// <summary>
    /// «Обследовать биом» on the stock surface scanner (Patches/StockTweaks.cfg). Since Homestead 0.8.116 the survey takes time
    /// and power, as a Kerbalism experiment (todo/survey-timed-tz.md, п. 1–7): the press checks what the one-press survey
    /// checked and starts it; it runs <see cref="surveyHours"/> of game time drawing <see cref="surveyEcRate"/> EC a second,
    /// stands while there is no EC, keeps what it did when the player stops it, is broken off when the vessel leaves its place;
    /// with Kerbalism it runs in the background and under warp as well; at its end the checks again and what the press did
    /// before (Surveys/BiomeSurvey). Its state is saved in the module's fields (an unloaded part's — in its snapshot).
    /// </summary>
    [KSPModule("Surveyor")]
    public class Homestead_SurveyModule : Homestead_DepotModule
    {
        protected override bool Founds => false;

        private static string SURVEY_GUI_NAME = "#LOC_Homestead_SURVEY_GUI_NAME"; // "Survey biome.";

        /// <summary>п. 1: game hours a survey takes (the part's config; TweakScale does not know this field).</summary>
        [KSPField] public double surveyHours = 120;
        /// <summary>п. 1: EC a second the survey draws while it runs.</summary>
        [KSPField] public double surveyEcRate = 0.1;

        /// <summary>«» — none, «run», «stop» (SurveyRules.Word).</summary>
        [KSPField(isPersistant = true)] public string surveyState = "";
        /// <summary>Game seconds counted so far.</summary>
        [KSPField(isPersistant = true)] public double surveyDone;
        /// <summary>The place it started at: the body, orbit or surface, the surface spot (degrees).</summary>
        [KSPField(isPersistant = true)] public string surveyBody = "";
        [KSPField(isPersistant = true)] public bool surveyOrbit;
        [KSPField(isPersistant = true)] public double surveyLat;
        [KSPField(isPersistant = true)] public double surveyLon;

        [KSPField(guiActive = false, guiName = "#LOC_Homestead_Survey_Status")]
        public string surveyStatus = "";

        /// <summary>The step asked by this loaded part (BrigadeEnergy: credited at the next step if the EC was there).</summary>
        readonly BrigadeStep _step = new BrigadeStep();
        /// <summary>The place this frame said «paused» (off the ground): the window says why it stands.</summary>
        SurveyPlaceCheck _place = SurveyPlaceCheck.Here;
        float _nextUi;
        /// <summary>The last loaded step failed (KSP.log): the window says so instead of «идёт».</summary>
        bool _failed;
        /// <summary>When this part started (real time): a survey not yet stepped right after a load is not «not stepped».</summary>
        float _startedAt;
        bool _notSteppedLogged;
        const float StepGraceS = 5;
        const float UiEvery = 0.5f;

        double TotalS => SurveyRules.Seconds(surveyHours);

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        // ------------------------------------------------------------------ the buttons

        protected override void ConnectToDepot()
        {
            // A broken scanner (science instrument failures, Ships/ScienceFailures.cs) hides this button, but an action
            // group still runs a switched-off module.
            if (Ships.ScienceFailures.HeldOff(this))
            {
                ScreenMessages.PostScreenMessage(Localizer.Format("#LOC_Homestead_Repair_NoSurvey", part.partInfo?.title ?? ""),
                    6f, ScreenMessageStyle.UPPER_CENTER);
                return;
            }
            var r = SurveyRecord.Of(this);
            double total = TotalS;
            if (!(total > 0) || !(surveyEcRate > 0))
            {
                Debug.LogError(BiomeSurvey.Log + $"{part.partInfo?.name}: surveyHours {surveyHours}, surveyEcRate {surveyEcRate} — " +
                               "both must be above 0; no survey");
                DisplayMessage(Localizer.Format("#LOC_Homestead_Survey_BadConfig"));
                return;
            }
            if (r.State == SurveyState.Running)
            {
                DisplayMessage(Localizer.Format("#LOC_Homestead_Survey_AlreadyRunning", SurveyRules.Percent(r.DoneS, total)));
                return;
            }
            string note = null;
            var refusal = BiomeSurvey.Refusal(vessel, out string biome, out _, out bool surveyed, out _)
                          ?? BiomeSurvey.StartRefusal(vessel, part.flightID, biome, surveyed, out note);
            if (refusal != null)
            {
                DisplayMessage(refusal);
                return;
            }
            if (r.State == SurveyState.Stopped && r.DoneS > 0 && BiomeSurvey.PlaceOf(vessel, r) != SurveyPlaceCheck.Moved)
            {
                r.State = SurveyState.Running;
                r.To(this);
                Debug.Log(BiomeSurvey.Log + $"{vessel.vesselName}: survey of {vessel.mainBody.name}:{biome} goes on at {r.DoneS:F0} s");
                DisplayMessage(Localizer.Format("#LOC_Homestead_Survey_Resumed", SurveyRules.Percent(r.DoneS, total)));
            }
            else
            {
                r.Clear();
                r.State = SurveyState.Running;
                BiomeSurvey.TakePlace(vessel, r);
                r.To(this);
                Debug.Log(BiomeSurvey.Log + $"{vessel.vesselName}: survey of {vessel.mainBody.name}:{biome} started, " +
                          $"{(r.Orbit ? "orbit" : $"surface {r.Lat:F5}, {r.Lon:F5}")}, {total:F0} s at {surveyEcRate} EC/s");
                DisplayMessage(Localizer.Format("#LOC_Homestead_Survey_Started", biome, Num(surveyHours), Num(surveyEcRate)));
            }
            // п. 8.4, 8.7 а: a repeat for the file only; the private drive full (the base is founded all the same)
            if (note != null)
                DisplayMessage(note);
            _step.PendingS = 0;
            // an idle survey takes no steps (the module's step returns at once): its first step comes after this press, so the
            // window waits for it as after a load instead of saying «Kerbalism не ведёт»
            _startedAt = Time.unscaledTime;
            Refresh();
        }

        [KSPEvent(guiActive = true, guiName = "#LOC_Homestead_Survey_Stop", active = false)]
        public void StopSurvey()
        {
            var r = SurveyRecord.Of(this);
            if (r.State != SurveyState.Running) return;
            r.State = SurveyState.Stopped;
            r.To(this);
            Debug.Log(BiomeSurvey.Log + $"{vessel?.vesselName}: survey stopped by the player at {r.DoneS:F0} s");
            DisplayMessage(Localizer.Format("#LOC_Homestead_Survey_StoppedMsg", SurveyRules.Percent(r.DoneS, TotalS)));
            Refresh();
        }

        [KSPAction("#LOC_Homestead_Survey_Stop")]
        public void StopSurveyAction(KSPActionParam param) => StopSurvey();

        // ------------------------------------------------------------------ Kerbalism (as the brigades: ResourceUpdate, BackgroundUpdate, PlannerUpdate)

        /// <summary>The name Kerbalism shows for the survey's rate.</summary>
        static string Broker => Localizer.Format("#LOC_Homestead_Survey_Broker");

        /// <summary>Kerbalism, a loaded vessel, each of its steps (found by name; the step is TimeWarp.fixedDeltaTime). Nothing may
        /// escape: Kerbalism's loop has no try/catch.</summary>
        public string ResourceUpdate(Dictionary<string, double> availableResources, List<KeyValuePair<string, double>> resourceChangeRequest)
        {
            try
            {
                if (part != null && vessel != null && HighLogic.LoadedSceneIsFlight)
                {
                    Step(availableResources, resourceChangeRequest, TimeWarp.fixedDeltaTime);
                    _failed = false;
                }
            }
            catch (Exception e)
            {
                _failed = true;
                BiomeSurvey.LogOnce("the loaded step", vessel?.vesselName, e);
            }
            return Broker;
        }

        void Step(IDictionary<string, double> available, List<KeyValuePair<string, double>> requests, double elapsed)
        {
            var r = SurveyRecord.Of(this);
            if (r.State == SurveyState.Idle) return;
            BiomeSurvey.ForgetBackground(part.persistentId);
            var after = BiomeSurvey.Step(vessel, r, _step, TotalS, surveyEcRate, Working, available, requests, elapsed, out _place);
            r.To(this);
            Done(after);
        }

        void Done(BiomeSurvey.After after)
        {
            if (after == BiomeSurvey.After.Moved)
            {
                Debug.Log(BiomeSurvey.Log + $"{vessel.vesselName}: the vessel left the survey's place — broken off");
                BiomeSurvey.TellMoved(vessel);
            }
            else if (after == BiomeSurvey.After.Finish)
                BiomeSurvey.Finish(vessel, part.flightID);
        }

        /// <summary>The scanner works: not switched off by a broken node (Ships/ScienceFailures) or by anything else.</summary>
        bool Working => isEnabled && !Ships.ScienceFailures.HeldOff(this);

        /// <summary>Kerbalism, an unloaded vessel, each background step (static, found by name; only KSP's types, so no
        /// reference to Kerbalism): the survey's state is read from the part's snapshot and written back, its numbers are the
        /// prefab's. A switched-off module (a broken scanner) stands.</summary>
        // ReSharper disable once UnusedMember.Global - called by Kerbalism through reflection
        public static string BackgroundUpdate(Vessel v, ProtoPartSnapshot part_snapshot, ProtoPartModuleSnapshot module_snapshot,
            PartModule proto_part_module, Part proto_part, Dictionary<string, double> availableResources,
            List<KeyValuePair<string, double>> resourceChangeRequest, double elapsed_s)
        {
            try
            {
                if (v == null || part_snapshot == null || module_snapshot == null || !(proto_part_module is Homestead_SurveyModule numbers))
                    return Broker;
                var r = SurveyRecord.Of(module_snapshot);
                if (r.State == SurveyState.Idle) return Broker;
                var before = SurveyRecord.Of(module_snapshot);
                bool working = Ships.ScienceFailures.GetBool(module_snapshot, "isEnabled", true);
                var after = BiomeSurvey.Step(v, r, BiomeSurvey.BackgroundStep(part_snapshot.persistentId), SurveyRules.Seconds(numbers.surveyHours),
                    numbers.surveyEcRate, working, availableResources, resourceChangeRequest, elapsed_s, out _);
                if (!r.SameAs(before))
                    r.To(module_snapshot);
                if (after == BiomeSurvey.After.Moved)
                {
                    Debug.Log(BiomeSurvey.Log + $"{v.vesselName} (unloaded): the vessel left the survey's place — broken off");
                    BiomeSurvey.TellMoved(v);
                }
                else if (after == BiomeSurvey.After.Finish)
                    BiomeSurvey.Finish(v, part_snapshot.flightID);
            }
            catch (Exception e)
            {
                BiomeSurvey.LogOnce("the background step", v?.vesselName, e);
            }
            return Broker;
        }

        /// <summary>Kerbalism's planner in the VAB: the survey's EC while it runs (п. 5, as the experiments').</summary>
        public string PlannerUpdate(List<KeyValuePair<string, double>> resourceChangeRequest, CelestialBody body, Dictionary<string, double> environment)
        {
            try
            {
                if (surveyEcRate > 0)
                    resourceChangeRequest.Add(new KeyValuePair<string, double>("ElectricCharge", -surveyEcRate));
            }
            catch (Exception e)
            {
                BiomeSurvey.LogOnce("the planner", "the editor's vessel", e);
            }
            return Broker;
        }

        /// <summary>Without Kerbalism: a loaded vessel's survey takes its EC the stock way each physics frame.</summary>
        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || part == null || vessel == null || Homestead.Construction.Brigades.KerbalismHere) return;
            try
            {
                var r = SurveyRecord.Of(this);
                if (r.State == SurveyState.Idle) return;
                var after = BiomeSurvey.StockStep(this, r, _step, TotalS, Working, TimeWarp.fixedDeltaTime, out _place);
                r.To(this);
                _failed = false;
                Done(after);
            }
            catch (Exception e)
            {
                _failed = true;
                BiomeSurvey.LogOnce("the stock step", vessel?.vesselName, e);
            }
        }

        // ------------------------------------------------------------------ the part's window

        protected override void Update()
        {
            base.Update();
            if (!HighLogic.LoadedSceneIsFlight || Time.unscaledTime < _nextUi) return;
            _nextUi = Time.unscaledTime + UiEvery;
            Refresh();
        }

        /// <summary>
        /// The buttons and the status line: «Обследовать биом» while none runs (a stopped one goes on with it), «Остановить
        /// обзор» while one runs; the status — how much is done, how long is left, why it stands. A stopped survey whose vessel
        /// has left its place is broken off here as well (the steps do it too, but without Kerbalism a stopped survey has none).
        /// </summary>
        void Refresh()
        {
            try
            {
                var r = SurveyRecord.Of(this);
                if (r.State == SurveyState.Stopped && vessel != null && BiomeSurvey.PlaceOf(vessel, r) == SurveyPlaceCheck.Moved)
                {
                    r.Clear();
                    r.To(this);
                    Done(BiomeSurvey.After.Moved);
                }
                bool running = r.State == SurveyState.Running;
                Events["ConnectToDepotEvent"].active = !running;
                Events[nameof(StopSurvey)].active = running;
                // п. 8.8: no survey running — the line says the vessel carries an untransmitted survey file (lost with the vessel)
                string aboard = null;
                if (r.State == SurveyState.Idle && vessel != null)
                {
                    var files = SurveyScience.FilesOnBoard(vessel);
                    if (files.Count > 0) aboard = Localizer.Format("#LOC_Homestead_Survey_StatusFileAboard", string.Join(", ", files.ToArray()));
                }
                Fields[nameof(surveyStatus)].guiActive = r.State != SurveyState.Idle || aboard != null;
                surveyStatus = aboard ?? StatusText(r);
            }
            catch (Exception e)
            {
                surveyStatus = "?";
                Events["ConnectToDepotEvent"].active = true;
                Events[nameof(StopSurvey)].active = true;
                BiomeSurvey.LogOnce("the part's window", vessel?.vesselName, e);
            }
        }

        string StatusText(SurveyRecord r)
        {
            double total = TotalS;
            int pct = SurveyRules.Percent(r.DoneS, total);
            string left = Span(SurveyRules.LeftS(r.DoneS, total));
            switch (r.State)
            {
                case SurveyState.Idle:
                    return "";
                case SurveyState.Stopped:
                    return Localizer.Format("#LOC_Homestead_Survey_StatusStopped", pct);
            }
            if (_failed || !(total > 0) || !(surveyEcRate > 0))
                return Localizer.Format("#LOC_Homestead_Survey_StatusError", pct);
            if (Homestead.Construction.Brigades.KerbalismHere && Time.unscaledTime - _startedAt > StepGraceS &&
                !BiomeSurvey.Stepped(_step, Planetarium.GetUniversalTime()))
            {
                if (!_notSteppedLogged)
                {
                    _notSteppedLogged = true;
                    Debug.LogWarning(BiomeSurvey.Log + $"{vessel?.vesselName}: Kerbalism does not step this vessel (its type: " +
                                     $"{vessel?.vesselType}) — the survey stands");
                }
                return Localizer.Format("#LOC_Homestead_Survey_StatusNotStepped", pct);
            }
            if (_place == SurveyPlaceCheck.Paused)
                return Localizer.Format(r.Orbit ? "#LOC_Homestead_Survey_StatusBand" : "#LOC_Homestead_Survey_StatusOffGround", pct);
            if (_step.Starved && _step.LackEc)
                return Localizer.Format("#LOC_Homestead_Survey_StatusNoPower", pct, left);
            return Localizer.Format("#LOC_Homestead_Survey_StatusRunning", pct, left);
        }

        /// <summary>«72 ч» from an hour (whole hours), else «35 мин».</summary>
        static string Span(double seconds)
        {
            if (seconds >= 3600)
                return Localizer.Format("#LOC_Homestead_Survey_Hours", Homestead.UI.Core.NumberFormat.Whole(Math.Ceiling(seconds / 3600), Ru));
            return Localizer.Format("#LOC_Homestead_Survey_Minutes", Homestead.UI.Core.NumberFormat.Whole(Math.Max(1, Math.Ceiling(seconds / 60)), Ru));
        }

        /// <summary>A config number as written: «120», «0,1», «0,25».</summary>
        static string Num(double v)
        {
            int decimals = v == Math.Round(v) ? 0 : v * 10 == Math.Round(v * 10) ? 1 : 2;
            return Homestead.UI.Core.NumberFormat.Number(v, decimals, Ru);
        }

        public override string GetInfo()
        {
            // HsText: Localizer.Format with arguments would collapse the items' indents
            return Homestead.UI.HsText.Format("#LOC_Homestead_Survey_Info", Localizer.Format(PartInfo), Num(surveyHours), Num(surveyEcRate),
                Homestead.UI.Core.NumberFormat.Whole(surveyEcRate * SurveyRules.Seconds(surveyHours), Ru)) + FileInfo();
        }

        /// <summary>п. 8.10: «наука — файлом N МБ на диск детали, места на M файла» — the file from the experiment's definition
        /// (baseValue × dataScale, Surveys/SurveyExperiment.cfg), the room from the part's private drive (Kerbalism HardDrive);
        /// empty without them (no Kerbalism: the survey gives no file).</summary>
        string FileInfo()
        {
            try
            {
                PartModule drive = null;
                foreach (PartModule m in part.Modules)
                    if (m != null && m.moduleName == "HardDrive") drive = m;
                if (drive == null) return "";
                double room = drive.Fields.GetValue<double>("dataCapacity");
                double file = 0;
                foreach (var n in GameDatabase.Instance.GetConfigNodes("EXPERIMENT_DEFINITION"))
                {
                    if (n.GetValue("id") != SurveyScience.ExperimentId) continue;
                    double baseValue = 0, dataScale = 0;
                    if (n.TryGetValue("baseValue", ref baseValue) && n.TryGetValue("dataScale", ref dataScale)) file = baseValue * dataScale;
                }
                if (!(file > 0) || !(room > 0)) return "";
                return Homestead.UI.HsText.Format("#LOC_Homestead_Survey_InfoFile", Num(file),
                    Homestead.UI.Core.NumberFormat.Whole(Math.Floor(room / file + 1e-9), Ru));
            }
            catch (Exception e)
            {
                BiomeSurvey.LogOnce("the part's info", part?.partInfo?.name, e);
                return "";
            }
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            if (!SurveyRules.TryParse(surveyState, out _))
            {
                Debug.LogError(BiomeSurvey.Log + $"{part?.partInfo?.name}: surveyState «{surveyState}» is not a survey state — none runs");
                surveyState = SurveyRules.IdleWord;
            }
            surveyDone = SurveyRules.CleanDone(surveyDone, out bool bad);
            if (bad)
                Debug.LogError(BiomeSurvey.Log + $"{part?.partInfo?.name}: surveyDone in the save is not a number of seconds — 0");
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);

            if (Localizer.TryGetStringByTag("#LOC_Homestead_SURVEY_GUI_NAME", out string surveyGuiName))
            {
                SURVEY_GUI_NAME = surveyGuiName;
            }
            Events["ConnectToDepotEvent"].guiName = SURVEY_GUI_NAME;
            Actions["ConnectToDepotAction"].guiName = SURVEY_GUI_NAME;
            _startedAt = Time.unscaledTime;
            if (HighLogic.LoadedSceneIsFlight && part != null)
                BiomeSurvey.ForgetBackground(part.persistentId);
        }
    }
}
