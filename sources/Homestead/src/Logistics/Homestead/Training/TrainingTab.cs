using System.Linq;
using UnityEngine;
using Homestead;

namespace Homestead.Training
{
    /// <summary>
    /// "Training" tab of the Homestead window at the space center: who teaches what, who is training, how long is left,
    /// and buttons to assign teachers and start courses.
    /// </summary>
    public class TrainingTab
    {
        private const string ZONE = TrainingRules.ZONE_KSC;
        private Vector2 _scroll = Vector2.zero;
        private bool _showTeacherCandidates;
        private string _message = string.Empty;

        public void Draw()
        {
            var scenario = TrainingScenario.Instance;
            var roster = HighLogic.CurrentGame?.CrewRoster;
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Width(680), GUILayout.Height(760));
            GUILayout.BeginVertical();

            if (scenario == null || roster == null)
            {
                GUILayout.Label(Loc.T("#LOC_Homestead_Training_NotAvailable"), UIHelper.whiteLabelStyle);
                GUILayout.EndVertical();
                GUILayout.EndScrollView();
                return;
            }

            GUILayout.Label(Loc.T("#LOC_Homestead_Training_Rules",
                HomesteadUnits.Format(TrainingRules.Fee), KSPUtil.PrintDateDeltaCompact(TrainingRules.HalfYear, false, false)),
                UIHelper.whiteLabelStyle);
            if (!string.IsNullOrEmpty(_message))
                GUILayout.Label(_message, UIHelper.yellowLabelStyle);

            DrawTeachers(scenario, roster);
            GUILayout.Space(10);
            DrawCourses(scenario);
            GUILayout.Space(10);
            DrawNewCourses(scenario, roster);

            GUILayout.EndVertical();
            GUILayout.EndScrollView();
        }

        private void DrawTeachers(TrainingScenario scenario, KerbalRoster roster)
        {
            GUILayout.Label(Loc.T("#LOC_Homestead_Training_TeachersHeader"), UIHelper.labelStyle);
            var teachers = scenario.Teachers.Where(t => t.Zone == ZONE).OrderBy(t => t.Trait).ToList();
            if (teachers.Count < 1)
                GUILayout.Label(Loc.T("#LOC_Homestead_Training_NoTeachers"), UIHelper.whiteLabelStyle);

            foreach (var teacher in teachers)
            {
                var kerbal = TrainingRules.Find(teacher.Name);
                if (kerbal == null)
                    continue;
                var course = scenario.CourseOfTeacher(teacher.Name);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{kerbal.displayName} — {kerbal.experienceTrait.Title} {kerbal.experienceLevel}*", UIHelper.whiteLabelStyle, GUILayout.Width(260));
                GUILayout.Label(Loc.T("#LOC_Homestead_Training_TeachesTo", TrainingRules.Cap(kerbal.experienceLevel)), UIHelper.yellowLabelStyle, GUILayout.Width(110));
                GUILayout.Label(Retirement(teacher.Name), UIHelper.yellowLabelStyle, GUILayout.Width(150));
                if (course != null)
                {
                    GUILayout.Label(Loc.T("#LOC_Homestead_Training_Busy"), UIHelper.yellowLabelStyle, GUILayout.Width(110));
                }
                else if (GUILayout.Button(Loc.T("#LOC_Homestead_Training_Remove"), UIHelper.buttonStyle, GUILayout.Width(110)))
                {
                    _message = scenario.RemoveTeacher(teacher) ?? Loc.T("#LOC_Homestead_Training_Removed", kerbal.displayName);
                }
                GUILayout.EndHorizontal();
            }

            if (GUILayout.Button(_showTeacherCandidates
                    ? Loc.T("#LOC_Homestead_Training_HideCandidates")
                    : Loc.T("#LOC_Homestead_Training_AssignTeacher"),
                UIHelper.buttonStyle, GUILayout.Width(250)))
            {
                _showTeacherCandidates = !_showTeacherCandidates;
            }
            if (!_showTeacherCandidates)
                return;

            var candidates = roster.Crew
                .Where(k => TrainingRules.IsFree(k)
                    && TrainingRules.Cap(k.experienceLevel) >= 1
                    && scenario.TeacherFor(ZONE, k.trait) == null)
                .OrderBy(k => k.trait).ThenByDescending(k => k.experienceLevel)
                .ToList();
            if (candidates.Count < 1)
                GUILayout.Label(Loc.T("#LOC_Homestead_Training_NoCandidates"), UIHelper.whiteLabelStyle);
            foreach (var kerbal in candidates)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{kerbal.displayName} — {kerbal.experienceTrait.Title} {kerbal.experienceLevel}*", UIHelper.whiteLabelStyle, GUILayout.Width(260));
                GUILayout.Label(Loc.T("#LOC_Homestead_Training_TeachesTo", TrainingRules.Cap(kerbal.experienceLevel)), UIHelper.yellowLabelStyle, GUILayout.Width(110));
                GUILayout.Label(Retirement(kerbal.name), UIHelper.yellowLabelStyle, GUILayout.Width(150));
                if (GUILayout.Button(Loc.T("#LOC_Homestead_Training_Assign"), UIHelper.buttonStyle, GUILayout.Width(110)))
                {
                    _message = scenario.AssignTeacher(ZONE, kerbal) ?? Loc.T("#LOC_Homestead_Training_Assigned", kerbal.displayName);
                    _showTeacherCandidates = false;
                }
                GUILayout.EndHorizontal();
            }
        }

        private void DrawCourses(TrainingScenario scenario)
        {
            GUILayout.Label(Loc.T("#LOC_Homestead_Training_CoursesHeader"), UIHelper.labelStyle);
            var courses = scenario.Courses.Where(c => c.Zone == ZONE).OrderBy(c => c.End).ToList();
            if (courses.Count < 1)
                GUILayout.Label(Loc.T("#LOC_Homestead_Training_NoCourses"), UIHelper.whiteLabelStyle);
            var now = Planetarium.GetUniversalTime();
            foreach (var course in courses)
            {
                var student = TrainingRules.Find(course.Student);
                var teacher = TrainingRules.Find(course.Teacher);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{student?.displayName ?? course.Student} — {student?.experienceTrait.Title ?? course.Trait}", UIHelper.whiteLabelStyle, GUILayout.Width(260));
                GUILayout.Label($"{course.From}* → {course.To}*", UIHelper.yellowLabelStyle, GUILayout.Width(70));
                GUILayout.Label(Loc.T("#LOC_Homestead_Training_Teacher", teacher?.displayName ?? course.Teacher), UIHelper.whiteLabelStyle, GUILayout.Width(170));
                GUILayout.Label(Loc.T("#LOC_Homestead_Training_Left",
                    KSPUtil.PrintDateDeltaCompact(System.Math.Max(0, course.End - now), false, false),
                    KSPUtil.PrintDate(course.End, false)), UIHelper.yellowLabelStyle);
                GUILayout.EndHorizontal();
            }
        }

        private void DrawNewCourses(TrainingScenario scenario, KerbalRoster roster)
        {
            GUILayout.Label(Loc.T("#LOC_Homestead_Training_NewHeader"), UIHelper.labelStyle);
            var freeTeachers = scenario.Teachers
                .Where(t => t.Zone == ZONE && scenario.CourseOfTeacher(t.Name) == null)
                .OrderBy(t => t.Trait)
                .ToList();
            if (freeTeachers.Count < 1)
            {
                GUILayout.Label(Loc.T("#LOC_Homestead_Training_NoFreeTeachers"), UIHelper.whiteLabelStyle);
                return;
            }

            foreach (var teacher in freeTeachers)
            {
                var teacherKerbal = TrainingRules.Find(teacher.Name);
                if (teacherKerbal == null)
                    continue;
                var cap = TrainingRules.Cap(teacherKerbal.experienceLevel);
                GUILayout.Label(Loc.T("#LOC_Homestead_Training_StudentsOf", teacherKerbal.displayName, teacherKerbal.experienceTrait.Title, cap), UIHelper.whiteLabelStyle);

                var students = roster.Crew
                    .Where(k => k.trait == teacher.Trait
                        && TrainingRules.IsFree(k)
                        && !scenario.IsTeacher(k.name)
                        && TrainingRules.TrainedLevel(k) < cap)
                    .OrderBy(k => k.experienceLevel)
                    .ToList();
                if (students.Count < 1)
                {
                    GUILayout.Label("   " + Loc.T("#LOC_Homestead_Training_NoStudents"), UIHelper.yellowLabelStyle);
                    continue;
                }
                foreach (var student in students)
                {
                    var from = TrainingRules.TrainedLevel(student);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("   " + Loc.T("#LOC_Homestead_Training_StudentLine", student.displayName, student.experienceLevel, from),
                        UIHelper.whiteLabelStyle, GUILayout.Width(260));
                    for (var to = from + 1; to <= cap; to++)
                    {
                        var label = Loc.T("#LOC_Homestead_Training_ToLevel", to,
                            HomesteadUnits.Format(TrainingRules.Cost(from, to)),
                            KSPUtil.PrintDateDeltaCompact(TrainingRules.Duration(from, to), false, false));
                        if (GUILayout.Button(label, UIHelper.buttonStyle, GUILayout.Width(200)))
                        {
                            var problem = scenario.StartCourse(teacher, student, to);
                            _message = problem ?? Loc.T("#LOC_Homestead_Training_Started", student.displayName, to);
                        }
                    }
                    GUILayout.EndHorizontal();
                }
            }
        }

        private static string Retirement(string kerbalName)
        {
            var date = TrainingRules.RetirementDate(kerbalName);
            if (!date.HasValue)
                return string.Empty;
            var left = date.Value - Planetarium.GetUniversalTime();
            return Loc.T("#LOC_Homestead_Training_Retires", KSPUtil.PrintDateDeltaCompact(System.Math.Max(0, left), false, false));
        }
    }
}
