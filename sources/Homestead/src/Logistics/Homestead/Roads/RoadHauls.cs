using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Homestead.Bases;
using Homestead.Finance;
using Homestead.Roads.Core;
using Homestead.Routes;
using UnityEngine;

namespace Homestead.Roads
{
    /// <summary>Cargo given to the roads and taken off (ТС24–ТС29): the way through the network, what the depots give and get, when it comes, why it does not go and what would help.</summary>
    internal static class RoadHauls
    {
        static string L(string key, params object[] args) => RoadBuilds.L(key, args);
        static string N(double v, int d = 0) => RoadBuilds.N(v, d);
        static string Base(string body, string biome) => RoadBuilds.Base(body, biome);

        // ------------------------------------------------------------------ names

        /// <summary>The bases the way passes, in their order.</summary>
        internal static List<string> Through(string body, string from, IEnumerable<NetStep> way)
        {
            var list = new List<string>();
            foreach (var s in way ?? Enumerable.Empty<NetStep>())
            {
                var p = RoadsScenario.Piece(s.Piece);
                if (p != null) list.Add(s.Forward ? p.B : p.A);
            }
            if (list.Count > 0) list.RemoveAt(list.Count - 1);
            return list;
        }

        /// <summary>«дорогой», «канатной линией» or both, by the pieces of the way.</summary>
        internal static string By(IEnumerable<NetStep> way)
        {
            var kinds = (way ?? Enumerable.Empty<NetStep>()).Select(s => RoadsScenario.Piece(s.Piece)?.Kind).Where(k => k != null).Distinct().ToList();
            return L(kinds.Count > 1 ? "ByMixed" : kinds.Count == 1 && kinds[0] == WayKind.Line ? "ByLine" : "ByRoad");
        }

        /// <summary>«Mun:Lowlands #1  >  Mun:Lowlands #2, дорогой, 164 км».</summary>
        internal static string Title(string body, string from, string to, double km, IList<NetStep> way)
        {
            var through = Through(body, from, way);
            return $"{body}:{from}  >  {body}:{to}, " + (through.Count == 0 ? L("By", By(way), N(km)) : L("ByThrough", By(way), N(km), string.Join(", ", through.Select(b => Base(body, b)).ToArray())));
        }

        // ------------------------------------------------------------------ what the windows list

        /// <summary>All that goes over the roads and all that may: the hauls, then the joined pairs without one.</summary>
        internal static IEnumerable<ICargoWay> Ways()
        {
            if (!RoadsScenario.IsLoaded) yield break;
            foreach (var h in RoadsScenario.Hauls) yield return h;
            if (!RoadSites.On) yield break;
            foreach (string body in RoadsScenario.Pieces.Where(p => p.Ready).Select(p => p.Body).Distinct())
            {
                var net = RoadNets.Of(body);
                if (net == null) continue;
                var bases = net.Pieces.Where(p => p.Ready).SelectMany(p => new[] { p.A, p.B }).Distinct().ToList();
                foreach (string from in bases)
                {
                    var near = net.Component(from);
                    foreach (string to in bases)
                        if (to != from && near.Contains(to) && !RoadsScenario.Hauls.Any(h => h.Body == body && h.From == from && h.To == to))
                            yield return new RoadOffer { Body = body, From = from, To = to };
                }
            }
        }

        // ------------------------------------------------------------------ why not, and what helps (ТС26)

        /// <summary>The refusal of a way found (or not) for so many kg a day, with the ways out and their numbers (without <paramref name="net"/> — none: only whether it goes); null — it goes.</summary>
        internal static string Refusal(string body, string from, string to, double kg, RoadNet net, NetPath p)
        {
            switch (p.Verdict)
            {
                case NetVerdict.NotJoined: return L("NotJoined", Base(body, from), Base(body, to));
                case NetVerdict.NoLane: return L("NoLane", Base(body, p.Tight.A), Base(body, p.Tight.B), RoadBuilds.T(p.FreeKg / 1000));
                case NetVerdict.Ok:
                    return PostRefusal(body, from, p);
            }
            if (net == null) return "";   // only whether it goes
            var ways = new List<string> { L("ExitYard", N(net.YardGives(RoadSites.YardHaul(p.LackKind)))) };
            // a straight piece where the cargo goes round by other bases: its length by the straight line, as much longer as this way's pieces are than theirs. The cargo has it to itself:
            // all its t·km are new there, while a part of the way round may be a return trip
            if (p.Way.Count > 1 && !RoadsScenario.Pieces.Any(x => x.Body == body && x.Touches(from) && x.Touches(to)))
            {
                double along = p.Way.Select(s => net.Piece(s.Piece)).Sum(x => Construction.PowerLines.Way(body, x.A, x.B));
                double km = Construction.PowerLines.Way(body, from, to) * p.Km / along;
                double saves = p.Adds[(int)p.LackKind] - km * kg / 1000;
                if (km <= RoadSites.Rules.PieceKm && saves >= 1) ways.Add(L("ExitPiece", N(Math.Floor(saves))));
            }
            RoadHaul best = null;
            double most = 1;
            var near = net.Component(from);
            foreach (var h in RoadsScenario.Hauls.Where(h => h.Body == body && near.Contains(h.From)))
            {
                double saves = Saves(h, out _, p.LackKind);
                if (saves < most) continue;
                most = saves;
                best = h;
            }
            if (best != null) ways.Add(L("ExitRelead", Base(body, best.From), Base(body, best.To), N(Math.Floor(most))));
            return L("NoHaul", N(p.Lacks), L("Haul_" + RoadRules.IdOf(p.LackKind)), string.Join("\n", ways.Select(w => "  " + w).ToArray()));
        }

        /// <summary>ТС43: a base on the way whose post has no energy lets nothing new through; null — none.</summary>
        internal static string PostRefusal(string body, string from, NetPath p) =>
            Through(body, from, p.Way).Where(b => RoadPosts.IsShort(body, b)).Select(b => L("NoPost", Base(body, b), N(RoadSites.Rules.PostKW))).FirstOrDefault();

        /// <summary>What the window says of so many steps more: the way, the km, the t·km they add, the days and the date; or why they do not go.</summary>
        internal static string PlanText(string body, string from, string to, string resource, int steps, double now)
        {
            var net = RoadNets.Of(body);
            double? kg = CargoRules.Kg(resource, steps);
            if (!RoadSites.On) return L("Off");
            if (net == null) return L("NoRules");
            if (kg == null) return "";
            var p = net.Path(from, to, kg.Value);
            string why = Refusal(body, from, to, kg.Value, net, p);
            if (why != null) return why;
            var lines = new List<string>();
            var through = Through(body, from, p.Way);
            lines.Add(through.Count == 0 ? L("PlanWay", By(p.Way), N(p.Km)) : L("PlanWayThrough", By(p.Way), N(p.Km), string.Join(", ", through.Select(b => Base(body, b)).ToArray())));
            double adds = p.Adds.Sum();
            lines.Add(adds < 0.05 ? L("PlanReturn") : L("PlanAdds", N(adds, adds < 10 ? 1 : 0)));
            if (BasesOptions.CargoOnWayOn)
            {
                double days = net.DaysOf(p.Way);
                lines.Add(L("PlanComes", Passengers.Trips.Days(days), KSPUtil.PrintDate(now + days * Fleets.DaySeconds, false)));
            }
            // ТС26: what lies under the other base's own feet
            var vein = Valve.DebtValve.DepotOf(body, to)?.GetResources().FirstOrDefault(r => r.ResourceName == resource + Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX);
            if (vein != null && vein.Available > 0) lines.Add(L("OwnVein", Fleets.Amount(resource, vein.Available)));
            return string.Join("\n", lines.ToArray());
        }

        // ------------------------------------------------------------------ giving

        /// <summary>
        /// So many steps a day of the resource from one base to another: the network leads them (RoadNet.Path); the first depot gives them from now, the second has them once they have come —
        /// at once with <paramref name="immediate"/> or with «Груз маршрутов в пути» off. They go into the record of the same way, or a new one. The answer as a route's;
        /// RoadRefusedNegotiationResult — the roads do not take them, nothing changed.
        /// </summary>
        internal static NegotiationResult Give(string body, string from, string to, string resource, int steps, bool immediate, out RoadHaul haul)
        {
            haul = null;
            if (!RoadsScenario.IsLoaded || !RoadSites.On) return new RoadRefusedNegotiationResult(L("Off"));
            double? kg = CargoRules.Kg(resource, steps);
            IDepot a = Valve.DebtValve.DepotOf(body, from), b = Valve.DebtValve.DepotOf(body, to);
            var net = RoadNets.Of(body);
            if (net == null) return new RoadRefusedNegotiationResult(L("NoRules"));
            if (kg == null || steps < 1 || a == null || b == null) return new BrokenNegotiationResult(new List<string> { resource });
            var p = net.Path(from, to, kg.Value);
            string why = Refusal(body, from, to, kg.Value, net, p);
            if (why != null) return new RoadRefusedNegotiationResult(why);
            // all that may fail before the depots are asked
            double now = FinanceScenario.Now(), arrives = now + net.DaysOf(p.Way) * Fleets.DaySeconds;
            var flow = new Dictionary<string, int> { { resource, steps } };
            var given = a.NegotiateConsumer(flow);
            if (given is FailedNegotiationResult) return given;

            haul = RoadsScenario.Hauls.FirstOrDefault(h => h.Body == body && h.From == from && h.To == to && NetStep.Write(h.Way) == NetStep.Write(p.Way));
            if (haul == null)
            {
                haul = new RoadHaul { Body = body, From = from, To = to, Way = p.Way, Km = p.Km };
                RoadsScenario.Add(haul);
            }
            haul.Resources[resource] = (haul.Resources.TryGetValue(resource, out int had) ? had : 0) + steps;
            Debug.Log($"[Homestead] roads: haul {haul.Id} {body}: {from} -> {to} by {NetStep.Write(p.Way)}, {p.Km:0.###} km: {resource} +{steps} ({kg:0.###} kg a day), adds {p.Adds[0]:0.###} + {p.Adds[1]:0.###} t·km");
            if (immediate || !BasesOptions.CargoOnWayOn || !(arrives > now)) return b.NegotiateProvider(flow);
            haul.OnWay.Add(resource, steps, now, arrives);
            return new OkNegotiationResult();
        }

        /// <summary>Takes so many steps off (as Route.RemoveResource): what is on the way first, the rest only if the second base has it free; the first has it all back at once. The return trip
        /// it was for others never costs them more (ТС24).</summary>
        internal static NegotiationResult Take(RoadHaul h, string resource, int steps)
        {
            steps = Math.Abs(steps);
            if (!h.Resources.TryGetValue(resource, out int has) || steps > has) return new BrokenNegotiationResult(new List<string> { resource });
            IDepot a = h.OriginDepot, b = h.DestinationDepot;
            int fromWay = Math.Min(steps, h.OnWay.Of(resource));
            // a depot of the save that did not read: the first base has it back once it is there, what the second has cannot be asked back
            if (a == null && !Construction.ConstructionScenario.IsLoaded) return new RoadRefusedNegotiationResult(L("NoDepot", Base(h.Body, h.From)));
            if (steps > fromWay)
            {
                if (b == null) return new RoadRefusedNegotiationResult(L("NoDepot", Base(h.Body, h.To)));
                var back = b.NegotiateProvider(new Dictionary<string, int> { { resource, fromWay - steps } });
                if (back is BrokenNegotiationResult) return back;
            }
            h.OnWay.Cut(resource, fromWay);
            if (a == null)
            {
                Construction.ConstructionScenario.AddPendingRelease(h.Body, h.From, new Dictionary<string, int> { { resource, steps } });
                Debug.LogWarning($"[Homestead] roads: haul {h.Id}: no depot {h.Body}:{h.From} in the game — its {resource} {steps} goes back to it when it is there");
            }
            else
            {
                var given = a.GetResources().FirstOrDefault(s => s.ResourceName == resource);
                if ((given?.Outgoing ?? 0) < steps)
                    Debug.LogError($"[Homestead] roads: haul {h.Id} {h.Body}: {h.From} -> {h.To}: the first base gives {given?.Outgoing ?? 0} of {resource}, less than the {steps} taken off — the save's sums differ");
                if (given != null) given.Outgoing = Math.Max(0, given.Outgoing - steps);
            }
            Less(h, resource, steps);
            Debug.Log($"[Homestead] roads: haul {h.Id} {h.Body}: {h.From} -> {h.To}: {resource} -{steps} ({fromWay} of it on the way)");
            return new OkNegotiationResult();
        }

        /// <summary>Off the record alone: the depots' streams are the caller's (the waste of a module taken apart). An empty record goes.</summary>
        internal static void Less(RoadHaul h, string resource, int steps)
        {
            if (h.Resources.TryGetValue(resource, out int has))
            {
                if (has > steps) h.Resources[resource] = has - steps;
                else h.Resources.Remove(resource);
            }
            if (h.Resources.Count == 0) RoadsScenario.Remove(h);
        }

        /// <summary>A module taken apart takes its waste off the hauls of the pair — the records alone, its streams go by its own record (Valve). As much as they carry.</summary>
        internal static void DropCargo(string body, string from, string to, string resource, int steps)
        {
            foreach (var h in RoadsScenario.Hauls.Where(h => h.Body == body && h.From == from && h.To == to && h.Resources.ContainsKey(resource)).ToList())
            {
                int take = Math.Min(steps, h.Resources[resource]);
                Less(h, resource, take);
                steps -= take;
                if (steps <= 0) return;
            }
            if (steps > 0) Debug.LogError($"[Homestead] roads: {body}: {from} -> {to}: {steps} of {resource} of a module taken apart were on no haul");
        }

        /// <summary>Steps a day of the resource all the hauls of the pair carry.</summary>
        internal static int Carried(string body, string from, string to, string resource) =>
            RoadsScenario.Hauls.Where(h => h.Body == body && h.From == from && h.To == to).Sum(h => h.Resources.TryGetValue(resource, out int v) ? v : 0);

        // ------------------------------------------------------------------ led anew (ТС27)

        /// <summary>The t·km a day it would save to lead the haul anew by the network of now, and that way; 0 without a way — nothing better. With <paramref name="kind"/> — of that kind of way
        /// only.</summary>
        internal static double Saves(RoadHaul h, out NetPath path, WayKind? kind = null)
        {
            var net = RoadNets.Of(h.Body, h);
            path = null;
            if (net == null) return 0;
            double kg = h.Kg;
            var p = net.Path(h.From, h.To, kg);
            if (Refusal(h.Body, h.From, h.To, kg, null, p) != null || NetStep.Write(p.Way) == NetStep.Write(h.Way)) return 0;
            bool lost = h.Way.Any(s => net.Piece(s.Piece) == null);
            // its own way may have a piece whose record did not read: whatever is whole is better
            double saves = lost ? Math.Max(1, h.Km * kg / 1000 - p.Adds.Sum()) : net.Delta(h.Way, kg).Sum() - p.Adds.Sum();
            if (saves < 0.05 && !(p.Km < h.Km - 0.5 && saves > -0.05)) return 0;
            path = p;
            if (kind != null && !lost) return net.Delta(h.Way, kg)[(int)kind.Value] - p.Adds[(int)kind.Value];
            return Math.Max(saves, 0.05);
        }

        /// <summary>«Пересчитать путь»: the cargo is not interrupted, what is on the way comes when it was to. The message; <paramref name="now"/> — the record it is in after it (it may have joined another of the same way).</summary>
        internal static string Relead(RoadHaul h, out RoadHaul now)
        {
            now = h;
            if (RoadNets.Of(h.Body) == null) return L("NoRules");
            double saves = Saves(h, out var p);
            if (p == null) return L("ReleadNone");
            double was = h.Km;
            var same = RoadsScenario.Hauls.FirstOrDefault(x => x != h && x.Body == h.Body && x.From == h.From && x.To == h.To && NetStep.Write(x.Way) == NetStep.Write(p.Way));
            if (same == null)
            {
                h.Way = p.Way;
                h.Km = p.Km;
            }
            else
            {
                foreach (var r in h.Resources) same.Resources[r.Key] = (same.Resources.TryGetValue(r.Key, out int had) ? had : 0) + r.Value;
                foreach (var o in h.OnWay.All.ToList()) same.OnWay.Restore(o);
                RoadsScenario.Remove(h);
                now = same;
            }
            Debug.Log($"[Homestead] roads: haul {h.Id} {h.Body}: {h.From} -> {h.To} led anew by {NetStep.Write(p.Way)}: {was:0.###} -> {p.Km:0.###} km, saves {saves:0.###} t·km{(same == null ? "" : $", joined haul {same.Id}")}");
            return L("Releaded", Base(h.Body, h.From), Base(h.Body, h.To), N(was), N(p.Km));
        }

        /// <summary>ТС27: the hauls of the body a shorter way was built for: how many, how many t·km they would save together (each as if it alone were led anew). False — none.</summary>
        internal static bool Better(string body, out int count, out double saves)
        {
            count = 0;
            saves = 0;
            foreach (var h in RoadsScenario.Hauls.Where(h => h.Body == body))
            {
                double s = Saves(h, out var p);
                if (p == null || s < 1) continue;
                count++;
                saves += s;
            }
            return count > 0;
        }

        /// <summary>«Пересчитать все»: one after another, each by the network the one before left. The message.</summary>
        internal static string ReleadAll(string body)
        {
            int n = 0;
            double saved = 0;
            foreach (var h in RoadsScenario.Hauls.Where(h => h.Body == body).ToList())
            {
                double s = RoadsScenario.Hauls.Contains(h) ? Saves(h, out var p) : 0;
                if (s < 1) continue;
                Relead(h, out _);
                n++;
                saved += s;
            }
            return n == 0 ? L("ReleadNoneAll") : L("ReleadedAll", n, N(Math.Floor(saved)));
        }

        // ------------------------------------------------------------------ what others ask

        /// <summary>Steps a day of the resource the base gives to the roads (the valve's list of who takes it).</summary>
        internal static int GivenBy(string body, string biome, string resource) =>
            RoadsScenario.Hauls.Where(h => h.Body == body && h.From == biome).Sum(h => h.Resources.TryGetValue(resource, out int v) ? v : 0);

        internal static bool Due(double ut)
        {
            var list = RoadsScenario.Hauls;
            for (int i = 0; i < list.Count; i++)
                if (list[i].OnWay.Count > 0 && list[i].OnWay.NextUT <= ut) return true;
            return false;
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>MCP: the hauls of a body.</summary>
        public static string McpHauls(string body)
        {
            var sb = new StringBuilder();
            var list = RoadsScenario.Hauls.Where(h => h.Body == body).ToList();
            sb.Append($"{list.Count} hauls");
            foreach (var h in list)
                sb.Append($"\nhaul {h.Id} «{h.Title}» by {NetStep.Write(h.Way)}: {string.Join(", ", h.Resources.Select(r => $"{r.Key} {r.Value}").ToArray())} ({h.Kg:0.###} kg a day), on the way " +
                          $"[{string.Join(", ", h.OnWay.All.Select(o => $"{o.Resource} {o.Steps} at {o.ArrivesUT:0} (in {(o.ArrivesUT - FinanceScenario.Now()) / Fleets.DaySeconds:0.###} d)").ToArray())}], " +
                          $"free {h.FreeKg:0.###} kg, led anew saves {Saves(h, out _):0.###}");
            return sb.ToString();
        }

        /// <summary>MCP (god mode, mcp_* saves): gives steps a day of the resource to the roads, below 0 — takes them off the first haul of the pair that has it.</summary>
        public static string McpHaul(string body, string from, string to, string resource, int steps)
        {
            string plan = steps > 0 ? PlanText(body, from, to, resource, steps, FinanceScenario.Now()) : "";
            NegotiationResult r;
            if (steps > 0) r = Give(body, from, to, resource, steps, false, out _);
            else
            {
                var h = RoadsScenario.Hauls.FirstOrDefault(x => x.Body == body && x.From == from && x.To == to && x.Resources.ContainsKey(resource));
                if (h == null) return "no such haul";
                r = Take(h, resource, -steps);
            }
            return $"{(r is RoadRefusedNegotiationResult no ? "refused: " + no.Message : r.GetType().Name)}\nplan: {plan}\n{McpHauls(body)}\n{RoadBuilds.McpState(body)}";
        }

        public static string McpRelead(int id)
        {
            var h = RoadsScenario.Hauls.FirstOrDefault(x => x.Id == id);
            return h == null ? "no haul " + id.ToString(CultureInfo.InvariantCulture) : Relead(h, out _) + "\n" + McpHauls(h.Body);
        }
    }
}
