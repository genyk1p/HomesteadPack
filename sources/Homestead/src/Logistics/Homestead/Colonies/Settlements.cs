using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Colonies.Core;
using Homestead.UI.Core;
using Homestead.Valve.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Colonies
{
    /// <summary>
    /// А8 (Colonies/Core/SettlementRules): the settlements of the game and their needs. Kerbals join a node — the bases near it are its
    /// settlement, its needs with the newcomers are counted; something lacks — they do not join (<see cref="GrowthRefusal"/>). The goods, the
    /// medics' points and the places of clubs and domes the settlement takes are held in the streams of its nodes (<see cref="Depot.Needs"/>,
    /// <see cref="Book"/>), so nothing else takes them; housing is told by the recipes of the modules that joined. A kerbal leaving frees
    /// his share and is never held by the needs (ФН57: they only forbid to grow). Not on Kerbin's surface (ФН48). Guests are not counted (П40).
    /// </summary>
    public static class Settlements
    {
        public const string NodeName = "HOMESTEAD_LIVING";
        const string Habitation = "Habitation";

        static string L(string key, params object[] args) => UI.HsText.Format("#LOC_Homestead_Settle_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static bool read;
        static LivingModel model;

        /// <summary>The numbers of Economy/Living.cfg; null — missing or broken (one error in KSP.log): no needs, colonies grow as before.</summary>
        public static LivingModel Model
        {
            get
            {
                if (!read)
                {
                    read = true;
                    try
                    {
                        model = Load();
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] settlements: {NodeName} not read — no needs of settlements: {e}");
                    }
                }
                return model;
            }
        }

        static LivingModel Load()
        {
            var nodes = GameDatabase.Instance.GetConfigNodes(NodeName);
            if (nodes == null || nodes.Length != 1)
            {
                Debug.LogError($"[Homestead] settlements: {nodes?.Length ?? 0} {NodeName} nodes (Economy/Living.cfg, need one) — no needs of settlements");
                return null;
            }
            var bad = new List<string>();
            double Number(ConfigNode n, string key, bool must)
            {
                string s = n.GetValue(key);
                if (s == null && !must) return 0;
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsNaN(v) && !double.IsInfinity(v)) return v;
                bad.Add(key + " " + (s ?? "missing"));
                return 0;
            }
            var m = new LivingModel { LinkM = Number(nodes[0], "linkKm", true) * 1000, GoodsStepKg = Units.Table.MassKg(SettlementRules.Goods, 1) ?? 0,
                ClubGives = (int)Number(nodes[0], "recreationPerClub", true), DomeGives = (int)Number(nodes[0], "greenhousePerDome", true) };
            foreach (var l in nodes[0].GetNodes("LEVEL"))
                m.Levels.Add(new LivingLevel
                {
                    Name = l.GetValue("name") ?? "?", Housing = l.GetValue("housing"),
                    UpTo = l.HasValue("upTo") ? (int)Number(l, "upTo", true) : int.MaxValue,
                    GoodsKg = Number(l, "goodsKg", false), MedicPer = Number(l, "medicPer", false),
                    Recreation = (int)Number(l, "recreation", false), Greenhouse = (int)Number(l, "greenhouse", false),
                });
            if (bad.Count == 0 && m.Broken() is string broken) bad.Add(broken);
            if (bad.Count == 0) return m;
            Debug.LogError($"[Homestead] settlements: {NodeName}: {string.Join(", ", bad.ToArray())} — no needs of settlements");
            return null;
        }

        /// <summary>The needs are counted: the setting is on and the numbers are read.</summary>
        public static bool On => BasesOptions.SettlementNeedsOn && Model != null;

        // ------------------------------------------------------------ the settlement of a node

        /// <summary>The nodes of the settlement <paramref name="depot"/> is in, itself the first; null — none: a node on Kerbin's surface (ФН48). An
        /// orbital node and a depot without a base (no coordinates) are settlements of their own.</summary>
        public static List<Depot> Of(Depot depot)
        {
            if (depot == null || Places.IsHomeSurfaceDepot(depot.Body, depot.Biome)) return null;
            var alone = new List<Depot> { depot };
            var site = SiteOf(depot);
            var body = FlightGlobals.GetBodyByName(depot.Body);
            var m = Model;
            if (site == null || body == null || m == null) return alone;
            var bases = (Routes.Fleets.Registry?.GetDepots() ?? Enumerable.Empty<IDepot>()).OfType<Depot>()
                .Where(d => d != depot && d.IsEstablished && d.Body == depot.Body && !Places.IsHomeSurfaceDepot(d.Body, d.Biome))
                .Select(d => new KeyValuePair<Depot, BaseSite>(d, SiteOf(d))).Where(x => x.Value != null).ToList();
            bases.Insert(0, new KeyValuePair<Depot, BaseSite>(depot, site));
            return SettlementRules.Groups(bases, (a, b) => BaseGeometry.SurfaceDistance(a.Value.Latitude, a.Value.Longitude, b.Value.Latitude,
                b.Value.Longitude, body.Radius), m.LinkM)[0].Select(x => x.Key).ToList();
        }

        static BaseSite SiteOf(Depot d) => BasesScenario.Catalog.Bases.FirstOrDefault(b => b.Body == d.Body && b.Name == d.Biome);

        public static int Heads(IEnumerable<Depot> nodes) => nodes.Sum(d => d.Residents.Count);

        static int Available(Depot d, string stream) => d.GetResources().FirstOrDefault(r => r.ResourceName == stream)?.Available ?? 0;

        static int Held(Depot d, string stream) => d.Needs.TryGetValue(stream, out int n) ? n : 0;

        /// <summary>The places of the nodes' housing by its level: by the modules' records (what a building waiting for its berm holds back left
        /// out); beds of no record — normal housing.</summary>
        static int[] PlacesOf(IEnumerable<Depot> nodes)
        {
            var places = new int[Model.Levels.Count];
            foreach (var d in nodes)
            {
                int known = 0;
                foreach (var r in d.Modules)
                {
                    int beds = r.Given.Where(kv => kv.Key == Habitation).Sum(kv => kv.Value);
                    places[SettlementRules.LevelOfHousing(Model, r.Key)] += beds;
                    known += beds;
                }
                int all = d.GetResources().FirstOrDefault(r => r.ResourceName == Habitation)?.Incoming ?? 0;
                places[SettlementRules.LevelOfHousing(Model, null)] += Math.Max(0, all - known);
            }
            return places;
        }

        // ------------------------------------------------------------ growing

        /// <summary>
        /// Why <paramref name="add"/> kerbals may not settle into the node now — a line a norm that lacks —, or null: they may (or nobody
        /// comes, or the needs are off). <paramref name="recipes"/> — what joins the node with them, the crew's own recipe too;
        /// <paramref name="housing"/> — the housing among it, by recipe key and beds.
        /// </summary>
        public static string GrowthRefusal(Depot depot, int add, IEnumerable<IRecipe> recipes, IEnumerable<KeyValuePair<string, int>> housing)
        {
            if (add <= 0 || !On) return null;
            var nodes = Of(depot);
            if (nodes == null) return null;
            int heads = Heads(nodes) + add;
            var lines = Lacks(nodes, heads, recipes, housing);
            if (lines.Count == 0) return null;
            string who = add == 1 ? L("NoOne", heads) : L("NoSome", add, heads);
            return (nodes.Count == 1 ? who : L("Bases", nodes.Count) + " " + who) + "\n  " + string.Join("\n  ", lines.ToArray()) + "\n" + L("Hint");
        }

        static List<string> Lacks(List<Depot> nodes, int heads, IEnumerable<IRecipe> recipes, IEnumerable<KeyValuePair<string, int>> housing)
        {
            var needs = SettlementRules.Needs(Model, heads);
            var places = PlacesOf(nodes);
            foreach (var h in housing ?? Enumerable.Empty<KeyValuePair<string, int>>()) places[SettlementRules.LevelOfHousing(Model, h.Key)] += h.Value;
            var joining = recipes?.ToList() ?? new List<IRecipe>();
            int Comes(string s) => joining.Sum(r => (r.OutputIngredients.TryGetValue(s, out int o) ? o : 0) - (r.InputIngredients.TryGetValue(s, out int i) ? i : 0));
            // a node in the red gives nothing to the others, and takes nothing of theirs
            int Has(string s) => nodes.Sum(d => Held(d, s)) + Math.Max(0, Available(nodes[0], s) + Comes(s)) + nodes.Skip(1).Sum(d => Math.Max(0, Available(d, s)));
            var lines = SettlementRules.LackPlaces(needs, SettlementRules.OrBetter(places)).Select(x => L("Lack_" + Model.Levels[x.Key].Name, HomesteadUnits.Format(x.Value))).ToList();
            lines.AddRange(SettlementRules.LackStreams(needs, Has).Select(x => L("Lack_" + x.Key, Amount(x.Key, x.Value), Gives(x.Key))));
            return lines;
        }

        /// <summary>What one club or dome gives, for the text of its norm.</summary>
        static int Gives(string stream) => stream == SettlementRules.Recreation ? Model.ClubGives : stream == SettlementRules.Greenhouse ? Model.DomeGives : 0;

        /// <summary>Goods — kg a day, the rest — whole numbers.</summary>
        static string Amount(string stream, int steps) =>
            stream == SettlementRules.Goods ? NumberFormat.Number(steps * Model.GoodsStepKg, 1, Ru) : HomesteadUnits.Format(steps);

        // ------------------------------------------------------------ holding the needs

        /// <summary>The settlement's nodes hold what its kerbals need now, as far as they have it free; more than needed is let go. Called when
        /// a kerbal has settled or left — things already done, so a failure here only goes to KSP.log: the next newcomer holds the rest.</summary>
        public static void Book(Depot depot)
        {
            try
            {
                Hold(depot, 0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] settlements: the needs of the settlement of {depot?.Body}:{depot?.Biome} not held (the next newcomer holds them): {e}");
            }
        }

        static float nextLook;

        /// <summary>Once a second out of the editor: with the needs off — the setting, or numbers not read — the nodes hold nothing for them.</summary>
        internal static void Tick()
        {
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 1;
            if (On || HighLogic.CurrentGame?.Parameters?.CustomParams<BasesOptions>() == null || Radiation.BermSites.SettingsOpen) return;
            foreach (var d in (Routes.Fleets.Registry?.GetDepots() ?? Enumerable.Empty<IDepot>()).OfType<Depot>().Where(d => d.Needs.Count > 0))
                foreach (var kv in d.Needs.ToList())
                {
                    Change(d, kv.Key, -kv.Value);
                    Debug.Log($"[Homestead] settlements: the needs are off — {Name(d)} lets {kv.Key} {kv.Value} go");
                }
        }

        static void Hold(Depot depot, int leaving)
        {
            var nodes = On ? Of(depot) : null;
            if (nodes == null) return;
            var needs = SettlementRules.Needs(Model, Heads(nodes) - leaving);
            foreach (string s in SettlementRules.Streams)
            {
                int need = needs.Of(s);
                var change = SettlementRules.Share(need, nodes.Select(d => Held(d, s)).ToList(), nodes.Select(d => Available(d, s)).ToList());
                for (int i = 0; i < nodes.Count; i++)
                    if (change[i] != 0) Change(nodes[i], s, change[i]);
                int held = nodes.Sum(d => Held(d, s));
                if (change.Any(c => c != 0))
                    Debug.Log($"[Homestead] settlements: {Name(depot)} and {nodes.Count - 1} more: {s} held {held} of {need} for {Heads(nodes) - leaving} kerbals");
            }
        }

        static void Change(Depot d, string stream, int steps)
        {
            if (steps < 0)
            {
                // straight from the stream, as Construction/Brigades.Release: a negotiation refuses a node in the red, and would keep it for ever
                var s = d.GetResources().FirstOrDefault(r => r.ResourceName == stream);
                if (s != null) s.Outgoing = Math.Max(0, s.Outgoing + steps);
                d.SetNeed(stream, Held(d, stream) + steps);
                return;
            }
            var result = d.NegotiateConsumer(new Dictionary<string, int> { [stream] = steps });
            if (result is OkNegotiationResult) d.SetNeed(stream, Held(d, stream) + steps);
            else Debug.LogError($"[Homestead] settlements: {Name(d)}: {stream} {steps} not booked for the settlement's kerbals ({result?.GetType().Name})");
        }

        static string Name(Depot d) => d.Body + ":" + d.Biome;

        /// <summary>The crew points of <paramref name="stream"/> the node could give back when one of its kerbals leaves: those held for the settlement's
        /// needs do not hold him (ФН57).</summary>
        public static int Lets(Depot depot, string stream) => Held(depot, stream);

        /// <summary>A kerbal of the node is about to leave: his share of the needs is let go, and <paramref name="points"/> of his
        /// <paramref name="stream"/> too, if only the needs hold them. <see cref="Book"/> afterwards holds what is needed and free.</summary>
        public static void LetGo(Depot depot, string stream, int points)
        {
            if (Places.IsHomeSurfaceDepot(depot.Body, depot.Biome)) return;
            Hold(depot, 1);
            int lack = Math.Min(Held(depot, stream), points - Available(depot, stream));
            if (lack > 0) Change(depot, stream, -lack);
        }

        // ------------------------------------------------------------ for the windows

        /// <summary>A norm of the settlement for the player: the norm, what there is, what is needed now and with one kerbal more.</summary>
        public struct Norm
        {
            public string Title, Has, Now, Next;
            public bool Short;
        }

        /// <summary>The settlement of the node for the window «Жители»; null — the needs are off or Kerbin's surface.</summary>
        public static List<Norm> NormsOf(Depot depot, out List<Depot> nodes)
        {
            nodes = On ? Of(depot) : null;
            if (nodes == null) return null;
            var at = nodes;
            int heads = Heads(at);
            SettlementNeeds now = SettlementRules.Needs(Model, heads), next = SettlementRules.Needs(Model, heads + 1);
            var norms = new List<Norm>();
            var places = SettlementRules.OrBetter(PlacesOf(at));
            for (int i = 1; i < places.Length; i++)
                if (next.Places[i] > 0)
                    norms.Add(new Norm
                    {
                        Title = L("Norm_" + Model.Levels[i].Name), Has = HomesteadUnits.Format(places[i]), Now = HomesteadUnits.Format(now.Places[i]),
                        Next = HomesteadUnits.Format(next.Places[i]), Short = places[i] < next.Places[i],
                    });
            foreach (string s in SettlementRules.Streams)
            {
                if (next.Of(s) == 0) continue;
                int has = at.Sum(d => Held(d, s) + Math.Max(0, Available(d, s)));
                norms.Add(new Norm { Title = L("Norm_" + s, Gives(s)), Has = Amount(s, has), Now = Amount(s, now.Of(s)), Next = Amount(s, next.Of(s)), Short = has < next.Of(s) });
            }
            return norms;
        }

        /// <summary>The heading of the settlement: its bases and kerbals, and by what norms the next one will live.</summary>
        public static string Heading(List<Depot> nodes)
        {
            int heads = Heads(nodes);
            string level = L("Level_" + SettlementRules.LevelOf(Model, heads + 1).Name);
            return (nodes.Count == 1 ? L("HeadOne", heads) : L("Head", nodes.Count, string.Join(", ", nodes.Select(d => d.Biome).ToArray()), heads)) + " " + L("NextLevel", heads + 1, level);
        }

        /// <summary>The VAB planner: what the crew assigned changes at the settlement of the depot; null — nothing to say (no crew, Kerbin's
        /// surface, the needs off). <paramref name="red"/> — they could not join.</summary>
        public static string PlannerLine(Depot depot, int crew, IRecipe ship, IEnumerable<KeyValuePair<string, int>> housing, out bool red)
        {
            red = false;
            var nodes = crew > 0 && On ? Of(depot) : null;
            if (nodes == null) return null;
            string no = GrowthRefusal(depot, crew, new[] { ship }, housing);
            red = no != null;
            return no ?? L("Plan", Heads(nodes) + crew);
        }

        /// <summary>The housing among joining modules, by recipe key and beds.</summary>
        internal static IEnumerable<KeyValuePair<string, int>> HousingOf(IEnumerable<ModuleRecord> joining) =>
            joining.Select(r => new KeyValuePair<string, int>(r.Key, r.Out.TryGetValue(Habitation, out int beds) ? beds : 0)).Where(kv => kv.Value > 0);

        internal static IEnumerable<KeyValuePair<string, int>> HousingOf(IEnumerable<JoiningModule> joining) =>
            joining.Where(m => m.Recipe != null).Select(m => new KeyValuePair<string, int>(m.Key, m.Recipe.OutputIngredients.TryGetValue(Habitation, out int beds) ? beds : 0))
                .Where(kv => kv.Value > 0);

        /// <summary>Test (MCP): the settlement of a node — its nodes, kerbals, norms and what each node holds.</summary>
        public static string McpState(string body, string biome)
        {
            var depot = Valve.DebtValve.DepotOf(body, biome);
            if (depot == null) return "no depot";
            var norms = NormsOf(depot, out var nodes);
            if (norms == null) return On ? "Kerbin's surface" : "off";
            var lines = new List<string> { Heading(nodes) };
            lines.AddRange(norms.Select(n => $"  {n.Title}: has {n.Has}, now {n.Now}, next {n.Next}{(n.Short ? " SHORT" : "")}"));
            lines.AddRange(nodes.Select(d => $"  {Name(d)}: kerbals {d.Residents.Count}, holds " + string.Join(" ", d.Needs.Select(x => x.Key + "=" + x.Value).ToArray())));
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>Test (MCP): why <paramref name="add"/> kerbals without anything of theirs may not settle here.</summary>
        public static string McpGrow(string body, string biome, int add) => GrowthRefusal(Valve.DebtValve.DepotOf(body, biome), add, null, null) ?? "may grow";
    }
}
