using System;

namespace RelayFormation
{
    /// <summary>
    /// The alarms before the burns: in the stock alarm clock; when another mod switched it off (StockAlarmClockDisabler
    /// destroys its scenario, for those who play with Kerbal Alarm Clock) — in Kerbal Alarm Clock.
    /// </summary>
    internal static class Alarms
    {
        public enum Clock
        {
            /// <summary>Nowhere to set an alarm.</summary>
            None,
            Stock,
            Kerbal,
        }

        /// <summary>What became of the alarms of a plan.</summary>
        public struct Tally
        {
            /// <summary>Alarms in the clock.</summary>
            public int Set;
            /// <summary>Alarms the clock did not take, or with no clock to take them.</summary>
            public int Failed;
            /// <summary>Alarms in the clock that ring at once: the burn starts sooner than the alarm's lead.</summary>
            public int Late;

            public void Add(Tally t)
            {
                Set += t.Set;
                Failed += t.Failed;
                Late += t.Late;
            }
        }

        static bool StockRuns => AlarmClockScenario.Instance != null;

        public static Clock Current => StockRuns ? Clock.Stock : KerbalAlarmClock.Running ? Clock.Kerbal : Clock.None;

        /// <summary>Why no alarm can be set now, the key of the text for the player; null — alarms can be set.</summary>
        public static string Obstacle => Current != Clock.None ? null : KerbalAlarmClock.Installed ? "AlarmsKerbalOff" : "AlarmsNoClock";

        /// <summary>Sets an alarm of a vessel that stops the time warp and shows a message; its id goes into <paramref name="w"/>.</summary>
        /// <param name="ut">When it rings, s.</param>
        /// <param name="nodeUt">The time of the maneuver node it is for, s.</param>
        public static bool Set(Vessel v, string title, string notes, double ut, double nodeUt, FormationScenario.Written w)
        {
            try
            {
                switch (Current)
                {
                    case Clock.Stock:
                        var alarm = new AlarmTypeRaw
                        {
                            title = title,
                            description = notes,
                            ut = ut,
                            vesselId = v.persistentId,
                            vesselName = v.GetDisplayName(),
                            linkToVessel = true,
                        };
                        alarm.actions.warp = AlarmActions.WarpEnum.KillWarp;
                        alarm.actions.message = AlarmActions.MessageEnum.Yes;
                        if (!AlarmClockScenario.AddAlarm(alarm)) break;
                        w.Alarms.Add(alarm.Id);
                        return true;
                    case Clock.Kerbal:
                        string id = KerbalAlarmClock.Add(title, notes, ut, nodeUt - ut, v.id);
                        if (id == null) break;
                        w.KerbalAlarms.Add(id);
                        return true;
                }
                Log.Warning($"alarm «{title}» not set ({Current})");
            }
            catch (Exception e)
            {
                // the nodes are on the vessel already: the plan goes on without this alarm
                Log.Warning($"alarm «{title}» not set ({Current}): {e}");
            }
            return false;
        }

        /// <summary>Deletes the alarms this mod set for a vessel. Those of a clock that does not run now are remembered: its
        /// mod may come back with them.</summary>
        public static void Clear(FormationScenario.Written w)
        {
            if (StockRuns)
            {
                foreach (uint id in w.Alarms)
                    if (AlarmClockScenario.Instance.alarms.ContainsKey(id))
                        AlarmClockScenario.DeleteAlarm(id);
                w.Alarms.Clear();
            }
            if (KerbalAlarmClock.Running)
            {
                foreach (string id in w.KerbalAlarms) KerbalAlarmClock.Delete(id);
                w.KerbalAlarms.Clear();
            }
        }

        /// <summary>How many alarms of a vessel belong to a clock that does not run now (<see cref="Clear"/> could not delete them).</summary>
        public static int Kept(FormationScenario.Written w) =>
            (StockRuns ? 0 : w.Alarms.Count) + (KerbalAlarmClock.Running ? 0 : w.KerbalAlarms.Count);
    }
}
