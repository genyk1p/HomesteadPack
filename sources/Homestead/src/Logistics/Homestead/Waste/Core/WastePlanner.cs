using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.Waste.Core
{
    /// <summary>A route out of the station's node the waste may take (Е4, ECONOMY_draft.txt 20.4 step 2): a direct route to
    /// another node, its free capacity and the free intakes at its destination. The game layer fills it (Waste/WasteSites).</summary>
    public sealed class RouteOffer
    {
        /// <summary>The game layer's id of the route.</summary>
        public string Key;
        /// <summary>Over the roads between two bases of a body (ТС31), not by a route.</summary>
        public bool Haul;
        /// <summary>For the player, with <see cref="Haul"/>: «дорогой», «канатной линией».</summary>
        public string By;
        /// <summary>For the player: «Mun:Lowlands #2 -> Minmus:Flats».</summary>
        public string Title;
        /// <summary>Kg a day the route can still take.</summary>
        public double FreeKg;
        /// <summary>The free intake streams at its destination (intake name -> units).</summary>
        public Dictionary<string, int> DestinationFree = new Dictionary<string, int>();
    }

    public enum WayKind
    {
        /// <summary>Into a repository of the node.</summary>
        Direct,
        /// <summary>Into the reprocessing of the node: its useful share comes back to the node, its waste goes its own way.</summary>
        Reprocess,
        /// <summary>By a route to another node, taken there <see cref="Way.AtDestination"/>.</summary>
        Route,
    }

    /// <summary>How one waste goes: all its steps one way (20.4: a station's waste is not split).</summary>
    public sealed class Way
    {
        public string Resource;
        public int Steps;
        public WayKind Kind;
        /// <summary>Direct: the repository's intake stream; Reprocess: the reprocessing's.</summary>
        public string Intake;
        /// <summary>Units of <see cref="Intake"/> taken: Direct — steps × the waste's units; Reprocess — steps.</summary>
        public int IntakeUnits;
        /// <summary>Reprocess: the useful output (rounded down) and the waste it leaves (rounded up).</summary>
        public int Useful, Left;
        public string UsefulResource, LeftResource;
        /// <summary>Route: the route and kg a day of its capacity the waste takes.</summary>
        public RouteOffer Route;
        public double RouteKg;
        /// <summary>Route: how its destination takes the waste — Direct, or Reprocess with <see cref="LeftAtDestination"/>.</summary>
        public Way AtDestination;
        /// <summary>Route into a reprocessing: the waste it leaves, Direct at the destination (no second route: direct routes only).</summary>
        public Way LeftAtDestination;
    }

    /// <summary>A recipe of the plan: what a depot gives and takes for it (intakes and wastes).</summary>
    public sealed class Flow
    {
        public readonly Dictionary<string, int> In = new Dictionary<string, int>();
        public readonly Dictionary<string, int> Out = new Dictionary<string, int>();

        internal static void Add(Dictionary<string, int> d, string k, int v)
        {
            if (v == 0 || string.IsNullOrEmpty(k)) return;
            d[k] = (d.TryGetValue(k, out var have) ? have : 0) + v;
        }
    }

    /// <summary>Where all the waste of a vessel's stations goes.</summary>
    public sealed class WastePlan
    {
        public readonly List<Way> Ways = new List<Way>();

        public bool UsesRoutes => Ways.Any(w => w.Kind == WayKind.Route);

        /// <summary>The routes it puts waste on (each once).</summary>
        public IEnumerable<RouteOffer> Routes => Ways.Where(w => w.Kind == WayKind.Route).Select(w => w.Route).Distinct();

        /// <summary>The recipes the vessel's own depot takes besides its modules' (one per way; a depot negotiates them with the
        /// modules', so a waste its stations give and its disposal takes offset each other). A way by route has none here: its
        /// waste stays in the depot for the route to take.</summary>
        public List<Flow> Origin()
        {
            var out_ = new List<Flow>();
            foreach (var w in Ways)
                if (w.Kind != WayKind.Route)
                    out_.Add(FlowOf(w));
            return out_;
        }

        /// <summary>The recipes the destination of <paramref name="route"/> takes once the route carries the waste there — of the
        /// ways <paramref name="only"/> when given (those the route did take).</summary>
        public List<Flow> Destination(RouteOffer route, ICollection<Way> only = null)
        {
            var out_ = new List<Flow>();
            foreach (var w in Ways.Where(w => w.Kind == WayKind.Route && w.Route == route && (only == null || only.Contains(w))))
            {
                out_.Add(FlowOf(w.AtDestination));
                if (w.LeftAtDestination != null)
                    out_.Add(FlowOf(w.LeftAtDestination));
            }
            return out_;
        }

        /// <summary>The waste each route carries: route, resource, steps.</summary>
        public IEnumerable<Way> Cargo => Ways.Where(w => w.Kind == WayKind.Route);

        static Flow FlowOf(Way w)
        {
            var f = new Flow();
            Flow.Add(f.In, w.Resource, w.Steps);
            Flow.Add(f.In, w.Intake, w.IntakeUnits);
            if (w.Kind == WayKind.Reprocess)
            {
                Flow.Add(f.Out, w.UsefulResource, w.Useful);
                Flow.Add(f.Out, w.LeftResource, w.Left);
            }
            return f;
        }
    }

    public static class WastePlanner
    {
        /// <summary>No more plans than this are searched (a few wastes × a few routes give far fewer).</summary>
        public const int MaxPlans = 64;

        /// <summary>
        /// Every plan that puts all the waste somewhere (ECONOMY_draft.txt 20.4), the ones within the node first (step 1: they go
        /// there by themselves), then the ones that need a route (step 2: one — the player confirms that the route becomes
        /// permanent; step 3: several — the player chooses); none — the station may not join (step 4).
        /// <paramref name="needs"/>: waste -> steps a day the vessel's stations give. <paramref name="free"/>: the free intake
        /// streams of the node (its depot's available plus what the vessel's own repositories bring). <paramref name="routes"/>:
        /// direct routes out of the node. <paramref name="routeKg"/>: kg a day of a route's capacity the steps of a waste would
        /// take (null — the route does not carry it).
        /// Within the node the reprocessing comes before a repository (the fuel comes back), at a destination too.
        /// </summary>
        public static List<WastePlan> Plans(WasteRules rules, IDictionary<string, int> needs, IDictionary<string, int> free,
                                            IList<RouteOffer> routes, Func<RouteOffer, string, int, double?> routeKg)
        {
            var s = new State
            {
                Rules = rules,
                Need = needs.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value),
                Free = free.ToDictionary(kv => kv.Key, kv => kv.Value),
                Routes = routes ?? new List<RouteOffer>(),
                RouteKg = routeKg,
            };
            foreach (var r in s.Routes)
            {
                s.Used[r] = 0;
                s.FreeAt[r] = new Dictionary<string, int>(r.DestinationFree);
            }
            Search(s);
            // stable: within each group the order of the search (its preferences)
            return s.Found.Where(p => !p.UsesRoutes).Concat(s.Found.Where(p => p.UsesRoutes)).ToList();
        }

        sealed class State
        {
            public WasteRules Rules;
            public Dictionary<string, int> Need, Free;
            public IList<RouteOffer> Routes;
            public Func<RouteOffer, string, int, double?> RouteKg;
            public readonly Dictionary<RouteOffer, double> Used = new Dictionary<RouteOffer, double>();
            public readonly Dictionary<RouteOffer, Dictionary<string, int>> FreeAt = new Dictionary<RouteOffer, Dictionary<string, int>>();
            public readonly List<Way> Ways = new List<Way>();
            public readonly List<WastePlan> Found = new List<WastePlan>();
        }

        static int Get(Dictionary<string, int> d, string k) => k != null && d.TryGetValue(k, out var v) ? v : 0;

        static void Search(State s)
        {
            if (s.Found.Count >= MaxPlans)
                return;
            // the spent fuel first: reprocessing it adds to the need of its waste
            var r = s.Need.Where(kv => kv.Value > 0).Select(kv => kv.Key)
                .OrderBy(k => k == s.Rules.ReprocessInput ? 0 : 1).ThenBy(k => k, StringComparer.Ordinal).FirstOrDefault();
            if (r == null)
            {
                var plan = new WastePlan();
                plan.Ways.AddRange(s.Ways);
                s.Found.Add(plan);
                return;
            }
            int w = s.Need[r];
            s.Need[r] = 0;
            try
            {
                foreach (var way in Here(s, s.Free, r, w))
                    Try(s, way, s.Free, () => Search(s));
                foreach (var route in s.Routes)
                {
                    var kg = s.RouteKg?.Invoke(route, r, w);
                    if (kg == null || s.Used[route] + kg.Value > route.FreeKg + 1e-6)
                        continue;
                    var at = s.FreeAt[route];
                    foreach (var there in Here(s, at, r, w))
                    {
                        // a destination takes what it gets — its reprocessing's waste must have a repository there
                        Way left = null;
                        if (there.Kind == WayKind.Reprocess)
                        {
                            left = Direct(s.Rules, at, s.Rules.ReprocessWaste, there.Left);
                            if (left == null)
                                continue;
                        }
                        var way = new Way { Resource = r, Steps = w, Kind = WayKind.Route, Route = route, RouteKg = kg.Value,
                                            AtDestination = there, LeftAtDestination = left };
                        s.Used[route] += kg.Value;
                        Take(at, there);
                        Take(at, left);
                        s.Ways.Add(way);
                        Search(s);
                        s.Ways.RemoveAt(s.Ways.Count - 1);
                        Give(at, left);
                        Give(at, there);
                        s.Used[route] -= kg.Value;
                    }
                }
            }
            finally
            {
                s.Need[r] = w;
            }
        }

        /// <summary>The ways the node with <paramref name="free"/> takes <paramref name="w"/> steps of <paramref name="r"/>
        /// itself: the reprocessing (its waste joins the need), a repository.</summary>
        static IEnumerable<Way> Here(State s, Dictionary<string, int> free, string r, int w)
        {
            var rules = s.Rules;
            if (r == rules.ReprocessInput && Get(free, rules.ReprocessIntake) >= w)
                yield return new Way { Resource = r, Steps = w, Kind = WayKind.Reprocess, Intake = rules.ReprocessIntake, IntakeUnits = w,
                                       Useful = rules.UsefulOf(w), Left = rules.WasteOf(w),
                                       UsefulResource = rules.Useful, LeftResource = rules.ReprocessWaste };
            var direct = Direct(rules, free, r, w);
            if (direct != null)
                yield return direct;
        }

        /// <summary>Into the repository of <paramref name="r"/> at a node with <paramref name="free"/>, or null — none, or not
        /// enough. No steps — a way that takes nothing.</summary>
        static Way Direct(WasteRules rules, Dictionary<string, int> free, string r, int w)
        {
            var intake = rules.IntakeOf(r);
            if (w <= 0)
                return new Way { Resource = r, Steps = 0, Kind = WayKind.Direct };
            if (intake == null)
                return null;
            long units = (long)w * intake.Units[r];
            if (units > int.MaxValue || Get(free, intake.Name) < units)
                return null;
            return new Way { Resource = r, Steps = w, Kind = WayKind.Direct, Intake = intake.Name, IntakeUnits = (int)units };
        }

        static void Try(State s, Way way, Dictionary<string, int> free, Action next)
        {
            Take(free, way);
            s.Ways.Add(way);
            int left = way.Kind == WayKind.Reprocess ? way.Left : 0;
            if (left > 0)
                s.Need[way.LeftResource] = Get(s.Need, way.LeftResource) + left;
            next();
            if (left > 0)
                s.Need[way.LeftResource] -= left;
            s.Ways.RemoveAt(s.Ways.Count - 1);
            Give(free, way);
        }

        static void Take(Dictionary<string, int> free, Way way)
        {
            if (way?.Intake != null)
                free[way.Intake] = Get(free, way.Intake) - way.IntakeUnits;
        }

        static void Give(Dictionary<string, int> free, Way way)
        {
            if (way?.Intake != null)
                free[way.Intake] = Get(free, way.Intake) + way.IntakeUnits;
        }
    }
}
