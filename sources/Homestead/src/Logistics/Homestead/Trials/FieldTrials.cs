using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Homestead.Trials.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Trials
{
    /// <summary>
    /// The switch «Полевые испытания» in the difficulty settings (todo/trials-tz.md, Т8): on — a recipe of a group stays closed
    /// until the group's trial is passed in flight; off — every recipe is open (the journal is kept either way). Career and
    /// science games; a sandbox has everything open.
    /// </summary>
    public class TrialsParameters : GameParameters.CustomParameterNode
    {
        [GameParameters.CustomParameterUI("#LOC_Homestead_Trials_Enabled",
            toolTip = "#LOC_Homestead_Trials_Enabled_Tip", autoPersistance = true)]
        public bool TrialsEnabled = true;   // not "Enabled": CustomParameterNode has a method of that name (FinanceParameters)

        public override string Section => "Homestead";
        public override string DisplaySection => "Homestead";
        public override string Title => Localizer.Format("#LOC_Homestead_Trials_Title");
        public override int SectionOrder => 3;   // after finances and hiring
        public override GameParameters.GameMode GameMode => GameParameters.GameMode.CAREER | GameParameters.GameMode.SCIENCE;
        public override bool HasPresets => false;
    }

    /// <summary>
    /// Field trials for the rest of Homestead (todo/trials-tz.md, Т1, Т4, Т8): the table of groups, whether a recipe is open,
    /// the journal of deployed recipes, seeding. The gates of recipes ask <see cref="IsRecipeOpen"/>
    /// (Homestead_RecipeOption.IsOpen, Homestead_ConverterModule.RecipeOnBody).
    /// </summary>
    public static class FieldTrials
    {
        public const string NodeName = "HOMESTEAD_TRIALS";
        static TrialTable table;
        static bool tableTried;
        static readonly HashSet<string> warnedNoScenario = new HashSet<string>();

        /// <summary>
        /// The groups and reactor licenses from GameData/Homestead/Trials/Trials.cfg (tools/gen_economy.py). Null — and one error
        /// in KSP.log — when
        /// the file is missing or unreadable: then no recipe is closed by a trial (the game is not locked by a broken file).
        /// Read once: parts ask it while they load (GetInfo), the file is in the game database by then.
        /// </summary>
        public static TrialTable Table
        {
            get
            {
                if (tableTried) return table;
                if (GameDatabase.Instance == null) return null;
                tableTried = true;
                try
                {
                    var nodes = GameDatabase.Instance.GetConfigNodes(NodeName);
                    if (nodes == null || nodes.Length != 1)
                    {
                        Debug.LogError($"[Homestead] trials: {nodes?.Length ?? 0} {NodeName} nodes (Trials/Trials.cfg, one expected) — no recipe is closed by a trial");
                        return null;
                    }
                    var groups = new List<TrialGroup>();
                    NotIntroducedGroups.Clear();
                    foreach (var n in nodes[0].GetNodes("GROUP"))
                    {
                        var g = new TrialGroup
                        {
                            Key = n.GetValue("key"),
                            Mode = n.GetValue("mode"),
                            MinKg = Number(n.GetValue("minKg")),
                            Resource = n.GetValue("resource"),
                            Science = Number(n.GetValue("science")),
                            Recipes = n.GetValues("recipe").ToList(),
                            Processes = n.GetValues("process").Select(ProcessOf).ToList(),
                            // Т9: the window's — missing, the window shows less
                            Part = n.GetValue("part"),
                            Place = n.GetValue("place"),
                            InputsKg = n.HasValue("inputsKg") ? Number(n.GetValue("inputsKg")) : double.NaN,
                        };
                        if (n.HasValue("inputsKg") && double.IsNaN(g.InputsKg))
                            Debug.LogWarning($"[Homestead] trials: group {g.Key}: inputsKg «{n.GetValue("inputsKg")}» is not a number — the window does not show its inputs");
                        foreach (var t in n.GetValues("kspieTitle"))
                        {
                            var bar = t.IndexOf('|');
                            if (bar > 0)
                                g.KspieTitles[t.Substring(0, bar).Trim()] = t.Substring(bar + 1).Trim();
                            else
                                Debug.LogWarning($"[Homestead] trials: group {g.Key}: kspieTitle «{t}» is not «class|name» — the window shows that activity as the part's own work");
                        }
                        foreach (var t in n.GetValues("kspieOnLoad"))
                            g.KspieOnLoad.Add(t.Trim());
                        // Т3 (ИС5): a group our patch brings its process for is introduced only while the game has that
                        // process — a Kerbalism one in Kerbalism's profile, a KSPIE factory's module on some part; without it
                        // (the patch removed, another profile, no KSPIE) its recipes stay open (ПИ20)
                        if (n.HasValue("patch") && g.Processes.Any(p => p.Kind == "kerbalism" ? !ProfileHasProcess(p.Name)
                                : p.Kind != "kspie" || !SomePartMakes(p.Name, p.Resource ?? g.Resource)))
                        {
                            NotIntroducedGroups.Add($"{g.Key} ({n.GetValue("patch")})");
                            continue;
                        }
                        groups.Add(g);
                    }
                    if (NotIntroducedGroups.Count > 0)
                        Debug.LogWarning("[Homestead] trials: groups not introduced — the game has not their process (not in Kerbalism's " +
                                         "profile, no part with that KSPIE module: the patch missing?), their recipes open: " +
                                         string.Join(", ", NotIntroducedGroups.ToArray()));
                    var licenses = new List<TrialLicense>();
                    NotIntroduced.Clear();
                    foreach (var n in nodes[0].GetNodes("LICENSE"))
                    {
                        var l = TrialLicense.From(TrialsScenario.ToRaw(n));
                        // ИС-К10: a fusion or MHD reactor's license is introduced only when the fork runs it in the background
                        // (step Т6-0) — without that build its recipe stays open (ПИ20)
                        if (!string.IsNullOrEmpty(l.Fork) && AccessTools.TypeByName(l.Fork) == null)
                        {
                            NotIntroduced.Add(l);
                            continue;
                        }
                        licenses.Add(l);
                    }
                    if (NotIntroduced.Count > 0)
                        Debug.Log("[Homestead] trials: KSPIE without the background of fusion and MHD reactors (the fork's step Т6-0) — " +
                                  $"licenses not introduced, their recipes open: {string.Join(", ", NotIntroduced.Select(l => l.Key).ToArray())}");
                    table = TrialTable.Build(groups, licenses, out var error);
                    if (table == null)
                        Debug.LogError($"[Homestead] trials: Trials/Trials.cfg not used — {error}; no recipe is closed by a trial");
                    else
                        Debug.Log($"[Homestead] trials: {table.Groups.Count} groups, {table.Groups.Sum(g => g.Recipes.Count)} recipes closed until their trial; " +
                                  $"{table.Licenses.Count} reactor licenses ({string.Join(", ", table.Licenses.Select(l => l.Key).ToArray())})");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] trials: Trials/Trials.cfg not read — no recipe is closed by a trial: {e}");
                    table = null;
                }
                return table;
            }
        }

        /// <summary>Т3: groups of Trials.cfg introduced by a patch of ours (GROUP patch) whose process this game has not (a
        /// Kerbalism process not in its profile, a KSPIE factory's module on no part) — «KEY (file)»; their recipes are open.</summary>
        public static readonly List<string> NotIntroducedGroups = new List<string>();

        static HashSet<string> profileProcesses;

        /// <summary>
        /// Т3: Kerbalism runs a Process of that name. Its own list (KERBALISM.Profile.processes): Kerbalism parses the profile
        /// when Module Manager is done (Kerbalism.Loader), before parts load and so before this table is read; a process it
        /// dropped (a resource missing) is not there. Not readable (Kerbalism changed) — the game database, as Kerbalism reads it:
        /// the first Profile named as the settings' Profile, and support profiles (KerbalismSupport) whose mod folder (moddir)
        /// is in GameData; resources not checked then.
        /// </summary>
        static bool ProfileHasProcess(string name)
        {
            if (profileProcesses == null)
            {
                profileProcesses = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    var profile = AccessTools.TypeByName("KERBALISM.Profile");
                    if (AccessTools.Field(profile, "processes")?.GetValue(null) is System.Collections.IEnumerable list)
                        foreach (var o in list)
                            if (o != null && AccessTools.Field(o.GetType(), "name")?.GetValue(o) is string n)
                                profileProcesses.Add(n);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Homestead] trials: Kerbalism's processes not readable ({e.Message}) — the reactions' groups are " +
                                     "introduced by the profile in the game database");
                }
                if (profileProcesses.Count == 0)
                    ProfileProcessesFromConfig(profileProcesses);
            }
            return profileProcesses.Contains(name);
        }

        /// <summary>Т3 (ИС5, МЕТАСТАБ): some part of the game has a module <paramref name="module"/> naming <paramref name="resource"/>
        /// (a KSPIE factory's outputResourceName) — the second forge module our patch adds; read from the game database (PART
        /// nodes after Module Manager).</summary>
        static bool SomePartMakes(string module, string resource)
        {
            foreach (var part in GameDatabase.Instance.GetConfigNodes("PART"))
                foreach (var m in part.GetNodes("MODULE"))
                    if (m.GetValue("name") == module && m.GetValue("outputResourceName") == resource)
                        return true;
            return false;
        }

        static void ProfileProcessesFromConfig(HashSet<string> into)
        {
            var active = GameDatabase.Instance.GetConfigNodes("Kerbalism").Select(k => k.GetValue("Profile"))
                .FirstOrDefault(v => !string.IsNullOrEmpty(v));
            var profiles = GameDatabase.Instance.GetConfigNodes("Profile");
            var main = profiles.FirstOrDefault(p => p.GetValue("name") == active);
            var gameData = System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
            foreach (var profile in profiles)
            {
                var moddir = profile.GetValue("moddir");
                if (profile != main && !(profile.GetValue("name") == "KerbalismSupport" && !string.IsNullOrEmpty(moddir)
                                         && System.IO.Directory.Exists(System.IO.Path.Combine(gameData, moddir))))
                    continue;
                foreach (var process in profile.GetNodes("Process"))
                    if (process.HasValue("name"))
                        into.Add(process.GetValue("name"));
            }
            Debug.Log($"[Homestead] trials: Kerbalism's processes read from the game database (profile «{active}»): {into.Count}");
        }

        /// <summary>Т6: licenses of Trials.cfg this game does not introduce (ИС-К10: the fork without Т6-0) — open; the window
        /// names them (LicensesTab).</summary>
        public static readonly List<TrialLicense> NotIntroduced = new List<TrialLicense>();

        static double Number(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;

        /// <summary>The trials close recipes in this game: a career or science game with the switch on and a table.</summary>
        public static bool Active
        {
            get
            {
                var game = HighLogic.CurrentGame;
                if (game == null || Table == null)
                    return false;
                if (game.Mode != Game.Modes.CAREER && game.Mode != Game.Modes.SCIENCE_SANDBOX)
                    return false;
                var p = game.Parameters?.CustomParams<TrialsParameters>();
                return p == null || p.TrialsEnabled;
            }
        }

        /// <summary>The group closing a recipe (null — none); the table only, the state of the game is not asked.</summary>
        public static TrialGroup GroupOf(string recipeKey) => Table?.GroupOf(recipeKey);

        /// <summary>Т6: the reactor license closing a recipe (null — none); the table only.</summary>
        public static TrialLicense LicenseOf(string recipeKey) => Table?.LicenseOf(recipeKey);

        /// <summary>Т4 г: the line of a recipe's description naming what opens it — a field trial or its reactor's license; null —
        /// nothing closes it. Written while parts load: the table, not this game's state.</summary>
        public static string InfoLine(string recipeKey)
        {
            var g = GroupOf(recipeKey);
            if (g != null)
                return Localizer.Format("#LOC_Homestead_RECIPE_TRIAL", Title(g));
            return LicenseOf(recipeKey) != null ? Localizer.Format("#LOC_Homestead_RECIPE_LICENSE") : null;
        }

        /// <summary>Т4 б: why a recipe closed by the trials cannot be chosen or join a depot, for the player — «закрыт, пока не
        /// пройдено полевое испытание …» or «нет лицензии: …» (<paramref name="recipeName"/> — the recipe's name, a reactor
        /// license is named by it).</summary>
        public static string ClosedMessage(string recipeKey, string recipeName)
        {
            var g = GroupOf(recipeKey);
            return g != null ? Localizer.Format("#LOC_Homestead_RECIPE_TRIAL_CLOSED_MESSAGE", recipeName, Title(g))
                : Localizer.Format("#LOC_Homestead_RECIPE_LICENSE_CLOSED_MESSAGE", recipeName);
        }

        /// <summary>A recipe's name for the player (Localization/Economy, generated for every written recipe), else its key.</summary>
        public static string RecipeTitle(string recipeKey) =>
            Localizer.TryGetStringByTag("#LOC_Homestead_RECIPE_" + recipeKey, out var name) ? name : recipeKey;

        /// <summary>The group's name for the player.</summary>
        public static string Title(TrialGroup group) =>
            group == null ? "" : Localizer.Format("#LOC_Homestead_TRIAL_" + group.Key);

        /// <summary>
        /// A recipe is open in this game: the trials are not active, no group or license closes it, or its group is open or its
        /// license passed, or it was written open (Т4, Т6). Asked before
        /// the save's trials are read (no scenario yet — a scene being built) it is open: one line in KSP.log; the gates ask in
        /// flight and in the editor, where the scenario is loaded.
        /// </summary>
        public static bool IsRecipeOpen(string recipeKey)
        {
            if (Table == null || !Table.Closes(recipeKey) || !Active)
                return true;
            var s = TrialsScenario.Instance;
            if (s == null || !s.Loaded)
            {
                if (warnedNoScenario.Add(recipeKey))   // once per recipe and session: the editor asks again and again
                {
                    Debug.LogWarning($"[Homestead] trials: recipe {recipeKey} asked before the save's trials are loaded — taken as open");
                }
                return true;
            }
            EnsureSeeded(s);
            return s.State.IsRecipeOpen(Table, recipeKey);
        }

        /// <summary>Т8, ПИ19: once per load, while the trials are active, the groups and licenses not seeded yet are seeded from the journal —
        /// lazily, at the first question, so the scenario's own load has read the journal.</summary>
        static void EnsureSeeded(TrialsScenario s)
        {
            if (s.SeedTried)
                return;
            if (s.NoJournal)
            {
                // Т8: depots of a save from before the journal seed nothing — said with their number (none in a new game);
                // only a line in KSP.log, so a failure here does not stop the seeding
                try
                {
                    var depots = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>()?.Registry?.GetDepots()?
                        .Count(d => d.IsEstablished) ?? 0;
                    if (depots > 0)
                        Debug.Log($"[Homestead] trials: a save from before the journal of deployed recipes — the modules of its " +
                                  $"{depots} depots open no group");
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Homestead] trials: depots of a save from before the journal not counted: {e.Message}");
                }
                s.NoJournal = false;
            }
            var licenses = new List<TrialLicense>();
            foreach (var g in s.State.Seed(Table, licenses))
                Debug.Log($"[Homestead] trials: group {g.Key} opened by the journal (a recipe of it was deployed before) — " +
                          string.Join(", ", g.Recipes.ToArray()));
            foreach (var l in licenses)
                Debug.Log($"[Homestead] trials: reactor license {l.Key} opened by the journal (its recipe was deployed before)");
            s.SeedTried = true;   // after Seed: a failure in it is tried again at the next question
        }

        // ------------------------------------------------------------------ Т5: the counter of a group's production

        static int version;
        static int pendingVersion = -1;
        static readonly List<TrialGroup> pending = new List<TrialGroup>();
        static readonly HashSet<string> trackedProcesses = new HashSet<string>(StringComparer.Ordinal);
        static readonly HashSet<string> trackedResources = new HashSet<string>(StringComparer.Ordinal);
        static readonly Dictionary<string, string> trackedKspie = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The groups open or the save changed: the tried groups are worked out again at the next step.</summary>
        internal static void Invalidate() => version++;

        /// <summary>Changes at every <see cref="Invalidate"/> (the reactor licenses' list of tried ones follows it).</summary>
        internal static int Version => version;

        /// <summary>The KSPIE processes being tried (class -> the step's broker «kspie:&lt;class&gt;»), as of the last
        /// <see cref="Tried"/>; empty — the fork's counter is not taken.</summary>
        internal static Dictionary<string, string> TriedKspie => trackedKspie;

        /// <summary>The save's trials are loaded (TrialsScenario.OnLoad ran in this scene).</summary>
        internal static bool ScenarioLoaded => TrialsScenario.Instance != null && TrialsScenario.Instance.Loaded;

        /// <summary>
        /// The groups being tried now (Т5): the trials active, the save's trials loaded, the group not open and with processes;
        /// with the brokers the step shows them under (TrialProcess.Broker: a Kerbalism process, «StockConverter:…»,
        /// «kspie:…») and the resources the counter reads. False — nothing to count (the patches return at once).
        /// </summary>
        internal static bool Tried(out List<TrialGroup> groups, out HashSet<string> processes, out HashSet<string> resources)
        {
            groups = pending;
            processes = trackedProcesses;
            resources = trackedResources;
            var s = TrialsScenario.Instance;
            if (s == null || !s.Loaded || !Active)
                return false;
            if (waitingScience.Count > 0)
                FlushScience();
            if (pendingVersion != version)
            {
                pendingVersion = version;
                CheckProcesses();
                pending.Clear();
                trackedProcesses.Clear();
                trackedResources.Clear();
                trackedKspie.Clear();
                EnsureSeeded(s);
                foreach (var g in Table.Groups)
                {
                    if (s.State.OpenGroups.Contains(g.Key))
                        continue;
                    // processes the step shows: Kerbalism's own, stock converters (a broker each, TrialCounter) and KSPIE's
                    // (the fork's counter, taken into the step as a broker «kspie:<class>»)
                    var counted = g.Processes.Where(p => p.Broker != null).ToList();
                    if (counted.Count == 0)
                        continue;
                    pending.Add(g);
                    foreach (var p in counted)
                    {
                        trackedProcesses.Add(p.Broker);
                        if (p.Kind == "kspie")
                            trackedKspie[p.Name] = p.Broker;
                    }
                    foreach (var r in g.CountedResources)
                        trackedResources.Add(r);
                }
            }
            return pending.Count > 0;
        }

        /// <summary>Kg a unit of a resource (its density); 0 — unknown, it counts nothing.</summary>
        internal static double KgPerUnit(string resource)
        {
            var def = PartResourceLibrary.Instance?.GetDefinition(resource);
            return def != null && def.density > 0 ? def.density * 1000.0 : 0;
        }

        /// <summary>ПИ6 (ИС-К3): a trial counts away from Kerbin's surface and air — its orbits do.</summary>
        internal static bool CountsHere(Vessel v)
        {
            if (v == null || v.mainBody == null)
                return false;
            if (!v.mainBody.isHomeWorld)
                return true;
            var sit = v.situation;
            return sit != Vessel.Situations.PRELAUNCH && sit != Vessel.Situations.LANDED && sit != Vessel.Situations.SPLASHED
                   && sit != Vessel.Situations.FLYING;
        }

        /// <summary>СГ18: whether what a vessel makes counts for this group — a trial of the air (place «atmosphere») takes only what was made in the
        /// air of the body or on its surface: a dish on the orbit collects the same gases, and one orbit would open every plant of the ground.</summary>
        internal static bool CountsHere(Vessel v, TrialGroup g) =>
            CountsHere(v) && (g.Place != "atmosphere" || v.LandedOrSplashed || v.altitude < v.mainBody.atmosphereDepth);

        static readonly Dictionary<string, double> waitingKg = new Dictionary<string, double>(StringComparer.Ordinal);
        static readonly Dictionary<string, string> waitingVessel = new Dictionary<string, string>(StringComparer.Ordinal);
        static readonly List<(string id, string title, double science)> waitingScience = new List<(string, string, double)>();
        static bool processesChecked;

        /// <summary>The save's trials were loaded (every scene change, TrialsScenario.OnLoad): kg that waited for a scenario belong
        /// to the scene left behind — dropped, with a line (a scene built while a vessel steps; a load of another save). Science
        /// that waited for the science department is given by the next step's Tried() or GiveScience.</summary>
        internal static void OnScenarioLoaded()
        {
            ReactorTrials.OnScenarioLoaded();
            if (waitingKg.Count > 0)
                Debug.LogWarning("[Homestead] trials: kg made while no save's trials were loaded, dropped: " +
                                 string.Join(", ", waitingKg.Select(kv => $"{kv.Key} {kv.Value:0.###} kg").ToArray()));
            waitingKg.Clear();
            waitingVessel.Clear();
        }

        /// <summary>Once a session: every Kerbalism process a group counts must be in Kerbalism's profile (else its broker never
        /// shows and the group never counts), every KSPIE process one the fork's counter counts, every stock converter on some part —
        /// a warning per missing name.</summary>
        static void CheckProcesses()
        {
            if (processesChecked)
                return;
            processesChecked = true;
            try
            {
                var kspie = Table.Groups.SelectMany(g => g.Processes.Where(p => p.Kind == "kspie").Select(p => (g.Key, p.Name))).ToList();
                if (kspie.Count > 0 && TrialCounter.KspieCounts == null)
                {
                    var groups = Table.Groups.Where(g => g.Processes.Any(p => p.Kind == "kspie")).ToList();
                    var never = groups.Where(g => g.Processes.All(p => p.Kind == "kspie")).Select(g => g.Key).ToArray();
                    var others = groups.Where(g => g.Processes.Any(p => p.Kind != "kspie")).Select(g => g.Key).ToArray();
                    Debug.LogWarning("[Homestead] trials: KSPIE without the trial counter (FNPlugin.Refinery.TrialOutput, the fork) — " +
                                     $"groups {string.Join(", ", never)} never open by production (seeding or the switch only); " +
                                     $"groups {string.Join(", ", others)} count only their other processes");
                }
                else
                    foreach (var (group, name) in kspie)
                        if (!TrialCounter.KspieCounts(name))
                            Debug.LogWarning($"[Homestead] trials: group {group}: KSPIE's counter has no process «{name}» — it never counts");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] trials: KSPIE's processes not checked: {e.Message}");
            }
            try
            {
                foreach (var g in Table.Groups)
                    foreach (var p in g.Processes)
                        if (p.Kind == "stock" && !ConverterNames().Contains(p.Name))
                            Debug.LogWarning($"[Homestead] trials: group {g.Key}: no part has the converter «{p.Name}» — it never counts. After a change of " +
                                             "the game's language delete GameData/ModuleManager.ConfigCache: it keeps the names of the old one");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] trials: the stock converters not checked: {e.Message}");
            }
            try
            {
                var profile = AccessTools.TypeByName("KERBALISM.Profile");
                var list = profile == null ? null : AccessTools.Field(profile, "processes")?.GetValue(null) as System.Collections.IEnumerable;
                if (list == null)
                {
                    Debug.LogWarning("[Homestead] trials: Kerbalism's processes not readable — the names of Trials.cfg not checked");
                    return;
                }
                var names = new HashSet<string>(StringComparer.Ordinal) { "Greenhouse" };
                foreach (var p in list)
                    if (p != null && AccessTools.Field(p.GetType(), "name")?.GetValue(p) is string n)
                        names.Add(n);
                foreach (var g in Table.Groups)
                    foreach (var p in g.Processes)
                        if (p.Kind == "kerbalism" && !names.Contains(p.Name))
                            Debug.LogWarning($"[Homestead] trials: group {g.Key}: Kerbalism has no process «{p.Name}» — it never counts");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] trials: Kerbalism's processes not checked: {e.Message}");
            }
        }

        /// <summary>
        /// Т5: <paramref name="kg"/> of the group's resource made by <paramref name="vessel"/> this step. At M_min the group opens
        /// with every recipe it has, its science goes to the science department (Т7) and the player is told. Without the scenario
        /// (a scene being changed while Kerbalism steps) the kg wait here for the next one, as ScienceIntake's science does.
        /// </summary>
        internal static void Credit(TrialGroup group, double kg, string vessel)
        {
            if (group == null || !(kg > 0) || double.IsInfinity(kg))
                return;
            waitingKg.TryGetValue(group.Key, out var was);
            waitingKg[group.Key] = was + kg;
            waitingVessel[group.Key] = vessel;
            var s = TrialsScenario.Instance;
            if (s == null || !s.Loaded)
                return;   // the counter asks only with the scenario loaded; kept for a scene being built, dropped at a load
            foreach (var key in waitingKg.Keys.ToList())
            {
                var g = Table?.Groups.FirstOrDefault(x => x.Key == key);
                var add = waitingKg[key];
                waitingKg.Remove(key);
                waitingVessel.TryGetValue(key, out var by);
                waitingVessel.Remove(key);
                if (g == null || s.State.OpenGroups.Contains(key))
                    continue;
                s.State.DoneKg.TryGetValue(key, out var done);
                done += add;
                s.State.DoneKg[key] = done;
                if (done >= g.MinKg)
                    Pass(s, g, by);
            }
        }

        static void Pass(TrialsScenario s, TrialGroup g, string vessel)
        {
            s.State.Open(g);
            Invalidate();
            var title = Title(g);
            Debug.Log($"[Homestead] trials: group {g.Key} passed by {vessel} ({s.State.DoneKg[g.Key]:0.###} kg of {string.Join("+", g.CountedResources)}, M_min " +
                      $"{g.MinKg} kg) — open: {string.Join(", ", g.Recipes.ToArray())}; science {g.Science}");
            // Т7 (ИС-К12): the science goes to the science department's queue, as transmitted science does (ФН14); with the
            // finance module off — to R&D, as a depot's reward does
            GiveScience(ScienceIdPrefix + g.Key, Localizer.Format("#LOC_Homestead_TRIAL_SCIENCE_TITLE", Title(g)), g.Science);
            try
            {
                var recipes = string.Join(", ", g.Recipes.Select(k =>
                    Localizer.TryGetStringByTag("#LOC_Homestead_RECIPE_" + k, out var n) ? n : k).Distinct().ToArray());   // a scoop's recipes, one a body, are called the same
                Autopause.Autopauses.Event(Autopause.Core.AutopauseKind.TrialPassed, Localizer.Format("#LOC_Homestead_TRIAL_PASSED_MESSAGE",
                    title, recipes, UI.Core.NumberFormat.Number(g.Science, 0, Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru"))));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] trials: group {g.Key} passed, its message not shown: {e}");
            }
        }

        /// <summary>
        /// Т7 (ИС-К12), ПИ15: the science of passed groups and of licenses' data goes to the science department's queue, as transmitted science does
        /// (ФН14); with the finance module off — to R&D, as a depot's reward does. The finance module on but its scenario not
        /// loaded (a scene being changed) — the science waits here for it, as ScienceIntake's does.
        /// </summary>
        internal static void FlushScience()
        {
            for (int i = waitingScience.Count - 1; i >= 0; i--)
            {
                var (key, title, science) = waitingScience[i];
                try
                {
                    if (Finance.Finances.Enabled)
                    {
                        var fin = Finance.FinanceScenario.Instance;
                        if (fin == null)
                            continue;   // waits for the next scene's finance scenario
                        fin.AddScience(key, title, science);
                    }
                    else if (ResearchAndDevelopment.Instance != null)
                        ResearchAndDevelopment.Instance.AddScience((float)science, TransactionReasons.ScienceTransmission);
                    else
                        continue;
                    waitingScience.RemoveAt(i);
                }
                catch (Exception e)
                {
                    waitingScience.RemoveAt(i);
                    Debug.LogError($"[Homestead] trials: the science of {key} ({science}) not given: {e}");
                }
            }
        }

        /// <summary>The science of a trial's topic in the science department: «homestead_trial_» + the group's key or the license's
        /// RecipeKey (Kerbalism's own subjects of a license's experiment start so too — ScienceIntake leaves them out).</summary>
        internal const string ScienceIdPrefix = "homestead_trial_";

        /// <summary>The science topic of a license (ПИ15).</summary>
        internal static string LicenseScienceId(TrialLicense l) => ScienceIdPrefix + l.Key;

        /// <summary>Т7, ПИ15: science of a trial for the science department's queue (finance off — R&D), under topic
        /// <paramref name="id"/>; waits here while the department's scenario is not loaded.</summary>
        internal static void GiveScience(string id, string title, double science)
        {
            if (!(science > 0) || double.IsInfinity(science))
                return;
            waitingScience.Add((id, title, science));
            FlushScience();
        }

        // ------------------------------------------------------------------ Т9: what the window shows

        static readonly TrialActivity activity = new TrialActivity();
        static string activityFolder;

        /// <summary>
        /// Т9: a step of vessel <paramref name="v"/> for a tried group, as the window shows it («who tests, how fast, why it
        /// stands»). Kept while the same save folder is played. Neither the Game object (the game makes a new one at every scene
        /// change) nor the time going back tells a load or a revert (the editor shows the time the save had when entered, behind
        /// the Space Center's own — both seen in the game 2026-11-13); none is needed: a vessel of that other timeline is no longer
        /// stepped and drops out of the window after TrialView.StaleSeconds, a vessel in both is written over by its next step.
        /// </summary>
        internal static void Observe(TrialGroup g, Vessel v, double seconds, TrialOutcome outcome, double madeKg, double creditKg,
                                     double roomKg, List<TrialProcess> missing)
        {
            if (g == null || v == null)
                return;
            if (HighLogic.SaveFolder != activityFolder)
            {
                activity.Clear();
                activityFolder = HighLogic.SaveFolder;
            }
            activity.Record(g.Key, v.id, v.vesselName, Planetarium.GetUniversalTime(), Time.realtimeSinceStartup, seconds, outcome,
                madeKg, creditKg, roomKg, missing);
        }

        /// <summary>Т9: the vessels seen making the group's resource in this save folder's play (none — empty).</summary>
        public static IReadOnlyCollection<TrialTester> Testers(TrialGroup g) =>
            g != null && HighLogic.SaveFolder == activityFolder ? activity.Of(g.Key) : new TrialTester[0];

        /// <summary>Т9: the save's trials, for the window (null — not loaded in this scene).</summary>
        public static TrialState State => ScenarioLoaded ? TrialsScenario.Instance.State : null;

        /// <summary>Т9: the groups' state as the gates see it — seeded first, as IsRecipeOpen does.</summary>
        public static TrialState SeededState()
        {
            var s = TrialsScenario.Instance;
            if (s == null || !s.Loaded || !Active)
                return null;
            EnsureSeeded(s);
            return s.State;
        }

        static Dictionary<string, string> kerbalismTitles;

        /// <summary>Kerbalism's processes of the active profile, name -> title; null — not readable (Kerbalism missing or changed:
        /// one warning; the window then names them by key and does not judge whether they count).</summary>
        static Dictionary<string, string> KerbalismProcesses()
        {
            if (kerbalismTitles != null)
                return kerbalismTitles.Count > 0 ? kerbalismTitles : null;
            kerbalismTitles = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                var profile = AccessTools.TypeByName("KERBALISM.Profile");
                if (AccessTools.Field(profile, "processes")?.GetValue(null) is System.Collections.IEnumerable list)
                    foreach (var o in list)
                        if (o != null && AccessTools.Field(o.GetType(), "name")?.GetValue(o) is string n)
                            kerbalismTitles[n] = AccessTools.Field(o.GetType(), "title")?.GetValue(o) as string ?? n;
                if (kerbalismTitles.Count == 0)
                    Debug.LogWarning("[Homestead] trials: Kerbalism's processes not readable — the window names them by key");
            }
            catch (Exception e)
            {
                kerbalismTitles.Clear();
                Debug.LogWarning($"[Homestead] trials: Kerbalism's processes not readable — the window names them by key: {e.Message}");
            }
            return kerbalismTitles.Count > 0 ? kerbalismTitles : null;
        }

        /// <summary>
        /// Т9: the processes of the group this game cannot count, so the window says so instead of «nobody makes it»: all of them
        /// while the counter is off; a Kerbalism process not in Kerbalism's profile; the stock converters when their patch did not
        /// take; a KSPIE process without the fork's counter or one it does not count. The same causes are lines in KSP.log
        /// (TrialCounter, CheckProcesses).
        /// </summary>
        public static List<TrialProcess> Uncounted(TrialGroup g)
        {
            var list = new List<TrialProcess>();
            if (g?.Processes == null)
                return list;
            var kerbalism = KerbalismProcesses();
            foreach (var p in g.Processes)
            {
                bool counted;
                if (!TrialCounter.Patched)
                    counted = false;
                else if (p.Kind == "kerbalism")
                    counted = p.Name == "Greenhouse" || kerbalism == null || kerbalism.ContainsKey(p.Name);
                else if (p.Kind == "stock")
                    counted = TrialCounter.ConvertersPatched && ConverterNames().Contains(p.Name);
                else if (p.Kind == "kspie")
                    counted = TrialCounter.KspieCounts != null && KspieCountsSafe(p.Name);
                else
                    counted = false;
                if (!counted)
                    list.Add(p);
            }
            return list;
        }

        static HashSet<string> converterNames;

        /// <summary>The names of the stock converters on the game's parts, as the parts carry them.</summary>
        static HashSet<string> ConverterNames()
        {
            if (converterNames != null)
                return converterNames;
            converterNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var ap in PartLoader.LoadedPartsList)
                if (ap?.partPrefab != null)
                    foreach (var c in ap.partPrefab.Modules.GetModules<ModuleResourceConverter>())
                        if (!string.IsNullOrEmpty(c.ConverterName))
                            converterNames.Add(c.ConverterName);
            return converterNames;
        }

        static bool KspieCountsSafe(string name)
        {
            try
            {
                return TrialCounter.KspieCounts(name);
            }
            catch (Exception)
            {
                return false;   // CheckProcesses has said it in KSP.log
            }
        }

        /// <summary>A group's process of Trials.cfg. A stock converter whose name the game translates is given by its localization key:
        /// the converter carries the text of the player's language, and so must we.</summary>
        static TrialProcess ProcessOf(string text)
        {
            var p = TrialProcess.Parse(text);
            if (p.Name.StartsWith("#", StringComparison.Ordinal))
            {
                var key = p.Name;
                p.Name = Localizer.Format(key);
                if (p.Name == key || p.Name.Length == 0)
                    Debug.LogError($"[Homestead] trials: no text for {key} (Trials.cfg process): what that converter makes does not count");
            }
            return p;
        }

        /// <summary>СГ18: the keeping of a low orbit while a dish collects gas (KSPIE's ScoopOrbitKeeping): twelve gases, one trial.</summary>
        internal const string ScoopProcess = "OrbitScoop";

        /// <summary>Т9: how the game names a process to the player — a Kerbalism process by its title in Kerbalism's profile, a
        /// stock converter by its ConverterName, a KSPIE activity by its name in KSPIE's refinery window (Trials.cfg kspieTitle).
        /// Null — no name of its own (Kerbalism's greenhouses, a KSPIE factory: the part is the process).</summary>
        public static string ProcessTitle(TrialGroup g, TrialProcess p)
        {
            if (p == null)
                return null;
            switch (p.Kind)
            {
                case "kerbalism":
                    if (p.Name == "Greenhouse")
                        return null;
                    var titles = KerbalismProcesses();
                    return titles != null && titles.TryGetValue(p.Name, out var title) && !string.IsNullOrEmpty(title) ? title : p.Name;
                case "kspie":
                    return g != null && g.KspieTitles.TryGetValue(p.Name, out var shown) ? shown.StartsWith("#", StringComparison.Ordinal) ? Localizer.Format(shown) : shown : null;
                default:
                    return p.Name;
            }
        }

        /// <summary>Т8: the journal — recipes that joined a depot, with the trials on or off. Without the scenario (it should
        /// be there in flight) the line goes to KSP.log and the journal misses them.</summary>
        public static void RecordDeployed(IEnumerable<string> recipeKeys)
        {
            var keys = (recipeKeys ?? Enumerable.Empty<string>()).Where(k => !string.IsNullOrEmpty(k)).ToList();
            if (keys.Count == 0)
                return;
            var s = TrialsScenario.Instance;
            if (s == null || !s.Loaded)
            {
                Debug.LogError("[Homestead] trials: no TrialsScenario — deployed recipes not written to the journal: " +
                               string.Join(", ", keys.ToArray()));
                return;
            }
            foreach (var k in keys)
                s.State.Deployed.Add(k);
        }
    }
}
