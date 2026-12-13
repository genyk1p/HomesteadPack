using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Waste.Core;

namespace Homestead.Valve.Core
{
    /// <summary>What a node's streams lose when a module goes, steps a day: of what comes in and of what goes out.</summary>
    public sealed class NodeChange
    {
        public string Body, Biome;
        public readonly Dictionary<string, int> Incoming = new Dictionary<string, int>(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Outgoing = new Dictionary<string, int>(StringComparer.Ordinal);
    }

    /// <summary>What a module's going does to its node (and to the nodes its waste goes to), and what holds it there.</summary>
    public static class ValveRules
    {
        static void Add(Dictionary<string, int> d, string k, int v)
        {
            if (v == 0 || string.IsNullOrEmpty(k)) return;
            d[k] = (d.TryGetValue(k, out int have) ? have : 0) + v;
        }

        static NodeChange At(List<NodeChange> list, string body, string biome)
        {
            var c = list.FirstOrDefault(x => x.Body == body && x.Biome == biome);
            if (c == null) list.Add(c = new NodeChange { Body = body, Biome = biome });
            return c;
        }

        /// <summary>
        /// The streams a module of the node body:biome gives back and takes away when it goes: its recipe, its waste taken at the
        /// node or at another one, its waste on the routes (off the origin, not at the destination any more).
        /// </summary>
        public static List<NodeChange> Changes(ModuleRecord r, string body, string biome)
        {
            var list = new List<NodeChange>();
            var here = At(list, body, biome);
            // РД6: what a building waiting for its berm holds back is not in the streams
            foreach (var kv in r.Given) Add(here.Incoming, kv.Key, kv.Value);
            foreach (var kv in r.In) Add(here.Outgoing, kv.Key, kv.Value);
            foreach (var f in r.Flows)
            {
                var at = At(list, f.Body, f.Biome);
                foreach (var kv in f.Out) Add(at.Incoming, kv.Key, kv.Value);
                foreach (var kv in f.In) Add(at.Outgoing, kv.Key, kv.Value);
            }
            foreach (var c in r.Cargo)
            {
                Add(At(list, c.FromBody, c.FromBiome).Outgoing, c.Resource, c.Steps);
                Add(At(list, c.ToBody, c.ToBiome).Incoming, c.Resource, c.Steps);
            }
            return list;
        }

        /// <summary>
        /// ОВ15: what a set of modules of the node gives back and takes away when it goes together — the changes of each, added up
        /// a node each (the node itself first, even for an empty set).
        /// </summary>
        public static List<NodeChange> Changes(IEnumerable<ModuleRecord> set, string body, string biome)
        {
            var list = new List<NodeChange>();
            At(list, body, biome);
            foreach (var r in set ?? Enumerable.Empty<ModuleRecord>())
                foreach (var c in Changes(r, body, biome))
                {
                    var at = At(list, c.Body, c.Biome);
                    foreach (var kv in c.Incoming) Add(at.Incoming, kv.Key, kv.Value);
                    foreach (var kv in c.Outgoing) Add(at.Outgoing, kv.Key, kv.Value);
                }
            return list;
        }

        /// <summary>The most partners <see cref="Partners"/> looks for, and the most sets it checks (a big node gives up, not hangs).</summary>
        public const int MaxPartners = 6, MaxChecks = 4000;

        /// <summary>
        /// ОВ15: a module that may not go alone because modules of its own node feed on what it gives — a pair or a group feeding
        /// each other (a nuclear plant and the maintenance that takes its power; a nuclear plant and the uranium's enrichment): the
        /// fewest of <paramref name="modules"/> (the node's records) to take apart with it so that no stream of any node falls below
        /// zero. Null — no such set: it may go alone, or what holds it is not a module of the node (residents, routes, works, a
        /// stream at another node), or more than <see cref="MaxPartners"/> would be needed (or <see cref="MaxChecks"/> sets checked).
        /// <paramref name="stream"/> — (body, biome, resource) -> what comes in and goes out now. Only the streams: the routes of the
        /// waste and the terminal's tickets are the caller's to check for the whole set.
        /// The search: a resource short at the node is mended only by one more module taking it going too, so the sets are grown a
        /// taker of the first short resource at a time (the biggest taker first), deeper one partner at a time — the first clear set
        /// found has the fewest partners.
        /// </summary>
        public static List<ModuleRecord> Partners(ModuleRecord r, IList<ModuleRecord> modules, string body, string biome,
                                                  Func<string, string, string, KeyValuePair<int, int>> stream)
        {
            if (r == null || modules == null) return null;
            var start = new List<ModuleRecord> { r };
            var alone = ShortOf(start, body, biome, stream, out bool elsewhere);
            if (alone.Count == 0 || elsewhere) return null;
            int checks = 0;
            for (int depth = 1; depth <= MaxPartners && checks < MaxChecks; depth++)
            {
                var found = Grow(start, depth, modules, body, biome, stream, new HashSet<string>(StringComparer.Ordinal), ref checks);
                if (found != null) return found.Skip(1).ToList();
            }
            return null;
        }

        /// <summary>A clear set of <paramref name="set"/> and at most <paramref name="left"/> more takers of what is short, or null.
        /// <paramref name="seen"/> — the sets of this depth already tried (by the modules' places in the list).</summary>
        static List<ModuleRecord> Grow(List<ModuleRecord> set, int left, IList<ModuleRecord> modules, string body, string biome,
                                       Func<string, string, string, KeyValuePair<int, int>> stream, HashSet<string> seen, ref int checks)
        {
            if (++checks > MaxChecks) return null;
            var missing = ShortOf(set, body, biome, stream, out bool elsewhere);
            if (elsewhere) return null;   // a stream of another node: no module of this one mends it
            if (missing.Count == 0) return set;
            if (left == 0) return null;
            string res = missing.OrderBy(x => x, StringComparer.Ordinal).First();
            foreach (var m in modules.Where(m => m != null && !set.Contains(m) && Takes(m, res, body, biome))
                         .OrderByDescending(m => Taken(m, res, body, biome)).ToList())
            {
                var next = new List<ModuleRecord>(set) { m };
                string key = string.Join(",", next.Skip(1).Select(x => modules.IndexOf(x)).OrderBy(i => i)
                    .Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());
                if (!seen.Add(key)) continue;
                var found = Grow(next, left - 1, modules, body, biome, stream, seen, ref checks);
                if (found != null) return found;
                if (checks > MaxChecks) return null;
            }
            return null;
        }

        /// <summary>The resources short at the node <paramref name="body"/>:<paramref name="biome"/> without the set;
        /// <paramref name="elsewhere"/> — a stream of another node (the waste's) is short too.</summary>
        static HashSet<string> ShortOf(IList<ModuleRecord> set, string body, string biome,
                                       Func<string, string, string, KeyValuePair<int, int>> stream, out bool elsewhere)
        {
            elsewhere = false;
            var here = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in Changes(set, body, biome))
            {
                var missing = Short(c, res => stream(c.Body, c.Biome, res));
                if (missing.Count == 0) continue;
                if (c.Body == body && c.Biome == biome) here.UnionWith(missing.Keys);
                else elsewhere = true;
            }
            return here;
        }

        static bool Clear(IList<ModuleRecord> set, string body, string biome, Func<string, string, string, KeyValuePair<int, int>> stream) =>
            ShortOf(set, body, biome, stream, out bool elsewhere).Count == 0 && !elsewhere;

        /// <summary>The module takes <paramref name="resource"/> at the node: its recipe, its waste's share there, its waste carried
        /// off it by a route.</summary>
        static bool Takes(ModuleRecord m, string resource, string body, string biome) => Taken(m, resource, body, biome) > 0;

        /// <summary>How much of <paramref name="resource"/> the module takes at the node, steps a day (as <see cref="Takes"/>).</summary>
        static int Taken(ModuleRecord m, string resource, string body, string biome) =>
            (m.In.TryGetValue(resource, out int v) ? Math.Max(0, v) : 0)
            + m.Flows.Where(f => f.Body == body && f.Biome == biome).Sum(f => f.In.TryGetValue(resource, out int w) ? Math.Max(0, w) : 0)
            + m.Cargo.Where(c => c.FromBody == body && c.FromBiome == biome && c.Resource == resource).Sum(c => Math.Max(0, c.Steps));

        /// <summary>
        /// ОВ14, п. 3: the streams of the node that would go below zero without the module — resource -> steps a day short. A stream
        /// the module's going does not make worse (short already, for a reason of its own) does not hold it. <paramref name="stream"/>
        /// — what comes in and goes out of a resource now (0, 0 — no stream).
        /// </summary>
        public static Dictionary<string, int> Short(NodeChange c, Func<string, KeyValuePair<int, int>> stream)
        {
            var missing = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in c.Incoming)
            {
                var now = stream(kv.Key);
                c.Outgoing.TryGetValue(kv.Key, out int freed);
                int incoming = Math.Max(0, now.Key - kv.Value), outgoing = Math.Max(0, now.Value - freed);
                if (incoming < outgoing && incoming - outgoing < now.Key - now.Value)
                    missing[kv.Key] = outgoing - incoming;
            }
            return missing;
        }

        /// <summary>
        /// Е4: the batch's waste plan shared out to its modules — each gets what its own waste takes, so that the modules' shares add
        /// up to the plan exactly (the reprocessing's rounded outputs too: the share of a module is what the plan's total grows by
        /// with it). <paramref name="modules"/> — the records of the batch (their <see cref="ModuleRecord.Out"/> — what they give);
        /// <paramref name="taken"/> — of a way by route: null — the route did not take it (the waste stays at the node: nothing is
        /// written), false — carried, but not taken there, true — carried and taken. <paramref name="place"/> — a route's two ends
        /// by its offer. False with <paramref name="why"/> — the plan's steps are not the modules' waste (a bug): that way is left out,
        /// and the valve will refuse those modules (their waste would go below zero).
        /// </summary>
        public static bool ShareWaste(WastePlan plan, WasteRules rules, IList<ModuleRecord> modules, string body, string biome,
                                      Func<RouteOffer, WasteCargo> place, Func<Way, bool?> taken, out string why)
        {
            why = null;
            // what each module still has to put somewhere: its own waste, and what the reprocessing here leaves of it
            var need = modules.Select(m => new Dictionary<string, int>(m.Out, StringComparer.Ordinal)).ToList();
            foreach (var way in plan.Ways)
            {
                if (way.Steps <= 0) continue;
                var shares = need.Select(n => n.TryGetValue(way.Resource, out int v) ? Math.Max(0, v) : 0).ToList();
                if (shares.Sum() != way.Steps)
                {
                    why = $"{way.Resource}: the plan takes {way.Steps} steps, the modules give {shares.Sum()}";
                    continue;
                }
                bool route = way.Kind == WayKind.Route;
                bool? there = route ? taken(way) : null;
                if (route && there == null) continue;
                int before = 0;
                for (int i = 0; i < modules.Count; i++)
                {
                    int steps = shares[i];
                    if (steps == 0) continue;
                    need[i].Remove(way.Resource);
                    var m = modules[i];
                    if (!route)
                    {
                        var flow = new NodeFlow { Body = body, Biome = biome };
                        int left = Take(flow, way, rules, before, steps);
                        if (left > 0) Add(need[i], way.LeftResource, left);
                        m.Flows.Add(flow);
                    }
                    else
                    {
                        var cargo = place(way.Route);
                        cargo.Resource = way.Resource;
                        cargo.Steps = steps;
                        m.Cargo.Add(cargo);
                        if (there == true && way.AtDestination != null)
                        {
                            var flow = new NodeFlow { Body = cargo.ToBody, Biome = cargo.ToBiome };
                            int left = Take(flow, way.AtDestination, rules, before, steps);
                            // the reprocessing's own waste goes into a repository there
                            if (left > 0 && way.LeftAtDestination != null && way.LeftAtDestination.Steps > 0)
                            {
                                Add(flow.In, way.LeftAtDestination.Resource, left);
                                Add(flow.In, way.LeftAtDestination.Intake, left * (way.LeftAtDestination.IntakeUnits / way.LeftAtDestination.Steps));
                            }
                            m.Flows.Add(flow);
                        }
                    }
                    before += steps;
                }
            }
            return why == null;
        }

        /// <summary>The share of <paramref name="steps"/> steps of a way's waste after <paramref name="before"/> steps of it taken
        /// by the modules before: the waste and the intake in, what the reprocessing gives out. Returns the waste it leaves.</summary>
        static int Take(NodeFlow flow, Way way, WasteRules rules, int before, int steps)
        {
            Add(flow.In, way.Resource, steps);
            if (way.Kind != WayKind.Reprocess)
            {
                Add(flow.In, way.Intake, steps * (way.IntakeUnits / way.Steps));
                return 0;
            }
            Add(flow.In, way.Intake, steps);
            int useful = rules.UsefulOf(before + steps) - rules.UsefulOf(before), left = rules.WasteOf(before + steps) - rules.WasteOf(before);
            Add(flow.Out, way.UsefulResource, useful);
            Add(flow.Out, way.LeftResource, left);
            return left;
        }

        /// <summary>Why a terminal may not go (Б15: the tickets and the flights are consumers, ОВ14 п. 3) — by what would be left
        /// at the node.</summary>
        public enum TerminalHold { None, Tickets, Flights }

        /// <summary>
        /// A node's terminal leaving: <paramref name="seats"/>, <paramref name="inFlight"/> — F and Q of the node without it;
        /// <paramref name="tickets"/> — kerbals with a ticket whose way still goes through the node; <paramref name="arriving"/>,
        /// <paramref name="departed"/> — kerbals on flights to the node and from it.
        /// </summary>
        public static TerminalHold HoldsTerminal(int seats, int inFlight, int tickets, int arriving, int departed)
        {
            if (departed > Math.Max(0, inFlight) || arriving > 0 && seats <= 0) return TerminalHold.Flights;
            return tickets > 0 && (seats <= 0 || inFlight <= 0) ? TerminalHold.Tickets : TerminalHold.None;
        }
    }
}
