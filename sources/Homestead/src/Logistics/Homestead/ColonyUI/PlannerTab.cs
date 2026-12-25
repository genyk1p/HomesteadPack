using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Планировщик» of the colonies window in the editor (the old window's Homestead_PlanningMonitor): a depot picked
    /// (the Space Center's first; a list or «&lt;» / «&gt;»), and the vessel in the editor as it would work there with the crew
    /// assigned now — each recipe as at that depot's body (Homestead_ConverterModule.RecipeOnBody; a recipe of other bodies or one
    /// Kerbin's ground refuses is left out and named in Ember), the light of a solar station (Д1), the camp (Р10), what the
    /// warehouse would not take (Р6 г), where a station's waste goes (Е4; into the node — its recipes join the sums), the colonies'
    /// money with this crew (В5), the settlement (А8), hoppers mixed with other parts; then the depot's resources the vessel
    /// touches — incoming and outgoing with the vessel's share in brackets, free after it (Ember below zero) — and its veins.
    /// Counted twice a second; the lines and rows are kept in pools and only rewritten (an editor vessel changes all the time).
    /// </summary>
    public class PlannerTab : ColonyTab
    {
        const float ArrowWidth = 30, DepotWidth = 320, LabelWidth = 64, NumberWidth = 130;

        readonly ColonyWindow owner;
        HsButton depotButton;
        TextMeshProUGUI none;
        RectTransform body, lines, table, veinTable;
        readonly List<TextMeshProUGUI> linePool = new List<TextMeshProUGUI>();
        readonly List<TextMeshProUGUI[]> rowPool = new List<TextMeshProUGUI[]>(), veinPool = new List<TextMeshProUGUI[]>();
        readonly List<HsRow> rowBacks = new List<HsRow>(), veinBacks = new List<HsRow>();
        TextMeshProUGUI noRows, noVeins;
        string depotKey;
        bool hasHoppers, hasNonHoppers;
        readonly List<string> refusals = new List<string>();
        readonly List<string> state = new List<string>();
        int shownLines = -1, shownRows = -1, shownVeins = -1;

        public PlannerTab(ColonyWindow owner) => this.owner = owner;

        public override string Id => "planner";
        public override string Name => Localizer.Format("#LOC_Homestead_GUI_TAB_PLANNER");

        static string Gui(string key) => Localizer.Format("#LOC_Homestead_GUI_" + key);
        static string Col(string key) => Localizer.Format("#LOC_Homestead_GUI_COL_" + key);

        static IRegistryCollection Registry()
        {
            var reg = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>()?.Registry;
            return reg != null && reg.IsLoaded ? reg : null;
        }

        static List<IDepot> Depots(IRegistryCollection reg) =>
            (reg?.GetDepots() ?? new List<IDepot>())
            .OrderBy(d => d.Body, StringComparer.Ordinal).ThenBy(d => d.Biome, StringComparer.Ordinal).ToList();

        /// <summary>kW the depot's recharging post gives back to the yard of the plan; 0 — no post, or no yard in the plan.</summary>
        int postSpare;

        static string Key(IDepot d) => d.Body + ":" + d.Biome;

        // ------------------------------------------------------------------ build

        public override void Build(Transform parent)
        {
            var t = Section(parent);
            none = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Show(none, false);
            body = (RectTransform)HsUi.Vertical(t, "planner", 0).transform;
            HsUi.Layout(body, -1, -1, 1);
            var bt = body.transform;
            var pick = new HsRow(bt, false, HsStyle.ButtonHeight).FlushRight();
            pick.Label(Col("DEPOT"), LabelWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            HsButton.Create(pick.T, "<", () => Step(-1), false, ArrowWidth);
            depotButton = HsButton.Create(pick.T, "", PickDepot, false, DepotWidth);
            HsButton.Create(pick.T, ">", () => Step(1), false, ArrowWidth);
            pick.Label("", -1);
            HsUi.Gap(bt, HsStyle.GroupGap);
            lines = (RectTransform)HsUi.Vertical(bt, "lines", HsStyle.Step / 2).transform;
            HsUi.Layout(lines, -1, -1, 1);
            HsUi.Gap(bt, HsStyle.GroupGap);
            table = Table(bt, Col("RESOURCE"), Col("INCOMING"), Col("OUTGOING"), Col("AVAILABLE"), out noRows);
            HsUi.Gap(bt, HsStyle.GroupGap);
            veinTable = Table(bt, Col("VEIN"), Col("ABUNDANCE"), Col("HARVESTED"), Col("AVAILABLE"), out noVeins);
        }

        static RectTransform Table(Transform parent, string a, string b, string c, string d, out TextMeshProUGUI empty)
        {
            var head = new HsRow(parent, false).FlushRight();
            head.Label(a, -1, HsStyle.SizeLabel, HsStyle.Lichen);
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = b;
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = c;
            head.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = d;
            var rows = (RectTransform)HsUi.Vertical(parent, "rows", 0).transform;
            empty = new HsRow(parent, false).Label(Gui("NONE"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            return rows;
        }

        void PickDepot()
        {
            var all = Depots(Registry());
            if (all.Count == 0) return;
            HsDropdown.Open((RectTransform)depotButton.transform, all.Select(d => new HsDropdown.Item
            {
                Text = Key(d), Current = Key(d) == depotKey,
            }).ToList(), i =>
            {
                depotKey = Key(all[i]);
                owner.RefreshNow();
            });
        }

        void Step(int by)
        {
            var all = Depots(Registry());
            if (all.Count == 0) return;
            int i = all.FindIndex(d => Key(d) == depotKey);
            i = ((i < 0 ? 0 : i + by) % all.Count + all.Count) % all.Count;
            depotKey = Key(all[i]);
            owner.RefreshNow();
        }

        // ------------------------------------------------------------------ refresh

        public override bool Refresh()
        {
            state.Clear();
            var reg = Registry();
            var all = Depots(reg);
            string why = reg == null ? ColonyWindow.L("NotLoaded")
                : all.Count == 0 ? Localizer.Format("#LOC_Homestead_NO_DEPOTS_ESTABLISHED_MESSAGE") : null;
            bool changed = false;
            if (none.gameObject.activeSelf != (why != null))
            {
                HsUi.Show(none, why != null);
                HsUi.Show(body, why == null);
                changed = true;
            }
            HsUi.Set(none, why ?? "");
            if (why != null)
            {
                state.Add("none: " + why);
                return changed;
            }
            // the Space Center's depot first, as the old window did; a depot gone — the first
            var depot = all.FirstOrDefault(d => Key(d) == depotKey) ?? all.FirstOrDefault(d => d.Body == "Kerbin" && d.Biome == "KSC") ?? all[0];
            depotKey = Key(depot);
            depotButton.SetText(depotKey);
            state.Add("depot: " + depotKey);

            var ship = EditorLogic.fetch?.ship;
            var parts = ship?.parts ?? new List<Part>();
            var recipe = VesselRecipe(parts, depot, reg, Colonies.Places.IsHomeSurfaceDepot(depot.Body, depot.Biome));
            int kerbals = KSP.UI.CrewAssignmentDialog.Instance?.GetManifest()?.CrewCount ?? 0;
            var said = new List<(string text, bool red)>();
            foreach (var refusal in refusals) said.Add((refusal, true));
            // Д1: a solar station aboard — the light of the depot's place its power comes from
            var light = Solar.SolarSites.PlannerLine(parts, depot, reg);
            if (light != null) said.Add((light, false));
            // Р10: the camp at this depot
            foreach (var (line, red) in Construction.CampSites.PlannerLines(parts, depot as Depot)) said.Add((line, red));
            // Р10, Р6 г: what this depot's warehouse would not take, by the weight on its body for the crew assigned now
            foreach (var (line, red) in Construction.Unloading.PlannerLines(parts, kerbals, FlightGlobals.GetBodyByName(depot.Body), depot.Biome))
                said.Add((line, red));
            // Е4: where the waste of the vessel's stations goes; into the node — its recipes join the table
            var wasteIn = new Dictionary<string, int>(recipe.InputIngredients);
            var wasteOut = new Dictionary<string, int>(recipe.OutputIngredients);
            var wasteLines = Waste.WasteSites.PlannerLines(reg, depot, wasteIn, wasteOut, out var wasteTaken, out var wasteRed);
            foreach (var line in wasteLines) said.Add((line, wasteRed));
            if (wasteTaken.Count > 0)
            {
                foreach (var flow in wasteTaken)
                {
                    foreach (var kv in flow.In) wasteIn[kv.Key] = (wasteIn.TryGetValue(kv.Key, out var a) ? a : 0) + kv.Value;
                    foreach (var kv in flow.Out) wasteOut[kv.Key] = (wasteOut.TryGetValue(kv.Key, out var b) ? b : 0) + kv.Value;
                }
                recipe = new Recipe(wasteIn, wasteOut);
            }
            // В5: the colonies' money with the crew assigned now living here
            foreach (var (line, red) in MoneyLines()) said.Add((line, red));
            // ЗК22: what the ship's modules would bring by Kerbin's contracts, all at once
            foreach (var line in Exports.ExportFacts.PlanLines(() => recipe.OutputIngredients)) said.Add((line, false));
            // А8: the settlement with that crew
            var settlement = Colonies.Settlements.PlannerLine(depot as Depot, kerbals, recipe,
                Colonies.Settlements.HousingOf(parts.SelectMany(p => p.FindModulesImplementing<IRecipeProvider>()).Select(JoiningModule.Of)),
                out var settlementRed);
            if (settlement != null) said.Add((settlement, settlementRed));
            if (hasHoppers && hasNonHoppers) said.Add((Localizer.Format("#LOC_Homestead_INVALID_HOPPER_PART_ATTACHMENT_MESSAGE"), true));

            var touched = recipe.InputIngredients.Keys.Union(recipe.OutputIngredients.Keys).OrderBy(r => r, StringComparer.Ordinal).ToList();
            // Ф2: what the plan needs or gives and a route is bringing — the depot does not have it yet, the table does not count it
            if (reg is ScenarioPersister routes)
                foreach (var p in routes.CargoOnWayTo(depot.Body, depot.Biome).Where(p => touched.Contains(p.Value.Resource)))
                    said.Add((ColonyWindow.L("OnWayFrom", p.Value.Resource, Homestead.Routes.CargoArrivals.Text(p.Value), p.Key.OriginBody + ":" + p.Key.OriginBiome), false));

            // ТС43: a freight yard frees the energy of the recharging post at its base
            postSpare = Roads.RoadPosts.SpareFor(depot, Roads.RoadPosts.Power, recipe.OutputIngredients.Keys);
            if (postSpare > 0) said.Add((Roads.RoadBuilds.L("PostSpare", postSpare), false));

            changed |= WriteLines(said);

            var depotResources = depot.GetResources();
            string suffix = Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX;
            var resources = touched.Where(r => !r.EndsWith(suffix)).ToList();
            var veins = touched.Where(r => r.EndsWith(suffix)).ToList();
            changed |= WriteRows(table, rowPool, rowBacks, noRows, resources, depotResources, recipe, false, ref shownRows);
            changed |= WriteRows(veinTable, veinPool, veinBacks, noVeins, veins, depotResources, recipe, true, ref shownVeins);
            return changed;
        }

        bool WriteLines(List<(string text, bool red)> said)
        {
            while (linePool.Count < said.Count)
                linePool.Add(HsUi.Text(lines, "", HsStyle.SizeLabel, HsStyle.Birch));
            for (int i = 0; i < linePool.Count; i++)
            {
                bool on = i < said.Count;
                HsUi.Show(linePool[i], on);
                if (!on) continue;
                // a warning is Ember and starts with «!»: the colour is not the only sign; a line's leading spaces (the money's
                // items under their head) become TextMeshPro's indent, spaces alone would be eaten
                string text = UI.Core.TextLayout.Indented(said[i].text);
                HsUi.Set(linePool[i], said[i].red ? "! " + text : text, said[i].red ? HsStyle.Ember : HsStyle.Birch);
                state.Add((said[i].red ? "RED " : "line ") + said[i].text);
            }
            bool changed = said.Count != shownLines;
            shownLines = said.Count;
            return changed;
        }

        bool WriteRows(RectTransform parent, List<TextMeshProUGUI[]> pool, List<HsRow> backs, TextMeshProUGUI empty, List<string> names,
                       List<IResourceStream> depotResources, IRecipe recipe, bool vein, ref int shown)
        {
            while (pool.Count < names.Count)
            {
                var row = new HsRow(parent, pool.Count % 2 == 1).FlushRight();
                pool.Add(new[] { row.Label("", -1), row.Number(NumberWidth), row.Number(NumberWidth), row.Number(NumberWidth) });
                backs.Add(row);
            }
            for (int i = 0; i < pool.Count; i++)
            {
                bool on = i < names.Count;
                HsUi.Show(backs[i].Group, on);
                if (!on) continue;
                string name = names[i];
                var d = depotResources.FirstOrDefault(r => r.ResourceName == name);
                int gives = recipe.OutputIngredients.TryGetValue(name, out int o) ? o : 0;
                int takes = recipe.InputIngredients.TryGetValue(name, out int n) ? n : 0;
                int available = (d?.Available ?? 0) + (name == Roads.RoadPosts.Power ? postSpare : 0);
                // a vein: harvesting takes from what is left; a vein the vessel finds (an output) adds to it
                int after = vein && takes != 0 ? available - takes : available + gives - takes;
                var cells = pool[i];
                HsUi.Set(cells[0], vein ? Colonies.Units.VeinTitle(name) ?? name.Substring(0, name.Length - Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX.Length) : name);
                HsUi.Set(cells[1], HomesteadUnits.Format(d?.Incoming ?? 0) + (gives == 0 ? "" : " (+" + HomesteadUnits.Format(gives) + ")"));
                HsUi.Set(cells[2], HomesteadUnits.Format(d?.Outgoing ?? 0) + (takes == 0 ? "" : " (-" + HomesteadUnits.Format(takes) + ")"));
                HsUi.Set(cells[3], HomesteadUnits.Format(after), after < 0 ? HsStyle.Ember : HsStyle.Birch);
                state.Add($"{(vein ? "vein" : "res")} {name}: {cells[1].text} | {cells[2].text} | {after}");
            }
            HsUi.Show(empty.transform.parent, names.Count == 0);   // the row of «нет», not only its text
            bool changed = names.Count != shown;
            shown = names.Count;
            return changed;
        }

        /// <summary>В5 (Finance.ColonyLines): the colonies' money with the crew assigned now living at the depot.</summary>
        static List<(string, bool)> MoneyLines()
        {
            var result = new List<(string, bool)>();
            var fin = Finance.FinanceScenario.Instance;
            if (fin == null || !Finance.Finances.Enabled) return result;
            var crew = KSP.UI.CrewAssignmentDialog.Instance?.GetManifest()?.GetAllCrew(false)
                .Where(k => k != null && k.type == ProtoCrewMember.KerbalType.Crew).ToList() ?? new List<ProtoCrewMember>();
            double wages = crew.Sum(k => Finance.Core.Costs.Wage(fin.Model, k.experienceLevel));
            result.AddRange(fin.ColonyMoney(wages, wages + crew.Count * fin.AevuminPerKerbal()).Planner());
            return result;
        }

        /// <summary>The vessel's recipes as one, each as it works at <paramref name="depot"/> (the old planner's GetVesselRecipe:
        /// Homestead_ConverterModule.RecipeOnBody, the numbers the depot gets when the module connects), and the crew assigned
        /// now. The refusals (a recipe of other bodies, power Kerbin's ground refuses — Е2, Д6) go to <see cref="refusals"/>.</summary>
        IRecipe VesselRecipe(List<Part> parts, IDepot depot, IRegistryCollection reg, bool homeSurface)
        {
            var providers = parts.SelectMany(p => p.FindModulesImplementing<IRecipeProvider>())
                .Where(p => !(p is Homestead_SurveyModule)).ToList();
            hasHoppers = providers.Any(p => p is Homestead_HopperModule);
            hasNonHoppers = providers.Any(p => !(p is Homestead_HopperModule));
            refusals.Clear();
            var recipes = new List<IRecipe>();
            foreach (var p in providers)
            {
                var r = Homestead_ConverterModule.RecipeOnBody(p, depot.Body, out var refusal, out _, homeSurface, depot.Biome, reg);
                if (r != null) recipes.Add(r);
                else if (refusal != null && !refusals.Contains(refusal)) refusals.Add(refusal);
            }
            var manifest = KSP.UI.CrewAssignmentDialog.Instance?.GetManifest();
            if (manifest != null && manifest.CrewCount > 0)
                recipes.Add(Homestead_CrewModule.GetCrewRecipe(manifest.GetAllCrew(false)));
            var input = recipes.SelectMany(r => r.InputIngredients).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(i => i.Value));
            var output = recipes.SelectMany(r => r.OutputIngredients).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(i => i.Value));
            return new Recipe(input, output);
        }

        // ------------------------------------------------------------------ MCP

        public override string McpState() => string.Join("\n", state.ToArray());

        /// <summary>«depot» body:biome, «prev», «next».</summary>
        public override string McpPress(string what, string arg)
        {
            switch (what)
            {
                case "depot":
                    if (!Depots(Registry()).Any(d => Key(d) == arg)) return "no depot «" + arg + "»";
                    depotKey = arg;
                    return null;
                case "prev":
                    Step(-1);
                    return null;
                case "next":
                    Step(1);
                    return null;
            }
            return "no such word «" + what + "» (depot, prev, next)";
        }
    }
}
