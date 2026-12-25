using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Trials.Core
{
    /// <summary>A process whose output counts towards a group (Т5): kind — kerbalism (a Kerbalism process, its broker named
    /// as the process; «Greenhouse» — the greenhouses' broker), kspie (a KSPIE refinery activity's class), stock (a stock
    /// converter); name — that process, broker, class or ConverterName.</summary>
    public sealed class TrialProcess
    {
        public string Kind;
        public string Name;
        /// <summary>The game's resource this process counts instead of the group's (Trials.cfg «kind:name@Resource», ИС-К13: the
        /// KSPIE alternative of САБАТЬЕ makes Methane gas, the same kg of M_min); null — the
        /// group's <see cref="TrialGroup.Resources"/>.</summary>
        public string Resource;

        /// <summary>The prefix of a stock converter's own broker (TrialCounter gives each converter Kerbalism runs in the
        /// background a broker of its ConverterName instead of the shared «StockConverter»).</summary>
        public const string StockBrokerPrefix = "StockConverter:";

        /// <summary>The prefix under which the step carries a KSPIE process's output: the fork's counter (FNPlugin.Refinery.
        /// TrialOutput), taken in Kerbalism's step of the vessel, goes into the step as if a broker «kspie:&lt;class&gt;» made it —
        /// Kerbalism has no such broker.</summary>
        public const string KspieBrokerPrefix = "kspie:";

        /// <summary>The broker that carries this process's output in a step: a Kerbalism process's — its name; a stock
        /// converter's — <see cref="StockBrokerPrefix"/> + ConverterName; a KSPIE activity's or factory's —
        /// <see cref="KspieBrokerPrefix"/> + its class. Worked out once (the trial counter asks it every step of every vessel):
        /// Kind and Name are set before it is asked.</summary>
        public string Broker => broker ?? (broker = Kind == "kerbalism" ? Name : Kind == "stock" ? StockBrokerPrefix + Name
            : Kind == "kspie" ? KspieBrokerPrefix + Name : null);
        string broker;

        /// <summary>A process of Trials.cfg, «kind:name[@Resource]»: the name may hold spaces, «=» and «&amp;» («Alumina =&gt;
        /// Aluminium &amp; LOX»), not a colon before it; «@Resource» — what follows the last «@», trimmed (an empty one stays empty:
        /// TrialTable.Build refuses it). No colon — the whole text is the kind and the name is empty (Build refuses it).</summary>
        public static TrialProcess Parse(string text)
        {
            var i = text?.IndexOf(':') ?? -1;
            if (i <= 0)
                return new TrialProcess { Kind = text, Name = "" };
            var rest = text.Substring(i + 1);
            var at = rest.LastIndexOf('@');
            return new TrialProcess
            {
                Kind = text.Substring(0, i).Trim(),
                Name = (at < 0 ? rest : rest.Substring(0, at)).Trim(),
                Resource = at < 0 ? null : rest.Substring(at + 1).Trim(),
            };
        }
    }

    /// <summary>
    /// A group of field trials (todo/trials-tz.md, Т1; rules — economy/rules_trials.txt): the recipes it closes until its trial
    /// is passed, and what passes it (Т5: <see cref="MinKg"/> made in flight of the game's <see cref="Resource"/> — or of a
    /// process's own resource, ИС-К13: everything counted is <see cref="CountedResources"/>). Numbers and
    /// lists are the model's — GameData/Homestead/Trials/Trials.cfg, written by tools/gen_economy.py from trials_out.csv.
    /// </summary>
    public sealed class TrialGroup
    {
        /// <summary>ASCII key (AIR, ELECTROLYSIS…; tools/trial_names.csv): the group's name in the save; the player's name is
        /// #LOC_Homestead_TRIAL_&lt;Key&gt;.</summary>
        public string Key;
        /// <summary>one — its process; any — any of its processes; all — a step counts while every process makes (Т5).</summary>
        public string Mode;
        public double MinKg;
        /// <summary>The game's resource its processes count; several joined by «+» (ЭКЗОТИКА: «Silicon+Aluminium+Carbon+Beryllium»).
        /// A process with a resource of its own counts that one instead — what the group counts at all is
        /// <see cref="CountedResources"/>.</summary>
        public string Resource;
        public double Science;

        /// <summary><see cref="Resource"/> split at «+» and trimmed, worked out once (asked every step of every vessel); empty
        /// when there is none. Resource is set before it is asked.</summary>
        public string[] Resources => resources ?? (resources = string.IsNullOrEmpty(Resource) ? new string[0]
            : Resource.Split('+').Select(r => r.Trim()).Where(r => r.Length > 0).ToArray());
        string[] resources;

        /// <summary>Every resource a process of the group counts: <see cref="Resources"/> when a process counts the group's,
        /// and each process's own (<see cref="TrialProcess.Resource"/>), no repeats. Worked out once, like Resources: Resource
        /// and Processes are set before it is asked.</summary>
        public string[] CountedResources
        {
            get
            {
                if (counted != null)
                    return counted;
                var list = new List<string>();
                foreach (var p in Processes ?? new List<TrialProcess>())
                    if (p == null)
                        continue;
                    else if (p.Resource == null)
                        list.AddRange(Resources);
                    else
                        list.Add(p.Resource);
                return counted = list.Distinct(StringComparer.Ordinal).ToArray();
            }
        }
        string[] counted;

        /// <summary>The process counts <paramref name="resource"/> for this group: its own resource, or the group's.</summary>
        public bool Counts(TrialProcess p, string resource) =>
            p.Resource != null ? p.Resource == resource : Array.IndexOf(Resources, resource) >= 0;

        public List<string> Recipes = new List<string>();
        /// <summary>The processes that pass it (Т5); none — the group cannot be passed by production, only seeded or
        /// switched off.</summary>
        public List<TrialProcess> Processes = new List<TrialProcess>();

        // Т9 (the window «Полевые испытания»): what it shows of the group besides the numbers above. Missing in Trials.cfg — the
        // window shows less, the trial itself is the same.
        /// <summary>The sample part (its cfg name): what the model tests the group with.</summary>
        public string Part;
        /// <summary>Where its process works at all: any (anywhere but Kerbin's surface and air, ПИ6), atmosphere (the air
        /// of any body but Kerbin or its surface, not its orbit), airless (the surface of a body without one, not Kerbin), orbit (an orbit over any
        /// body with air, Kerbin's too).</summary>
        public string Place;
        /// <summary>Kg of inputs for the whole trial (M_min) by the game's process; 0 — it takes them from its surroundings; NaN —
        /// not known (the model has only its node recipe there), not shown.</summary>
        public double InputsKg = double.NaN;
        /// <summary>A KSPIE activity's class -> its name in KSPIE's refinery window (ActivityName).</summary>
        public Dictionary<string, string> KspieTitles = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>KSPIE activities the fork's background does not run: their output is made, and counted, at once when the
        /// vessel loads (the fork's BackgroundConsumers, LoadedOnly).</summary>
        public HashSet<string> KspieOnLoad = new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>The groups and the reactor licenses of Trials.cfg and which of them closes a recipe (RecipeKey). A recipe of
    /// neither is open.</summary>
    public sealed class TrialTable
    {
        readonly Dictionary<string, TrialGroup> _byRecipe = new Dictionary<string, TrialGroup>(StringComparer.Ordinal);
        readonly Dictionary<string, TrialLicense> _licenses = new Dictionary<string, TrialLicense>(StringComparer.Ordinal);
        public readonly List<TrialGroup> Groups = new List<TrialGroup>();
        /// <summary>Т6: the reactor licenses introduced in this game (their power recipes closed until passed).</summary>
        public readonly List<TrialLicense> Licenses = new List<TrialLicense>();

        TrialTable() { }

        /// <summary>The groups only (no license).</summary>
        public static TrialTable Build(IEnumerable<TrialGroup> groups, out string error) => Build(groups, null, out error);

        /// <summary>The table, or null and <paramref name="error"/>: a group without a key or a recipe, a key twice, a recipe in
        /// two groups, a number not above 0, an unknown mode; a license not valid (TrialLicense.Invalid), twice, or of a recipe a
        /// group closes, or named as a group — the whole table is refused rather than half used.</summary>
        public static TrialTable Build(IEnumerable<TrialGroup> groups, IEnumerable<TrialLicense> licenses, out string error)
        {
            error = null;
            var table = new TrialTable();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in groups ?? Enumerable.Empty<TrialGroup>())
            {
                if (g == null || string.IsNullOrEmpty(g.Key))
                {
                    error = "a group without a key";
                    return null;
                }
                if (!keys.Add(g.Key))
                {
                    error = $"group {g.Key} twice";
                    return null;
                }
                if (g.Mode != "one" && g.Mode != "any" && g.Mode != "all")
                {
                    error = $"group {g.Key}: mode «{g.Mode}»";
                    return null;
                }
                if (!(g.MinKg > 0) || !(g.Science > 0) || double.IsInfinity(g.MinKg) || double.IsInfinity(g.Science))
                {
                    error = $"group {g.Key}: minKg {g.MinKg}, science {g.Science} — above 0 expected";
                    return null;
                }
                if (string.IsNullOrEmpty(g.Resource))
                {
                    error = $"group {g.Key}: no resource";
                    return null;
                }
                if (g.Recipes == null || g.Recipes.Count == 0)
                {
                    error = $"group {g.Key}: no recipe";
                    return null;
                }
                // a broker counting one resource twice for the group (kspie:X and kspie:X@<the group's resource>) would
                // credit its output twice: the trial would pass at half M_min
                var counted = new HashSet<string>(StringComparer.Ordinal);
                foreach (var p in g.Processes ?? new List<TrialProcess>())
                {
                    if (p == null || string.IsNullOrEmpty(p.Name) || (p.Kind != "kerbalism" && p.Kind != "kspie" && p.Kind != "stock")
                        || (p.Resource != null && p.Resource.Trim().Length == 0))
                    {
                        error = $"group {g.Key}: a process «{p?.Kind}:{p?.Name}{(p?.Resource != null ? "@" + p.Resource : "")}»";
                        return null;
                    }
                    foreach (var r in p.Resource != null ? new[] { p.Resource } : g.Resources)
                        if (!counted.Add(p.Broker + "|" + r))
                        {
                            error = $"group {g.Key}: process {p.Kind}:{p.Name} counts {r} twice";
                            return null;
                        }
                }
                foreach (var r in g.Recipes)
                {
                    if (string.IsNullOrEmpty(r))
                    {
                        error = $"group {g.Key}: an empty recipe";
                        return null;
                    }
                    if (table._byRecipe.TryGetValue(r, out var other))
                    {
                        error = $"recipe {r} in the groups {other.Key} and {g.Key}";
                        return null;
                    }
                    table._byRecipe[r] = g;
                }
                table.Groups.Add(g);
            }
            foreach (var l in licenses ?? Enumerable.Empty<TrialLicense>())
            {
                error = l == null ? "an empty license" : l.Invalid();
                if (error != null)
                    return null;
                if (table._licenses.ContainsKey(l.Key))
                {
                    error = $"license {l.Key} twice";
                    return null;
                }
                if (table._byRecipe.TryGetValue(l.Key, out var g))
                {
                    error = $"recipe {l.Key}: both the group {g.Key} and a license close it";
                    return null;
                }
                if (keys.Contains(l.Key))
                {
                    error = $"license {l.Key} is named as a group (the save keeps both in «seeded»)";
                    return null;
                }
                table._licenses[l.Key] = l;
                table.Licenses.Add(l);
            }
            return table;
        }

        /// <summary>Т6: the license closing <paramref name="recipeKey"/>; null — no license does.</summary>
        public TrialLicense LicenseOf(string recipeKey)
        {
            if (string.IsNullOrEmpty(recipeKey))
                return null;
            return _licenses.TryGetValue(recipeKey, out var l) ? l : null;
        }

        /// <summary>A group or a license closes the recipe.</summary>
        public bool Closes(string recipeKey) => GroupOf(recipeKey) != null || LicenseOf(recipeKey) != null;

        /// <summary>The group closing <paramref name="recipeKey"/>; null — the recipe is open (no trial).</summary>
        public TrialGroup GroupOf(string recipeKey)
        {
            if (string.IsNullOrEmpty(recipeKey))
                return null;
            return _byRecipe.TryGetValue(recipeKey, out var g) ? g : null;
        }
    }
}
