using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Homestead.Colonies;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tabs «Депо» and «Жилы» of the colonies window (the old window's ShowDepots and ShowHarvestableResources). The depots
    /// the filters let through, by body and biome: an established depot, or one with a resource of the tab. Each is a group —
    /// a line with its name and what stands there (the passenger terminal, П15; the brigades, 7-1в-3) and, outside the editor,
    /// «Жители» (Ф-20: who lives here, or a kerbal of the Space Center to settle) and «Модули» (D-6: the modules the debt's valve
    /// may take apart). Opened (the sign at its left, or the one in the header for all), it lists its resources — incoming,
    /// outgoing and free; a vein's what it gives, what is harvested and what is left — then (depots) its residents (Ф-18) and the
    /// brigades' and cranes' lines (Brigades.DepotLines). The veins tab has no kinds of resources: a vein is of none.
    /// A free amount below zero is Ember. The rows are rebuilt when the depots, their resources or what a group's line holds
    /// change; numbers and the brigades' texts are written in place twice a second.
    /// </summary>
    public class DepotsTab : ColonyTab
    {
        const float SignWidth = 22, NameWidth = 230, NumberWidth = 90, ButtonWidth = 90;
        /// <summary>Indent of a depot's rows under its line (the sign's width and a gap); a brigade line's level adds a step.</summary>
        const float RowIndent = 34, LevelIndent = 16;

        readonly ColonyWindow owner;
        readonly bool veins;
        FilterBar filters;
        HsButton allSign;
        HsRow columns;
        RectTransform rows;
        TextMeshProUGUI none;
        /// <summary>The depots opened, by «body:biome».</summary>
        readonly HashSet<string> open = new HashSet<string>(StringComparer.Ordinal);
        string signature;
        /// <summary>Written at every refresh into the rows of the last rebuild, in the same order (the signature holds it).</summary>
        readonly List<Action<Shown>> refreshers = new List<Action<Shown>>();
        /// <summary>The brigades' errors already in KSP.log (each once, whatever the depot).</summary>
        readonly HashSet<string> brigadesFailed = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>What the tab shows now (MCP): lines of the last refresh.</summary>
        readonly List<string> state = new List<string>();

        public DepotsTab(ColonyWindow owner, bool veins)
        {
            this.owner = owner;
            this.veins = veins;
        }

        public override string Id => veins ? "veins" : "depots";
        public override string Name => Localizer.Format(veins ? "#LOC_Homestead_GUI_TAB_HARVESTABLE" : "#LOC_Homestead_GUI_TAB_DEPOTS");

        static string L(string key, params object[] args) => ColonyWindow.L(key, args);
        static bool Ru => ColonyWindow.Ru;
        static string Col(string key) => Localizer.Format("#LOC_Homestead_GUI_COL_" + key);

        // ------------------------------------------------------------------ what is shown

        sealed class Group
        {
            public IDepot Depot;
            public string Key;
            public bool Terminal, Residents, Modules;
            public int BrigadeCount;
            public List<IResourceStream> Resources;
            /// <summary>Ф2: the cargo of routes on its way here (not in the streams yet).</summary>
            public List<KeyValuePair<Homestead.Routes.ICargoWay, Homestead.Routes.Core.CargoOrder>> OnWay = new List<KeyValuePair<Homestead.Routes.ICargoWay, Homestead.Routes.Core.CargoOrder>>();
            public List<KeyValuePair<int, string>> Brigades;
        }

        /// <summary>One refresh's groups.</summary>
        sealed class Shown
        {
            public List<Group> Groups = new List<Group>();
        }

        static Homestead_ScenarioModule Scenario() => UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>();

        /// <summary>The depots of the game now (the filter's lists); empty while the colonies are not loaded.</summary>
        static List<IDepot> AllDepots()
        {
            var reg = Scenario()?.Registry;
            return reg != null && reg.IsLoaded ? reg.GetDepots() ?? new List<IDepot>() : new List<IDepot>();
        }

        bool Vein(IResourceStream r) => r.ResourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX);

        static string ResourceTitle(string name) =>
            Units.VeinTitle(name)
            ?? (name.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX)
                ? name.Substring(0, name.Length - Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX.Length)
                : name);

        /// <summary>The level of the line that says the brigades were not read (Ember, not indented).</summary>
        const int FailedLevel = -1;

        /// <summary>The brigades' and cranes' lines of a depot and how many brigades. A failure is a line of its own (the depot
        /// must not look as one without brigades) and goes to KSP.log once.</summary>
        List<KeyValuePair<int, string>> BrigadeLines(IDepot d, out int count)
        {
            count = 0;
            try
            {
                count = Construction.Brigades.CountAt(d.Body, d.Biome);
            }
            catch (Exception e)
            {
                Failed(d, "count", e);
                count = -1;   // the depot's line says «not read», not «no brigades»
            }
            try
            {
                return Construction.Brigades.DepotLines(d.Body, d.Biome) ?? new List<KeyValuePair<int, string>>();
            }
            catch (Exception e)
            {
                Failed(d, "lines", e);
                return new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(FailedLevel, L("BrigadesFailed")) };
            }
        }

        void Failed(IDepot d, string what, Exception e)
        {
            if (brigadesFailed.Add(what + ":" + e))
                Debug.LogError($"[Homestead] colonies window: the brigades' {what} of {d.Body}:{d.Biome} not made (logged once): {e}");
        }

        Shown Collect(out string why)
        {
            why = null;
            var shown = new Shown();
            var scenario = Scenario();
            var reg = scenario?.Registry;
            if (reg == null || !reg.IsLoaded)
            {
                why = L("NotLoaded");
                return shown;
            }
            var conf = scenario.Configuration;
            var depots = reg.GetDepots() ?? new List<IDepot>();
            if (depots.Count == 0)
            {
                why = L(veins ? "NoVeins" : "NoDepots");
                return shown;
            }
            bool editor = HighLogic.LoadedSceneIsEditor;
            var f = owner.Filters;
            foreach (var d in depots.Where(f.ShowsDepot).OrderBy(d => d.Body, StringComparer.Ordinal).ThenBy(d => d.Biome, StringComparer.Ordinal))
            {
                var res = d.GetResources()
                    .Where(r => veins ? Vein(r) : !Vein(r) && f.ShowsResource(r.ResourceName, conf))
                    .OrderBy(r => r.ResourceName, StringComparer.Ordinal).ToList();
                if (!d.IsEstablished && res.Count == 0) continue;
                var g = new Group { Depot = d, Key = d.Body + ":" + d.Biome, Resources = res };
                if (!veins)
                {
                    if (reg is ScenarioPersister routes)
                        g.OnWay = routes.CargoOnWayTo(d.Body, d.Biome).Where(p => f.ShowsResource(p.Value.Resource, conf)).ToList();
                    g.Terminal = Passengers.PassengersScenario.HasTerminal(d.Body, d.Biome);
                    g.Brigades = BrigadeLines(d, out g.BrigadeCount);
                    if (!editor && d is Depot node)
                    {
                        g.Residents = node.Residents.Count > 0 || Unsettling.AtHome(node) || Passengers.Guests.At(node.Body, node.Biome).Count > 0;
                        g.Modules = node.Modules.Count > 0;
                    }
                }
                shown.Groups.Add(g);
            }
            if (shown.Groups.Count == 0) why = f.Any(!veins) ? L("NoneFiltered") : L(veins ? "NoVeins" : "NoDepots");
            return shown;
        }

        string Signature(Shown s, string why)
        {
            var sb = new StringBuilder(why ?? "");
            foreach (var g in s.Groups)
            {
                bool opened = open.Contains(g.Key);
                sb.Append('|').Append(g.Key).Append(opened ? '+' : '-').Append(g.Terminal ? 'T' : '.')
                  .Append(g.Residents ? 'R' : '.').Append(g.Modules ? 'M' : '.')
                  .Append('b').Append(g.BrigadeCount);
                if (!opened) continue;
                foreach (var r in g.Resources) sb.Append(',').Append(r.ResourceName);
                foreach (var p in g.OnWay) sb.Append('>').Append(p.Value.Resource);
                if (Training.TrainingScenario.Instance?.At(g.Depot.Body, g.Depot.Biome).Any() ?? false) sb.Append('C');
                if (g.Depot.Residents != null)
                    foreach (var p in g.Depot.Residents) sb.Append(";").Append(p.Name).Append(p.Level);
                if (g.Brigades != null)
                    foreach (var l in g.Brigades) sb.Append('~').Append(l.Key);
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ build

        public override void Build(Transform body)
        {
            var t = Section(body);
            filters = new FilterBar(owner.Filters, false, !veins, AllDepots) { Changed = owner.RefreshNow };
            filters.Build(t);
            HsUi.Gap(t, HsStyle.GroupGap);
            columns = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
            allSign = HsButton.Create(columns.T, "+", ToggleAll, false, SignWidth);
            columns.Label(veins ? Col("VEIN") : Col("RESOURCE"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            columns.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = veins ? Col("ABUNDANCE") : Col("INCOMING");
            columns.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = veins ? Col("HARVESTED") : Col("OUTGOING");
            columns.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Col("AVAILABLE");
            rows = (RectTransform)HsUi.Vertical(t, "depots", 0).transform;
            none = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Show(none, false);
        }

        void ToggleAll()
        {
            var keys = Collect(out _).Groups.Select(g => g.Key).ToList();
            bool anyClosed = keys.Any(k => !open.Contains(k));
            if (anyClosed) open.UnionWith(keys);
            else open.Clear();
            owner.RefreshNow();
        }

        void Toggle(string key)
        {
            if (!open.Remove(key)) open.Add(key);
            owner.RefreshNow();
        }

        public override bool Refresh()
        {
            filters.Refresh();
            var s = Collect(out string why);
            string sig = Signature(s, why);
            bool changed = false;
            if (sig != signature)
            {
                // the signature only after a rebuild that went through: a failed one is tried again at the next refresh
                signature = null;
                Rebuild(s, why);
                signature = sig;
                changed = true;
            }
            state.Clear();
            state.Add("filters: " + owner.Filters.Describe());
            if (why != null) state.Add("none: " + why);
            foreach (var r in refreshers) r(s);
            var keys = s.Groups.Select(g => g.Key).ToList();
            allSign.SetText(keys.Count > 0 && keys.All(open.Contains) ? "-" : "+");
            allSign.SetEnabled(keys.Count > 0, why);
            return changed;
        }

        void Rebuild(Shown s, string why)
        {
            refreshers.Clear();
            // a destroyed child is gone only at the end of the frame: off now, or the window would fit its height to it
            for (int i = rows.childCount - 1; i >= 0; i--)
            {
                var child = rows.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
            HsUi.Set(none, why ?? "");
            HsUi.Show(none, why != null);
            HsUi.Show(columns.Group, why == null);
            for (int gi = 0; gi < s.Groups.Count; gi++) BuildGroup(s.Groups[gi], gi);
        }

        void BuildGroup(Group g, int gi)
        {
            string key = g.Key;
            bool opened = open.Contains(key);
            if (gi > 0) HsUi.Gap(rows, HsStyle.Step);
            var head = new HsRow(rows, false, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            HsButton.Create(head.T, opened ? "-" : "+", () => Toggle(key), false, SignWidth);
            head.Label(key, NameWidth, HsStyle.SizeTable, HsStyle.Birch, true);
            var notes = head.Label("", -1, HsStyle.SizeLabel, HsStyle.Lichen);
            // each button keeps its column: a depot with only one of them has the other's place empty
            if (!HighLogic.LoadedSceneIsEditor)
            {
                if (g.Residents) HsButton.Create(head.T, Localizer.Format("#LOC_Homestead_Live_Open"), () => ResidentsWindow.Open(g.Depot.Body, g.Depot.Biome), false, ButtonWidth);
                else HsUi.Layout(HsUi.Node(head.T, "noResidents"), ButtonWidth);
                if (g.Modules) HsButton.Create(head.T, Localizer.Format("#LOC_Homestead_Valve_Open"), () => Valve.ValveWindow.Open(g.Depot.Body, g.Depot.Biome), false, ButtonWidth);
                else HsUi.Layout(HsUi.Node(head.T, "noModules"), ButtonWidth);
            }
            int index = gi;
            refreshers.Add(sh =>
            {
                var now = sh.Groups[index];
                var parts = new List<string>();
                if (now.Terminal) parts.Add(L("Terminal"));
                if (now.BrigadeCount > 0) parts.Add(Localizer.Format("#LOC_Homestead_Depot_BrigadesShort", now.BrigadeCount));
                else if (now.BrigadeCount < 0) parts.Add(L("BrigadesFailed"));
                string text = string.Join(", ", parts.ToArray());
                HsUi.Set(notes, text);
                state.Add($"depot {now.Key} {(opened ? "open" : "closed")}{(text.Length > 0 ? " [" + text + "]" : "")}"
                          + (now.Residents ? " +residents" : "") + (now.Modules ? " +modules" : ""));
            });
            if (!opened) return;

            var list = HsUi.Vertical(rows, "group", 0, new RectOffset((int)RowIndent, 0, 0, 0));
            HsUi.Layout(list, -1, -1, 1);
            var lt = list.transform;
            if (g.Resources.Count == 0)
                new HsRow(lt, false).Label(Localizer.Format("#LOC_Homestead_GUI_NONE"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            for (int ri = 0; ri < g.Resources.Count; ri++)
            {
                int rIndex = ri;
                var row = new HsRow(lt, ri % 2 == 1).FlushRight();
                row.Label(ResourceTitle(g.Resources[ri].ResourceName), -1);
                var inc = row.Number(NumberWidth);
                var outg = row.Number(NumberWidth);
                var free = row.Number(NumberWidth);
                refreshers.Add(sh =>
                {
                    var r = sh.Groups[index].Resources[rIndex];
                    HsUi.Set(inc, HomesteadUnits.Format(r.Incoming));
                    HsUi.Set(outg, HomesteadUnits.Format(r.Outgoing));
                    HsUi.Set(free, HomesteadUnits.Format(r.Available), r.Available < 0 ? HsStyle.Ember : HsStyle.Birch);
                    state.Add($"  {r.ResourceName}: {r.Incoming} / {r.Outgoing} / {r.Available}");
                });
            }

            if (veins) return;
            // Ф2: the cargo of routes that has not come yet — of a resource the depot may not have at all so far
            for (int oi = 0; oi < g.OnWay.Count; oi++)
            {
                int oIndex = oi;
                var line = HsUi.Text(Indented(lt, 0), "", HsStyle.SizeLabel, HsStyle.Lichen);
                refreshers.Add(sh =>
                {
                    var p = sh.Groups[index].OnWay[oIndex];
                    string said = L("OnWayFrom", ResourceTitle(p.Value.Resource), Routes.CargoArrivals.Text(p.Value), p.Key.OriginBody + ":" + p.Key.OriginBiome);
                    HsUi.Set(line, said);
                    state.Add("  " + said);
                });
            }
            // Ф-18 (ФН50): who settled here
            var residents = g.Depot.Residents;
            if (residents != null && residents.Count > 0)
            {
                HsUi.Gap(lt, HsStyle.Step);
                HsUi.Text(lt, Localizer.Format("#LOC_Homestead_Depot_Residents", residents.Count, residents.Sum(r => r.Points)),
                    HsStyle.SizeLabel, HsStyle.Lichen);
                foreach (var p in residents)
                {
                    var line = HsUi.Text(Indented(lt, 1), Localizer.Format("#LOC_Homestead_Depot_Resident", p.Name, Residents.TraitTitle(p.Trait), p.Level),
                        HsStyle.SizeLabel, HsStyle.Birch);
                    string said = line.text;
                    refreshers.Add(_ => state.Add("  resident " + said));
                }
            }
            // ТУ13: what the courses of the base hold of its streams
            if (Training.TrainingScenario.Instance?.At(g.Depot.Body, g.Depot.Biome).Any() ?? false)
            {
                HsUi.Gap(lt, HsStyle.Step);
                var line = HsUi.Text(lt, "", HsStyle.SizeLabel, HsStyle.Lichen);
                string body = g.Depot.Body, biome = g.Depot.Biome;
                refreshers.Add(_ =>
                {
                    string said = Training.TrainingScenario.Instance?.HoldsText(body, biome) ?? "";
                    HsUi.Set(line, said);
                    state.Add("  courses " + said);
                });
            }
            // 7-1в-3: the brigades connected here — their state, power and kits, the lift (Р26); the node's cranes (7.3)
            if (g.Brigades != null && g.Brigades.Count > 0)
            {
                HsUi.Gap(lt, HsStyle.Step);
                for (int bi = 0; bi < g.Brigades.Count; bi++)
                {
                    int bIndex = bi;
                    int level = g.Brigades[bi].Key;
                    var line = HsUi.Text(Indented(lt, level), "", HsStyle.SizeLabel,
                        level == FailedLevel ? HsStyle.Ember : level == 0 ? HsStyle.Lichen : HsStyle.Birch);
                    refreshers.Add(sh =>
                    {
                        var b = sh.Groups[index].Brigades;
                        string text = bIndex < b.Count ? b[bIndex].Value : "";
                        HsUi.Set(line, text);
                        state.Add("  brigade " + text);
                    });
                }
            }
        }

        /// <summary>A line's holder indented by <paramref name="level"/> steps.</summary>
        static Transform Indented(Transform parent, int level)
        {
            var h = HsUi.Vertical(parent, "line", 0, new RectOffset((int)(LevelIndent * Math.Max(0, level)), 0, 0, 0));
            HsUi.Layout(h, -1, -1, 1);
            return h.transform;
        }

        // ------------------------------------------------------------------ MCP

        public override string McpState() => string.Join("\n", state.ToArray());

        /// <summary>«open» body:biome — the sign of a depot; «all» — the sign of the header; «residents» / «modules» body:biome —
        /// its buttons; the filters' words (FilterBar.McpPress).</summary>
        public override string McpPress(string what, string arg)
        {
            switch (what)
            {
                case "open":
                    if (!Collect(out _).Groups.Any(g => g.Key == arg)) return "no depot «" + arg + "» on the tab";
                    Toggle(arg);
                    return null;
                case "all":
                    ToggleAll();
                    return null;
                case "residents":
                case "modules":
                    var g2 = Collect(out _).Groups.FirstOrDefault(g => g.Key == arg);
                    if (g2 == null) return "no depot «" + arg + "» on the tab";
                    if (what == "residents" ? !g2.Residents : !g2.Modules) return "the depot has no such button";
                    if (what == "residents") ResidentsWindow.Open(g2.Depot.Body, g2.Depot.Biome);
                    else Valve.ValveWindow.Open(g2.Depot.Body, g2.Depot.Biome);
                    return null;
            }
            string no = filters.McpPress(what, arg);
            return no == "?" ? "no such word «" + what + "» (open, all, residents, modules, body, biome, kind, reset)" : no;
        }
    }
}
