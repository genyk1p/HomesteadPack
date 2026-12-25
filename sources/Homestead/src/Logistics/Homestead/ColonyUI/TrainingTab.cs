using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Homestead.Training;
using Homestead.UI;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Обучение» of the colonies window: the place on top — the space center (in its scene, this file) or a base with an academy (TrainingTab.Bases.cs). The space center: the
    /// rules (a star's price and time), the teachers of the Space Center — the level each teaches to, when he retires, «Снять»
    /// (or «ведёт занятия» while a course runs) — and «Назначить учителя...» with the free kerbals who may teach a profession with no
    /// teacher yet; the courses running (who, from and to which star, the teacher, the time left and its end); and for each free
    /// teacher the kerbals he may teach, with a button for each level up to his cap (its price and time). The answer of the last
    /// button is the Wheat line under the rules. Rebuilt when who teaches, studies or may study changes; the times are written in place.
    /// </summary>
    public partial class TrainingTab : ColonyTab
    {
        const string Zone = TrainingRules.ZONE_KSC;
        // a course's row: the teacher's name keeps about 150 (250 for the student left it 80 and «учитель: ...»)
        const float CourseNameWidth = 200, CourseLeftWidth = 220;
        const float NameWidth = 250, CapWidth = 100, RetireWidth = 150, ButtonWidth = 150, LevelsWidth = 80, LevelButtonWidth = 190,
            StudentIndent = 16;

        TextMeshProUGUI rules, message, none;
        RectTransform content;
        bool showCandidates;
        string signature;
        readonly List<Action> refreshers = new List<Action>();
        /// <summary>What the tab shows (MCP): the lines of every refresh, and those written at the last rebuild only.</summary>
        readonly List<string> state = new List<string>(), built = new List<string>();

        public override string Id => "training";
        public override string Name => Loc.T("#LOC_Homestead_Training_Tab");

        static string T(string key, params object[] args) => Loc.T("#LOC_Homestead_Training_" + key, args);

        public override void Build(Transform body)
        {
            var t = Section(body);
            BuildPlace(t);
            rules = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            message = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Wheat);
            HsUi.Show(message, false);
            none = HsUi.Text(t, T("NotAvailable"), HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Show(none, false);
            content = (RectTransform)HsUi.Vertical(t, "training", 0).transform;
            HsUi.Layout(content, -1, -1, 1);
        }

        void Say(string text)
        {
            HsUi.Set(message, text ?? "");
            HsUi.Show(message, !string.IsNullOrEmpty(text));
            signature = null;   // the button changed who teaches or studies: rebuild now
        }

        static string Kerbal(ProtoCrewMember k) => $"{k.displayName} — {k.experienceTrait.Title} {k.experienceLevel}*";

        static string Retirement(string kerbalName)
        {
            var date = TrainingRules.RetirementDate(kerbalName);
            if (!date.HasValue) return "";
            return T("Retires", KSPUtil.PrintDateDeltaCompact(Math.Max(0, date.Value - Planetarium.GetUniversalTime()), false, false));
        }

        public override bool Refresh()
        {
            state.Clear();
            var scenario = TrainingScenario.Instance;
            var roster = HighLogic.CurrentGame?.CrewRoster;
            bool off = scenario == null || roster == null;
            string zone = off ? null : Place();
            off |= zone == null;
            HsUi.Set(none, scenario == null || roster == null ? T("NotAvailable") : C("NoPlacesTip"));
            bool changed = false;
            if (none.gameObject.activeSelf != off)
            {
                HsUi.Show(none, off);
                HsUi.Show(rules, !off);
                HsUi.Show(content, !off);
                changed = true;
            }
            if (off)
            {
                state.Add("none: " + none.text);
                return changed;
            }
            state.Add("place: " + zone);
            if (zone != Zone) return RefreshBase(scenario, zone) || changed;
            HsUi.Set(rules, HsText.Format("#LOC_Homestead_Training_Rules",
                HomesteadUnits.Format(TrainingRules.Fee), KSPUtil.PrintDateDeltaCompact(TrainingRules.HalfYear, false, false)));
            if (message.gameObject.activeSelf) state.Add("message: " + message.text);

            var teachers = scenario.Teachers.Where(x => x.Zone == Zone).OrderBy(x => x.Trait).ToList();
            var candidates = showCandidates
                ? roster.Crew.Where(k => TrainingRules.IsFree(k) && TrainingRules.Cap(k.experienceLevel) >= 1 && scenario.TeacherFor(Zone, k.trait) == null)
                    .OrderBy(k => k.trait).ThenByDescending(k => k.experienceLevel).ToList()
                : new List<ProtoCrewMember>();
            var courses = scenario.Courses.Where(c => c.Zone == Zone).OrderBy(c => c.End).ToList();
            var free = teachers.Where(x => scenario.CourseOfTeacher(x.Name) == null).ToList();
            var students = free.ToDictionary(x => x.Name, x =>
            {
                var k = TrainingRules.Find(x.Name);
                int cap = k == null ? 0 : TrainingRules.Cap(k.experienceLevel);
                return roster.Crew.Where(s => s.trait == x.Trait && TrainingRules.IsFree(s) && !scenario.IsTeacher(s.name) && TrainingRules.TrainedLevel(s) < cap)
                    .OrderBy(s => s.experienceLevel).ToList();
            });

            var sb = new StringBuilder(showCandidates ? "C" : "c");
            foreach (var x in teachers) sb.Append("|t").Append(x.Name).Append(scenario.CourseOfTeacher(x.Name) != null ? '*' : '.')
                .Append(TrainingRules.Find(x.Name)?.experienceLevel ?? -1);
            foreach (var k in candidates) sb.Append("|c").Append(k.name).Append(k.experienceLevel);
            foreach (var c in courses) sb.Append("|s").Append(c.Student).Append(c.From).Append(c.To);
            foreach (var kv in students)
            {
                sb.Append("|f").Append(kv.Key);
                foreach (var s in kv.Value) sb.Append(',').Append(s.name).Append(TrainingRules.TrainedLevel(s)).Append(s.experienceLevel);
            }
            string sig = sb.ToString();
            if (sig != signature)
            {
                signature = null;
                Rebuild(scenario, teachers, candidates, courses, free, students);
                signature = sig;
                changed = true;
            }
            foreach (var r in refreshers) r();
            return changed;
        }

        void Rebuild(TrainingScenario scenario, List<TrainingTeacher> teachers, List<ProtoCrewMember> candidates,
                     List<TrainingCourse> courses, List<TrainingTeacher> free, Dictionary<string, List<ProtoCrewMember>> students)
        {
            Clear();
            var t = content.transform;

            // the teachers of the Space Center
            HsUi.Gap(t, HsStyle.GroupGap);
            Header(t, T("TeachersHeader"));
            if (teachers.Count == 0) Note(t, T("NoTeachers"));
            int n = 0;
            foreach (var teacher in teachers)
            {
                var k = TrainingRules.Find(teacher.Name);
                if (k == null) continue;
                var row = new HsRow(t, n++ % 2 == 1, HsStyle.ButtonHeight).FlushRight();
                row.Label(Kerbal(k), NameWidth);
                row.Label(T("TeachesTo", TrainingRules.Cap(k.experienceLevel)), CapWidth, HsStyle.SizeTable, HsStyle.Lichen);
                var retire = row.Label("", -1, HsStyle.SizeTable, HsStyle.Lichen);
                string name = teacher.Name, shown = k.displayName;
                if (scenario.CourseOfTeacher(teacher.Name) != null)
                    row.Label(T("Busy"), ButtonWidth, HsStyle.SizeTable, HsStyle.Lichen);
                else
                {
                    var tr = teacher;
                    HsButton.Create(row.T, T("Remove"), () => Say(scenario.RemoveTeacher(tr) ?? T("Removed", shown)), false, ButtonWidth);
                }
                refreshers.Add(() =>
                {
                    HsUi.Set(retire, Retirement(name));
                    state.Add($"teacher {shown}: {retire.text}");
                });
            }
            var toggle = new HsRow(t, false, HsStyle.ButtonHeight);
            HsButton.Create(toggle.T, showCandidates ? T("HideCandidates") : T("AssignTeacher"), () =>
            {
                showCandidates = !showCandidates;
                signature = null;
            }, false, 250);
            toggle.Label("", -1);
            if (showCandidates)
            {
                if (candidates.Count == 0) Note(t, T("NoCandidates"));
                n = 0;
                foreach (var k in candidates)
                {
                    var row = new HsRow(t, n++ % 2 == 1, HsStyle.ButtonHeight).FlushRight();
                    row.Label(Kerbal(k), NameWidth);
                    row.Label(T("TeachesTo", TrainingRules.Cap(k.experienceLevel)), CapWidth, HsStyle.SizeTable, HsStyle.Lichen);
                    var retire = row.Label("", -1, HsStyle.SizeTable, HsStyle.Lichen);
                    var kerbal = k;
                    HsButton.Create(row.T, T("Assign"), () =>
                    {
                        showCandidates = false;
                        Say(scenario.AssignTeacher(Zone, kerbal) ?? T("Assigned", kerbal.displayName));
                    }, false, ButtonWidth);
                    string name = k.name, shown = k.displayName;
                    refreshers.Add(() =>
                    {
                        HsUi.Set(retire, Retirement(name));
                        state.Add($"candidate {shown}: {retire.text}");
                    });
                }
            }

            // the courses running
            HsUi.Gap(t, HsStyle.SectionGap);
            Header(t, T("CoursesHeader"));
            if (courses.Count == 0) Note(t, T("NoCourses"));
            n = 0;
            foreach (var course in courses)
            {
                var student = TrainingRules.Find(course.Student);
                var teacher = TrainingRules.Find(course.Teacher);
                var row = new HsRow(t, n++ % 2 == 1).FlushRight();
                row.Label($"{student?.displayName ?? course.Student} — {student?.experienceTrait.Title ?? course.Trait}", CourseNameWidth);
                row.Label(ColonyWindow.L("Levels", course.From, course.To), LevelsWidth);
                row.Label(T("Teacher", teacher?.displayName ?? course.Teacher), -1, HsStyle.SizeTable, HsStyle.Lichen);
                var left = row.Label("", CourseLeftWidth, HsStyle.SizeTable, HsStyle.Birch);
                var c = course;
                refreshers.Add(() =>
                {
                    HsUi.Set(left, T("Left", KSPUtil.PrintDateDeltaCompact(Math.Max(0, c.End - Planetarium.GetUniversalTime()), false, false),
                        KSPUtil.PrintDate(c.End, false)));
                    state.Add($"course {c.Student} {c.From}-{c.To}: {left.text}");
                });
            }

            // new courses: each free teacher and whom he may teach
            HsUi.Gap(t, HsStyle.SectionGap);
            Header(t, T("NewHeader"));
            if (free.Count == 0) Note(t, T("NoFreeTeachers"));
            foreach (var teacher in free)
            {
                var tk = TrainingRules.Find(teacher.Name);
                if (tk == null) continue;
                int cap = TrainingRules.Cap(tk.experienceLevel);
                HsUi.Gap(t, HsStyle.Step);
                new HsRow(t, false).Label(T("StudentsOf", tk.displayName, tk.experienceTrait.Title, cap), -1, HsStyle.SizeTable, HsStyle.Birch, true);
                var list = students[teacher.Name];
                var wrap = HsUi.Vertical(t, "students", 0, new RectOffset((int)StudentIndent, 0, 0, 0));
                HsUi.Layout(wrap, -1, -1, 1);
                if (list.Count == 0)
                {
                    Note(wrap.transform, T("NoStudents"));
                    continue;
                }
                n = 0;
                foreach (var s in list)
                {
                    int from = TrainingRules.TrainedLevel(s);
                    var row = new HsRow(wrap.transform, n++ % 2 == 1, HsStyle.ButtonHeight).FlushRight();
                    row.Label(T("StudentLine", s.displayName, s.experienceLevel, from), -1);
                    var tr = teacher;
                    var st = s;
                    for (int to = from + 1; to <= cap; to++)
                    {
                        int level = to;
                        string label = T("ToLevel", to, HomesteadUnits.Format(TrainingRules.Cost(from, to)),
                            KSPUtil.PrintDateDeltaCompact(TrainingRules.Duration(from, to), false, false));
                        HsButton.Create(row.T, label, () => Say(scenario.StartCourse(tr, st, level) ?? T("Started", st.displayName, level)),
                            false, LevelButtonWidth);
                        built.Add($"student {s.displayName} of {tk.displayName}: {label}");
                    }
                }
            }
        }

        static void Header(Transform t, string text) =>
            new HsRow(t, false).Label(text, -1, HsStyle.SizeHeader, HsStyle.Birch, true);

        static void Note(Transform t, string text) => HsUi.Text(t, text, HsStyle.SizeLabel, HsStyle.Lichen);

        public override string McpState() => string.Join("\n", state.Concat(built).ToArray());

        /// <summary>«candidates» — «Назначить учителя...» / «Скрыть список»; «assign» kerbal name — its «Сделать учителем»; «remove»
        /// kerbal name — the teacher's «Снять»; «start» student name + «:» + level — the student's button of that level.</summary>
        public override string McpPress(string what, string arg)
        {
            var scenario = TrainingScenario.Instance;
            var roster = HighLogic.CurrentGame?.CrewRoster;
            if (scenario == null || roster == null) return "no training here";
            if (what == "base" || place != Zone) return PressBase(what, arg);
            switch (what)
            {
                case "candidates":
                    showCandidates = !showCandidates;
                    signature = null;
                    return null;
                case "assign":
                {
                    var k = roster.Crew.FirstOrDefault(x => x.name == arg);
                    if (k == null) return "no kerbal «" + arg + "»";
                    showCandidates = false;
                    Say(scenario.AssignTeacher(Zone, k) ?? T("Assigned", k.displayName));
                    return null;
                }
                case "remove":
                {
                    var teacher = scenario.Teachers.FirstOrDefault(x => x.Zone == Zone && x.Name == arg);
                    if (teacher == null) return "no teacher «" + arg + "»";
                    Say(scenario.RemoveTeacher(teacher) ?? T("Removed", TrainingRules.Find(arg)?.displayName ?? arg));
                    return null;
                }
                case "start":
                {
                    int at = arg.LastIndexOf(':');
                    if (at < 0 || !int.TryParse(arg.Substring(at + 1), out int level)) return "start: «name:level»";
                    var s = roster.Crew.FirstOrDefault(x => x.name == arg.Substring(0, at));
                    if (s == null) return "no kerbal «" + arg.Substring(0, at) + "»";
                    var teacher = scenario.Teachers.FirstOrDefault(x => x.Zone == Zone && x.Trait == s.trait && scenario.CourseOfTeacher(x.Name) == null);
                    if (teacher == null) return "no free teacher of " + s.trait;
                    Say(scenario.StartCourse(teacher, s, level) ?? T("Started", s.displayName, level));
                    return null;
                }
            }
            return "no such word «" + what + "» (candidates, assign, remove, start)";
        }
    }
}
