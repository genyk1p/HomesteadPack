using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;

// Industrial departments (todo/departments-tz.md, D-1, D-2; rules — tools/wolf_economy/economy/rules_departments.txt, ОТ1–ОТ48).
// No KSP or Unity types here: these files are also compiled into Homestead.Tests.
namespace Homestead.Departments.Core
{
    /// <summary>
    /// The industrial departments a part or a module needs to be built away from Kerbin (ОТ5): H heavy industry, N nuclear,
    /// P precision. Not the finance module's departments (Finance.Core.Dept: ships, science, construction).
    /// </summary>
    [Flags]
    public enum DeptSet
    {
        None = 0,
        H = 1,
        N = 2,
        P = 4,
    }

    /// <summary>A job of a body's queue the department valve would stop (<see cref="DepartmentRules.Stalled{T}"/>).</summary>
    public struct Stall<T>
    {
        public T Job;
        /// <summary>The departments it needs that the body would not have.</summary>
        public DeptSet Missing;
    }

    /// <summary>The rules of the industrial departments without KSP (D-1).</summary>
    public static class DepartmentRules
    {
        /// <summary>Letters in the order the files and windows write them (ОТ5).</summary>
        public const string Order = "HNP";

        /// <summary>«No department» in GameData/Homestead/Economy/Departments.cfg.</summary>
        public const string NoneText = "-";

        static readonly DeptSet[] ByLetter = { DeptSet.H, DeptSet.N, DeptSet.P };

        /// <summary>ОТ14: the abstract streams a department's module gives its node (the outputs of its recipes, D-0); nothing
        /// consumes them, no route carries them.</summary>
        public const string HeavyStream = "DeptHeavy", NuclearStream = "DeptNuclear", PrecisionStream = "DeptPrecision";

        /// <summary>The department of a stream (ОТ14); None — not a department's.</summary>
        public static DeptSet OfStream(string resource) =>
            resource == HeavyStream ? DeptSet.H : resource == NuclearStream ? DeptSet.N : resource == PrecisionStream ? DeptSet.P
                : DeptSet.None;

        /// <summary>The stream of one department; null — not a single department.</summary>
        public static string StreamOf(DeptSet one) =>
            one == DeptSet.H ? HeavyStream : one == DeptSet.N ? NuclearStream : one == DeptSet.P ? PrecisionStream : null;

        /// <summary>
        /// ОТ1, ОТ2, ОТ14: the departments present on a body — from the streams (resource, Incoming) of all its nodes, the
        /// surface of any biome and the orbit alike: a department's stream with Incoming above 0 at any of them. (A body is its
        /// nodes' Body by name; a moon is its own body.)
        /// </summary>
        public static DeptSet Present(IEnumerable<KeyValuePair<string, int>> streams)
        {
            var set = DeptSet.None;
            if (streams == null)
                return set;
            foreach (var s in streams)
                if (s.Value > 0)
                    set |= OfStream(s.Key);
            return set;
        }

        /// <summary>
        /// The departments of a file's letters: «-» — none; otherwise letters of <see cref="Order"/>, each once, in any order.
        /// False for anything else, a missing or empty value too (a damaged file must not read as «no department»; then
        /// <paramref name="set"/> is None).
        /// </summary>
        public static bool TryParse(string text, out DeptSet set)
        {
            set = DeptSet.None;
            string t = text?.Trim() ?? "";
            if (t.Length == 0)
                return false;
            if (t == NoneText)
                return true;
            foreach (char c in t)
            {
                int i = Order.IndexOf(c);
                if (i < 0 || (set & ByLetter[i]) != 0)
                {
                    set = DeptSet.None;
                    return false;
                }
                set |= ByLetter[i];
            }
            return true;
        }

        /// <summary>The letters of a set in the order of <see cref="Order"/>; «» for none.</summary>
        public static string Letters(DeptSet set)
        {
            var s = "";
            for (int i = 0; i < ByLetter.Length; i++)
                if ((set & ByLetter[i]) != 0)
                    s += Order[i];
            return s;
        }

        /// <summary>
        /// How far above the threshold a part's own mass may be and still count as at it, t: 15 parts of the table weigh
        /// exactly 5,0 t (the 3,75 m frame, the depot), and the game's part.mass − the inventory's mass in float leaves a frame
        /// with a cargo at 5,0000005 t; the nearest heavier part of the table is 5,0625 t.
        /// </summary>
        public const double MassToleranceT = 1e-3;

        /// <summary>
        /// ОТ15: a part needs its record's letters, and H too when its own dry mass — without the inventory items it holds,
        /// with TweakScale and its B9 variant — is above <paramref name="bigPartT"/> (by more than
        /// <see cref="MassToleranceT"/>). A mass that is not a number counts as heavy (a wrong mass must not let a part past
        /// H). ОТ16: a module's recipe has no threshold.
        /// </summary>
        public static DeptSet ForPart(DeptSet record, double ownMassT, double bigPartT) =>
            ownMassT <= bigPartT + MassToleranceT ? record : record | DeptSet.H;

        /// <summary>
        /// ОТ35: what a body lacks of <paramref name="needed"/> with <paramref name="present"/> on its nodes; nothing on the home
        /// body (ОТ3: Kerbin and its low orbit are always open).
        /// </summary>
        public static DeptSet Check(bool homeBody, DeptSet present, DeptSet needed) =>
            homeBody ? DeptSet.None : needed & ~present;

        /// <summary>
        /// ОТ19: a part or recipe without a record is built on the home body only — away from it, <paramref name="noRecord"/>
        /// names refuse the order.
        /// </summary>
        public static bool NoRecordRefuses(bool homeBody, int noRecord) => !homeBody && noRecord > 0;

        /// <summary>
        /// ОТ12, D-6: the jobs of a body that stand with <paramref name="present"/> departments (before the valve takes one, the
        /// window names them): each job and what it would lack. Nothing on the home body.
        /// </summary>
        public static List<Stall<T>> Stalled<T>(IEnumerable<KeyValuePair<T, DeptSet>> jobs, bool homeBody, DeptSet present)
        {
            var out_ = new List<Stall<T>>();
            if (jobs == null)
                return out_;
            foreach (var j in jobs)
            {
                var missing = Check(homeBody, present, j.Value);
                if (missing != DeptSet.None)
                    out_.Add(new Stall<T> { Job = j.Key, Missing = missing });
            }
            return out_;
        }
    }

    /// <summary>
    /// A module of a colony with one recipe as the list writes it (MODULE of Departments.cfg): the departments it needs (ОТ16) and
    /// what its build on the spot needs (D-4; rules_departments.txt ОТ24–ОТ28, departments_modules_out.csv).
    /// </summary>
    public sealed class ModuleBuild
    {
        /// <summary>The part as the game names it, and the recipe's RecipeKey.</summary>
        public string Part, RecipeKey;
        public DeptSet Needed;
        /// <summary>The module with this recipe, t (А2) — and the CP·days of its build (ОТ28: a CP·day a tonne).</summary>
        public double MassT;
        /// <summary>Its price without the materials, funds (ОТ24, work_f): what the placing pays is this × the experience
        /// multiplier of the part and recipe (<see cref="ModuleBuildRules.Price"/>).</summary>
        public double WorkF;
        /// <summary>The tonnes of each material its build gathers (ОТ26).</summary>
        public readonly Dictionary<string, double> Materials = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>ОТ27: the uranium sealed in it — a material of its build too, in its own units (the recipe's SealedFuel; the
        /// small fission plant: EnrichedUranium 15); null and 0 — none.</summary>
        public string Uranium;
        public double UraniumUnits;
    }

    /// <summary>ОТ36: a craft's departments, by department (<see cref="DepartmentTable.Summary"/>).</summary>
    public sealed class DeptSummary
    {
        /// <summary>The union of what the copies need.</summary>
        public DeptSet Needed;
        /// <summary>Per department (one letter): the copies needing it.</summary>
        public readonly Dictionary<DeptSet, int> Copies = new Dictionary<DeptSet, int>();
        /// <summary>Per department (one letter): the parts needing it and their copies, most first, then by name.</summary>
        public readonly Dictionary<DeptSet, List<KeyValuePair<string, int>>> Parts = new Dictionary<DeptSet, List<KeyValuePair<string, int>>>();
        /// <summary>The copies needing no department.</summary>
        public int None;
        /// <summary>The names the list has not, once each in the order met (away from Kerbin they refuse the craft, ОТ19).</summary>
        public readonly List<string> NoRecord = new List<string>();
    }

    /// <summary>A copy of a craft as the departments read it (D-7): its part as the game names it, a module of a colony's RecipeKey
    /// (null — not such a module), its own dry mass, t — without the items it holds (they are copies of their own, ОТ36).</summary>
    public struct DeptCopy
    {
        public string Part, RecipeKey;
        public double OwnMassT;
        /// <summary>Copies it stands for — a stack of items in a container is one entry (0 or below counts as 1). The lock
        /// (<see cref="DepartmentTable.Needed"/>) is a union and does not read it; the window's counts do (Summary).</summary>
        public int Quantity;
    }

    /// <summary>Why a module's build or a ship of the yard in a node's queue stands before its brigades and materials are looked at
    /// (ОТ35, ОТ37; D-4, D-7).</summary>
    public enum ModuleStop
    {
        /// <summary>Nothing of the departments stops it.</summary>
        None,
        /// <summary>The switch «Отделы» is off and the node is away from the home body: it stands as without a department.</summary>
        Off,
        /// <summary>Its body lacks a department it needs.</summary>
        Departments,
    }

    /// <summary>The rules of a module's build on the spot without KSP (D-4; ОТ24, ОТ35, ОТ37).</summary>
    public static class ModuleBuildRules
    {
        /// <summary>ОТ24: what the placing pays, all at once — the work × the experience multiplier (no materials: they gather by
        /// the reserves); NaN for numbers that are not (the caller refuses then).</summary>
        public static double Price(double workF, double multiplier) =>
            workF >= 0 && multiplier > 0 && !double.IsInfinity(workF) && !double.IsInfinity(multiplier) ? workF * multiplier : double.NaN;

        /// <summary>
        /// ОТ35 (the condition «может идти» of this work only), ОТ37: what stops the build now — on the home body nothing (ОТ3);
        /// away from it the switch off stops it whatever it needs, else the departments its body lacks
        /// (<paramref name="missing"/>).
        /// </summary>
        public static ModuleStop Stops(bool on, bool homeBody, DeptSet present, DeptSet needed, out DeptSet missing)
        {
            missing = DepartmentRules.Check(homeBody, present, needed);
            if (homeBody) return ModuleStop.None;
            if (!on) return ModuleStop.Off;
            return missing != DeptSet.None ? ModuleStop.Departments : ModuleStop.None;
        }
    }

    /// <summary>
    /// The list of departments of the game (D-2): node HOMESTEAD_DEPARTMENTS of GameData/Homestead/Economy/Departments.cfg,
    /// written by KSPMods/Homestead/tools/gen_economy.py from the model's departments_parts_out.csv and
    /// departments_modules_out.csv. A part by its name as the game knows it; a module of a colony by its part and RecipeKey
    /// (a module's part has no part record: without its recipe it is «no record», ОТ16, ОТ19), with its build (D-4).
    /// </summary>
    public sealed class DepartmentTable
    {
        public const string NodeName = "HOMESTEAD_DEPARTMENTS";

        readonly Dictionary<string, DeptSet> parts = new Dictionary<string, DeptSet>(StringComparer.Ordinal);
        readonly Dictionary<string, Dictionary<string, ModuleBuild>> modules =
            new Dictionary<string, Dictionary<string, ModuleBuild>>(StringComparer.Ordinal);

        /// <summary>ОТ15: a part heavier than this (t, its own dry mass) needs H too (balance.toml [departments] big_part_t).</summary>
        public double BigPartT { get; private set; }

        public int PartCount => parts.Count;

        public int RecipeCount { get; private set; }

        /// <summary>
        /// What a part — or a module of a colony with its recipe — needs (ОТ15, ОТ16); <paramref name="noRecord"/> — the list
        /// knows neither (ОТ19), then None.
        /// </summary>
        public DeptSet Required(string part, string recipeKey, double ownMassT, out bool noRecord)
        {
            noRecord = false;
            if (part != null && modules.TryGetValue(part, out var recipes))
            {
                if (recipeKey != null && recipes.TryGetValue(recipeKey, out var r))
                    return r.Needed;
                noRecord = true;
                return DeptSet.None;
            }
            if (part != null && parts.TryGetValue(part, out var letters))
                return DepartmentRules.ForPart(letters, ownMassT, BigPartT);
            noRecord = true;
            return DeptSet.None;
        }

        /// <summary>The part is a module of a colony in the list (its records are its recipes).</summary>
        public bool IsModule(string part) => part != null && modules.ContainsKey(part);

        /// <summary>
        /// D-7 (ОТ15, ОТ16, ОТ19, ОТ36, ОТ40): what a craft needs — the union over its copies, the parts and the items in their
        /// containers alike, each its own record (a part by its letters and its own dry mass against the threshold, a module of a
        /// colony by its recipe); the names the list has not go to <paramref name="noRecord"/> (each once, in the order met; null —
        /// not wanted) and add nothing.
        /// </summary>
        public DeptSet Needed(IEnumerable<DeptCopy> copies, List<string> noRecord)
        {
            var set = DeptSet.None;
            if (copies == null) return set;
            foreach (var c in copies)
            {
                var r = Required(c.Part, c.RecipeKey, c.OwnMassT, out bool none);
                if (none)
                {
                    if (noRecord != null && !noRecord.Contains(c.Part ?? "")) noRecord.Add(c.Part ?? "");
                    continue;
                }
                set |= r;
            }
            return set;
        }

        /// <summary>
        /// ОТ36 (D-8): what a craft needs, by department, for the yard's window — every copy (parts and items alike, each its own
        /// record, as <see cref="Needed"/>) counted under each department it needs (a copy needing H and P counts under both), the
        /// parts under each by copies, most first (then by name); the copies needing none; the names the list has not (once each,
        /// in the order met). Pure: the window turns names into titles.
        /// </summary>
        public DeptSummary Summary(IEnumerable<DeptCopy> copies)
        {
            var s = new DeptSummary();
            var counts = new Dictionary<DeptSet, Dictionary<string, int>>();
            if (copies != null)
                foreach (var c in copies)
                {
                    var r = Required(c.Part, c.RecipeKey, c.OwnMassT, out bool none);
                    string name = c.Part ?? "";
                    int q = Math.Max(1, c.Quantity);
                    if (none)
                    {
                        if (!s.NoRecord.Contains(name)) s.NoRecord.Add(name);
                        continue;
                    }
                    if (r == DeptSet.None)
                    {
                        s.None += q;
                        continue;
                    }
                    s.Needed |= r;
                    foreach (var one in new[] { DeptSet.H, DeptSet.N, DeptSet.P })
                    {
                        if ((r & one) == 0) continue;
                        if (!counts.TryGetValue(one, out var byPart)) counts[one] = byPart = new Dictionary<string, int>(StringComparer.Ordinal);
                        byPart.TryGetValue(name, out int n);
                        byPart[name] = n + q;
                    }
                }
            foreach (var kv in counts)
            {
                s.Copies[kv.Key] = kv.Value.Values.Sum();
                s.Parts[kv.Key] = kv.Value.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
            }
            return s;
        }

        /// <summary>D-4: a module of a colony with its recipe, as its build on the spot needs it; null — the list has not the pair.</summary>
        public ModuleBuild Build(string part, string recipeKey) =>
            part != null && recipeKey != null && modules.TryGetValue(part, out var recipes) && recipes.TryGetValue(recipeKey, out var b)
                ? b : null;

        /// <summary>Every module and recipe of the list (D-8's window lists the open ones; MCP checks them against the game).</summary>
        public IEnumerable<ModuleBuild> Builds
        {
            get
            {
                foreach (var recipes in modules.Values)
                    foreach (var b in recipes.Values)
                        yield return b;
            }
        }

        static double Positive(RawNode n, string key, string what)
        {
            string v = n.Get(key);
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || !(d > 0) || double.IsInfinity(d))
                throw new FormatException($"{NodeName}: {what}: {key} «{v ?? "missing"}» is not a number above 0");
            return d;
        }

        /// <summary>A MODULE's build (D-4): mass, work, MATERIALS (one at least, each above 0), uranium «Resource,amount» or none.</summary>
        static void ReadBuild(RawNode m, ModuleBuild b, string what)
        {
            b.MassT = Positive(m, "mass", what);
            b.WorkF = Positive(m, "work", what);
            var mats = m.All("MATERIALS").ToList();
            if (mats.Count != 1)
                throw new FormatException($"{NodeName}: {what}: {mats.Count} MATERIALS nodes (need one)");
            foreach (var v in mats[0].Values)
            {
                string name = v.Key?.Trim();
                if (string.IsNullOrEmpty(name) || b.Materials.ContainsKey(name))
                    throw new FormatException($"{NodeName}: {what}: a material without a name or twice ({name})");
                if (!double.TryParse(v.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double t) || !(t > 0) ||
                    double.IsInfinity(t))
                    throw new FormatException($"{NodeName}: {what}: {name} = {v.Value} is not tonnes above 0");
                b.Materials[name] = t;
            }
            if (b.Materials.Count == 0)
                throw new FormatException($"{NodeName}: {what}: no material");
            string u = m.Get("uranium");
            if (u == null) return;
            var bits = u.Split(',');
            if (bits.Length != 2 || bits[0].Trim().Length == 0 ||
                !double.TryParse(bits[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double units) || !(units > 0) ||
                double.IsInfinity(units))
                throw new FormatException($"{NodeName}: {what}: uranium «{u}» (Resource,units above 0)");
            b.Uranium = bits[0].Trim();
            b.UraniumUnits = units;
            if (b.Materials.ContainsKey(b.Uranium))
                throw new FormatException($"{NodeName}: {what}: {b.Uranium} both a material and the uranium");
        }

        /// <summary>The list from its node; FormatException on a bad file (a value that is not letters, a part twice, a module's
        /// part with a part record, a threshold not above 0, a module's build not read).</summary>
        public static DepartmentTable Parse(RawNode node)
        {
            if (node == null)
                throw new FormatException($"no {NodeName} node");
            var t = new DepartmentTable();
            string big = node.Get("bigPartT");
            if (!double.TryParse(big, NumberStyles.Float, CultureInfo.InvariantCulture, out double b) || !(b > 0) ||
                double.IsInfinity(b))
                throw new FormatException($"{NodeName}: bigPartT {big ?? "missing"} is not a number of tonnes above 0");
            t.BigPartT = b;
            foreach (var m in node.All("MODULE"))
            {
                string part = m.Get("part")?.Trim(), key = m.Get("recipe")?.Trim(), text = m.Get("letters");
                if (string.IsNullOrEmpty(part) || string.IsNullOrEmpty(key))
                    throw new FormatException($"{NodeName}: a MODULE without part or recipe");
                if (!DepartmentRules.TryParse(text, out var set))
                    throw new FormatException($"{NodeName}: MODULE {part} {key}: letters «{text ?? "missing"}» (letters of " +
                                              $"{DepartmentRules.Order} or «-»)");
                if (!t.modules.TryGetValue(part, out var recipes))
                    t.modules[part] = recipes = new Dictionary<string, ModuleBuild>(StringComparer.Ordinal);
                if (recipes.ContainsKey(key))
                    throw new FormatException($"{NodeName}: MODULE {part} {key} twice");
                var build = new ModuleBuild { Part = part, RecipeKey = key, Needed = set };
                ReadBuild(m, build, $"MODULE {part} {key}");
                recipes[key] = build;
                t.RecipeCount++;
            }
            int lists = 0;
            foreach (var p in node.All("PARTS"))
            {
                lists++;
                foreach (var v in p.Values)
                {
                    string name = v.Key?.Trim();
                    if (string.IsNullOrEmpty(name))
                        throw new FormatException($"{NodeName}: a part without a name");
                    if (!DepartmentRules.TryParse(v.Value, out var set))
                        throw new FormatException($"{NodeName}: {name} = {v.Value}: not letters of {DepartmentRules.Order} or «-»");
                    if (t.parts.ContainsKey(name))
                        throw new FormatException($"{NodeName}: {name} twice");
                    if (t.modules.ContainsKey(name))
                        throw new FormatException($"{NodeName}: {name} is a module of a colony — its records are its recipes");
                    t.parts[name] = set;
                }
            }
            if (lists != 1)
                throw new FormatException($"{NodeName}: {lists} PARTS nodes (need one)");
            return t;
        }
    }
}
