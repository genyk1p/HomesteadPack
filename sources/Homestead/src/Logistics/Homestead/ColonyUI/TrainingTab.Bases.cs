using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Homestead.Colonies;
using Homestead.Colonies.Core;
using Homestead.Finance;
using Homestead.Messages;
using Homestead.Training;
using Homestead.Training.Core;
using Homestead.UI;
using Homestead.UI.Core;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// «Обучение» at a base with an academy (todo/training-tz.md, ШК-5; rules_training.txt ТУ17): the courses going — who, up to which star, who teaches, the time left, what they hold, «Прервать» —
    /// and whom to teach: the residents and the guests, those a course gives crew points first (of them those it can begin for now), a button for each star not learnt yet. A star that cannot be begun is grey, its tooltip
    /// says why; the line under the kerbal says what the nearest star gives, or why none can be begun. «Учить» and «Прервать» ask first, with everything in figures.
    /// Nothing is counted here: <see cref="TrainingScenario.Offer"/>.
    /// </summary>
    public partial class TrainingTab
    {
        const float PlaceWidth = 400, StarWidth = 60, WhoWidth = 150, StopWidth = 110;
        const int QuestionWidth = 480;

        HsButton pick;
        HsRow pickRow;
        PopupDialog dialog;
        /// <summary>The place shown: the zone of a base, or KSC; null — not picked yet in this window.</summary>
        string place;
        /// <summary>The last end of a course the tab has shown (TrainingScenario.EventNumber), over the scenes.</summary>
        static long seenEvent;

        static string C(string key, params object[] args) => TrainingScenario.L(key, args);
        static bool AtCenter => HighLogic.LoadedScene == GameScenes.SPACECENTER;
        static bool Ru => ColonyWindow.Ru;

        void BuildPlace(Transform t)
        {
            pickRow = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
            pickRow.Label(C("Place"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            pick = HsButton.Create(pickRow.T, "", PickPlace, false, PlaceWidth);
            HsUi.Gap(t, HsStyle.GroupGap);
        }

        static string PlaceTitle(string zone) => zone == Zone ? C("PlaceCenter") : zone;

        void PickPlace()
        {
            var zones = Zones();
            if (zones.Count == 0) return;
            HsDropdown.Open((RectTransform)pick.transform, zones.Select(z => new HsDropdown.Item { Text = PlaceTitle(z), Note = z == Zone ? "" : PlacesText(TrainingScenario.DepotAt(z)), Current = z == place }).ToList(),
                i => Go(zones[i]));
        }

        void Go(string zone)
        {
            CloseDialog();
            place = zone;
            Say(null);
            ColonyWindow.Poke();
        }

        /// <summary>The space center (in its scene) and the bases with an academy or a course.</summary>
        static List<string> Zones()
        {
            var zones = TrainingScenario.Academies().Select(d => TrainingScenario.ZoneOf(d)).ToList();
            if (AtCenter) zones.Insert(0, Zone);
            return zones;
        }

        static string PlacesText(Depot depot)
        {
            if (depot == null) return "";
            var s = depot.GetResources().FirstOrDefault(r => r.ResourceName == CourseTable.Places);
            return C("PlacesTaken", s?.Outgoing ?? 0, s?.Incoming ?? 0);
        }

        /// <summary>The place to show now: the base of a course's end not seen yet (ТУ21), the one picked, else the first there is. Null — nothing to show in this scene.</summary>
        string Place()
        {
            var zones = Zones();
            if (TrainingScenario.EventNumber != seenEvent)
            {
                seenEvent = TrainingScenario.EventNumber;
                Say(null);   // «учится до …» of the course that is over
                if (TrainingScenario.EventZone != null && zones.Contains(TrainingScenario.EventZone)) place = TrainingScenario.EventZone;
            }
            if (place == null || !zones.Contains(place)) place = zones.FirstOrDefault();
            pick.SetText(place == null ? C("NoPlaces") : place == Zone ? PlaceTitle(place) : place + " — " + PlacesText(TrainingScenario.DepotAt(place)));
            pick.SetEnabled(zones.Count > 0, C("NoPlacesTip"));
            return place;
        }

        public override void Closed() => CloseDialog();

        void CloseDialog()
        {
            if (dialog != null) dialog.Dismiss();
            dialog = null;
        }

        // ------------------------------------------------------------------ a base

        /// <summary>One of «Кого учить» with his offers, the star -> the course up to it.</summary>
        sealed class Pupil
        {
            public TrainingScenario.BaseKerbal K;
            public SortedDictionary<int, TrainingScenario.CourseOffer> Offers;
            public TrainingScenario.CourseOffer Best;
        }

        static string Stars(int from, int to) => ColonyWindow.L("Levels", from, to);
        static string Whole(double v) => NumberFormat.Whole(v, Ru);
        static string Days(double seconds) => C("Days", NumberFormat.Number(Math.Max(0, seconds) / Routes.Fleets.DaySeconds, 0, Ru));
        static string Kind(bool resident) => C(resident ? "Resident" : "Guest");

        bool RefreshBase(TrainingScenario scenario, string zone)
        {
            var depot = TrainingScenario.DepotAt(zone);
            HsUi.Set(rules, C("Lead"));
            if (message.gameObject.activeSelf) state.Add("message: " + message.text);
            if (depot == null)
            {
                bool had = signature != "none " + zone;
                if (had) Clear();
                signature = "none " + zone;
                return had;
            }
            var courses = scenario.At(depot.Body, depot.Biome).OrderBy(c => c.StepEnd).ToList();
            var people = TrainingScenario.PeopleOf(depot);
            var pupils = new List<Pupil>();
            foreach (var k in people.Where(k => !courses.Any(c => c.Student == k.Name && c.Resident == k.Resident)))
            {
                var p = new Pupil { K = k, Offers = scenario.Offers(depot, people, k) };
                p.Best = TrainingScenario.BestOf(p.Offers);
                pupils.Add(p);
            }
            var order = CourseRules.Order(pupils.Where(p => p.Best != null).Select(p => p.Best.AsPupil)).Select(x => x.Name).ToList();
            pupils = pupils.OrderBy(p => p.Best == null || p.Best.Gain <= 0 ? 2 : p.Best.Refusal == null ? 0 : 1).ThenBy(p => p.Best == null ? int.MaxValue : order.IndexOf(p.K.Name)).ThenBy(p => p.K.Trait, StringComparer.Ordinal).ThenBy(p => p.K.Name, StringComparer.Ordinal).ToList();

            var sb = new StringBuilder("base ").Append(zone);
            foreach (var c in courses) sb.Append("|c").Append(c.Student).Append(c.Teacher).Append(c.From).Append(c.Step).Append(c.To);
            foreach (var p in pupils)
                sb.Append("|p").Append(p.K.Name).Append(p.K.Resident ? 'r' : 'g').Append(p.K.Level).Append(p.K.Trained).Append(p.Best == null ? '-' : p.Best.Gain > 0 ? '+' : '0');
            string sig = sb.ToString();
            bool changed = sig != signature;
            if (changed)
            {
                signature = null;
                RebuildBase(depot, courses, pupils);
                signature = sig;
            }
            // the rows were built for the same kerbals in the same order: each reads its own of now
            shown.Clear();
            foreach (var p in pupils) shown[Key(p.K)] = p;   // two residents may have one name (neither learns then)
            foreach (var r in refreshers) r();
            return changed;
        }

        /// <summary>A resident and a guest may have the same name.</summary>
        static string Key(TrainingScenario.BaseKerbal k) => (k.Resident ? "r" : "g") + k.Name;

        readonly Dictionary<string, Pupil> shown = new Dictionary<string, Pupil>(StringComparer.Ordinal);

        void Clear()
        {
            refreshers.Clear();
            built.Clear();
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var child = content.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
        }

        static TextMeshProUGUI Under(Transform t)
        {
            var text = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            text.margin = new Vector4(StudentIndent, 0, 0, HsStyle.Step);
            return text;
        }

        void RebuildBase(Depot depot, List<TrainingCourse> courses, List<Pupil> pupils)
        {
            Clear();
            var t = content.transform;
            string body = depot.Body, biome = depot.Biome;
            HsUi.Gap(t, HsStyle.GroupGap);
            Header(t, T("CoursesHeader"));
            if (courses.Count == 0) Note(t, T("NoCourses"));
            int n = 0;
            foreach (var course in courses)
            {
                var c = course;
                var box = HsUi.Vertical(t, "course", 0);
                HsUi.Layout(box, -1, -1, 1);
                var row = new HsRow(box.transform, n++ % 2 == 1, HsStyle.ButtonHeight).FlushRight();
                row.Label(TrainingScenario.TitleOf(c.Student, c.Resident));
                row.Label($"{Residents.TraitTitle(c.Trait)}, {Kind(c.Resident)}", WhoWidth, HsStyle.SizeTable, HsStyle.Lichen);
                row.Label(Stars(c.From, c.To), LevelsWidth);
                HsButton.Create(row.T, C("Stop"), () => AskStop(body, biome, c.Student), false, StopWidth);
                var line = Under(box.transform);
                refreshers.Add(() =>
                {
                    double now = Planetarium.GetUniversalTime();
                    string left = c.Step == c.To ? C("LeftLast", c.To, Days(c.End - now), FinTab.Date(c.End)) : C("LeftStep", c.Step, Days(c.StepEnd - now), c.To, FinTab.Date(c.End));
                    HsUi.Set(line, left + "\n" + C("TaughtBy", TrainingScenario.TitleOf(c.Teacher, c.TeacherResident), TrainingScenario.HeldText(c)));
                    state.Add($"course {c.Student} {c.From}-{c.To}: {line.text.Replace("\n", " | ")}");
                });
            }

            HsUi.Gap(t, HsStyle.SectionGap);
            Header(t, C("PupilsHeader"));
            if (pupils.Count == 0) Note(t, C("NoPupils"));
            n = 0;
            bool gains = pupils.Any(p => p.Best != null && p.Best.Gain > 0), parted = false;
            foreach (var pupil in pupils)
            {
                if (gains && !parted && (pupil.Best == null || pupil.Best.Gain <= 0))
                {
                    parted = true;
                    HsUi.Gap(t, HsStyle.Step);
                    Note(t, C("NoGainHeader"));
                }
                string name = pupil.K.Name, key = Key(pupil.K);
                bool resident = pupil.K.Resident;
                var box = HsUi.Vertical(t, "pupil", 0);
                HsUi.Layout(box, -1, -1, 1);
                var row = new HsRow(box.transform, n++ % 2 == 1, HsStyle.ButtonHeight).FlushRight();
                row.Label(pupil.K.Title);
                row.Label($"{Residents.TraitTitle(pupil.K.Trait)}, {Kind(pupil.K.Resident)}", WhoWidth, HsStyle.SizeTable, HsStyle.Lichen);
                row.Label(C("StarsNow", pupil.K.Level, ResidentRules.Points(pupil.K.Level)), LevelsWidth + StarWidth, HsStyle.SizeTable, HsStyle.Lichen);
                var buttons = new Dictionary<int, HsButton>();
                for (int star = 1; star <= (TrainingScenario.Table?.MaxStar ?? 0); star++)
                {
                    int to = star;
                    if (!pupil.Offers.ContainsKey(to)) row.Label("", StarWidth);   // the columns stay in line
                    else buttons[to] = HsButton.Create(row.T, to + "*", () => AskTeach(body, biome, name, resident, to), false, StarWidth);
                }
                var line = Under(box.transform);
                refreshers.Add(() =>
                {
                    if (!shown.TryGetValue(key, out var p)) return;
                    foreach (var b in buttons)
                    {
                        if (!p.Offers.TryGetValue(b.Key, out var o)) continue;
                        b.Value.SetEnabled(o.Refusal == null, o.Refusal);
                        if (o.Refusal == null) b.Value.SetTip(OfferText(o));
                        state.Add($"  button {name} {b.Key}*: {o.Refusal ?? "on"}");
                    }
                    string said = p.Best == null ? p.K.Barred ?? C("NothingToLearn", p.K.Trained) : p.Best.Refusal ?? Short(p.Best);
                    HsUi.Set(line, said, p.Best != null && p.Best.Refusal == null ? HsStyle.Birch : HsStyle.Lichen);
                    state.Add($"pupil {name}: {said}");
                });
            }
        }

        /// <summary>«до 2*: очков 2 -> 4, 730 суток, занято MaterialKits 20 кг, … в сутки».</summary>
        static string Short(TrainingScenario.CourseOffer o) =>
            C(o.Gain > 0 ? "ShortGain" : "ShortNoGain", o.To, ResidentRules.Points(o.Student.Level), ResidentRules.Points(o.After), Days(o.End - Planetarium.GetUniversalTime()), TrainingScenario.GoodsText(o.Held));

        /// <summary>Everything about the course before it begins (ТУ17): the button's tooltip and the question.</summary>
        static string OfferText(TrainingScenario.CourseOffer o)
        {
            var lines = new List<string>
            {
                C("AskWho", o.Student.Title, Residents.TraitTitle(o.Student.Trait), Kind(o.Student.Resident), o.From, o.To, o.Teacher.Title, o.Teacher.Level),
                C("AskTerm", Days(o.End - Planetarium.GetUniversalTime()), FinTab.Date(o.End)),
                C("AskHeld", TrainingScenario.GoodsText(o.Held)),
            };
            if (o.To - o.From > 1) lines.Add(C("AskTonnes", NumberFormat.Number(o.AtOnceT, 1, Ru), NumberFormat.Number(o.ByStarT, 1, Ru), o.To - o.From));
            lines.Add("");
            if (o.Gain > 0) lines.Add(C(o.Student.Resident ? "AskGain" : "AskGainGuest", o.After, ResidentRules.Points(o.Student.Level), ResidentRules.Points(o.After)));
            else lines.Add(C("AskNoGain", o.Student.Level));
            if (o.Promised > 0) lines.Add(C("AskWage", Whole(o.Promised)));
            if (o.Student.Resident && o.Gain > 0) lines.Add(C("AskFree", Residents.TraitTitle(o.Student.Trait), o.FreePoints + o.Gain));
            lines.Add(C("AskTied"));
            if (o.Warning != null)
            {
                lines.Add("");
                lines.Add(o.Warning);
            }
            return string.Join("\n", lines.ToArray());
        }

        // ------------------------------------------------------------------ questions

        void AskTeach(string body, string biome, string student, bool? resident, int to)
        {
            var scenario = TrainingScenario.Instance;
            var depot = TrainingScenario.DepotAt(TrainingScenario.ZoneOf(body, biome));
            var people = depot == null ? null : TrainingScenario.PeopleOf(depot);
            var one = people?.FirstOrDefault(p => p.Name == student && (resident == null || p.Resident == resident));
            if (scenario == null || one == null)
            {
                Say(C("NotHere", student));
                return;
            }
            var o = scenario.Offer(depot, people, one, null, to);
            if (o.Refusal != null)
            {
                Say(o.Refusal);
                return;
            }
            scenario.Detail(depot, o);
            string teacher = o.Teacher.Name;
            Ask(C("AskTitle"), OfferText(o), C("Teach"), () =>
                scenario.StartBaseCourse(depot, student, one.Resident, teacher, to, out var c) ?? C("Started", o.Student.Title, to, FinTab.Date(c.End)));
        }

        void AskStop(string body, string biome, string student)
        {
            var scenario = TrainingScenario.Instance;
            var c = scenario?.At(body, biome).FirstOrDefault(x => x.Student == student);
            if (c == null)
            {
                Say(C("Gone"));
                return;
            }
            double now = Planetarium.GetUniversalTime(), whole = scenario.StepSeconds(c.Step, c.Resident);
            string title = TrainingScenario.TitleOf(c.Student, c.Resident);
            Ask(C("StopTitle"), C("AskStop", title, c.Step, NumberFormat.Number(100 * Math.Max(0, Math.Min(1, 1 - (c.StepEnd - now) / whole)), 0, Ru), TrainingScenario.GoodsText(TrainingScenario.Goods(c))), C("Stop"),
                () => scenario.StopBaseCourse(body, biome, student) ?? C("Stopped", title));
        }

        void Ask(string title, string text, string yes, Func<string> act)
        {
            CloseDialog();
            dialog = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadCourse", TextLayout.Indented(text), title, HighLogic.UISkin, QuestionWidth,
                    new DialogGUIButton(yes, () =>
                    {
                        dialog = null;
                        // called by the dialog's button: nothing above it would catch or say a failure
                        try
                        {
                            Say(act());
                        }
                        catch (Exception e)
                        {
                            Debug.LogError($"[Homestead] training tab: «{title}» at {place} failed: {e}");
                            Say(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                        }
                        ColonyWindow.Poke();
                    }),
                    new DialogGUIButton(Localizer.Format("#LOC_Homestead_Live_No"), () => dialog = null)),
                false, HighLogic.UISkin);
        }

        /// <summary>The words of a base: «base» «body:biome» (or KSC); «start» «name:star» and «stop» name — their question (answer it with dialog_choose «HomesteadCourse»). Null — done.</summary>
        string PressBase(string what, string arg)
        {
            if (what == "base")
            {
                if (!Zones().Contains(arg)) return "no such place: " + string.Join(", ", Zones().ToArray());
                Go(arg);
                return null;
            }
            var depot = TrainingScenario.DepotAt(place);
            if (depot == null) return "no base shown";
            if (what == "stop")
            {
                AskStop(depot.Body, depot.Biome, arg);
                return dialog != null ? null : "not asked";
            }
            if (what != "start") return "no such word «" + what + "» (base, start, stop)";
            int at = arg.LastIndexOf(':');
            if (at < 0 || !int.TryParse(arg.Substring(at + 1), out int star)) return "start: «name:star»";
            AskTeach(depot.Body, depot.Biome, arg.Substring(0, at), null, star);
            return dialog != null ? null : "not asked";
        }
    }
}
