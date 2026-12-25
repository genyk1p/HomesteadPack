using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Homestead.UI;
using KSP.Localization;
using TMPro;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The tab «Маршруты» of the colonies window (the old window's Homestead_RouteMonitor): the routes between the places the
    /// filters let through (origin and destination; kinds of resources do not filter routes), by origin then destination. Each
    /// route is a line — from, to, what its containers hold (7д) — and opened (its sign) lists the resources it carries now and how
    /// much («нет» — nothing yet). Above the table: «Перевозки» opens the window that adds and removes a route's resources
    /// (<see cref="TransfersWindow"/>); outside the editor «Поставка» (В7, Supply.SupplyWindow) and «Открыть маршруты» (the fleets
    /// of the routes, Routes.RoutesWindow) — ships come back outside the editor only. The rows are rebuilt when the routes, their
    /// resources or what is opened change; the quantities are written in place.
    /// </summary>
    public class RoutesTab : ColonyTab
    {
        const float SignWidth = 22, PlaceWidth = 220, CargoWidth = 90, NumberWidth = 90, ButtonWidth = 150, OnWayWidth = 300;
        const float RowIndent = 34;

        readonly ColonyWindow owner;
        FilterBar filters;
        HsButton allSign;
        HsRow columns;
        RectTransform rows;
        TextMeshProUGUI none;
        readonly HashSet<string> open = new HashSet<string>(StringComparer.Ordinal);
        string signature;
        readonly List<Action<List<IRoute>>> refreshers = new List<Action<List<IRoute>>>();
        readonly List<string> state = new List<string>();

        public RoutesTab(ColonyWindow owner) => this.owner = owner;

        public override string Id => "routes";
        public override string Name => Localizer.Format("#LOC_Homestead_GUI_TAB_ROUTES");

        static string L(string key, params object[] args) => ColonyWindow.L(key, args);
        static string Gui(string key) => Localizer.Format("#LOC_Homestead_GUI_" + key);

        static string Key(IRoute r) => $"{r.OriginBody}:{r.OriginBiome}>{r.DestinationBody}:{r.DestinationBiome}";

        static IRegistryCollection Registry()
        {
            var reg = UnityEngine.Object.FindObjectOfType<Homestead_ScenarioModule>()?.Registry;
            return reg != null && reg.IsLoaded ? reg : null;
        }

        static List<IDepot> AllDepots() => Registry()?.GetDepots() ?? new List<IDepot>();

        List<IRoute> Collect(out string why)
        {
            why = null;
            var reg = Registry();
            if (reg == null)
            {
                why = L("NotLoaded");
                return new List<IRoute>();
            }
            var all = reg.GetRoutes() ?? new List<IRoute>();
            var shown = all.Where(owner.Filters.ShowsRoute)
                .OrderBy(r => r.OriginBody, StringComparer.Ordinal).ThenBy(r => r.OriginBiome, StringComparer.Ordinal)
                .ThenBy(r => r.DestinationBody, StringComparer.Ordinal).ThenBy(r => r.DestinationBiome, StringComparer.Ordinal)
                .ToList();
            if (shown.Count == 0) why = all.Count == 0 ? L("NoRoutes") : L("NoneFilteredRoutes");
            return shown;
        }

        string Signature(List<IRoute> routes, string why)
        {
            var sb = new StringBuilder(why ?? "");
            foreach (var r in routes)
            {
                string key = Key(r);
                bool opened = open.Contains(key);
                sb.Append('|').Append(key).Append(opened ? '+' : '-');
                if (opened)
                    foreach (var name in r.GetResources().Keys.OrderBy(k => k, StringComparer.Ordinal)) sb.Append(',').Append(name);
            }
            return sb.ToString();
        }

        public override void Build(Transform body)
        {
            var t = Section(body);
            filters = new FilterBar(owner.Filters, true, false, AllDepots) { Changed = owner.RefreshNow };
            filters.Build(t);
            HsUi.Gap(t, HsStyle.GroupGap);
            var buttons = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
            buttons.Label("", -1);
            if (!HighLogic.LoadedSceneIsEditor)
            {
                if (Exports.ExportsWindow.Offered)
                    HsButton.Create(buttons.T, Localizer.Format("#LOC_Homestead_Contracts_Open"), Exports.ExportsWindow.Show, false, ButtonWidth);
                HsButton.Create(buttons.T, Localizer.Format("#LOC_Homestead_Supply_Open"), Supply.SupplyWindow.Show, false, ButtonWidth);
                HsButton.Create(buttons.T, Localizer.Format("#LOC_Homestead_Routes_Open"), Routes.RoutesWindow.Show, false, ButtonWidth);
            }
            HsButton.Create(buttons.T, Gui("ROUTES_MANAGE"), () => TransfersWindow.Toggle(null), false, ButtonWidth);
            HsUi.Gap(t, HsStyle.GroupGap);
            columns = new HsRow(t, false, HsStyle.ButtonHeight).FlushRight();
            allSign = HsButton.Create(columns.T, "+", ToggleAll, false, SignWidth);
            columns.Label(Gui("ROUTES_ORIGIN"), PlaceWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            columns.Label(Gui("ROUTES_DESTINATION"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            columns.Number(CargoWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Gui("ROUTES_CARGO");
            rows = (RectTransform)HsUi.Vertical(t, "routes", 0).transform;
            none = HsUi.Text(t, "", HsStyle.SizeLabel, HsStyle.Lichen);
            HsUi.Show(none, false);
        }

        void ToggleAll()
        {
            var keys = Collect(out _).Select(Key).ToList();
            if (keys.Any(k => !open.Contains(k))) open.UnionWith(keys);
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
            var routes = Collect(out string why);
            string sig = Signature(routes, why);
            bool changed = false;
            if (sig != signature)
            {
                signature = null;
                Rebuild(routes, why);
                signature = sig;
                changed = true;
            }
            state.Clear();
            state.Add("filters: " + owner.Filters.Describe());
            if (why != null) state.Add("none: " + why);
            foreach (var r in refreshers) r(routes);
            var keys = routes.Select(Key).ToList();
            allSign.SetText(keys.Count > 0 && keys.All(open.Contains) ? "-" : "+");
            allSign.SetEnabled(keys.Count > 0, why);
            return changed;
        }

        void Rebuild(List<IRoute> routes, string why)
        {
            refreshers.Clear();
            for (int i = rows.childCount - 1; i >= 0; i--)
            {
                var child = rows.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
            HsUi.Set(none, why ?? "");
            HsUi.Show(none, why != null);
            HsUi.Show(columns.Group, why == null);
            for (int i = 0; i < routes.Count; i++) BuildRoute(routes[i], i);
        }

        void BuildRoute(IRoute r, int index)
        {
            string key = Key(r);
            bool opened = open.Contains(key);
            var head = new HsRow(rows, index % 2 == 1, HsStyle.ButtonHeight + HsStyle.Step / 2).FlushRight();
            HsButton.Create(head.T, opened ? "-" : "+", () => Toggle(key), false, SignWidth);
            head.Label($"{r.OriginBody}:{r.OriginBiome}", PlaceWidth);
            head.Label($"{r.DestinationBody}:{r.DestinationBiome}", -1);
            var cargo = head.Number(CargoWidth);
            refreshers.Add(rs =>
            {
                var now = rs[index];
                string t = Colonies.Units.Tonnes(now.Payload);
                HsUi.Set(cargo, t);
                state.Add($"route {Key(now)} {(opened ? "open" : "closed")} cargo={t}");
            });
            if (!opened) return;
            var list = HsUi.Vertical(rows, "resources", 0, new RectOffset((int)RowIndent, 0, 0, 0));
            HsUi.Layout(list, -1, -1, 1);
            var names = r.GetResources().Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (names.Count == 0)
            {
                new HsRow(list.transform, false).Label(Gui("NONE"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
                return;
            }
            var sub = new HsRow(list.transform, false).FlushRight();
            sub.Label(Gui("COL_RESOURCE"), -1, HsStyle.SizeLabel, HsStyle.Lichen);
            sub.Number(NumberWidth, HsStyle.SizeLabel, HsStyle.Lichen).text = Gui("ROUTES_QUANTITY");
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                var row = new HsRow(list.transform, i % 2 == 1).FlushRight();
                row.Label(name, -1);
                var onWay = row.Number(OnWayWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                var qty = row.Number(NumberWidth);
                refreshers.Add(rs =>
                {
                    int v = rs[index].GetResources().TryGetValue(name, out int q) ? q : 0;
                    HsUi.Set(qty, HomesteadUnits.Format(v));
                    // Ф2: what of it has not come yet, by its nearest arrival
                    var orders = (rs[index] as Route)?.OnWay.All.Where(o => o.Resource == name).ToList();
                    string said = orders == null || orders.Count == 0 ? ""
                        : ColonyWindow.L("OnWay", HomesteadUnits.Format(orders.Sum(o => o.Steps)), KSPUtil.PrintDate(orders[0].ArrivesUT, false));
                    HsUi.Set(onWay, said);
                    state.Add($"  {name}: {v}{(said.Length > 0 ? " — " + said : "")}");
                });
            }
        }

        public override string McpState() => string.Join("\n", state.ToArray());

        /// <summary>«open» origin>destination (as McpState names a route) — its sign; «all»; «transfers» — the button
        /// «Перевозки»; «supply», «contracts», «fleets» — the other buttons; the filters' words (FilterBar.McpPress).</summary>
        public override string McpPress(string what, string arg)
        {
            switch (what)
            {
                case "open":
                    if (!Collect(out _).Any(r => Key(r) == arg)) return "no route «" + arg + "» on the tab";
                    Toggle(arg);
                    return null;
                case "all":
                    ToggleAll();
                    return null;
                case "transfers":
                    TransfersWindow.Toggle(null);
                    return null;
                case "supply":
                case "contracts":
                case "fleets":
                    if (HighLogic.LoadedSceneIsEditor) return "not in the editor";
                    if (what == "supply") Supply.SupplyWindow.Show();
                    else if (what == "contracts") Exports.ExportsWindow.Show();
                    else Routes.RoutesWindow.Show();
                    return null;
            }
            string no = filters.McpPress(what, arg);
            return no == "?" ? "no such word «" + what + "» (open, all, transfers, supply, contracts, fleets, body, biome, tobody, tobiome, reset)" : no;
        }
    }
}
