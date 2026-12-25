using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;

// Pure numbers and rules of the courses at the bases (todo/training-tz.md, rules_training.txt ТУ1–ТУ21). No KSP or Unity types in this folder: compiled into
// Homestead.Tests too. The space center's own training (TrainingRules) has nothing of this.
namespace Homestead.Training.Core
{
    /// <summary>What the course of one star holds of the base's free streams the whole time, steps a day by resource (ТУ7).</summary>
    public sealed class CourseStep
    {
        public readonly Dictionary<string, int> Guest = new Dictionary<string, int>(StringComparer.Ordinal), Resident = new Dictionary<string, int>(StringComparer.Ordinal);
        public Dictionary<string, int> Of(bool resident) => resident ? Resident : Guest;
    }

    /// <summary>The professions that take the same goods.</summary>
    public sealed class CourseGroup
    {
        public string Name;
        public readonly List<string> Traits = new List<string>();
        /// <summary>By star: [0] — the course of the 1st.</summary>
        public CourseStep[] Steps;
    }

    /// <summary>The node HOMESTEAD_TRAINING (GameData/Homestead/Economy/Training.cfg, tools/gen_training.py): every number of the courses at the bases.</summary>
    public sealed class CourseTable
    {
        public const string NodeName = "HOMESTEAD_TRAINING";
        /// <summary>The abstract stream of an academy: 1 = a place of one pupil (ТУ4). No route and no road carries it.</summary>
        public const string Places = "TrainingPlaces";

        /// <summary>Places an academy gives (its recipe has them too: this is for the texts).</summary>
        public int PerAcademy;
        /// <summary>How fast a resident learns beside its work, of a guest's pace (ТУ6).</summary>
        public double ResidentPace;
        /// <summary>Half-years of Kerbin a guest learns a star: [0] — the 1st.</summary>
        public int[] HalfYears;
        /// <summary>The highest star a teacher teaches, by the teacher's own star, 0 to 5 (ТУ5).</summary>
        public int[] Teaches;
        public readonly List<CourseGroup> Groups = new List<CourseGroup>();

        public int MaxStar => HalfYears.Length;

        /// <summary>Null — a profession the model does not know: it is not taught at a base.</summary>
        public CourseGroup GroupOf(string trait) => Groups.FirstOrDefault(g => g.Traits.Contains(trait));

        /// <summary>The highest star a teacher of this level teaches; 0 — none.</summary>
        public int CapOf(int teacher) => teacher < 0 ? 0 : Teaches[Math.Min(teacher, Teaches.Length - 1)];

        /// <summary>Half-years of the course of one star, and of the whole course from star to star.</summary>
        public double HalfYearsOf(int star, bool resident) => HalfYears[star - 1] / (resident ? ResidentPace : 1);
        public double HalfYearsOf(int from, int to, bool resident)
        {
            double sum = 0;
            for (int s = from + 1; s <= to; s++) sum += HalfYearsOf(s, resident);
            return sum;
        }

        /// <summary>ТУ9: the whole course holds the most of each resource any of its steps does, from the first day.</summary>
        public Dictionary<string, int> Held(CourseGroup group, int from, int to, bool resident)
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int s = from + 1; s <= to; s++)
                foreach (var kv in group.Steps[s - 1].Of(resident))
                    if (!d.TryGetValue(kv.Key, out int had) || had < kv.Value) d[kv.Key] = kv.Value;
            return d;
        }

        /// <summary>ТУ9: tonnes the course holds in all, taught at once and star by star. <paramref name="stepKg"/> — kg of a step of the resource, <paramref name="halfYearDays"/> — days of
        /// Kerbin in a half-year.</summary>
        public void Tonnes(CourseGroup group, int from, int to, bool resident, Func<string, double> stepKg, double halfYearDays, out double atOnce, out double byStar)
        {
            double Kg(int a, int b) => Held(group, a, b, resident).Sum(kv => kv.Value * stepKg(kv.Key)) * HalfYearsOf(a, b, resident) * halfYearDays / 1000;
            atOnce = Kg(from, to);
            byStar = 0;
            for (int s = from; s < to; s++) byStar += Kg(s, s + 1);
        }

        static FormatException Bad(string what) => new FormatException($"{NodeName}: {what}");

        static int[] Whole(RawNode n, string key)
        {
            var bits = (n.Get(key) ?? "").Split(',');
            var v = new int[bits.Length];
            for (int i = 0; i < bits.Length; i++)
                if (!int.TryParse(bits[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i]) || v[i] < 0) throw Bad($"{key} «{n.Get(key)}» is not a list of whole numbers");
            return v;
        }

        static void Goods(RawNode n, string key, Dictionary<string, int> into, string where)
        {
            var bits = (n.Get(key) ?? "").Split(',');
            if (bits.Length < 2 || bits.Length % 2 != 0) throw Bad($"{where}: {key} «{n.Get(key)}» is not «resource,steps,…»");
            for (int i = 0; i < bits.Length; i += 2)
            {
                string name = bits[i].Trim();
                if (name.Length == 0 || into.ContainsKey(name) || !int.TryParse(bits[i + 1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int steps) || steps < 1)
                    throw Bad($"{where}: {key} «{n.Get(key)}»");
                into[name] = steps;
            }
        }

        /// <summary>Reads the node; throws FormatException with what is wrong.</summary>
        public static CourseTable Parse(RawNode n)
        {
            if (n == null) throw new FormatException($"no {NodeName} node");
            var t = new CourseTable { HalfYears = Whole(n, "halfYears"), Teaches = Whole(n, "teaches") };
            var places = Whole(n, "places");
            if (places.Length != 1 || places[0] < 1) throw Bad($"places «{n.Get("places")}»");
            t.PerAcademy = places[0];
            if (!double.TryParse(n.Get("residentPace"), NumberStyles.Float, CultureInfo.InvariantCulture, out t.ResidentPace) || !(t.ResidentPace > 0 && t.ResidentPace <= 1))
                throw Bad($"residentPace «{n.Get("residentPace")}» is not above 0 and up to 1");
            if (t.HalfYears.Any(h => h < 1)) throw Bad($"halfYears «{n.Get("halfYears")}»: a star with no time");
            if (t.Teaches.Length != 6 || t.Teaches.Any(x => x > t.MaxStar)) throw Bad($"teaches «{n.Get("teaches")}»: six numbers, a teacher of 0 to 5 stars, none above {t.MaxStar}");
            foreach (var g in n.All("GROUP"))
            {
                var group = new CourseGroup { Name = g.Get("name"), Steps = new CourseStep[t.MaxStar] };
                if (string.IsNullOrEmpty(group.Name)) throw Bad("a GROUP without a name");
                foreach (string trait in (g.Get("traits") ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                {
                    if (t.GroupOf(trait) != null || group.Traits.Contains(trait)) throw Bad($"GROUP {group.Name}: {trait} twice");
                    group.Traits.Add(trait);
                }
                if (group.Traits.Count == 0) throw Bad($"GROUP {group.Name}: no traits");
                foreach (var s in g.All("STEP"))
                {
                    var star = Whole(s, "star");
                    if (star.Length != 1 || star[0] < 1 || star[0] > t.MaxStar || group.Steps[star[0] - 1] != null) throw Bad($"GROUP {group.Name}: STEP star «{s.Get("star")}»");
                    var step = group.Steps[star[0] - 1] = new CourseStep();
                    Goods(s, "need", step.Guest, $"GROUP {group.Name} star {star[0]}");
                    Goods(s, "needResident", step.Resident, $"GROUP {group.Name} star {star[0]}");
                }
                if (group.Steps.Any(s => s == null)) throw Bad($"GROUP {group.Name}: not every star up to {t.MaxStar} has its STEP");
                t.Groups.Add(group);
            }
            if (t.Groups.Count == 0) throw Bad("no GROUP");
            return t;
        }
    }
}
