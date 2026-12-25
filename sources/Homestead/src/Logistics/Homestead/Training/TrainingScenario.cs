using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Homestead;

namespace Homestead.Training
{
    public class TrainingTeacher
    {
        public string Zone;
        public string Name;
        public string Trait;
    }

    public class TrainingCourse
    {
        public string Zone;
        public string Student;
        public string Teacher;
        public string Trait;
        public int From;
        public int To;
        public double Start;
        public double End;
        public int Cost;

        /// <summary>A course at a base (TrainingScenario.Bases.cs): its zone is «body:biome» of the depot, the space center's is KSC.</summary>
        public bool AtBase => Zone != TrainingRules.ZONE_KSC;
        public string Body => Zone.Substring(0, Math.Max(0, Zone.IndexOf(':')));
        public string Biome => Zone.Substring(Zone.IndexOf(':') + 1);
        /// <summary>At a base only: the star learnt now and when it is; the pupil, the teacher is a resident (else a guest: a resident's name may be a guest's too); his real star after the whole course, counted once at its beginning (Cr2-3); the steps a day of the
        /// depot's streams it holds, the academy's place too.</summary>
        public int Step, EndLevel;
        public double StepEnd;
        public bool Resident, TeacherResident;
        public Dictionary<string, int> Booked;
    }

    /// <summary>
    /// Teachers and courses of every training zone: the space center, "KSC", here; the bases with an academy — TrainingScenario.Bases.cs. The center's teachers and students
    /// are "on assignment": stock inactive flag, so they cannot be put into a vessel. A teacher stays until removed;
    /// a student comes back on his own when the course ends (inactiveTimeEnd = end of the course).
    /// </summary>
    [KSPScenario(ScenarioCreationOptions.AddToAllGames,
        GameScenes.SPACECENTER, GameScenes.FLIGHT, GameScenes.TRACKSTATION, GameScenes.EDITOR)]
    public partial class TrainingScenario : ScenarioModule
    {
        public static TrainingScenario Instance { get; private set; }

        public readonly List<TrainingTeacher> Teachers = new List<TrainingTeacher>();
        public readonly List<TrainingCourse> Courses = new List<TrainingCourse>();

        private double _nextCheck;

        public override void OnAwake()
        {
            base.OnAwake();
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        #region Persistence
        public override void OnLoad(ConfigNode node)
        {
            Teachers.Clear();
            Courses.Clear();
            ClearBases();
            foreach (var t in node.GetNodes("TEACHER"))
            {
                Teachers.Add(new TrainingTeacher
                {
                    Zone = t.GetValue("zone") ?? TrainingRules.ZONE_KSC,
                    Name = t.GetValue("name"),
                    Trait = t.GetValue("trait"),
                });
            }
            foreach (var c in node.GetNodes("COURSE"))
            {
                var course = new TrainingCourse
                {
                    Zone = c.GetValue("zone") ?? TrainingRules.ZONE_KSC,
                    Student = c.GetValue("student"),
                    Teacher = c.GetValue("teacher"),
                    Trait = c.GetValue("trait"),
                };
                if (course.AtBase)
                {
                    if (LoadBase(c, course)) Courses.Add(course);
                    continue;
                }
                int.TryParse(c.GetValue("from"), out course.From);
                int.TryParse(c.GetValue("to"), out course.To);
                double.TryParse(c.GetValue("start"), out course.Start);
                double.TryParse(c.GetValue("end"), out course.End);
                int.TryParse(c.GetValue("cost"), out course.Cost);
                Courses.Add(course);
            }

            // Kerbals were loaded (and their experience calculated) before this scenario: count the training
            // stars again in case the patch could not see them then.
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (roster != null)
            {
                foreach (var kerbal in roster.Crew)
                {
                    if (TrainingRules.TrainedLevel(kerbal) > 0)
                        TrainingRules.Recalculate(kerbal);
                }
            }
        }

        public override void OnSave(ConfigNode node)
        {
            foreach (var t in Teachers)
            {
                var n = node.AddNode("TEACHER");
                n.AddValue("zone", t.Zone);
                n.AddValue("name", t.Name);
                n.AddValue("trait", t.Trait);
            }
            foreach (var c in Courses)
            {
                var n = node.AddNode("COURSE");
                n.AddValue("zone", c.Zone);
                n.AddValue("student", c.Student);
                n.AddValue("teacher", c.Teacher);
                n.AddValue("trait", c.Trait);
                n.AddValue("from", c.From);
                n.AddValue("to", c.To);
                n.AddValue("start", c.Start.ToString("R", Inv));
                n.AddValue("end", c.End.ToString("R", Inv));
                n.AddValue("cost", c.Cost);
                if (c.AtBase) SaveBase(n, c);
            }
            foreach (var n in _unread) node.AddNode("COURSE", n.CreateCopy());
        }
        #endregion

        #region Queries
        public TrainingTeacher TeacherFor(string zone, string trait)
        {
            return Teachers.FirstOrDefault(t => t.Zone == zone && t.Trait == trait);
        }

        public bool IsTeacher(string name) => Teachers.Any(t => t.Name == name);

        /// <summary>The space center's course of the teacher, of the student (a base's — <see cref="BusyAt"/>).</summary>
        public TrainingCourse CourseOfTeacher(string teacher) => Courses.FirstOrDefault(c => !c.AtBase && c.Teacher == teacher);

        public TrainingCourse CourseOfStudent(string student) => Courses.FirstOrDefault(c => !c.AtBase && c.Student == student);
        #endregion

        #region Commands
        /// <summary>Makes a kerbal the teacher of his profession in the zone. Null if done, else why not.</summary>
        public string AssignTeacher(string zone, ProtoCrewMember kerbal)
        {
            if (!TrainingRules.IsFree(kerbal))
                return Loc.T("#LOC_Homestead_Training_NotFree", kerbal?.displayName);
            if (TrainingRules.Cap(kerbal.experienceLevel) < 1)
                return Loc.T("#LOC_Homestead_Training_TooLowToTeach", kerbal.displayName);
            var existing = TeacherFor(zone, kerbal.trait);
            if (existing != null)
                return Loc.T("#LOC_Homestead_Training_HasTeacher", existing.Name);

            Teachers.Add(new TrainingTeacher { Zone = zone, Name = kerbal.name, Trait = kerbal.trait });
            KeepOnAssignment(kerbal);
            Debug.Log($"[Homestead] training: {kerbal.name} ({kerbal.trait} {kerbal.experienceLevel}*) is a teacher at {zone}");
            return null;
        }

        /// <summary>
        /// A teacher is "on assignment" until removed. The stock inactive flag needs an end date: 100 game years
        /// ahead, renewed while ticking (double.MaxValue would break the date shown in the Astronaut Complex).
        /// </summary>
        private static void KeepOnAssignment(ProtoCrewMember kerbal)
        {
            var now = Planetarium.GetUniversalTime();
            if (!kerbal.inactive || kerbal.inactiveTimeEnd < now + KSPUtil.dateTimeFormatter.Year * 50)
            {
                kerbal.inactiveTimeEnd = now + KSPUtil.dateTimeFormatter.Year * 100;
                kerbal.inactive = true;
            }
        }

        public string RemoveTeacher(TrainingTeacher teacher)
        {
            if (CourseOfTeacher(teacher.Name) != null)
                return Loc.T("#LOC_Homestead_Training_TeacherBusy", teacher.Name);
            Teachers.Remove(teacher);
            var kerbal = TrainingRules.Find(teacher.Name);
            if (kerbal != null)
            {
                kerbal.inactive = false;
                kerbal.inactiveTimeEnd = 0;
            }
            Debug.Log($"[Homestead] training: {teacher.Name} is no longer a teacher");
            return null;
        }

        /// <summary>Why the course cannot start, or null if it can.</summary>
        public string CheckCourse(TrainingTeacher teacher, ProtoCrewMember student, int to)
        {
            var teacherKerbal = TrainingRules.Find(teacher.Name);
            if (teacherKerbal == null)
                return Loc.T("#LOC_Homestead_Training_TeacherGone", teacher.Name);
            if (CourseOfTeacher(teacher.Name) != null)
                return Loc.T("#LOC_Homestead_Training_TeacherBusy", teacher.Name);
            if (!TrainingRules.IsFree(student) || IsTeacher(student.name))
                return Loc.T("#LOC_Homestead_Training_NotFree", student?.displayName);
            if (student.trait != teacher.Trait)
                return Loc.T("#LOC_Homestead_Training_WrongTrait", student.displayName);
            var from = TrainingRules.TrainedLevel(student);
            var cap = TrainingRules.Cap(teacherKerbal.experienceLevel);
            if (to <= from || to > cap)
                return Loc.T("#LOC_Homestead_Training_OverCap", teacherKerbal.displayName, cap);

            var cost = TrainingRules.Cost(from, to);
            if (HighLogic.CurrentGame.Mode == Game.Modes.CAREER && Funding.Instance != null && Funding.Instance.Funds < cost)
                return Loc.T("#LOC_Homestead_Training_NoFunds", HomesteadUnits.Format(cost));

            var end = Planetarium.GetUniversalTime() + TrainingRules.Duration(from, to);
            var teacherRetires = TrainingRules.RetirementDate(teacher.Name);
            if (teacherRetires.HasValue && teacherRetires.Value < end)
                return Loc.T("#LOC_Homestead_Training_TeacherRetires", teacherKerbal.displayName, KSPUtil.PrintDate(teacherRetires.Value, false));
            var studentRetires = TrainingRules.RetirementDate(student.name);
            if (studentRetires.HasValue && studentRetires.Value < end)
                return Loc.T("#LOC_Homestead_Training_StudentRetires", student.displayName, KSPUtil.PrintDate(studentRetires.Value, false));
            return null;
        }

        public string StartCourse(TrainingTeacher teacher, ProtoCrewMember student, int to)
        {
            var problem = CheckCourse(teacher, student, to);
            if (problem != null)
                return problem;

            var from = TrainingRules.TrainedLevel(student);
            var cost = TrainingRules.Cost(from, to);
            var now = Planetarium.GetUniversalTime();
            var course = new TrainingCourse
            {
                Zone = teacher.Zone,
                Student = student.name,
                Teacher = teacher.Name,
                Trait = teacher.Trait,
                From = from,
                To = to,
                Start = now,
                End = now + TrainingRules.Duration(from, to),
                Cost = cost,
            };
            if (HighLogic.CurrentGame.Mode == Game.Modes.CAREER && Funding.Instance != null && cost > 0)
                Funding.Instance.AddFunds(-cost, TransactionReasons.CrewRecruited);
            Courses.Add(course);
            Autopause.Autopauses.Changed = true;
            student.inactiveTimeEnd = course.End;
            student.inactive = true;
            Debug.Log($"[Homestead] training: {student.name} trains with {teacher.Name} {from}* -> {to}*, cost {cost}, ends at UT {course.End:F0}");
            return null;
        }
        #endregion

        #region Ticking
        private void Update()
        {
            // Not in the editor: after «Revert to VAB» the game is back at the launch, but its clock still shows the last minute of the flight (FinanceScenario.Now) — the courses would end ahead of time.
            if (HighLogic.CurrentGame == null || HighLogic.LoadedSceneIsEditor)
                return;
            var now = Planetarium.GetUniversalTime();
            if (now < _nextCheck)
                return;
            _nextCheck = now + 1d;
            Tick(now);
        }

        private void Tick(double now)
        {
            // Finished courses
            foreach (var course in Courses.Where(c => !c.AtBase && c.End <= now).ToList())
            {
                Courses.Remove(course);
                var student = TrainingRules.Find(course.Student);
                if (student == null)
                {
                    Debug.Log($"[Homestead] training: {course.Student} left the roster before the course ended");
                    continue;
                }
                if (TrainingRules.TrainedLevel(student) < course.To)
                    TrainingRules.GrantTrainedLevel(student, course.To);
                student.inactive = false;
                student.inactiveTimeEnd = 0;
                Stop(course.Zone, Loc.T("#LOC_Homestead_Training_Finished", student.displayName, course.To, student.experienceLevel));
                Debug.Log($"[Homestead] training: {student.name} finished, trained {course.To}*, level now {student.experienceLevel}*");
            }

            TickBases(now);

            // Teachers who left the roster (retired, quit): the teaching post is free again.
            foreach (var teacher in Teachers.ToList())
            {
                var kerbal = TrainingRules.Find(teacher.Name);
                if (kerbal == null
                    || kerbal.rosterStatus == ProtoCrewMember.RosterStatus.Dead
                    || kerbal.rosterStatus == ProtoCrewMember.RosterStatus.Missing)
                {
                    Teachers.Remove(teacher);
                    ScreenMessages.PostScreenMessage(Loc.T("#LOC_Homestead_Training_TeacherLeft", teacher.Name), 8f);
                    Debug.Log($"[Homestead] training: teacher {teacher.Name} left the roster");
                }
                else
                {
                    KeepOnAssignment(kerbal);
                }
            }
        }
        #endregion
    }
}
