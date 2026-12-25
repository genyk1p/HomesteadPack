using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Autopause.Core;
using Homestead.Messages;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Autopause
{
    /// <summary>
    /// The difficulty settings' page «Homestead: автопаузы» (todo/autopause-tz.md): a switch for every event that stops the time
    /// warp, and the days before payday of the money warning. The finance window's «Настройки» change the same values; they are
    /// kept in the save with the game's settings. Career and science games (field trials are in both; in a science game the
    /// finance rows have nothing to stop).
    /// </summary>
    public class AutopauseParameters : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("#LOC_Homestead_Auto_ShipBuilt", toolTip = "#LOC_Homestead_Auto_ShipBuilt_Tip", autoPersistance = true)]
        public bool ShipBuilt = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Auto_RolledOut", toolTip = "#LOC_Homestead_Auto_RolledOut_Tip", autoPersistance = true)]
        public bool RolledOut = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Auto_BuildingBuilt", toolTip = "#LOC_Homestead_Auto_BuildingBuilt_Tip", autoPersistance = true)]
        public bool BuildingBuilt = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Auto_Payday", toolTip = "#LOC_Homestead_Auto_Payday_Tip", autoPersistance = true)]
        public bool Payday = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Auto_ScienceNode", toolTip = "#LOC_Homestead_Auto_ScienceNode_Tip", autoPersistance = true)]
        public bool ScienceNode = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Auto_DeptIdle", toolTip = "#LOC_Homestead_Auto_DeptIdle_Tip", autoPersistance = true)]
        public bool DeptIdle = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Auto_MoneyShort", toolTip = "#LOC_Homestead_Auto_MoneyShort_Tip", autoPersistance = true)]
        public bool MoneyShort = true;

        [GameParameters.CustomIntParameterUI("#LOC_Homestead_Auto_MoneyDays", toolTip = "#LOC_Homestead_Auto_MoneyDays_Tip", autoPersistance = true,
            minValue = MinDays, maxValue = MaxDays, stepSize = 1)]
        public int MoneyDays = DefaultDays;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Auto_Retired", toolTip = "#LOC_Homestead_Auto_Retired_Tip", autoPersistance = true)]
        public bool Retired = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Auto_TrialPassed", toolTip = "#LOC_Homestead_Auto_TrialPassed_Tip", autoPersistance = true)]
        public bool TrialPassed = true;

        [GameParameters.CustomParameterUI("#LOC_Homestead_Auto_CourseDone", toolTip = "#LOC_Homestead_Auto_CourseDone_Tip", autoPersistance = true)]
        public bool CourseDone = true;

        /// <summary>How many times faster than the stock alarm clock the warp comes down before an event (WarpLimit.MaxIndex).</summary>
        [GameParameters.CustomIntParameterUI("#LOC_Homestead_Auto_WarpFaster", toolTip = "#LOC_Homestead_Auto_WarpFaster_Tip", autoPersistance = true,
            minValue = MinFaster, maxValue = MaxFaster, stepSize = 1)]
        public int WarpFaster = DefaultFaster;

        public const int MinDays = 1, MaxDays = 15, DefaultDays = 3;
        public const int MinFaster = 1, MaxFaster = 5, DefaultFaster = 3;

        public override string Section => "HomesteadAutopause";   // its own page: «Homestead» has three groups already
        public override string DisplaySection => "#LOC_Homestead_Auto_Section";
        public override string Title => Localizer.Format("#LOC_Homestead_Auto_Title");
        public override int SectionOrder => 1;
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.CAREER | GameParameters.GameMode.SCIENCE;
        public override bool HasPresets => false;

        public bool Get(AutopauseKind k)
        {
            switch (k)
            {
                case AutopauseKind.ShipBuilt: return ShipBuilt;
                case AutopauseKind.BuildingBuilt: return BuildingBuilt;
                case AutopauseKind.RolledOut: return RolledOut;
                case AutopauseKind.Payday: return Payday;
                case AutopauseKind.ScienceNode: return ScienceNode;
                case AutopauseKind.DeptIdle: return DeptIdle;
                case AutopauseKind.MoneyShort: return MoneyShort;
                case AutopauseKind.Retired: return Retired;
                case AutopauseKind.TrialPassed: return TrialPassed;
                case AutopauseKind.CourseDone: return CourseDone;
                default: return true;
            }
        }

        public void Set(AutopauseKind k, bool on)
        {
            switch (k)
            {
                case AutopauseKind.ShipBuilt: ShipBuilt = on; break;
                case AutopauseKind.BuildingBuilt: BuildingBuilt = on; break;
                case AutopauseKind.RolledOut: RolledOut = on; break;
                case AutopauseKind.Payday: Payday = on; break;
                case AutopauseKind.ScienceNode: ScienceNode = on; break;
                case AutopauseKind.DeptIdle: DeptIdle = on; break;
                case AutopauseKind.MoneyShort: MoneyShort = on; break;
                case AutopauseKind.Retired: Retired = on; break;
                case AutopauseKind.TrialPassed: TrialPassed = on; break;
                case AutopauseKind.CourseDone: CourseDone = on; break;
            }
        }
    }

    /// <summary>
    /// The autopauses (todo/autopause-tz.md): the code of an event calls <see cref="Event"/> instead of posting its own screen
    /// message; at the end of the frame <see cref="AutopauseDriver"/> posts one message with every event of the frame (upper
    /// centre: the window «Сообщения» keeps it too) and, when the switch of one of them is on, stops the time warp. Ahead of
    /// an event the driver brings the warp down as the stock alarm clock does, so a high warp does not jump over it: the
    /// times come from <see cref="Homestead.Finance.FinanceScenario.NextAutopause"/> (field trials cannot be foreseen and stop
    /// when they happen).
    /// </summary>
    public static class Autopauses
    {
        static readonly AutopauseBatch batch = new AutopauseBatch();

        public static AutopauseParameters Settings => HighLogic.CurrentGame?.Parameters?.CustomParams<AutopauseParameters>();

        /// <summary>Does the event stop the warp (its switch); on when the settings are not there (no game).</summary>
        public static bool Stops(AutopauseKind k) => Settings?.Get(k) ?? true;

        public static void Set(AutopauseKind k, bool on)
        {
            var s = Settings;
            if (s == null) return;
            s.Set(k, on);
            Changed = true;
        }

        public static int MoneyDays
        {
            get => Math.Max(AutopauseParameters.MinDays, Math.Min(AutopauseParameters.MaxDays, Settings?.MoneyDays ?? AutopauseParameters.DefaultDays));
            set
            {
                var s = Settings;
                if (s == null) return;
                s.MoneyDays = Math.Max(AutopauseParameters.MinDays, Math.Min(AutopauseParameters.MaxDays, value));
                Changed = true;
            }
        }

        /// <summary>«Faster by N» of the warp-down before an event (1 — the stock pace). AlarmWarpGuard reads it by reflection
        /// each frame near an alarm (todo/alarm-warp-guard-pace-tz.md): keep the full name, static, int.</summary>
        public static int WarpFaster
        {
            get => Math.Max(AutopauseParameters.MinFaster, Math.Min(AutopauseParameters.MaxFaster, Settings?.WarpFaster ?? AutopauseParameters.DefaultFaster));
            set
            {
                var s = Settings;
                if (s == null) return;
                s.WarpFaster = Math.Max(AutopauseParameters.MinFaster, Math.Min(AutopauseParameters.MaxFaster, value));
            }
        }

        /// <summary>Something the forecast reads changed (a switch, an event, a queue, a sum, new science, a building level):
        /// the driver foresees the next event again in this frame, not at its next round a quarter of a second later (at
        /// ×100 000 that is half a day of game time). Set by <see cref="Set"/>, <see cref="MoneyDays"/>, <see cref="Event"/> and
        /// the finance module's changes (FinanceScenario: the ship list and queue, sums, science, building queue, settings).</summary>
        public static bool Changed;

        /// <summary>An event happened: its message (what and where to look) and, by its switch, a stop of the warp — at the
        /// end of this frame, together with the frame's other events.</summary>
        public static void Event(AutopauseKind kind, string text)
        {
            batch.Add(kind, text);
            Changed = true;
        }

        /// <summary>The frame's events: one message, one stop. Returns whether there were any.</summary>
        internal static bool Flush()
        {
            if (!batch.Any) return false;
            batch.Take(SafeStops, out bool stop, out string message, out var kinds);
            // a ship is being measured for a node (Д8): the stop would end its measurement — the message comes, the measurement
            // stops the warp itself when it is done, in minutes
            if (Acceptance.AcceptanceRun.Measuring) stop = false;
            bool warping = TimeWarp.fetch != null && TimeWarp.CurrentRateIndex > 0;
            // The text into the log first: whatever fails below, what happened is on record.
            Debug.Log($"[Homestead] autopause: {string.Join(", ", kinds.Select(k => k.ToString()).ToArray())} at UT " +
                      $"{Planetarium.GetUniversalTime():F0}{(warping ? stop ? ", time warp stopped" : Acceptance.AcceptanceRun.Measuring ? ", time warp kept (a ship is measured)" : ", time warp kept (switch off)" : "")}: " +
                      message.Replace("\n", " | "));
            // the career log (item 14 of todo/dev-next-2026-11-15.md): whether the player was told and the time warp stopped
            int rate = TimeWarp.fetch != null ? TimeWarp.CurrentRateIndex : 0;
            Diagnostics.CareerEvents.Fire("autopause", () => Diagnostics.CareerEvents.F("kinds", kinds.Select(k => (object)k.ToString()).ToList(),
                "stop", stop, "warping", warping, "warp_index", rate, "message", message));
            if (stop && warping)
            {
                try
                {
                    TimeWarp.fetch.CancelAutoWarp();
                    TimeWarp.SetRate(0, true);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] autopause: the time warp was not stopped: {e}");
                }
            }
            if (message.Length > 0)
            {
                MessageHub.NeverHide = true;
                try
                {
                    ScreenMessages.PostScreenMessage(message, AutopauseBatch.Duration(message), ScreenMessageStyle.UPPER_CENTER);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] autopause: the message was not shown: {e}");
                }
                finally
                {
                    MessageHub.NeverHide = false;
                }
            }
            return true;
        }

        static bool SafeStops(AutopauseKind k)
        {
            try
            {
                return Stops(k);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] autopause: the switch of {k} is not read, the warp stops: {e}");
                return true;
            }
        }
    }

    /// <summary>
    /// Every game scene: the end-of-frame message and stop of <see cref="Autopauses"/> (in the editor too — there is no warp
    /// there, only the message), and, in the scenes with a clock (Space Center, flight with its map view, tracking station),
    /// the warp coming down ahead of the next foreseen event (the stock alarm clock's rule, <see cref="WarpLimit"/>). Only
    /// lowers the warp, never raises it; only the high («on rails») warp — a physics warp is four times at most and stops in
    /// the event's own frame.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.AllGameScenes, false)]
    public class AutopauseDriver : MonoBehaviour
    {
        const float ForeseeEverySeconds = 0.25f;
        double nextUT = double.PositiveInfinity;
        float foreseenAt = -100;
        bool wasWarping, failed;

        void LateUpdate()
        {
            bool fired = false;
            try
            {
                fired = Autopauses.Flush();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] autopause: the events of this frame were not shown: {e}");
            }
            if (failed || !HighLogic.LoadedSceneIsGame || HighLogic.LoadedSceneIsEditor) return;
            try
            {
                Limit(fired);
            }
            catch (Exception e)
            {
                failed = true;   // a broken forecast must not throw every frame; the events themselves still stop the warp
                Debug.LogError($"[Homestead] autopause: the warp is no longer brought down ahead of events in this scene: {e}");
            }
        }

        void Limit(bool fired)
        {
            var tw = TimeWarp.fetch;
            bool warping = tw != null && TimeWarp.WarpMode == TimeWarp.Modes.HIGH && TimeWarp.CurrentRateIndex > 0
                && !Acceptance.AcceptanceRun.Measuring;
            bool started = warping && !wasWarping;
            wasWarping = warping;
            if (!warping) return;
            if (fired || started || Autopauses.Changed || Time.realtimeSinceStartup - foreseenAt > ForeseeEverySeconds)
            {
                Autopauses.Changed = false;
                foreseenAt = Time.realtimeSinceStartup;
                nextUT = Homestead.Finance.FinanceScenario.Instance?.NextAutopause(Planetarium.GetUniversalTime()) ?? double.PositiveInfinity;
            }
            double left = nextUT - Planetarium.GetUniversalTime();
            if (!(left > 0)) return;   // due or passed: the event stops the warp itself when it comes
            int index = WarpLimit.MaxIndex(tw.warpRates, TimeWarp.CurrentRateIndex, left, Autopauses.WarpFaster);
            if (index < TimeWarp.CurrentRateIndex)
            {
                tw.CancelAutoWarp();
                TimeWarp.SetRate(index, true);
            }
        }
    }
}
