using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Bases;
using Homestead.Colonies;
using Homestead.Colonies.Core;
using Homestead.Construction;
using Homestead.Finance;
using Homestead.Finance.Core;
using Homestead.Passengers;
using Homestead.Passengers.Core;
using Homestead.Radiation;
using Homestead.Training.Core;
using Homestead.Trials;
using Homestead.UI.Core;
using Homestead.Yard;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Training
{
    /// <summary>
    /// The courses at the bases (todo/training-tz.md, ШК-3, ШК-4; rules_training.txt ТУ5–ТУ14). A base with an academy is a zone of its own, «body:biome» of its depot. A resident or a guest
    /// learns from a resident or a guest of the same base and profession; instead of money the course holds a part of the base's free streams and one place of the academy until it ends
    /// or is broken off. A star comes at the end of every step. A resident gives his points and takes the wage of the new star at once; the wage is counted in the colonies' threshold from
    /// the first day (<see cref="PromisedPerMonth"/>). Both are tied to the base meanwhile (<see cref="BusyAt"/>, asked at every way out). The space center's own training is not touched:
    /// its courses are those of the zone KSC.
    /// </summary>
    public partial class TrainingScenario
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static CourseTable _table;
        static bool _tableTried, _on = true;

        internal static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Course_" + key, args);

        /// <summary>The numbers of the courses (Economy/Training.cfg); null — they did not read (KSP.log says why, once): no course begins, those begun go on.</summary>
        internal static CourseTable Table
        {
            get
            {
                if (_tableTried || GameDatabase.Instance == null) return _table;
                _tableTried = true;
                try
                {
                    var nodes = GameDatabase.Instance.GetConfigNodes(CourseTable.NodeName);
                    if (nodes == null || nodes.Length != 1)
                        throw new FormatException($"{nodes?.Length ?? 0} {CourseTable.NodeName} nodes in GameData (need one, GameData/Homestead/Economy/Training.cfg)");
                    _table = CourseTable.Parse(TrialsScenario.ToRaw(nodes[0]));
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] training: the numbers of the courses at the bases not read — none can begin: {e.Message}");
                }
                return _table;
            }
        }

        /// <summary>The difficulty setting «Обучение на базах» (ТУ19). While the settings' window is open it is not believed: a press there may still be taken back.</summary>
        internal static bool On
        {
            get
            {
                if (!BermSites.SettingsOpen) _on = BasesOptions.BaseTrainingOn;
                return _on;
            }
        }

        internal static string ZoneOf(IDepot depot) => ZoneOf(depot.Body, depot.Biome);
        internal static string ZoneOf(string body, string biome) => body + ":" + biome;

        /// <summary>COURSE nodes of bases that did not read: saved back as they were, what they hold of the depots stays held.</summary>
        readonly List<ConfigNode> _unread = new List<ConfigNode>();

        internal IEnumerable<TrainingCourse> At(string body, string biome) => Courses.Where(c => c.AtBase && c.Zone == ZoneOf(body, biome));

        static Depot DepotOf(TrainingCourse c)
        {
            var reg = Routes.Fleets.Registry;
            return reg != null && reg.IsLoaded && reg.TryGetDepot(c.Body, c.Biome, out var depot) ? depot as Depot : null;
        }

        // ------------------------------------------------------------------ the save

        void ClearBases()
        {
            _unread.Clear();
            _learnt.Clear();
            _said.Clear();
        }

        /// <summary>A COURSE of a base. False — a value did not read: the node is kept as it is.</summary>
        bool LoadBase(ConfigNode n, TrainingCourse c)
        {
            string why = null;
            bool Num(string key, out double v)
            {
                bool ok = double.TryParse(n.GetValue(key), NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
                if (!ok) why = $"{key} «{n.GetValue(key)}»";
                return ok;
            }
            bool Whole(string key, out int v)
            {
                bool ok = int.TryParse(n.GetValue(key), NumberStyles.Integer, Inv, out v) && v >= 0;
                if (!ok) why = $"{key} «{n.GetValue(key)}»";
                return ok;
            }
            c.Booked = new Dictionary<string, int>(StringComparer.Ordinal);
            if (c.Zone.IndexOf(':') < 1 || string.IsNullOrEmpty(c.Student) || string.IsNullOrEmpty(c.Teacher) || string.IsNullOrEmpty(c.Trait)) why = "zone, student, teacher or trait";
            else if (Whole("from", out c.From) && Whole("to", out c.To) && Num("start", out c.Start) && Num("end", out c.End) && Whole("step", out c.Step) && Num("stepEnd", out c.StepEnd)
                     && Whole("endLevel", out c.EndLevel))
            {
                if (!bool.TryParse(n.GetValue("resident"), out c.Resident)) why = $"resident «{n.GetValue("resident")}»";
                else if (!bool.TryParse(n.GetValue("teacherResident"), out c.TeacherResident)) why = $"teacherResident «{n.GetValue("teacherResident")}»";
                else if (!(c.From < c.Step && c.Step <= c.To)) why = $"step {c.Step} of {c.From} to {c.To}";
                var booked = n.GetNode("BOOKED");
                if (booked == null) why = why ?? "no BOOKED";
                else
                    foreach (ConfigNode.Value v in booked.values)
                    {
                        if (!int.TryParse(v.value, NumberStyles.Integer, Inv, out int steps) || steps < 1 || c.Booked.ContainsKey(v.name)) why = why ?? $"BOOKED {v.name} «{v.value}»";
                        else c.Booked[v.name] = steps;
                    }
            }
            if (why == null) return true;
            Debug.LogError($"[Homestead] training: the course of {c.Student ?? "?"} at {c.Zone} does not read ({why}): kept in the save as it is, what it holds stays held");
            _unread.Add(n.CreateCopy());
            return false;
        }

        static void SaveBase(ConfigNode n, TrainingCourse c)
        {
            n.AddValue("step", c.Step);
            n.AddValue("stepEnd", c.StepEnd.ToString("R", Inv));
            n.AddValue("resident", c.Resident);
            n.AddValue("teacherResident", c.TeacherResident);
            n.AddValue("endLevel", c.EndLevel);
            var b = n.AddNode("BOOKED");
            foreach (var kv in c.Booked) b.AddValue(kv.Key, kv.Value);
        }

        // ------------------------------------------------------------------ who is there

        /// <summary>One of a base's kerbals, as the courses see him.</summary>
        internal sealed class BaseKerbal
        {
            public string Name, Title, Trait;
            /// <summary>The real star; the star of the training alone; the experience with both.</summary>
            public int Level, Trained;
            public double Xp;
            /// <summary>A resident — with his record; else a guest.</summary>
            public Resident Record;
            public bool Resident => Record != null;
            /// <summary>Why he neither learns nor teaches, whatever the course; null — he may.</summary>
            public string Barred;

            public CourseTeacher AsTeacher => new CourseTeacher { Name = Name, Level = Level, Resident = Resident };
        }

        /// <summary>What a resident's kept node says of his experience, once a node: a new star gives him a new one.</summary>
        static readonly Dictionary<ConfigNode, KeyValuePair<double, int>> _learnt = new Dictionary<ConfigNode, KeyValuePair<double, int>>();
        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The kerbal of a resident's record, made anew (he is in no roster). Null — his node is broken (logged once).</summary>
        static ProtoCrewMember Kept(Resident r)
        {
            try
            {
                var k = new ProtoCrewMember(HighLogic.CurrentGame.Mode, r.Kerbal.CreateCopy(), ProtoCrewMember.KerbalType.Crew);
                if (k.name == r.Name) return k;
                throw new InvalidOperationException($"the kept node is of «{k.name}»");
            }
            catch (Exception e)
            {
                if (_said.Add("kept " + r.Name)) Debug.LogError($"[Homestead] training: the resident {r.Name} could not be made anew from his kept node (logged once): {e}");
                return null;
            }
        }

        /// <summary>The residents and the guests of the base.</summary>
        internal static List<BaseKerbal> PeopleOf(Depot depot)
        {
            var list = new List<BaseKerbal>();
            foreach (var r in depot.Residents)
            {
                var one = new BaseKerbal { Name = r.Name, Title = r.Name, Trait = r.Trait, Level = r.Level, Record = r };
                if (!r.Crew) one.Barred = L("NotCrew");
                else if (r.Kerbal == null || !r.Whole) one.Barred = L("Unread");
                else
                {
                    if (!_learnt.TryGetValue(r.Kerbal, out var had))
                    {
                        var k = Kept(r);
                        had = k == null ? new KeyValuePair<double, int>(double.NaN, 0) : new KeyValuePair<double, int>(k.CalculateExperiencePoints(HighLogic.CurrentGame), TrainingRules.TrainedLevel(k));
                        _learnt[r.Kerbal] = had;
                    }
                    one.Xp = had.Key;
                    one.Trained = had.Value;
                    if (double.IsNaN(one.Xp)) one.Barred = L("Unread");
                }
                if (one.Barred == null && depot.Residents.Count(x => x.Name == r.Name) > 1) one.Barred = L("Namesakes");   // the courses find a resident by his name
                Common(one);
                list.Add(one);
            }
            foreach (var g in Guests.At(depot.Body, depot.Biome))
            {
                var k = HighLogic.CurrentGame?.CrewRoster?[g.Name];
                if (k == null) continue;
                var one = new BaseKerbal
                {
                    Name = g.Name, Title = k.displayName, Trait = k.trait, Level = k.experienceLevel, Trained = TrainingRules.TrainedLevel(k), Xp = k.CalculateExperiencePoints(HighLogic.CurrentGame),
                };
                Common(one);
                if (one.Barred == null && Tickets.Holds(g.Name)) one.Barred = L("HasTicket");
                if (one.Barred == null && !Trips.Free(g)) one.Barred = L("NotFree");
                list.Add(one);
            }
            return list;

            void Common(BaseKerbal one)
            {
                if (one.Barred == null && Table != null && Table.GroupOf(one.Trait) == null) one.Barred = L("NoProfession");
                if (one.Barred == null) one.Barred = BusyAt(depot.Body, depot.Biome, one.Name, one.Resident);
            }
        }

        // ------------------------------------------------------------------ a course offered

        /// <summary>A course as its beginning would go: what the window shows before the press.</summary>
        internal sealed class CourseOffer
        {
            public BaseKerbal Student, Teacher;
            public int From, To, After;
            public double End;
            /// <summary>Steps a day of the base's streams, without the place.</summary>
            public Dictionary<string, int> Held;
            /// <summary>Funds a month his wage grows by; 0 — a guest, or no new star.</summary>
            public double Promised;
            public string Refusal;
            /// <summary>By <see cref="Detail"/>, for the window: tonnes the course holds in all, taught at once and star by star; the free crew points of his profession now; a guest — why he
            /// could not become a resident after it (null — he could).</summary>
            public double AtOnceT, ByStarT;
            public int FreePoints;
            public string Warning;

            /// <summary>Crew points the course gives: a resident's at once, a guest's when he settles.</summary>
            public int Gain => AsPupil.Gain;
            public CoursePupil AsPupil => new CoursePupil { Name = Student.Name, Level = Student.Level, After = After, HalfYears = (End - Planetarium.GetUniversalTime()) / TrainingRules.HalfYear };
        }

        static double RetiresAt(BaseKerbal k) => k.Resident ? double.PositiveInfinity : TrainingRules.RetirementDate(k.Name) ?? double.PositiveInfinity;   // a resident's term stands (ФН55)

        static int Free(IDepot depot, string stream) => depot.GetResources().Where(r => r.ResourceName == stream).Sum(r => r.Available);

        /// <summary>«Machinery 11 кг, …»</summary>
        internal static string GoodsText(IDictionary<string, int> steps) =>
            string.Join(", ", steps.Select(kv => $"{YardOrders.ResTitle(kv.Key)} {YardWindow.KgText(kv.Value, YardWindow.StepKg(kv.Key))} {YardWindow.Unit(YardWindow.Grams(YardWindow.StepKg(kv.Key)))}").ToArray());

        /// <summary>
        /// The course of <paramref name="student"/> up to <paramref name="to"/> at the base, with the teacher the rules pick (ТУ5: the weakest who can) or the one named, and the first thing that
        /// stands in its way. Nothing is taken. <paramref name="polled"/> — asked by a window all the time.
        /// </summary>
        internal CourseOffer Offer(Depot depot, List<BaseKerbal> people, BaseKerbal student, string teacher, int to, bool polled = false)
        {
            var o = new CourseOffer { Student = student, From = student.Trained, To = to, After = student.Level };
            CourseOffer No(string why)
            {
                o.Refusal = o.Refusal ?? why;
                return o;
            }
            var table = Table;
            if (table == null || Routes.Fleets.Registry == null || !PassengersScenario.IsLoaded) return No(L("NotReady"));
            if (to <= student.Trained || to > table.MaxStar || table.GroupOf(student.Trait) == null) return No(student.Barred ?? L("NothingToLearn", table.MaxStar));
            double now = Planetarium.GetUniversalTime();
            o.Held = table.Held(table.GroupOf(student.Trait), student.Trained, to, student.Resident);
            o.End = now + table.HalfYearsOf(student.Trained, to, student.Resident) * TrainingRules.HalfYear;
            o.After = Math.Max(student.Level, CourseRules.LevelAfter(student.Xp, student.Trained, to));
            if (Finances.Model != null) o.Promised = CourseRules.Promised(student.Resident, student.Level, o.After, star => Costs.Wage(Finances.Model, star));

            if (!On) return No(L("Off"));
            if (student.Barred != null) return No(student.Barred);
            var going = At(depot.Body, depot.Biome).FirstOrDefault(c => c.Trait == student.Trait);
            if (going != null) return No(L("TraitBusy", Residents.TraitTitle(student.Trait), FinTab.Date(going.End)));
            var others = people.Where(p => p != student && p.Trait == student.Trait && p.Barred == null).ToList();
            var able = others.Where(p => RetiresAt(p) >= o.End).ToList();
            var pick = teacher != null ? able.FirstOrDefault(p => p.Name == teacher && table.CapOf(p.Level) >= to)?.AsTeacher : CourseRules.Pick(able.Select(p => p.AsTeacher), table, to);
            var barred = pick != null ? null : people.FirstOrDefault(p => p != student && p.Trait == student.Trait && p.Barred != null && table.CapOf(p.Level) >= to);
            if (pick == null && barred != null && !others.Any(p => table.CapOf(p.Level) >= to)) return No(L("TeacherBarred", barred.Title, barred.Barred));
            if (pick == null)
                return No(others.Any(p => table.CapOf(p.Level) >= to && RetiresAt(p) < o.End) ? L("TeacherTerm") : L("NeedTeacher", Residents.TraitTitle(student.Trait), Enumerable.Range(0, 6).First(s => table.CapOf(s) >= to)));
            o.Teacher = able.First(p => p.Name == pick.Name);
            if (RetiresAt(student) < o.End) return No(L("StudentTerm", FinTab.Date(RetiresAt(student))));
            if (Free(depot, CourseTable.Places) < 1)
                return No(L(depot.GetResources().Any(r => r.ResourceName == CourseTable.Places && r.Incoming > 0) ? "NoPlace"
                    : depot.Modules.Any(m => m.Berm == Radiation.Core.Berm.Waiting && m.Out.ContainsKey(CourseTable.Places)) ? "AcademyBare" : "NoAcademy"));
            var lacks = o.Held.Select(kv => new { kv.Key, Lack = kv.Value - Math.Max(0, Free(depot, kv.Key)) }).Where(x => x.Lack > 0).ToDictionary(x => x.Key, x => x.Lack);
            if (lacks.Count > 0) return No(L("Lacks", GoodsText(lacks)));
            string money = MoneyRefusal(o.Promised, polled);
            if (money != null) return No(money);
            return o;
        }

        static int _moneyFrame = -1;
        static readonly Dictionary<KeyValuePair<double, double>, KeyValuePair<Obligations.Refusal, double[]>> _money = new Dictionary<KeyValuePair<double, double>, KeyValuePair<Obligations.Refusal, double[]>>();

        /// <summary>May the colonies take <paramref name="add"/> funds a month more now; allowed, taken. Asked by a window (<paramref name="polled"/>) for every star of every kerbal: the same
        /// sums are counted once a frame. <paramref name="leaves"/> — what goes off the roster's wages with it (FinanceScenario.SettleRefusal).</summary>
        static Obligations.Refusal Money(double add, double leaves, bool polled, out double allowed, out double taken)
        {
            allowed = taken = 0;
            var fin = FinanceScenario.Instance;
            if (fin == null || !(add > 0)) return Obligations.Refusal.None;
            if (_moneyFrame != Time.frameCount)
            {
                _moneyFrame = Time.frameCount;
                _money.Clear();
            }
            var key = new KeyValuePair<double, double>(add, leaves);
            if (!polled || !_money.TryGetValue(key, out var had))
            {
                var no = fin.CanTakeObligation(add, out double can, out double has, leaves, !polled);
                had = _money[key] = new KeyValuePair<Obligations.Refusal, double[]>(no, new[] { can, has });
            }
            allowed = had.Value[0];
            taken = had.Value[1];
            return had.Key;
        }

        /// <summary>Why the colonies may not take the growth of a resident's wage now; null — they may.</summary>
        static string MoneyRefusal(double add, bool polled)
        {
            switch (Money(add, 0, polled, out double allowed, out double taken))
            {
                case Obligations.Refusal.Minus: return L("Minus");
                case Obligations.Refusal.AboveThreshold: return L("Threshold", FinTab.F(add), FinTab.F(taken + add), FinTab.F(allowed)) + PromisedText();
                case Obligations.Refusal.Unknown: return Localizer.Format("#LOC_Homestead_Wages_Unknown");
                default: return null;
            }
        }

        /// <summary>The same for guests who would settle: their whole wages, which leave the roster's with their Aevumin — as FinanceScenario.SettleRefusal asks for the button «Поселить».</summary>
        static string SettleMoneyRefusal(double wages, int kerbals)
        {
            switch (Money(wages, wages + kerbals * (FinanceScenario.Instance?.AevuminPerKerbal() ?? 0), true, out double allowed, out double taken))
            {
                case Obligations.Refusal.Minus: return L("SettleMinus", FinTab.F(wages));
                case Obligations.Refusal.AboveThreshold: return L("SettleThreshold", FinTab.F(wages), FinTab.F(taken + wages), FinTab.F(allowed)) + PromisedText();
                case Obligations.Refusal.Unknown: return Localizer.Format("#LOC_Homestead_Wages_Unknown");
                default: return null;
            }
        }

        /// <summary>Br2-11: «в том числе обещано курсами N», a line of its own after a refusal of the colonies' threshold; empty when the courses promise nothing.</summary>
        internal static string PromisedText()
        {
            double p = Instance?.PromisedPerMonth() ?? 0;
            return p > 0 ? "\n" + L("Promised", FinTab.F(p)) : "";
        }

        /// <summary>The courses open to him by the rules of the training alone, by star; each with what stands in its way now, the possible ones in full (<see cref="Detail"/>).</summary>
        internal SortedDictionary<int, CourseOffer> Offers(Depot depot, List<BaseKerbal> people, BaseKerbal student)
        {
            var d = new SortedDictionary<int, CourseOffer>();
            if (Table == null || Table.GroupOf(student.Trait) == null) return d;
            for (int to = student.Trained + 1; to <= Table.MaxStar; to++)
            {
                var o = d[to] = Offer(depot, people, student, null, to, true);
                if (o.Refusal == null) Detail(depot, o);
            }
            return d;
        }

        /// <summary>The course to show for him: the shortest possible one that gives points, else the shortest possible; none is possible — the shortest that would give points,
        /// else the nearest star (with why not). Null — no star left.</summary>
        internal static CourseOffer BestOf(SortedDictionary<int, CourseOffer> offers) =>
            offers.Values.FirstOrDefault(o => o.Refusal == null && o.Gain > 0) ?? offers.Values.FirstOrDefault(o => o.Refusal == null)
            ?? offers.Values.FirstOrDefault(o => o.Gain > 0) ?? offers.Values.FirstOrDefault();

        /// <summary>What the window says of a possible course besides the offer itself.</summary>
        internal void Detail(Depot depot, CourseOffer o)
        {
            Table.Tonnes(Table.GroupOf(o.Student.Trait), o.From, o.To, o.Student.Resident, YardWindow.StepKg, TrainingRules.HalfYear / Routes.Fleets.DaySeconds, out o.AtOnceT, out o.ByStarT);
            o.FreePoints = Math.Max(0, Free(depot, o.Student.Trait + Homestead_CrewModule.CREW_RESOURCE_SUFFIX));
            o.Warning = o.Student.Resident ? null : SettleWarning(depot, o.Student, o.After, o.End);
        }

        /// <summary>ТУ17: why the guest could not become a resident here at the end of the course: his term on that day; the settlement's norms and the money as they are now, with the other
        /// guests of the base on a course (Br2-10). It forbids nothing: he may settle elsewhere. Null — he could.</summary>
        static string SettleWarning(Depot depot, BaseKerbal guest, int after, double end)
        {
            var m = Finances.Model;
            var term = FinanceScenario.Instance?.Crew.Get(guest.Name);
            if (m != null && Finances.Enabled && term != null)
            {
                double year = KSPUtil.dateTimeFormatter.Year;
                bool aevumin = Aevumin.AevuminRules.Active;
                if (!UnsettleRules.TermAllows(end, term.HiredAt, term.RetireAt, aevumin, m.SettleMinTermShare, m.SettleMinYears, year))
                {
                    double left = Math.Max(0, term.RetireAt - end);
                    bool ru = ColonyUI.ColonyWindow.Ru;
                    return aevumin ? L("WarnYears", NumberFormat.Number(left / year, 1, ru), m.SettleMinYears.ToString("0.#"))
                        : L("WarnShare", NumberFormat.Number(100 * left / Math.Max(1, term.RetireAt - term.HiredAt), 0, ru), (m.SettleMinTermShare * 100).ToString("0"));
                }
            }
            var others = Instance.At(depot.Body, depot.Biome).Where(c => !c.Resident && c.Student != guest.Name).ToList();
            var points = others.Select(c => new KeyValuePair<string, int>(c.Trait, c.EndLevel)).Concat(new[] { new KeyValuePair<string, int>(guest.Trait, after) })
                .Select(x => (IRecipe)new Recipe(new Dictionary<string, int>(), new Dictionary<string, int> { [x.Key + Homestead_CrewModule.CREW_RESOURCE_SUFFIX] = ResidentRules.Points(x.Value) })).ToList();
            string why = Settlements.GrowthRefusal(depot, points.Count, points, null)
                         ?? (m == null ? null : SettleMoneyRefusal(others.Sum(c => Costs.Wage(m, c.EndLevel)) + Costs.Wage(m, after), others.Count + 1));
            return why == null ? null : L(others.Count > 0 ? "WarnNowOthers" : "WarnNow") + "\n" + why;
        }

        /// <summary>ТУ21: «Дальше по пользе: Дан, инженер 1*» — whom of the base to teach next; empty — nobody a course can begin for now would give points.</summary>
        string NextText(Depot depot)
        {
            try
            {
                var people = PeopleOf(depot);
                var best = people.Select(p => BestOf(Offers(depot, people, p))).Where(o => o != null && o.Refusal == null && o.Gain > 0).ToList();
                var first = CourseRules.Order(best.Select(o => o.AsPupil)).FirstOrDefault();
                if (first == null) return "";
                var one = best.First(o => o.Student.Name == first.Name).Student;
                return "\n" + L("Next", one.Title, Residents.TraitTitle(one.Trait), one.Level);
            }
            catch (Exception e)
            {
                if (_said.Add("next")) Debug.LogError($"[Homestead] training: who is next at {ZoneOf(depot)} not found, the message goes without it (logged once a load): {e}");
                return "";
            }
        }

        // ------------------------------------------------------------------ for the windows

        /// <summary>The zone of the last event that may have stopped the warp (ТУ21: the tab opens on it) and its number.</summary>
        internal static string EventZone { get; private set; }
        internal static long EventNumber { get; private set; }

        /// <summary>The end of a course (broken off by itself too) or of a resident's step: the message and, by its switch, a stop of the warp.</summary>
        static void Stop(string zone, string text)
        {
            EventZone = zone;
            EventNumber++;
            Autopause.Autopauses.Event(Autopause.Core.AutopauseKind.CourseDone, text);
        }

        /// <summary>UT of the next such event, for the warp to come down ahead of it: the end of a course at the space center, a step's of a resident, the whole course's of a guest (Br2-9).
        /// Infinity — none. One overdue is not counted: a course whose base is not read waits for ever.</summary>
        internal double NextEvent(double now) =>
            Courses.Select(c => c.AtBase && c.Resident ? c.StepEnd : c.End).Where(ut => ut > now).DefaultIfEmpty(double.PositiveInfinity).Min();

        internal static Depot DepotAt(string zone)
        {
            int at = zone?.IndexOf(':') ?? -1;
            return at < 1 ? null : Valve.DebtValve.DepotOf(zone.Substring(0, at), zone.Substring(at + 1)) as Depot;
        }

        /// <summary>The bases with an academy (one that waits for its berm gives no places yet) or with a course going.</summary>
        internal static List<Depot> Academies()
        {
            var reg = Routes.Fleets.Registry;
            if (Instance == null || reg == null || !reg.IsLoaded) return new List<Depot>();
            return reg.GetDepots().OfType<Depot>().Where(d => d.GetResources().Any(r => r.ResourceName == CourseTable.Places && r.Incoming > 0) || d.Modules.Any(m => m.Out.ContainsKey(CourseTable.Places)) || Instance.At(d.Body, d.Biome).Any())
                .OrderBy(d => d.Body, StringComparer.Ordinal).ThenBy(d => d.Biome, StringComparer.Ordinal).ToList();
        }

        /// <summary>His name as the player sees it: a resident is in no roster, and his name may be another's there.</summary>
        internal static string TitleOf(string name, bool resident) => resident ? name : HighLogic.CurrentGame?.CrewRoster?[name]?.displayName ?? name;

        /// <summary>What the course holds, without the place.</summary>
        internal static Dictionary<string, int> Goods(TrainingCourse c) => c.Booked.Where(kv => kv.Key != CourseTable.Places).ToDictionary(kv => kv.Key, kv => kv.Value);
        internal static string HeldText(TrainingCourse c) => GoodsText(Goods(c));

        /// <summary>ТУ13: «Курсы держат: MaterialKits 40 кг, … в сутки, до <дата>» of the base; null — no courses there.</summary>
        internal string HoldsText(string body, string biome)
        {
            var here = At(body, biome).ToList();
            if (here.Count == 0) return null;
            var sum = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in here.SelectMany(Goods)) sum[kv.Key] = (sum.TryGetValue(kv.Key, out int n) ? n : 0) + kv.Value;
            return L("Holds", GoodsText(sum), FinTab.Date(here.Max(c => c.End)));
        }

        /// <summary>The star of the training a resident has.</summary>
        internal static int TrainedOf(Depot depot, string resident) => PeopleOf(depot).FirstOrDefault(p => p.Resident && p.Name == resident)?.Trained ?? 0;

        /// <summary>Seconds of the step to <paramref name="star"/>; the numbers not read — by the rules of the space center, a resident twice as long.</summary>
        internal double StepSeconds(int star, bool resident) => (Table != null && star <= Table.MaxStar ? Table.HalfYearsOf(star, resident) : star * (resident ? 2 : 1)) * TrainingRules.HalfYear;

        /// <summary>The player's «Учить»: asked again as it is now, then the streams and the place at once — all or nothing. <paramref name="resident"/> null — a
        /// resident or a guest, by the name alone. Null — begun, else why not.</summary>
        internal string StartBaseCourse(Depot depot, string student, bool? resident, string teacher, int to, out TrainingCourse course)
        {
            course = null;
            var people = PeopleOf(depot);
            var one = people.FirstOrDefault(p => p.Name == student && (resident == null || p.Resident == resident));
            if (one == null) return L("NotHere", student);
            var o = Offer(depot, people, one, teacher, to);
            if (o.Refusal != null) return o.Refusal;
            var booked = new Dictionary<string, int>(o.Held, StringComparer.Ordinal) { [CourseTable.Places] = 1 };
            if (depot.NegotiateConsumer(new Dictionary<string, int>(booked)) is FailedNegotiationResult failed)
                return failed.MissingResources.ContainsKey(CourseTable.Places) ? L("NoPlace") : L("Lacks", GoodsText(failed.MissingResources));
            double now = Planetarium.GetUniversalTime();
            var c = course = new TrainingCourse
            {
                Zone = ZoneOf(depot), Student = one.Name, Teacher = o.Teacher.Name, Trait = one.Trait, From = o.From, To = to, Start = now, End = o.End, Step = o.From + 1,
                StepEnd = now + Table.HalfYearsOf(o.From + 1, one.Resident) * TrainingRules.HalfYear, Resident = one.Resident, TeacherResident = o.Teacher.Resident, EndLevel = o.After, Booked = booked,
            };
            Courses.Add(c);
            Autopause.Autopauses.Changed = true;
            _money.Clear();
            Debug.Log($"[Homestead] training: {c.Student} ({(c.Resident ? "resident" : "guest")}, {c.Trait} {one.Level}*, trained {c.From}*) learns at {c.Zone} from {c.Teacher} up to {c.To}* " +
                      $"(level {c.EndLevel} then), step ends at UT {c.StepEnd:F0}, course at {c.End:F0}; holds [{Brigades.BookedText(booked)}], promises {o.Promised:0} a month");
            Event(c, "start", one.Level);
            return null;
        }

        static void Event(TrainingCourse c, string what, int level) =>
            Diagnostics.CareerEvents.Fire("course", () => Diagnostics.CareerEvents.F("what", what, "kerbal", c.Student, "teacher", c.Teacher, "node", c.Zone, "resident", c.Resident,
                "from", c.From, "to", c.To, "step", c.Step, "level", level));

        /// <summary>The player's «Прервать»: the steps already over are given first. Null — done, else why not.</summary>
        internal string StopBaseCourse(string body, string biome, string student)
        {
            var c = At(body, biome).FirstOrDefault(x => x.Student == student);
            if (c == null) return L("Gone");
            if (DepotOf(c) == null) return L("NotReady");
            Steps(c, Planetarium.GetUniversalTime());
            if (Courses.Contains(c)) Close(c, null);
            return null;
        }

        // ------------------------------------------------------------------ who is tied to the base

        /// <summary>ТУ11: why the kerbal may not leave the base (as a passenger, aboard a ship, over the road), settle or stop living in it: he learns or teaches there. <paramref name="resident"/> — the
        /// base's resident is asked about, else its guest: their names may be the same. Null — he may.</summary>
        internal static string BusyAt(string body, string biome, string name, bool resident = false)
        {
            var s = Instance;
            if (s == null || s.Courses.Count == 0) return null;
            var here = s.At(body, biome).ToList();
            var c = here.FirstOrDefault(x => x.Student == name && x.Resident == resident);
            if (c != null) return L("Learns", FinTab.Date(c.End));
            c = here.FirstOrDefault(x => x.Teacher == name && x.TeacherResident == resident);
            return c == null ? null : L("Teaches", FinTab.Date(c.End));
        }

        /// <summary>The same of a guest, wherever he stays.</summary>
        internal static string BusyGuest(string name)
        {
            if (Instance == null || Instance.Courses.Count == 0) return null;
            var g = Guests.Of(name);
            return g == null ? null : BusyAt(g.Body, g.Biome, name);
        }

        /// <summary>ТУ12: a guest is off the node's list for good, whatever took him (retired, fired, dead, another mod): what he learnt till now is his, his courses end. Called before his record
        /// goes: the last star is given only to one who is still a guest here.</summary>
        internal static void GuestLeaves(string body, string biome, string name)
        {
            var s = Instance;
            if (s == null || s.Courses.Count == 0) return;
            foreach (var c in s.At(body, biome).Where(x => x.Student == name && !x.Resident || x.Teacher == name && !x.TeacherResident).ToList())
            {
                try
                {
                    var k = HighLogic.CurrentGame?.CrewRoster?[name];
                    // the editor's clock may show the future of a reverted flight
                    if (c.Teacher == name || k != null && k.rosterStatus == ProtoCrewMember.RosterStatus.Available) s.Steps(c, FinanceScenario.Now());
                    if (s.Courses.Contains(c)) s.Close(c, c.Student == name ? L("BrokenStudent", name, c.Zone) : L("BrokenTeacher", c.Student, name));
                }
                catch (Exception e)
                {
                    // his record, bed and life support go whatever happens here; the course is looked at again by the clock
                    Debug.LogError($"[Homestead] training: {name} leaves {body}:{biome}: the course of {c.Student} not closed now: {e}");
                }
            }
        }

        // ------------------------------------------------------------------ money

        /// <summary>ТУ14: what the courses of the residents promise, funds a month: the wages of the stars they will bring over those now. A course whose base or pupil is not found promises
        /// nothing: a failure here would forbid every new obligation.</summary>
        internal double PromisedPerMonth()
        {
            double sum = 0;
            if (Finances.Model == null) return 0;
            foreach (var c in Courses)
            {
                if (!c.AtBase || !c.Resident) continue;
                var r = DepotOf(c)?.Residents.FirstOrDefault(x => x.Name == c.Student);
                if (r != null) sum += CourseRules.Promised(true, r.Level, c.EndLevel, star => Costs.Wage(Finances.Model, star));
            }
            return sum;
        }

        // ------------------------------------------------------------------ time

        void TickBases(double now)
        {
            if (!Courses.Any(c => c.AtBase)) return;
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.IsLoaded || !PassengersScenario.IsLoaded) return;
            foreach (var c in Courses.Where(c => c.AtBase).ToList())
            {
                try
                {
                    var depot = DepotOf(c);
                    if (depot == null)
                    {
                        // the depot did not read, or is gone: the course waits with what it holds
                        if (_said.Add("depot " + c.Zone)) Debug.LogError($"[Homestead] training: no depot {c.Zone}: the course of {c.Student} waits for it (logged once a load)");
                        continue;
                    }
                    Steps(c, now);
                    if (!Courses.Contains(c)) continue;
                    bool student = Here(depot, c.Student, c.Resident), teacher = Here(depot, c.Teacher, c.TeacherResident);
                    if (!student || !teacher) Close(c, student ? L("BrokenTeacher", c.Student, c.Teacher) : L("BrokenStudent", c.Student, c.Zone));
                    else if (c.StepEnd <= now && _said.Add("stuck " + c.Zone + c.Student))
                    {
                        Debug.LogError($"[Homestead] training: the course of {c.Student} at {c.Zone} is overdue and its star cannot be given (see above): it holds [{Brigades.BookedText(c.Booked)}] until broken off");
                        Stop(c.Zone, L("Stuck", c.Student, c.Zone));
                    }
                }
                catch (Exception e)
                {
                    if (_said.Add("tick " + c.Zone + c.Student + e.Message)) Debug.LogError($"[Homestead] training: the course of {c.Student} at {c.Zone} not looked at (logged once a kind): {e}");
                }
            }
        }

        static bool Here(Depot depot, string name, bool resident) =>
            resident ? depot.Residents.Any(r => r.Name == name) : Guests.At(depot.Body, depot.Biome).Any(g => g.Name == name) && HighLogic.CurrentGame?.CrewRoster?[name] != null;

        /// <summary>The steps of the course over by now, one after another: a warp may have passed several. A step that fails stays where it is, logged once a kind: what is asked after
        /// it — «Прервать», a guest who leaves, a pupil who is gone — must go through.</summary>
        void Steps(TrainingCourse c, double now)
        {
            int first = -1, last = 0;
            string title = null;
            try
            {
                while (c.StepEnd <= now && Courses.Contains(c) && StepDone(c, out string who, out int was, out int level))
                {
                    if (first < 0) first = was;
                    title = who;
                    last = level;
                }
            }
            catch (Exception e)
            {
                if (_said.Add("step " + c.Zone + c.Student + e.Message)) Debug.LogError($"[Homestead] training: the star {c.Step} of {c.Student} at {c.Zone} not given (logged once a kind): {e}");
            }
            // several at once — one message
            if (first >= 0) Say(c, title, first, last, !Courses.Contains(c));
        }

        /// <summary>ТУ10: the step is learnt, the star of the pupil goes from <paramref name="was"/> to <paramref name="level"/>. False — the base or the pupil is not there, or a resident
        /// cannot be made anew from his kept node: nothing changed.</summary>
        bool StepDone(TrainingCourse c, out string title, out int was, out int level)
        {
            title = null;
            was = level = 0;
            var depot = DepotOf(c);
            if (depot == null) return false;
            if (c.Resident)
            {
                var r = depot.Residents.FirstOrDefault(x => x.Name == c.Student);
                var k = r == null ? null : Kept(r);
                if (k == null) return false;
                was = r.Level;
                title = r.Name;
                FinanceScenario.Instance?.BookDepotWages(c.StepEnd, true);   // what he earned till this minute — by the old star
                if (TrainingRules.TrainedLevel(k) < c.Step) TrainingRules.GrantTrainedLevel(k, c.Step);
                var kept = new ConfigNode(Resident.KerbalNode);
                k.Save(kept);
                int points = r.Points;
                r.Kerbal = kept;
                r.Level = level = Math.Max(was, k.experienceLevel);
                if (r.Points != points)
                {
                    string stream = r.Trait + Homestead_CrewModule.CREW_RESOURCE_SUFFIX;
                    if (!(depot.NegotiateProvider(new Dictionary<string, int> { [stream] = r.Points - points }) is OkNegotiationResult))
                        Debug.LogError($"[Homestead] training: {r.Points - points} {stream} of {r.Name}'s new star not taken by {c.Zone}");
                    Settlements.Book(depot);   // a medic's points are the settlement's too
                }
            }
            else
            {
                var k = Here(depot, c.Student, false) ? HighLogic.CurrentGame.CrewRoster[c.Student] : null;
                if (k == null) return false;
                was = k.experienceLevel;
                title = k.displayName;
                if (TrainingRules.TrainedLevel(k) < c.Step) TrainingRules.GrantTrainedLevel(k, c.Step);
                level = k.experienceLevel;
            }
            int step = c.Step, next = CourseRules.StepAfter(c.Step, c.To);
            Debug.Log($"[Homestead] training: {c.Student} at {c.Zone} learnt the star {step}, level {was} -> {level}{(next == 0 ? ", the course is over" : "")}");
            Event(c, "step", level);
            if (next == 0)
            {
                Release(c, depot);
                return true;
            }
            c.Step = next;
            c.StepEnd += StepSeconds(next, c.Resident);
            c.End = c.StepEnd + Enumerable.Range(next + 1, c.To - next).Sum(s => StepSeconds(s, c.Resident));   // the numbers may have changed since it began
            return true;
        }

        void Say(TrainingCourse c, string title, int was, int level, bool over)
        {
            string trait = Residents.TraitTitle(c.Trait), node = c.Zone;
            int points = ResidentRules.Points(level) - ResidentRules.Points(was);
            string text = c.Resident && points > 0
                ? L("StepResident", title, trait, level, node, points, FinTab.F(Finances.Model == null ? 0 : Costs.Wage(Finances.Model, level) - Costs.Wage(Finances.Model, was)))
                : L(level > was ? "StepStar" : "StepNoStar", title, trait, level, node, over ? c.To : c.Step - 1);
            if (over && !c.Resident) text += " " + L("GuestReady");
            if (!over && !c.Resident)
            {
                Messenger.DisplayMessage(text);
                return;
            }
            var depot = over ? DepotOf(c) : null;
            Stop(c.Zone, text + (depot == null ? "" : NextText(depot)));
        }

        /// <summary>What the course holds goes back to the base, and it is off the list.</summary>
        void Release(TrainingCourse c, Depot depot)
        {
            Courses.Remove(c);
            _money.Clear();
            Brigades.Release(c.Booked, c.Zone, $"course of {c.Student}", depot);
        }

        /// <summary>ТУ12: the course is broken off: the stars learnt stay, the one begun is lost, what it held is free. Without its depot it stays (there is nothing to give back to).</summary>
        void Close(TrainingCourse c, string said)
        {
            var depot = DepotOf(c);
            if (depot == null) return;
            Release(c, depot);
            Debug.Log($"[Homestead] training: the course of {c.Student} at {c.Zone} broken off at the star {c.Step} ({(said == null ? "by the player" : said)}); given back [{Brigades.BookedText(c.Booked)}]");
            Event(c, "broken", -1);
            if (said != null) Stop(c.Zone, said);
        }

        /// <summary>For «кто держит» of the valve and the lines of the windows: steps a day of the resource the courses of the base hold.</summary>
        internal int HeldAt(string body, string biome, string resource) => At(body, biome).Sum(c => c.Booked.TryGetValue(resource, out int n) ? n : 0);

        /// <summary>Whose courses hold it: «Вал, Дан».</summary>
        internal string HoldersAt(string body, string biome, string resource) =>
            string.Join(", ", At(body, biome).Where(c => c.Booked.ContainsKey(resource)).Select(c => c.Student).ToArray());

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>MCP: the kerbals of the base and its courses.</summary>
        public static string McpState(string body, string biome)
        {
            var depot = Valve.DebtValve.DepotOf(body, biome) as Depot;
            if (Instance == null || depot == null) return "no scenario or no depot";
            var lines = PeopleOf(depot).Select(p => $"{p.Name} {p.Trait} {p.Level}* trained {p.Trained}* xp {p.Xp:0.#} {(p.Resident ? "resident" : "guest")}{(p.Barred == null ? "" : " — " + p.Barred)}").ToList();
            lines.Insert(0, $"{ZoneOf(depot)}: places {Free(depot, CourseTable.Places)} free of {depot.GetResources().Where(r => r.ResourceName == CourseTable.Places).Sum(r => r.Incoming)}; " +
                            $"promised {Instance.PromisedPerMonth():0} a month; unread {Instance._unread.Count}");
            double now = Planetarium.GetUniversalTime();
            lines.AddRange(Instance.At(body, biome).Select(c => $"COURSE {c.Student} ({(c.Resident ? "resident" : "guest")}) from {c.Teacher}: {c.From}* -> {c.To}*, step {c.Step} in {(c.StepEnd - now) / Routes.Fleets.DaySeconds:0.##} d, " +
                                                          $"end in {(c.End - now) / Routes.Fleets.DaySeconds:0.##} d, level then {c.EndLevel}; holds [{Brigades.BookedText(c.Booked)}]"));
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>MCP (god mode, mcp_* saves): begins a course; teacher "" — the one the rules pick.</summary>
        public static string McpStart(string body, string biome, string name, int star, string teacher)
        {
            if (!(Valve.DebtValve.DepotOf(body, biome) is Depot depot)) return "no depot";
            return (Instance.StartBaseCourse(depot, name, null, string.IsNullOrEmpty(teacher) ? null : teacher, star, out _) ?? "ok") + "\n" + McpState(body, biome);
        }

        public static string McpStop(string body, string biome, string name) => (Instance.StopBaseCourse(body, biome, name) ?? "ok") + "\n" + McpState(body, biome);

        /// <summary>MCP: the step of the pupil's course ends in so many seconds, the rest of the course comes as much nearer; below 0 — in the past.</summary>
        public static string McpEndIn(string name, double seconds)
        {
            var c = Instance?.Courses.FirstOrDefault(x => x.AtBase && x.Student == name);
            if (c == null) return "no course of " + name;
            double by = c.StepEnd - (Planetarium.GetUniversalTime() + seconds);
            c.StepEnd -= by;
            c.End -= by;
            return McpState(c.Body, c.Biome);
        }

        /// <summary>MCP: a flight in the career log of a kerbal of the roster («Orbit:Mun,Land:Mun»): the experience of flights.</summary>
        public static string McpFlew(string name, string entries)
        {
            var k = HighLogic.CurrentGame?.CrewRoster?[name];
            if (k == null) return "no kerbal " + name;
            foreach (string e in entries.Split(','))
            {
                var bits = e.Split(':');
                k.careerLog.AddEntry(new FlightLog.Entry(k.careerLog.Flight, bits[0].Trim(), bits.Length > 1 ? bits[1].Trim() : "Kerbin"));
            }
            k.careerLog.AddFlight();
            TrainingRules.Recalculate(k);
            return $"{name}: xp {k.experience}, level {k.experienceLevel}";
        }
    }

    /// <summary>What the residents' courses promise, among the colonies' obligations (not among their running lines: nothing is paid until the star is there). Registered once, at the start.</summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class CourseMoney : MonoBehaviour
    {
        void Awake()
        {
            FinanceScenario.WolfRateSources.Add(() => TrainingScenario.Instance?.PromisedPerMonth() ?? 0);
            Destroy(this);
        }
    }
}
