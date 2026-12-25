using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Waste.Core;
using UnityEngine;

namespace Homestead.Waste
{
    /// <summary>
    /// The waste of the stations in the game (stage 6, Е4; ECONOMY_draft.txt 20.4): the rules of Economy/Waste.cfg, the plan of
    /// a vessel joining a depot (Homestead_ConverterModule.ConnectToDepot) and of the VAB planner (ColonyUI.PlannerTab),
    /// the waste carried by routes. A repository or the reprocessing provides its free intake as a stream of its depot; a station
    /// whose recipe gives a waste joins only when the waste has a way (Core/WastePlanner): into the node's reprocessing or
    /// repository by itself, else — by a direct route to a node that takes it (the player confirms: the route becomes permanent,
    /// its cargo cannot be cancelled), else not at all. Without the rules (Waste.cfg missing or broken) a station with waste
    /// does not join (the known wastes are named below), rather than leave its waste in the depot.
    /// </summary>
    public static class WasteSites
    {
        /// <summary>The wastes and intakes known without Waste.cfg (recipes_out.csv, tools/gen_economy.py INTAKE_*): a station
        /// that gives one is refused when the rules did not read, rather than joining with its waste left in the depot.</summary>
        static readonly string[] DefaultWastes = { "DepletedFuel", "Actinides", "ActivatedMetal" };
        static readonly string[] DefaultIntakes = { "RepositoryHLW", "RepositoryMetal", "ReprocessingSNF" };

        /// <summary>What a repository and the reprocessing give: room for the waste, not a product (the guide of the help asks).</summary>
        internal static IEnumerable<string> Intakes => DefaultIntakes;

        static WasteRules _rules;
        static bool _read;
        static string _error;

        /// <summary>The rules of Economy/Waste.cfg, read once; null — not read (<paramref name="why"/>, logged once).</summary>
        public static WasteRules Rules(out string why)
        {
            if (!_read)
            {
                _read = true;
                try
                {
                    _rules = Read(out _error);
                }
                catch (Exception e)
                {
                    _rules = null;
                    _error = e.Message;
                    Debug.LogError("[Homestead] waste: reading Economy/Waste.cfg failed: " + e);
                }
                if (_rules == null)
                    Debug.LogError("[Homestead] waste: Economy/Waste.cfg not read — stations with waste do not join depots: " + _error);
            }
            why = _error;
            return _rules;
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static WasteRules Read(out string why)
        {
            why = null;
            var nodes = GameDatabase.Instance?.GetConfigNodes("HOMESTEAD_WASTE");
            if (nodes == null || nodes.Length != 1)
            {
                why = $"{nodes?.Length ?? 0} HOMESTEAD_WASTE nodes (one expected)";
                return null;
            }
            var n = nodes[0];
            var r = new WasteRules();
            foreach (var i in n.GetNodes("INTAKE"))
            {
                var intake = new WasteRules.Intake { Name = i.GetValue("name") };
                foreach (var w in i.GetNodes("WASTE"))
                {
                    var res = w.GetValue("resource");
                    if (string.IsNullOrEmpty(res) || !int.TryParse(w.GetValue("units"), NumberStyles.Integer, Inv, out int u))
                    {
                        why = $"INTAKE {intake.Name}: a WASTE without resource or units";
                        return null;
                    }
                    intake.Units[res] = u;
                }
                r.Intakes.Add(intake);
            }
            var p = n.GetNode("REPROCESSING");
            if (p != null)
            {
                r.ReprocessIntake = p.GetValue("intake");
                r.ReprocessInput = p.GetValue("input");
                r.Useful = p.GetValue("useful");
                r.ReprocessWaste = p.GetValue("waste");
                double.TryParse(p.GetValue("usefulShare"), NumberStyles.Float, Inv, out r.UsefulShare);
                double.TryParse(p.GetValue("wasteShare"), NumberStyles.Float, Inv, out r.WasteShare);
            }
            why = r.Check();
            return why == null ? r : null;
        }

        /// <summary>A resource is a station's waste: the rules' and always the known ones (a Waste.cfg edited by hand that lost
        /// one still refuses its station: no repository takes it).</summary>
        public static bool IsWaste(string resource)
        {
            var r = Rules(out _);
            return Array.IndexOf(DefaultWastes, resource) >= 0 || (r != null && r.IsWaste(resource));
        }

        /// <summary>A resource is a repository's or the reprocessing's free intake (an abstract stream of a depot).</summary>
        public static bool IsIntake(string resource)
        {
            var r = Rules(out _);
            return r != null ? r.IntakeNames.Contains(resource) : Array.IndexOf(DefaultIntakes, resource) >= 0;
        }

        // ---------------------------------------------------------------- the routes' capacity (20.4: whole kg)

        /// <summary>Kg a day of a route's cargo: every resource's steps times its step, a waste's rounded up to whole kg
        /// (20.4: «ёмкость маршрута — вверх до целых кг/сут»: 27 g of spent fuel a day take 1 kg of the route).</summary>
        public static double CargoKg(IEnumerable<KeyValuePair<string, int>> cargo)
        {
            double kg = 0;
            if (cargo == null)
                return kg;
            var table = Colonies.Units.Table;
            foreach (var c in cargo)
            {
                var m = table.MassKg(c.Key, c.Value) ?? 0;
                kg += IsWaste(c.Key) ? Math.Ceiling(m - 1e-9) : m;
            }
            return kg;
        }

        // ---------------------------------------------------------------- the plan

        /// <summary>What a vessel's modules give and take, summed (its recipes as the depot would negotiate them).</summary>
        public static void Sum(IEnumerable<IRecipe> recipes, out Dictionary<string, int> inputs, out Dictionary<string, int> outputs)
        {
            inputs = new Dictionary<string, int>();
            outputs = new Dictionary<string, int>();
            foreach (var r in recipes)
            {
                foreach (var kv in r.InputIngredients)
                    Flow.Add(inputs, kv.Key, kv.Value);
                foreach (var kv in r.OutputIngredients)
                    Flow.Add(outputs, kv.Key, kv.Value);
            }
        }

        /// <summary>The waste the vessel's stations give a day: waste -> steps.</summary>
        public static Dictionary<string, int> Needs(Dictionary<string, int> outputs) =>
            outputs.Where(kv => kv.Value > 0 && IsWaste(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);

        internal static int Available(IDepot depot, string resource) =>
            depot?.GetResources().FirstOrDefault(s => s.ResourceName == resource)?.Available ?? 0;

        /// <summary>A route's id in a plan (RouteOffer.Key) and back.</summary>
        static string Key(IRoute r) => string.Join("|", new[] { r.OriginBody, r.OriginBiome, r.DestinationBody, r.DestinationBiome });

        /// <summary>The two ends of an offer's route (<see cref="Key"/>), for the module's record of the waste it puts there.</summary>
        public static Valve.Core.WasteCargo EndsOf(RouteOffer offer)
        {
            var p = offer.Key.Split('|');
            if (offer.Haul) return new Valve.Core.WasteCargo { FromBody = p[1], FromBiome = p[2], ToBody = p[1], ToBiome = p[3], Haul = true };
            return new Valve.Core.WasteCargo { FromBody = p[0], FromBiome = p[1], ToBody = p[2], ToBiome = p[3] };
        }

        static IRoute RouteOf(IRegistryCollection reg, string key)
        {
            var p = key?.Split('|');
            return p != null && p.Length == 4 ? reg?.GetRoute(p[0], p[1], p[2], p[3]) : null;
        }

        /// <summary>For the player: «Mun:Lowlands #2».</summary>
        public static string Place(string body, string biome) => Routes.Core.FleetMath.Key(body, biome);

        /// <summary>
        /// Every way for the waste of a vessel joining <paramref name="depot"/> (<paramref name="inputs"/>,
        /// <paramref name="outputs"/> — its modules' recipes summed): those within the node first, then those by a route. No
        /// waste — one plan of nothing. Empty with <paramref name="refusal"/> — nowhere (20.4 step 4), or the rules not read.
        /// The routes: direct ones out of the node, cargo routes still open, not to Kerbin's surface (20.4: «на поверхность
        /// Кербина маршрут с отходами не ведёт»); <paramref name="withRoutes"/> false — the node only.
        /// </summary>
        public static List<WastePlan> Plans(IRegistryCollection reg, IDepot depot, Dictionary<string, int> inputs,
                                            Dictionary<string, int> outputs, bool withRoutes, out string refusal)
        {
            refusal = null;
            var needs = Needs(outputs);
            if (needs.Count == 0)
                return new List<WastePlan> { new WastePlan() };
            var rules = Rules(out string why);
            if (rules == null)
            {
                refusal = Loc.T("#LOC_Homestead_WASTE_SETTINGS_MESSAGE");
                return new List<WastePlan>();
            }
            // the node's free intakes: its depot's, and the vessel's own repositories' (they join with it)
            var free = new Dictionary<string, int>();
            foreach (var name in rules.IntakeNames)
            {
                long v = (long)Available(depot, name) + (outputs.TryGetValue(name, out var o) ? o : 0)
                         - (inputs.TryGetValue(name, out var i) ? i : 0);
                free[name] = (int)Math.Max(0, Math.Min(int.MaxValue, v));
            }
            var offers = new List<RouteOffer>();
            // ТК15: the routes whose free capacity the parcels on their way cut — their payload's free kg, the route
            var cut = new Dictionary<RouteOffer, KeyValuePair<double, Route>>();
            if (withRoutes && reg != null && depot != null)
            {
                foreach (var route in reg.GetRoutes().OfType<Route>())
                {
                    if (route.Closed || route.Seats || route.OriginBody != depot.Body || route.OriginBiome != depot.Biome)
                        continue;
                    if (Colonies.Places.IsHomeSurfaceDepot(route.DestinationBody, route.DestinationBiome))
                        continue;
                    var there = new Dictionary<string, int>();
                    foreach (var name in rules.IntakeNames)
                        there[name] = Math.Max(0, Available(route.DestinationDepot, name));
                    double payloadFree = Math.Max(0, route.Payload - route.CargoKg);
                    double parcelsFree = Construction.Parcels.FreeForFlowsKg(route);
                    var offer = new RouteOffer
                    {
                        Key = Key(route),
                        Title = Place(route.DestinationBody, route.DestinationBiome),
                        // ТК15: the parcels on the way hold their share of it — what Route.AddResource lets the waste take
                        FreeKg = Math.Min(payloadFree, parcelsFree),
                        DestinationFree = there,
                    };
                    offers.Add(offer);
                    if (parcelsFree < payloadFree - 1e-6)
                        cut[offer] = new KeyValuePair<double, Route>(payloadFree, route);
                }
            }
            if (withRoutes && depot != null) offers.AddRange(RoadOffers(rules, depot, needs));
            Func<RouteOffer, string, int, double?> kgOf = (offer, res, steps) =>
            {
                if (offer.Haul) return Routes.CargoRules.Kg(res, steps);
                var route = RouteOf(reg, offer.Key) as Route;
                if (route == null || Colonies.Units.Table.MassKg(res, steps) == null)
                    return null;
                var cargo = route.GetResources();
                double before = CargoKg(cargo);
                Flow.Add(cargo, res, steps);
                return CargoKg(cargo) - before;
            };
            // the roads of a network share its yards: two destinations of one plan must fit together
            var plans = WastePlanner.Plans(rules, needs, free, offers, kgOf).Where(p =>
            {
                double kg = p.Cargo.Where(w => w.Route.Haul).Sum(w => w.RouteKg);
                return p.Routes.Where(r => r.Haul).All(r => kg <= r.FreeKg + 1e-6);
            }).ToList();
            if (plans.Count == 0)
                refusal = HeldRefusal(rules, needs, free, offers, cut, kgOf) ?? RoadsFull(rules, needs, free, offers, kgOf) ?? Loc.T("#LOC_Homestead_WASTE_NOWHERE_MESSAGE", WastesText(needs));
            return plans;
        }

        /// <summary>ТС31: the other bases of the node's network of roads, as routes are — not on Kerbin's surface. Nothing new over a base whose recharging post has no energy.</summary>
        static IEnumerable<RouteOffer> RoadOffers(WasteRules rules, IDepot depot, Dictionary<string, int> needs)
        {
            if (!Homestead.Roads.RoadSites.On || !Homestead.Roads.RoadNets.Has(depot.Body) || Colonies.Places.IsHomeSurfaceDepot(depot.Body, depot.Biome)) yield break;
            var net = Homestead.Roads.RoadNets.Of(depot.Body);
            if (net == null) yield break;
            double kg = needs.Sum(n => Routes.CargoRules.Kg(n.Key, n.Value) ?? 0);
            foreach (string to in net.Component(depot.Biome).Where(b => b != depot.Biome).OrderBy(b => b, StringComparer.Ordinal))
            {
                // a full network is an offer without room: the refusal then says what is in the way
                var path = net.Path(depot.Biome, to, kg);
                if (path.Way.Count == 0) path = net.Path(depot.Biome, to, 0);
                var at = Valve.DebtValve.DepotOf(depot.Body, to);
                if (at == null || path.Way.Count == 0 || Homestead.Roads.RoadHauls.PostRefusal(depot.Body, depot.Biome, path) != null) continue;
                var there = new Dictionary<string, int>();
                foreach (var name in rules.IntakeNames)
                    there[name] = Math.Max(0, Available(at, name));
                yield return new RouteOffer
                {
                    Key = Homestead.Roads.RoadOffer.KeyOf(depot.Body, depot.Biome, to), Haul = true, By = Homestead.Roads.RoadHauls.By(path.Way), Title = Place(depot.Body, to), FreeKg = net.MaxFlow(path.Way), DestinationFree = there,
                };
            }
        }

        /// <summary>
        /// ТК15: no plan, but one would be found with the routes the parcels on their way cut given their whole free payload — the
        /// parcels are the reason: the refusal says whose capacity they hold till when (the first such route a plan would take).
        /// Null — no such route, or a plan would not be found even so (then the waste has nowhere to go indeed).
        /// </summary>
        static string HeldRefusal(WasteRules rules, Dictionary<string, int> needs, Dictionary<string, int> free, List<RouteOffer> offers,
                                  Dictionary<RouteOffer, KeyValuePair<double, Route>> cut, Func<RouteOffer, string, int, double?> kgOf)
        {
            if (cut.Count == 0) return null;
            var whole = offers.Select(o => cut.TryGetValue(o, out var c)
                ? new RouteOffer { Key = o.Key, Haul = o.Haul, By = o.By, Title = o.Title, FreeKg = c.Key, DestinationFree = o.DestinationFree } : o).ToList();
            var plans = WastePlanner.Plans(rules, needs, free, whole, kgOf);
            if (plans.Count == 0) return null;
            var held = cut.FirstOrDefault(c => plans[0].Ways.Any(w => w.Kind == WayKind.Route && w.Route?.Key == c.Key.Key));
            var route = held.Key != null ? held.Value.Value : cut.First().Value.Value;
            var offer = held.Key ?? cut.First().Key;
            Debug.Log($"[Homestead] waste: {WastesText(needs)} a day would go by {offer.Key} but the parcels on its way hold its capacity " +
                      $"({offer.FreeKg:0.###} kg free of {cut[offer].Key:0.###}) — refused (ТК15)");
            return Loc.T("#LOC_Homestead_WASTE_PARCELS_MESSAGE", WastesText(needs), Construction.Parcels.HeldText(route, offer.FreeKg));
        }

        /// <summary>No plan, but one would be found over the roads if their yards or the way itself had room: the refusal says so (a parcel often holds them for some days). Null — not that.</summary>
        static string RoadsFull(WasteRules rules, Dictionary<string, int> needs, Dictionary<string, int> free, List<RouteOffer> offers, Func<RouteOffer, string, int, double?> kgOf)
        {
            var roads = offers.Where(o => o.Haul).Select(o => new RouteOffer
                { Key = o.Key, Haul = true, By = o.By, Title = o.Title, FreeKg = double.MaxValue, DestinationFree = o.DestinationFree }).ToList();
            if (roads.Count == 0) return null;
            var to = WastePlanner.Plans(rules, needs, free, roads, kgOf).FirstOrDefault()?.Routes.FirstOrDefault();
            return to == null ? null : Loc.T("#LOC_Homestead_Road_WasteFull", WastesText(needs), to.By, to.Title);
        }

        /// <summary>«DepletedFuel 27 г, Actinides 7 г» a day.</summary>
        static string WastesText(Dictionary<string, int> needs) =>
            string.Join(", ", needs.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + " " + Mass(kv.Key, kv.Value)).ToArray());

        /// <summary>The mass of steps of a resource for the player: «27 г», «7 кг», «1,2 т».</summary>
        public static string Mass(string resource, int steps)
        {
            var kg = Colonies.Units.Table.MassKg(resource, steps);
            if (kg == null)
                return steps.ToString(Inv);
            var ru = KSP.Localization.Localizer.CurrentLanguage != null && KSP.Localization.Localizer.CurrentLanguage.StartsWith("ru");
            if (kg.Value < 1)
                return Loc.T("#LOC_Homestead_WASTE_G", UI.Core.NumberFormat.Number(kg.Value * 1000, 0, ru));
            if (kg.Value < 1000)
                return Loc.T("#LOC_Homestead_WASTE_KG", UI.Core.NumberFormat.Number(kg.Value, kg.Value < 10 ? 1 : 0, ru));
            return Colonies.Units.Tonnes(kg.Value);
        }

        /// <summary>How the plan takes each waste, a line each: «DepletedFuel 27 г в сутки — в переработку ОЯТ ноды
        /// (EnrichedUranium обратно 22 г)», «… — маршрутом в Minmus:Flats, там в могильник».</summary>
        public static List<string> Describe(WastePlan plan)
        {
            var lines = new List<string>();
            foreach (var w in plan.Ways)
            {
                if (w.Steps <= 0)
                    continue;
                string how;
                if (w.Kind == WayKind.Route)
                    how = ByWay(w);
                else
                    how = Here(w);
                lines.Add(Loc.T("#LOC_Homestead_WASTE_LINE", w.Resource, Mass(w.Resource, w.Steps), how));
            }
            return lines;
        }

        static string ByWay(Way w) => w.Route.Haul ? Loc.T("#LOC_Homestead_Road_WasteBy", w.Route.Title, There(w.AtDestination), w.Route.By)
            : Loc.T("#LOC_Homestead_WASTE_BY_ROUTE", w.Route.Title, There(w.AtDestination));

        static string Here(Way w) => w.Kind == WayKind.Reprocess
            ? Loc.T("#LOC_Homestead_WASTE_TO_REPROCESSING", w.UsefulResource, Mass(w.UsefulResource, w.Useful))
            : Loc.T("#LOC_Homestead_WASTE_TO_REPOSITORY");

        static string There(Way w) => w.Kind == WayKind.Reprocess
            ? Loc.T("#LOC_Homestead_WASTE_THERE_REPROCESSING")
            : Loc.T("#LOC_Homestead_WASTE_THERE_REPOSITORY");

        /// <summary>A plan as the player picks it (20.4 step 3): what goes where — «Actinides 5 г — маршрутом в Mun:Lowlands #1,
        /// там в могильник; DepletedFuel 27 г — в переработку ОЯТ ноды (обратно …)» — and for each route the free intake at its
        /// destination and its own free capacity.</summary>
        public static string Choice(WastePlan plan)
        {
            ChoiceParts(plan, out var ways, out var free);
            return string.Join("; ", ways.ToArray()) + " (" + string.Join("; ", free.ToArray()) + ")";
        }

        static void ChoiceParts(WastePlan plan, out List<string> ways, out List<string> free)
        {
            ways = new List<string>();
            foreach (var w in plan.Ways)
            {
                if (w.Steps <= 0)
                    continue;
                var how = w.Kind == WayKind.Route ? ByWay(w) : Here(w);
                ways.Add(Loc.T("#LOC_Homestead_WASTE_WAY", w.Resource, Mass(w.Resource, w.Steps), how));
            }
            free = new List<string>();
            var rules = Rules(out _);
            foreach (var w in plan.Cargo)
            {
                // the room there as mass of this waste: the reprocessing's intake is its steps, a repository's — heat units
                var intake = w.AtDestination.Intake;
                int left = intake != null && w.Route.DestinationFree.TryGetValue(intake, out var f) ? f : 0;
                int units = w.AtDestination.Kind == WayKind.Reprocess ? 1
                    : rules?.IntakeOf(w.Resource)?.Units.TryGetValue(w.Resource, out var u) == true ? u : 1;
                free.Add(Loc.T(w.Route.Haul ? "#LOC_Homestead_Road_WasteChoice" : "#LOC_Homestead_WASTE_CHOICE", w.Route.Title, Mass(w.Resource, left / Math.Max(1, units)),
                               Colonies.Units.Tonnes(w.Route.FreeKg)));
            }
        }

        /// <summary>The same plan again (the player's choice made before a dialog, found among plans counted anew).</summary>
        public static string Signature(WastePlan plan) => string.Join(";", plan.Ways.Select(w =>
            $"{w.Resource}:{w.Steps}:{w.Kind}:{w.Route?.Key}:{w.AtDestination?.Kind}").ToArray());

        /// <summary>
        /// After the vessel joined: the routes take the waste the plan gives them (its depot already holds it), each destination
        /// takes it into its repository or reprocessing. Checked before (the plan was counted from the same depots in this frame),
        /// so a failure here is a bug: logged with what is left where, and said to the player. Returns null, or what failed.
        /// <paramref name="went"/> gets each way a route took, and whether its destination took it (the modules' records, Valve).
        /// </summary>
        public static string Carry(IRegistryCollection reg, WastePlan plan, IDictionary<Way, bool> went = null)
        {
            var failed = new List<string>();
            // a route at a time: every waste it carries first, then its destination takes them all at once (two wastes on one
            // route — the destination's recipes of both need both there)
            foreach (var group in plan.Cargo.GroupBy(w => w.Route).ToList())
            {
                var ends = EndsOf(group.Key);
                var route = group.Key.Haul ? null : RouteOf(reg, group.Key.Key);
                var destination = group.Key.Haul ? Valve.DebtValve.DepotOf(ends.ToBody, ends.ToBiome) : route?.DestinationDepot;
                if (destination == null)
                {
                    failed.Add($"{string.Join(", ", group.Select(w => w.Resource).ToArray())}: route {group.Key.Key} gone — the waste stays in the depot");
                    continue;
                }
                var carried = new List<Way>();
                foreach (var w in group)
                {
                    // ГМ10: waste has no way — its place at the destination is taken now
                    var added = group.Key.Haul ? Homestead.Roads.RoadHauls.Give(ends.FromBody, ends.FromBiome, ends.ToBiome, w.Resource, w.Steps, true, out _)
                        : route is Route own ? own.AddResource(w.Resource, w.Steps, true) : route.AddResource(w.Resource, w.Steps);
                    if (added is OkNegotiationResult)
                        carried.Add(w);
                    else
                        failed.Add($"{w.Resource} {w.Steps}: route {w.Route.Key} refused ({added?.GetType().Name}" +
                                   ((added as ParcelsHoldNegotiationResult)?.Message is string held ? ": " + held : "") +
                                   (added is Homestead.Roads.RoadRefusedNegotiationResult no ? ": " + no.Message : "") +
                                   ") — the waste stays in the depot");
                }
                if (carried.Count == 0)
                    continue;
                var recipes = plan.Destination(group.Key, carried).Select(f => (IRecipe)new Recipe(f.In, f.Out)).ToList();
                var there = destination.Negotiate(recipes);
                if (went != null)
                    foreach (var w in carried)
                        went[w] = !(there is FailedNegotiationResult);
                var what = string.Join(", ", carried.Select(w => $"{w.Resource} {w.Steps} ({w.AtDestination.Kind})").ToArray());
                if (there is FailedNegotiationResult miss)
                    failed.Add($"{what}: {ends.ToBody}:{ends.ToBiome} did not take it (" +
                               string.Join(", ", miss.MissingResources.Select(m => m.Key + " " + m.Value).ToArray()) +
                               ") — it arrives there and stays");
                else
                    Debug.Log($"[Homestead] waste: by the route {group.Key.Key}, taken there: {what} steps a day");
            }
            if (failed.Count == 0)
                return null;
            foreach (var f in failed)
                Debug.LogError("[Homestead] waste: " + f);
            return Loc.T("#LOC_Homestead_WASTE_CARRY_FAILED_MESSAGE");
        }

        /// <summary>The resources a depot lacks for <paramref name="recipes"/>, as Depot.Negotiate(List) would find (inputs and
        /// outputs of one resource offset first), without negotiating: checked before the player is asked about a route.</summary>
        public static Dictionary<string, int> Missing(IDepot depot, IEnumerable<IRecipe> recipes)
        {
            Sum(recipes, out var inputs, out var outputs);
            var missing = new Dictionary<string, int>();
            foreach (var kv in inputs)
            {
                int need = kv.Value - (outputs.TryGetValue(kv.Key, out var o) ? o : 0);
                if (need <= 0)
                    continue;
                int have = Available(depot, kv.Key) + Roads.RoadPosts.SpareFor(depot, kv.Key, outputs.Keys);
                if (have < need)
                    missing[kv.Key] = need - have;
            }
            return missing;
        }

        /// <summary>
        /// A repository's recipe at the intake the player set (20.2: «приём задаёт игрок, упаковка пропорциональна»): its
        /// packaging (<paramref name="scaled"/>) × <paramref name="share"/> rounded up, its intake rounded down; the rest as it is.
        /// </summary>
        public static IRecipe Scaled(IRecipe recipe, IEnumerable<string> scaled, double share)
        {
            if (share >= 1 - 1e-9)
                return recipe;
            var pack = new HashSet<string>(scaled);
            var inputs = recipe.InputIngredients.ToDictionary(kv => kv.Key,
                kv => pack.Contains(kv.Key) ? (int)Math.Ceiling(kv.Value * share - 1e-9) : kv.Value);
            var outputs = recipe.OutputIngredients.ToDictionary(kv => kv.Key,
                kv => IsIntake(kv.Key) ? (int)Math.Floor(kv.Value * share + 1e-9) : kv.Value);
            return new Recipe(inputs, outputs);
        }

        /// <summary>
        /// 20.4 steps 2 and 3: the node has no room for the waste, a route to a node with room has. One route — the player
        /// confirms that it becomes permanent; several — the player picks one (its destination, the free intake there, the
        /// route's free capacity). <paramref name="chosen"/> gets the plan's signature (the caller counts the plans anew).
        /// </summary>
        public static void AskRoute(List<WastePlan> plans, Action<string> chosen)
        {
            var options = new List<DialogGUIBase>();
            string text;
            if (plans.Count == 1)
            {
                var sig = Signature(plans[0]);
                text = Loc.T("#LOC_Homestead_WASTE_ASK_ONE", string.Join("\n", Describe(plans[0]).ToArray()));
                options.Add(new DialogGUIButton(Loc.T("#LOC_Homestead_WASTE_ASK_CONNECT"), () => chosen(sig), true));
            }
            else
            {
                var list = new List<string>();
                int n = 0;
                foreach (var p in plans.Take(MaxChoices))
                {
                    n++;
                    var sig = Signature(p);
                    // a choice is a block: its number, then each way and each route's room on a line of its own, indented
                    ChoiceParts(p, out var ways, out var free);
                    list.Add(n + ".\n" + string.Join("\n", ways.Concat(free).Select(l => "  " + l).ToArray()));
                    options.Add(new DialogGUIButton(Loc.T("#LOC_Homestead_WASTE_ASK_PICK", n,
                        string.Join(", ", p.Cargo.Select(w => w.Resource).ToArray()),
                        string.Join(", ", p.Routes.Select(r => r.Title).ToArray())), () => chosen(sig), true));
                }
                if (plans.Count > MaxChoices)
                    list.Add(Loc.T("#LOC_Homestead_WASTE_ASK_MORE", plans.Count - MaxChoices));
                text = Loc.T("#LOC_Homestead_WASTE_ASK_MANY", string.Join("\n\n", list.ToArray()));
            }
            options.Add(new DialogGUIButton(Loc.T("#LOC_Homestead_WASTE_ASK_CANCEL"), () => { }, true));
            PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new MultiOptionDialog("HomesteadWasteRoute", text, Loc.T("#LOC_Homestead_WASTE_ASK_TITLE"), HighLogic.UISkin, 480,
                    options.ToArray()), false, HighLogic.UISkin);
        }

        /// <summary>No more choices than this in the dialog (each a button).</summary>
        const int MaxChoices = 8;

        // ---------------------------------------------------------------- the VAB planner

        /// <summary>The planner's lines for the waste of the vessel at <paramref name="depot"/> (none — no waste) and, when it
        /// goes into the node, the recipes it takes there (shown with the vessel's). <paramref name="red"/> — nowhere.</summary>
        public static List<string> PlannerLines(IRegistryCollection reg, IDepot depot, Dictionary<string, int> inputs,
                                                Dictionary<string, int> outputs, out List<Flow> taken, out bool red)
        {
            taken = new List<Flow>();
            red = false;
            var lines = new List<string>();
            if (Needs(outputs).Count == 0)
                return lines;
            var plans = Plans(reg, depot, inputs, outputs, true, out string refusal);
            if (plans.Count == 0)
            {
                red = true;
                lines.Add(refusal);
                return lines;
            }
            var first = plans[0];
            if (!first.UsesRoutes)
            {
                taken = first.Origin();
                lines.AddRange(Describe(first));
                return lines;
            }
            lines.Add(Loc.T("#LOC_Homestead_WASTE_PLANNER_ROUTE", plans.Count));
            foreach (var p in plans.Take(3))
                lines.Add("  " + Choice(p));
            return lines;
        }

        // ---------------------------------------------------------------- MCP (tests on mcp_* saves)

        /// <summary>Test (god, mcp_* saves): give a depot a stream — <paramref name="amount"/> steps a day of a resource, as if a
        /// module provided it (negative — takes it back). «ok» or why not.</summary>
        public static string McpProvide(string body, string biome, string resource, int amount)
        {
            var reg = Routes.Fleets.Registry;
            var depot = reg?.GetDepot(body, biome);
            if (depot == null || !depot.IsEstablished)
                return $"no depot {body}:{biome}";
            var r = depot.NegotiateProvider(new Dictionary<string, int> { { resource, amount } });
            return r is OkNegotiationResult ? "ok" : r.GetType().Name;
        }

        /// <summary>Test: the plans for the active vessel at its depot, as «Connect» would count them.</summary>
        public static string McpPlans()
        {
            var v = FlightGlobals.ActiveVessel;
            var reg = Routes.Fleets.Registry;
            if (v == null || reg == null)
                return "no vessel or registry";
            var module = v.FindPartModuleImplementing<Homestead_ConverterModule>();
            if (module == null)
                return "no converter on the vessel";
            var depot = reg.GetDepot(v.mainBody.name, Homestead_AbstractPartModule.GetVesselBiome(v));
            if (depot == null)
                return "no depot here";
            var recipes = v.FindPartModulesImplementing<Homestead_AbstractPartModule>().Where(p => !(p is Homestead_SurveyModule))
                .Select(p => Homestead_ConverterModule.RecipeOnBody(p, v.mainBody.name, out _, out _, false, depot.Biome, reg))
                .Where(r => r != null).ToList();
            Sum(recipes, out var inputs, out var outputs);
            var plans = Plans(reg, depot, inputs, outputs, true, out string refusal);
            if (plans.Count == 0)
                return "nowhere: " + refusal;
            return string.Join("\n", plans.Select((p, i) => $"{i}: {(p.UsesRoutes ? "route" : "node")} {Signature(p)} | " +
                string.Join(" / ", Describe(p).ToArray())).ToArray());
        }
    }
}
