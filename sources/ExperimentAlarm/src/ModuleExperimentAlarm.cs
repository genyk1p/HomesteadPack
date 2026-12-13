using System;
using System.Collections.Generic;
using KERBALISM;
using KSP.Localization;

namespace ExperimentAlarm
{
    /// <summary>
    /// Added by MM to every part with a Kerbalism Experiment. In flight, one button per experiment module of the part
    /// goes into Kerbalism's "Science" group of the part window, right under the experiment lines. While the experiment
    /// runs, the button sets a stock Alarm Clock alarm (raw alarm linked to the vessel) for the moment the experiment
    /// finishes, with the same countdown Kerbalism shows (Experiment.RunningCountdown). Pressing it again moves the
    /// alarm: an alarm of this vessel with the same title is replaced.
    /// </summary>
    public class ModuleExperimentAlarm : PartModule
    {
        /// <summary>Kerbalism's PAW group of experiment buttons (Experiment.ToggleEvent and others).</summary>
        private const string ScienceGroup = "Science";
        private const string ScienceGroupTitle = "#KERBALISM_Group_Science";

        /// <summary>The alarm goes off this much later than the countdown: the countdown runs a little short in practice,
        /// so an alarm on the exact countdown leaves the experiment unfinished.</summary>
        private const double AlarmMargin = 1.01;

        private readonly List<KeyValuePair<Experiment, BaseEvent>> _buttons = new List<KeyValuePair<Experiment, BaseEvent>>();

        public override void OnStart(StartState state)
        {
            if (!HighLogic.LoadedSceneIsFlight)
                return;
            foreach (PartModule module in part.Modules)
            {
                if (!(module is Experiment experiment))
                    continue;
                var button = new BaseEvent(Events, "ExperimentAlarm" + _buttons.Count, () => SetAlarm(experiment), new KSPEvent
                {
                    guiName = "_",
                    active = false,
                    guiActive = true,
                    guiActiveUnfocused = true,
                    guiActiveUncommand = true,
                    externalToEVAOnly = true,
                    requireFullControl = false,
                    groupName = ScienceGroup,
                    groupDisplayName = ScienceGroupTitle,
                });
                Events.Add(button);
                _buttons.Add(new KeyValuePair<Experiment, BaseEvent>(experiment, button));
            }
        }

        public void Update()
        {
            if (_buttons.Count == 0 || part.PartActionWindow == null)
                return;
            foreach (KeyValuePair<Experiment, BaseEvent> pair in _buttons)
            {
                Experiment experiment = pair.Key;
                BaseEvent button = pair.Value;
                bool show = IsCounting(experiment);
                button.active = show;
                if (show)
                    button.guiName = Localizer.Format(FindAlarm(AlarmTitle(experiment)) != null
                        ? "#ExperimentAlarm_Move" : "#ExperimentAlarm_Set", experiment.ExpInfo.Title);
            }
        }

        /// <summary>Running and collecting: Kerbalism shows a countdown for it.</summary>
        private static bool IsCounting(Experiment experiment)
        {
            return experiment.isEnabled && experiment.enabled && experiment.ExpInfo != null
                && experiment.Status == Experiment.ExpStatus.Running && experiment.Subject != null
                && TimeLeft(experiment) > 0.0;
        }

        /// <summary>Seconds to the end of the experiment, as in Experiment.RunningCountdown.</summary>
        private static double TimeLeft(Experiment experiment)
        {
            double prodFactor = experiment.prodFactor > 0.0 ? experiment.prodFactor : 1.0;
            return Math.Max(1.0 - experiment.Subject.PercentCollectedTotal, 0.0)
                * (experiment.ExpInfo.DataSize / experiment.data_rate) / prodFactor;
        }

        private string AlarmTitle(Experiment experiment)
        {
            return Localizer.Format("#ExperimentAlarm_Title", vessel.GetDisplayName(), experiment.ExpInfo.Title);
        }

        private AlarmTypeBase FindAlarm(string title)
        {
            AlarmClockScenario scenario = AlarmClockScenario.Instance;
            if (scenario == null)
                return null;
            foreach (AlarmTypeBase alarm in scenario.alarms.Values)
                if (alarm.vesselId == vessel.persistentId && alarm.title == title)
                    return alarm;
            return null;
        }

        private void SetAlarm(Experiment experiment)
        {
            if (!IsCounting(experiment))
                return;
            try
            {
                double timeLeft = TimeLeft(experiment) * AlarmMargin;
                string title = AlarmTitle(experiment);
                for (AlarmTypeBase old = FindAlarm(title); old != null; old = FindAlarm(title))
                    AlarmClockScenario.DeleteAlarm(old);

                var alarm = new AlarmTypeRaw
                {
                    title = title,
                    description = Localizer.Format("#ExperimentAlarm_Description",
                        experiment.ExpInfo.Title, vessel.GetDisplayName(), part.partInfo.title,
                        experiment.Subject.SituationTitle,
                        experiment.Subject.ScienceCollectedTotal.ToString("0.0"), experiment.Subject.ScienceMaxValue.ToString("0.0")),
                    ut = Planetarium.GetUniversalTime() + timeLeft,
                    vesselId = vessel.persistentId,
                    vesselName = vessel.GetDisplayName(),
                    linkToVessel = true,
                };
                alarm.actions.warp = AlarmActions.WarpEnum.KillWarp;
                alarm.actions.message = AlarmActions.MessageEnum.Yes;
                if (!AlarmClockScenario.AddAlarm(alarm))
                {
                    ScreenMessages.PostScreenMessage(Localizer.Format("#ExperimentAlarm_Failed"), 5f, ScreenMessageStyle.UPPER_CENTER);
                    return;
                }
                ScreenMessages.PostScreenMessage(Localizer.Format("#ExperimentAlarm_Done", title,
                    KSPUtil.PrintDateDeltaCompact(timeLeft, true, false)), 5f, ScreenMessageStyle.UPPER_CENTER);
                Log.Info($"alarm set: \"{title}\" in {timeLeft:0} s, vessel {vessel.persistentId}");
            }
            catch (Exception e)
            {
                Log.Error($"setting the alarm failed: {e}");
            }
        }
    }
}
