using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Homestead.Hiring;
using UnityEngine;

namespace Homestead.Training
{
    /// <summary>
    /// Kerbal training (roadmap item 18, decisions of the player 2026-11-01).
    /// - A teacher teaches only his own profession, to half his level rounded up but always below his own:
    ///   1★ none, 2★ → 1★, 3★ → 2★, 4★ → 2★, 5★ → 3★.
    /// - Training stars are a base under flight experience, not instead of it: a kerbal trained to 2★ gets
    ///   8 XP from training plus everything he earns flying, Kerbin included (see TrainingExperiencePatch).
    /// - Every new star N costs fee × N (fee 60 000 by default) and takes N half-years of the game calendar.
    /// </summary>
    public static class TrainingRules
    {
        public const string ZONE_KSC = "KSC";

        /// <summary>Career log entry type prefix: "HomesteadTraining2" = trained to 2★.</summary>
        public const string ENTRY_PREFIX = "HomesteadTraining";

        /// <summary>Target of the training entries. Not a body, so stock experience ignores them.</summary>
        public const string ENTRY_TARGET = "Homestead";

        private static readonly float[] StockThresholds = { 2f, 8f, 16f, 32f, 64f };

        /// <summary>XP needed for a level: 1★ 2, 2★ 8, 3★ 16, 4★ 32, 5★ 64.</summary>
        public static float Threshold(int level)
        {
            if (level <= 0)
                return 0f;
            try
            {
                // Stock returns the XP needed to reach level + 1.
                return KerbalRoster.GetExperienceLevelRequirement(level - 1);
            }
            catch
            {
                return StockThresholds[Math.Min(level, StockThresholds.Length) - 1];
            }
        }

        /// <summary>Highest level a teacher of this level can train to (0 = cannot teach).</summary>
        public static int Cap(int teacherLevel)
        {
            if (teacherLevel < 2)
                return 0;
            return (teacherLevel + 1) / 2;
        }

        /// <summary>Level the kerbal has been trained to (0 if never), from his logs.</summary>
        public static int TrainedLevel(ProtoCrewMember kerbal)
        {
            return Math.Max(TrainedLevel(kerbal?.careerLog), TrainedLevel(kerbal?.flightLog));
        }

        private static int TrainedLevel(FlightLog log)
        {
            if (log == null)
                return 0;
            var best = 0;
            foreach (FlightLog.Entry entry in log.Entries)
            {
                if (entry.type == null || !entry.type.StartsWith(ENTRY_PREFIX))
                    continue;
                if (int.TryParse(entry.type.Substring(ENTRY_PREFIX.Length), out var level) && level > best)
                    best = level;
            }
            return best;
        }

        public static double HalfYear => KSPUtil.dateTimeFormatter.Year / 2d;

        public static int Fee => HiringOptions.TrainingFeeValue;

        /// <summary>Cost of training from one trained level to another: fee × N for every new star N.</summary>
        public static int Cost(int from, int to)
        {
            var cost = 0;
            for (var n = from + 1; n <= to; n++)
                cost += Fee * n;
            return cost;
        }

        /// <summary>Duration in seconds: N half-years for every new star N.</summary>
        public static double Duration(int from, int to)
        {
            var halfYears = 0;
            for (var n = from + 1; n <= to; n++)
                halfYears += n;
            return halfYears * HalfYear;
        }

        /// <summary>Gives the kerbal the training entry and recalculates his level.</summary>
        public static void GrantTrainedLevel(ProtoCrewMember kerbal, int level)
        {
            kerbal.careerLog.AddEntry(new FlightLog.Entry(kerbal.careerLog.Flight, ENTRY_PREFIX + level, ENTRY_TARGET));
            Recalculate(kerbal);
        }

        public static void Recalculate(ProtoCrewMember kerbal)
        {
            kerbal.experience = kerbal.CalculateExperiencePoints(HighLogic.CurrentGame);
            kerbal.experienceLevel = KerbalRoster.CalculateExperienceLevel(kerbal.experience);
        }

        public static ProtoCrewMember Find(string name)
        {
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster == null || string.IsNullOrEmpty(name))
                return null;
            return roster.Crew.FirstOrDefault(k => k.name == name);
        }

        /// <summary>Kerbal at the space center, free to be given a job: available and not on another assignment.</summary>
        public static bool IsFree(ProtoCrewMember kerbal)
        {
            return kerbal != null
                && kerbal.type == ProtoCrewMember.KerbalType.Crew
                && kerbal.rosterStatus == ProtoCrewMember.RosterStatus.Available
                && !kerbal.inactive;
        }

        #region Retirement (finance module)
        /// <summary>
        /// UT of the kerbal's retirement (the finance module's crew book, ФН30; todo/finance-module-tz.md, Ф-7), or null when
        /// the finance module is off or does not know the kerbal. Until 0.5.0 it was read from Bureaucracy by reflection.
        /// </summary>
        public static double? RetirementDate(string kerbalName)
        {
            if (!Finance.Finances.Enabled) return null;
            var r = Finance.FinanceScenario.Instance?.Crew.Get(kerbalName);
            return r != null && r.RetireAt > 0 ? r.RetireAt : (double?)null;
        }
        #endregion
    }
}
