using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance.Core;

namespace Homestead.Trials.Core
{
    /// <summary>
    /// Т6: the vessel testing a reactor license (ПИ13) — by the reactor part's persistentId (docking and undocking change the
    /// vessel's ids; the part's survives them, and when docking clashes two ids the game's onPartPersistentIdChanged is
    /// followed, ReactorTrials.PartIdChanged) — and the trial's time at power.
    /// </summary>
    public sealed class ReactorTester
    {
        /// <summary>persistentId of the reactor part.</summary>
        public uint Part;
        /// <summary>The vessel's name when last seen (the window's «идёт на …»).</summary>
        public string Vessel = "";
        /// <summary>Seconds the reactor held the trial's power (ПИ12; the window's days at power).</summary>
        public double Seconds;
    }

    /// <summary>
    /// What a save knows of the field trials (todo/trials-tz.md, Т1, Т6, Т8): open groups, open recipes, passed reactor licenses,
    /// groups and licenses already seeded, the journal of deployed recipes, the kg made towards each group, the vessel testing
    /// each license and the license science given so far. Pure: TrialsScenario saves it in the SCENARIO node.
    /// </summary>
    public sealed class TrialState
    {
        public readonly HashSet<string> OpenGroups = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Recipes opened: when a group opens (a trial passed or seeded) every recipe it has then is written — the model
        /// moving a recipe to another group later does not close it (ПИ1); so is a license's recipe.</summary>
        public readonly HashSet<string> OpenRecipes = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Т6: reactor licenses passed (their RecipeKeys).</summary>
        public readonly HashSet<string> Licenses = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Groups and licenses whose seeding is done (ПИ19): seeded once, also while closed — switching the trials off and
        /// on again does not seed again.</summary>
        public readonly HashSet<string> Seeded = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The journal (ИС-К11): every recipe that joined a depot, written with the trials off too (Т8).</summary>
        public readonly HashSet<string> Deployed = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Т5: kg of the group's resource made so far (all vessels together).</summary>
        public readonly Dictionary<string, double> DoneKg = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Т6, ПИ13: the vessel testing a license now (one a license; none — the next vessel to hold the power).</summary>
        public readonly Dictionary<string, ReactorTester> Testers = new Dictionary<string, ReactorTester>(StringComparer.Ordinal);
        /// <summary>Т6, ПИ15: the share of a license's trial whose science was given (the next science is for what came home
        /// since).</summary>
        public readonly Dictionary<string, double> Credited = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Т6: the license is passed — or its recipe was written open another way (ПИ1: a group opened it before the
        /// model moved it to a license): either way nothing is left to try.</summary>
        public bool IsLicenseOpen(TrialLicense license) =>
            license != null && (Licenses.Contains(license.Key) || OpenRecipes.Contains(license.Key));

        /// <summary>A recipe is open: no group or license closes it, or it was written open, or its group is open, or its
        /// license passed.</summary>
        public bool IsRecipeOpen(TrialTable table, string recipeKey)
        {
            if (OpenRecipes.Contains(recipeKey))
                return true;
            var g = table?.GroupOf(recipeKey);
            if (g != null)
                return OpenGroups.Contains(g.Key);
            var l = table?.LicenseOf(recipeKey);
            return l == null || Licenses.Contains(l.Key);
        }

        /// <summary>Opens <paramref name="group"/> and writes every recipe it has.</summary>
        public void Open(TrialGroup group)
        {
            OpenGroups.Add(group.Key);
            foreach (var r in group.Recipes)
                OpenRecipes.Add(r);
        }

        /// <summary>Т6: the license passed — its recipe open for good, nobody tests it any more.</summary>
        public void Open(TrialLicense license)
        {
            Licenses.Add(license.Key);
            OpenRecipes.Add(license.Key);
            Testers.Remove(license.Key);
        }

        /// <summary>Т8, ПИ19: each group not seeded yet is seeded now — opened if any of its recipes is in the journal (by the
        /// journal only: a product in a depot opens nothing, ИС-К11); so is each license (Т6: opened if its recipe is in the
        /// journal — a solar station opens none). Returns the groups opened; the licenses opened go to
        /// <paramref name="licensesOpened"/> when given.</summary>
        public List<TrialGroup> Seed(TrialTable table, List<TrialLicense> licensesOpened = null)
        {
            var opened = new List<TrialGroup>();
            if (table == null)
                return opened;
            foreach (var g in table.Groups)
            {
                if (!Seeded.Add(g.Key))
                    continue;
                if (OpenGroups.Contains(g.Key) || !g.Recipes.Any(Deployed.Contains))
                    continue;
                Open(g);
                opened.Add(g);
            }
            foreach (var l in table.Licenses)
            {
                if (!Seeded.Add(l.Key))
                    continue;
                if (Licenses.Contains(l.Key) || !Deployed.Contains(l.Key))
                    continue;
                Open(l);
                licensesOpened?.Add(l);
            }
            return opened;
        }

        // ------------------------------------------------------------------ the save (TrialsScenario's node)

        const string OpenKey = "open", RecipeKey = "recipe", SeededKey = "seeded", DeployedKey = "deployed", TrialNode = "TRIAL",
            GroupKey = "group", DoneKey = "done_kg", LicenseKey = "license", ReactorNode = "REACTOR", PartKey = "part",
            VesselKey = "vessel", SecondsKey = "seconds", CreditedNode = "CREDITED", ShareKey = "share";

        /// <summary>Reads the node SCENARIO name = TrialsScenario (everything held before is dropped):
        ///   open = GROUP, license = RecipeKey, recipe = RecipeKey, seeded = GROUP | RecipeKey, deployed = RecipeKey,
        ///   TRIAL { group, done_kg }, REACTOR { recipe, part, vessel, seconds }, CREDITED { recipe, share }.
        /// An entry that does not read is left out, with a line in <paramref name="errors"/> (the caller logs them).</summary>
        public void Load(RawNode node, List<string> errors)
        {
            OpenGroups.Clear();
            OpenRecipes.Clear();
            Licenses.Clear();
            Seeded.Clear();
            Deployed.Clear();
            DoneKg.Clear();
            Testers.Clear();
            Credited.Clear();
            foreach (var v in node.Values)
            {
                switch (v.Key)
                {
                    case OpenKey: OpenGroups.Add(v.Value); break;
                    case LicenseKey: Licenses.Add(v.Value); break;
                    case RecipeKey: OpenRecipes.Add(v.Value); break;
                    case SeededKey: Seeded.Add(v.Value); break;
                    case DeployedKey: Deployed.Add(v.Value); break;
                }
            }
            foreach (var t in node.All(TrialNode))
            {
                var g = t.Get(GroupKey);
                if (!string.IsNullOrEmpty(g) && Number(t.Get(DoneKey), out var kg) && kg >= 0)
                    DoneKg[g] = kg;
                else
                    errors?.Add($"TRIAL {{ group = {g}, done_kg = {t.Get(DoneKey)} }} not read — that group starts from 0");
            }
            foreach (var t in node.All(ReactorNode))
            {
                var r = t.Get(RecipeKey);
                if (!string.IsNullOrEmpty(r) && uint.TryParse(t.Get(PartKey), NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out var part) && part != 0 && Number(t.Get(SecondsKey), out var seconds) && seconds >= 0)
                    Testers[r] = new ReactorTester { Part = part, Vessel = t.Get(VesselKey) ?? "", Seconds = seconds };
                else
                    errors?.Add($"REACTOR {{ recipe = {r}, part = {t.Get(PartKey)}, seconds = {t.Get(SecondsKey)} }} not read — " +
                                "that license has no testing vessel until one holds the power");
            }
            foreach (var t in node.All(CreditedNode))
            {
                var r = t.Get(RecipeKey);
                if (!string.IsNullOrEmpty(r) && Number(t.Get(ShareKey), out var share) && share >= 0)
                    Credited[r] = share;
                else
                    errors?.Add($"CREDITED {{ recipe = {r}, share = {t.Get(ShareKey)} }} not read — the share of that license " +
                                "already home gets its science again, at once");
            }
        }

        /// <summary>Writes what <see cref="Load"/> reads, sorted (a save that changes nothing writes the same text).</summary>
        public void Save(RawNode node)
        {
            void Add(string key, string value) => node.Values.Add(new KeyValuePair<string, string>(key, value));
            RawNode Child(string name)
            {
                var c = new RawNode();
                node.Nodes.Add(new KeyValuePair<string, RawNode>(name, c));
                return c;
            }
            string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);
            foreach (var v in OpenGroups.OrderBy(k => k, StringComparer.Ordinal)) Add(OpenKey, v);
            foreach (var v in Licenses.OrderBy(k => k, StringComparer.Ordinal)) Add(LicenseKey, v);
            foreach (var v in OpenRecipes.OrderBy(k => k, StringComparer.Ordinal)) Add(RecipeKey, v);
            foreach (var v in Seeded.OrderBy(k => k, StringComparer.Ordinal)) Add(SeededKey, v);
            foreach (var v in Deployed.OrderBy(k => k, StringComparer.Ordinal)) Add(DeployedKey, v);
            foreach (var kv in DoneKg.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var t = Child(TrialNode);
                t.Values.Add(new KeyValuePair<string, string>(GroupKey, kv.Key));
                t.Values.Add(new KeyValuePair<string, string>(DoneKey, R(kv.Value)));
            }
            foreach (var kv in Testers.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var t = Child(ReactorNode);
                t.Values.Add(new KeyValuePair<string, string>(RecipeKey, kv.Key));
                t.Values.Add(new KeyValuePair<string, string>(PartKey, kv.Value.Part.ToString(CultureInfo.InvariantCulture)));
                t.Values.Add(new KeyValuePair<string, string>(VesselKey, kv.Value.Vessel ?? ""));
                t.Values.Add(new KeyValuePair<string, string>(SecondsKey, R(kv.Value.Seconds)));
            }
            foreach (var kv in Credited.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var t = Child(CreditedNode);
                t.Values.Add(new KeyValuePair<string, string>(RecipeKey, kv.Key));
                t.Values.Add(new KeyValuePair<string, string>(ShareKey, R(kv.Value)));
            }
        }

        static bool Number(string s, out double v) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
