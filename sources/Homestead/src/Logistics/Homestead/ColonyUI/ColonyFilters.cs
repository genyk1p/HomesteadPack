using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.UI;
using KSP.Localization;
using UnityEngine;

namespace Homestead.ColonyUI
{
    /// <summary>
    /// The filters of the colonies window (the old window's Homestead_GuiFilters): the depot of origin — a body, then one of its
    /// biomes («any» — all) — the destination (the routes tab only) and the five kinds of resources. One set for the window: the
    /// depots, veins and routes tabs show the same choice. A resource of no kind (a new resource of the model nobody put into
    /// Homestead.cfg) shows always. A body or biome picked whose depot is gone stays picked and lists nothing; «Сбросить» clears.
    /// </summary>
    public class ColonyFilters
    {
        public string OriginBody, OriginBiome, DestinationBody, DestinationBiome;
        public bool Raw = true, Refined = true, Assembled = true, LifeSupport = true, Crew = true;

        public void Reset()
        {
            OriginBody = OriginBiome = DestinationBody = DestinationBiome = null;
            Raw = Refined = Assembled = LifeSupport = Crew = true;
        }

        /// <summary>Something is filtered out: a place picked or a kind switched off (an empty list then says «the filters», not «none»).</summary>
        public bool Any(bool kinds) =>
            OriginBody != null || DestinationBody != null || (kinds && !(Raw && Refined && Assembled && LifeSupport && Crew));

        /// <summary>The depot is at the origin picked.</summary>
        public bool ShowsDepot(IDepot d) =>
            (OriginBody == null || OriginBody == d.Body) && (OriginBiome == null || OriginBiome == d.Biome);

        /// <summary>The route goes between the places picked.</summary>
        public bool ShowsRoute(IRoute r) =>
            (OriginBody == null || OriginBody == r.OriginBody) && (OriginBiome == null || OriginBiome == r.OriginBiome)
            && (DestinationBody == null || DestinationBody == r.DestinationBody)
            && (DestinationBiome == null || DestinationBiome == r.DestinationBiome);

        /// <summary>The resource is of a kind switched on (or of no kind). <paramref name="c"/> null — every resource shows.</summary>
        public bool ShowsResource(string name, Configuration c)
        {
            if (c == null) return true;
            bool assembled = c.AssembledResourcesFilter.Contains(name);
            bool crew = name.EndsWith(Homestead_CrewModule.CREW_RESOURCE_SUFFIX);
            bool life = c.LifeSupportResourcesFilter.Contains(name);
            bool raw = c.AllowedHarvestableResources.Contains(name);
            bool refined = c.RefinedResourcesFilter.Contains(name);
            if (!assembled && !crew && !life && !raw && !refined) return true;
            return (Assembled && assembled) || (Crew && crew) || (LifeSupport && life) || (Raw && raw) || (Refined && refined);
        }

        /// <summary>A short line of the choice now (MCP).</summary>
        public string Describe() =>
            $"origin={OriginBody ?? "*"}:{OriginBiome ?? "*"} destination={DestinationBody ?? "*"}:{DestinationBiome ?? "*"} " +
            $"raw={Raw} refined={Refined} assembled={Assembled} ls={LifeSupport} crew={Crew}";

        /// <summary>Switch a kind by its MCP word; false — no such word.</summary>
        public bool Toggle(string kind)
        {
            switch (kind)
            {
                case "raw": Raw = !Raw; return true;
                case "refined": Refined = !Refined; return true;
                case "assembled": Assembled = !Assembled; return true;
                case "ls": LifeSupport = !LifeSupport; return true;
                case "crew": Crew = !Crew; return true;
                default: return false;
            }
        }
    }

    /// <summary>
    /// The filters' rows at the top of a tab: «Депо» (or «Откуда» and «Куда» on the routes tab) — a body and a biome, picked from
    /// those with a depot; «Ресурсы» — five switches and «Сбросить». Each tab has its own rows; they show the window's one set of
    /// filters and are refreshed with their tab. <see cref="Changed"/> — after a pick (the tab rebuilds its rows).
    /// </summary>
    public class FilterBar
    {
        const float BodyWidth = 160, BiomeWidth = 200, LabelWidth = 64;

        readonly ColonyFilters f;
        readonly bool destination, kinds;
        readonly Func<List<IDepot>> depots;
        readonly List<HsToggle> toggles = new List<HsToggle>();
        HsButton originBody, originBiome, destinationBody, destinationBiome;
        public Action Changed;

        static string L(string key, params object[] args) => ColonyWindow.L(key, args);
        static string Old(string key) => Localizer.Format("#LOC_Homestead_GUI_FILTERS_" + key);

        /// <param name="withKinds">false — no row of the kinds of resources (the veins tab: a vein is of no kind).</param>
        public FilterBar(ColonyFilters filters, bool withDestination, bool withKinds, Func<List<IDepot>> depotsNow)
        {
            f = filters;
            destination = withDestination;
            kinds = withKinds;
            depots = depotsNow;
        }

        public void Build(Transform parent)
        {
            var place = new HsRow(parent, false, HsStyle.ButtonHeight);
            place.Label(destination ? Old("ORIGIN_LABEL") : L("FilterDepot"), LabelWidth, HsStyle.SizeLabel, HsStyle.Lichen);
            originBody = HsButton.Create(place.T, "", () => PickBody(false), false, BodyWidth);
            originBiome = HsButton.Create(place.T, "", () => PickBiome(false), false, BiomeWidth);
            if (destination)
            {
                var to = new HsRow(parent, false, HsStyle.ButtonHeight);
                to.Label(Old("DESTINATION_LABEL"), LabelWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                destinationBody = HsButton.Create(to.T, "", () => PickBody(true), false, BodyWidth);
                destinationBiome = HsButton.Create(to.T, "", () => PickBiome(true), false, BiomeWidth);
            }
            HsUi.Gap(parent, HsStyle.Step);
            var last = new HsRow(parent, false, HsStyle.ButtonHeight).FlushRight();
            if (kinds)
            {
                last.Label(Old("RESOURCES_LABEL"), LabelWidth, HsStyle.SizeLabel, HsStyle.Lichen);
                Toggle(last.T, "RAW_LABEL", () => f.Raw, v => f.Raw = v);
                Toggle(last.T, "REFINED_LABEL", () => f.Refined, v => f.Refined = v);
                Toggle(last.T, "ASSEMBLED_LABEL", () => f.Assembled, v => f.Assembled = v);
                Toggle(last.T, "LIFE_SUPPORT_LABEL", () => f.LifeSupport, v => f.LifeSupport = v);
                Toggle(last.T, "CREW_LABEL", () => f.Crew, v => f.Crew = v);
            }
            else last.Label("", -1);
            HsButton.Create(last.T, Old("RESET_BUTTON_LABEL"), () =>
            {
                f.Reset();
                Changed?.Invoke();
            });
        }

        void Toggle(Transform row, string key, Func<bool> get, Action<bool> set)
        {
            var t = HsToggle.Create(row, Old(key), get, v =>
            {
                set(v);
                Changed?.Invoke();
            });
            // as wide as its word: the five share the row, none squeezed into two lines by the flexible width
            HsUi.Layout(t, -1, HsStyle.RowHeight, -1);
            toggles.Add(t);
        }

        /// <summary>The buttons' texts and switches from the filters now (another tab may have changed them).</summary>
        public void Refresh()
        {
            originBody.SetText(f.OriginBody ?? L("AnyBody"));
            originBiome.SetText(f.OriginBiome ?? L("AnyBiome"));
            originBiome.SetEnabled(f.OriginBody != null, L("BodyFirst"));
            if (destination)
            {
                destinationBody.SetText(f.DestinationBody ?? L("AnyBody"));
                destinationBiome.SetText(f.DestinationBiome ?? L("AnyBiome"));
                destinationBiome.SetEnabled(f.DestinationBody != null, L("BodyFirst"));
            }
            foreach (var t in toggles) t.Refresh();
        }

        void PickBody(bool dest)
        {
            var bodies = depots().Select(d => d.Body).Distinct().OrderBy(b => b, StringComparer.CurrentCulture).ToList();
            string now = dest ? f.DestinationBody : f.OriginBody;
            var items = new List<HsDropdown.Item> { new HsDropdown.Item { Text = L("AnyBody"), Current = now == null } };
            items.AddRange(bodies.Select(b => new HsDropdown.Item { Text = b, Current = b == now }));
            var button = dest ? destinationBody : originBody;
            HsDropdown.Open((RectTransform)button.transform, items, i =>
            {
                string b = i == 0 ? null : bodies[i - 1];
                if (dest)
                {
                    if (b != f.DestinationBody) f.DestinationBiome = null;
                    f.DestinationBody = b;
                }
                else
                {
                    if (b != f.OriginBody) f.OriginBiome = null;
                    f.OriginBody = b;
                }
                Changed?.Invoke();
            });
        }

        void PickBiome(bool dest)
        {
            string body = dest ? f.DestinationBody : f.OriginBody;
            if (body == null) return;
            var biomes = depots().Where(d => d.Body == body).Select(d => d.Biome).Distinct()
                .OrderBy(b => b, StringComparer.CurrentCulture).ToList();
            string now = dest ? f.DestinationBiome : f.OriginBiome;
            var items = new List<HsDropdown.Item> { new HsDropdown.Item { Text = L("AnyBiome"), Current = now == null } };
            items.AddRange(biomes.Select(b => new HsDropdown.Item { Text = b, Current = b == now }));
            var button = dest ? destinationBiome : originBiome;
            HsDropdown.Open((RectTransform)button.transform, items, i =>
            {
                string b = i == 0 ? null : biomes[i - 1];
                if (dest) f.DestinationBiome = b;
                else f.OriginBiome = b;
                Changed?.Invoke();
            });
        }

        /// <summary>MCP: «body» / «biome» (and «tobody» / «tobiome» with a destination) — a name, «» for any; «kind» — raw,
        /// refined, assembled, ls, crew; «reset». Null — done, «?» — not a filter word, else why not.</summary>
        public string McpPress(string what, string arg)
        {
            string v = string.IsNullOrEmpty(arg) ? null : arg;
            switch (what)
            {
                case "body":
                    if (v != f.OriginBody) f.OriginBiome = null;
                    f.OriginBody = v;
                    break;
                case "biome":
                    if (f.OriginBody == null && v != null) return "pick a body first";
                    f.OriginBiome = v;
                    break;
                case "tobody":
                    if (!destination) return "this tab has no destination";
                    if (v != f.DestinationBody) f.DestinationBiome = null;
                    f.DestinationBody = v;
                    break;
                case "tobiome":
                    if (!destination) return "this tab has no destination";
                    if (f.DestinationBody == null && v != null) return "pick a body first";
                    f.DestinationBiome = v;
                    break;
                case "kind":
                    if (!kinds) return "this tab has no kinds of resources";
                    if (!f.Toggle(arg)) return "no kind «" + arg + "» (raw, refined, assembled, ls, crew)";
                    break;
                case "reset":
                    f.Reset();
                    break;
                default:
                    return "?";
            }
            Changed?.Invoke();
            return null;
        }
    }
}
