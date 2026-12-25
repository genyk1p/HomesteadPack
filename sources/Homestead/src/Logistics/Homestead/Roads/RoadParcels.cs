using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction;
using Homestead.Construction.Core;
using Homestead.Roads.Core;
using Homestead.Routes;
using UnityEngine;

namespace Homestead.Roads
{
    /// <summary>
    /// The parcels of the warehouses over the roads (ТС30): a place goes whole, no piece of it heavier than a truck takes; as fast as the yards and the way let it, no faster than the way itself takes.
    /// Then the queue «отправить подряд» (QUEUE in RoadsScenario): the places the player marked leave one after another. The record of a parcel on its way is the warehouses' own
    /// (ParcelRecord with its way); the network counts it among what it carries (RoadNets.Flows).
    /// </summary>
    internal static class RoadParcels
    {
        static string L(string key, params object[] args) => RoadBuilds.L(key, args);
        static string P(string key, params object[] args) => KSP.Localization.Localizer.Format("#LOC_Homestead_Parcel_" + key, args);

        /// <summary>The bases a parcel may go to from this one over the roads, by name; none on Kerbin's surface (ТС30).</summary>
        internal static List<string> Destinations(string body, string biome)
        {
            if (!RoadSites.On || !RoadNets.Has(body) || Colonies.Places.IsHomeSurfaceDepot(body, biome)) return new List<string>();
            return RoadNets.Of(body)?.Component(biome).Where(b => b != biome).OrderBy(b => b, StringComparer.Ordinal).ToList() ?? new List<string>();
        }

        /// <summary>«Mun:Lowlands #2, дорогой» — a row of the parcels' window.</summary>
        internal static string To(string body, string from, string to) => L("ParcelTo", body + ":" + to, RoadHauls.By(RoadNets.Of(body)?.Path(from, to, 0).Way));

        /// <summary>Why the place never goes over the roads, whatever is free; null — it may. K — its heaviest piece.</summary>
        static string Never(Place place, out double k)
        {
            k = PlacePieces.PieceOf(place.Part, $"a parcel of place {place.Id} over the roads");
            if (!PieceRules.IsPiece(k) && !(k == 0)) return P("WhyNoList");
            double pieceT = RoadSites.Rules.PieceT;
            return PieceRules.Fits(k, pieceT) ? null : L("PieceHeavy", RoadBuilds.T(k), Parcels.Whose(place), RoadBuilds.T(pieceT));
        }

        /// <summary>Why the place may not go over the roads to that base of its body now (the player's words), or null with its plan and way.</summary>
        internal static string Refusal(Place place, string to, out ParcelPlan plan, out NetPath way, out double k, out double m)
        {
            plan = null;
            way = null;
            k = m = double.NaN;
            if (!RoadSites.On) return L("Off");
            if (Colonies.Places.IsHomeSurfaceDepot(place.Body, to)) return P("WhyToKerbin");
            var net = RoadNets.Of(place.Body);
            var shortest = net?.Path(place.Biome, to, 0);
            if (shortest == null || shortest.Way.Count == 0) return L("NotJoined", RoadBuilds.Base(place.Body, place.Biome), RoadBuilds.Base(place.Body, to));
            string never = Never(place, out k);
            if (never != null) return never;
            m = PlaceReader.Read(place.Part, place.Quantity).TotalT;

            // the soonest of a few ways: the shortest, and those with room for the rate it would like or a part of it (a way round may have what the short one lacks)
            double legs = net.DaysOf(shortest.Way), want = legs > 0 ? m * 1000 / legs : 0;
            string post = null;
            foreach (double rate in new[] { 0, want, want / 2, want / 4, want / 8 })
            {
                var by = net.Path(place.Biome, to, rate);
                if (by.Way.Count == 0) continue;
                string no = RoadHauls.PostRefusal(place.Body, place.Biome, by);
                if (no != null)
                {
                    post = no;
                    continue;
                }
                var p = RoadParcel.Plan(k, m, net.MaxFlow(by.Way), net.DaysOf(by.Way), RoadSites.Rules.PieceT);
                if (way != null && !(p.Verdict == ParcelVerdict.Goes && (plan.Verdict != ParcelVerdict.Goes || p.Days < plan.Days))) continue;
                way = by;
                plan = p;
            }
            if (way == null) return post;
            if (plan.Verdict == ParcelVerdict.Goes) return null;
            // the nearest arrival that lets it go; what hauls hold no arrival frees
            var near = net.Component(place.Biome);
            foreach (var p in ConstructionScenario.AllParcels.Where(p => p.Road && p.FromBody == place.Body && near.Contains(p.FromBiome)).OrderBy(p => p.ArriveUT).Take(8))
                if (RoadNets.Of(place.Body, p).MaxFlow(way.Way) > 0) return P("WhyFullTill", KSPUtil.PrintDate(p.ArriveUT, false));
            return L("ParcelFull");
        }

        // ------------------------------------------------------------------ one after another

        /// <summary>
        /// A place in the queue leaves once it would go as fast as the way itself lets it, or as fast as it can now if it would not be there sooner after the next arrival in its network
        /// (the yards are one for all of it). By a base and its destination in the order they were marked; one that waits for room holds those behind it, one that never goes leaves the queue.
        /// </summary>
        internal static void Tick()
        {
            var queue = RoadsScenario.Queue;
            if (queue.Count == 0 || !RoadSites.On || !ConstructionScenario.IsLoaded || Fleets.Registry == null) return;
            var waits = new HashSet<string>(StringComparer.Ordinal);
            foreach (var q in queue.ToList())
            {
                var place = ConstructionScenario.Find(q.Place);
                if (place == null || place.Body != q.Body || place.Biome != q.From)
                {
                    // taken into a work, loaded on a ship, sent by hand
                    RoadsScenario.Remove(q);
                    Debug.Log($"[Homestead] roads: place {q.Place} of the parcels' queue is not on the warehouse of {q.Body}:{q.From} any more — out of the queue");
                    continue;
                }
                if (waits.Contains(q.Body + "|" + q.From + "|" + q.To)) continue;
                string why;
                try
                {
                    string never = Never(place, out _);
                    if (never != null)
                    {
                        RoadsScenario.Remove(q);
                        Messenger.DisplayMessage(P("No", Title(place), never.TrimEnd('.')));
                        continue;
                    }
                    why = Refusal(place, q.To, out var plan, out _, out _, out _);
                    if (why == null && plan.Days > plan.LegDays * 1.02 + 1e-6)
                    {
                        double now = Planetarium.GetUniversalTime();
                        var near = RoadNets.Of(q.Body).Component(q.From);
                        if (ConstructionScenario.AllParcels.Any(p => p.Road && p.FromBody == q.Body && near.Contains(p.FromBiome) && (p.ArriveUT - now) / Fleets.DaySeconds + plan.LegDays < plan.Days)) why = "";
                    }
                }
                catch (Exception e)
                {
                    // this one waits, the others go on
                    if (_said.Add(q.Place + e.ToString())) Debug.LogError($"[Homestead] roads: place {q.Place} of the parcels' queue to {q.Body}:{q.To} not looked at (said once): {e}");
                    continue;
                }
                if (why != null)
                {
                    waits.Add(q.Body + "|" + q.From + "|" + q.To);
                    continue;
                }
                RoadsScenario.Remove(q);
                Messenger.DisplayMessage(Parcels.Send(q.Place, q.Body, q.To, true));
            }
        }

        static readonly HashSet<string> _said = new HashSet<string>();
        internal static void Loaded() => _said.Clear();

        /// <summary>The place as the player knows it; its part's name — it does not read.</summary>
        internal static string Title(Place place)
        {
            try
            {
                return WarehouseActions.Named(PlaceReader.Read(place.Part, place.Quantity).Title, place.Quantity);
            }
            catch (Exception)
            {
                return place.PartName ?? "?";   // the warehouse's tab says what is wrong with it
            }
        }

        /// <summary>«Отправить подряд»: the places, in this order, behind those marked before; one already in the queue keeps its turn, one that never goes is named instead.
        /// What the player is told.</summary>
        internal static string Enqueue(string body, string from, string to, IEnumerable<int> places)
        {
            int n = 0;
            var said = new List<string>();
            foreach (int id in places)
            {
                if (RoadsScenario.Queue.Any(q => q.Place == id)) continue;
                var place = ConstructionScenario.Find(id);
                if (place == null || place.Body != body || place.Biome != from) continue;
                string never = Never(place, out _);
                if (never != null)
                {
                    said.Add(P("No", Title(place), never.TrimEnd('.')));
                    continue;
                }
                RoadsScenario.Add(new RoadQueued { Place = id, Body = body, From = from, To = to });
                n++;
            }
            if (n == 0) return said.Count > 0 ? string.Join("\n", said.ToArray()) : L("QueueNone");
            Debug.Log($"[Homestead] roads: {n} places of {body}:{from} in the queue of parcels to {to}");
            Tick();
            said.Insert(0, L("QueuedMany", n, RoadBuilds.Base(body, to)));
            return string.Join("\n", said.ToArray());
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>MCP: what place <paramref name="id"/> would do over the roads to that base.</summary>
        public static string McpPlan(int id, string to)
        {
            var place = ConstructionScenario.Find(id);
            if (place == null) return "no place";
            string why = Refusal(place, to, out var plan, out var way, out double k, out double m);
            return FormattableString.Invariant($"K {k:0.###} t, M {m:0.###} t, by {(way == null ? "-" : NetStep.Write(way.Way))} {way?.Km ?? 0:0.#} km, f {plan?.F ?? 0:0.####} t/d, leg {plan?.LegDays ?? 0:0.###} d, days {plan?.Days ?? 0:0.###}: {why ?? "goes"}");
        }

        /// <summary>MCP (god mode, mcp_* saves): «отправить подряд» of places «1,2,3».</summary>
        public static string McpEnqueue(string body, string from, string to, string places) =>
            Enqueue(body, from, to, places.Split(',').Select(p => int.Parse(p.Trim(), CultureInfo.InvariantCulture))) + "\n" + McpQueue();

        public static string McpQueue() => $"{RoadsScenario.Queue.Count} in the queue: " + string.Join(", ", RoadsScenario.Queue.Select(q => $"{q.Place} {q.Body}:{q.From} -> {q.To}").ToArray());
    }

    /// <summary>A place of a warehouse waiting for its turn to go over the roads: QUEUE { place; body; from; to } in RoadsScenario.</summary>
    internal sealed class RoadQueued
    {
        public const string NodeName = "QUEUE";
        public int Place;
        public string Body, From, To;

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("place", Place);
            n.AddValue("body", Body);
            n.AddValue("from", From);
            n.AddValue("to", To);
        }

        public static RoadQueued Load(ConfigNode n, out string why)
        {
            var q = new RoadQueued { Body = n.GetValue("body"), From = n.GetValue("from"), To = n.GetValue("to") };
            why = !n.TryGetValue("place", ref q.Place) || q.Place <= 0 ? $"place «{n.GetValue("place")}»"
                : string.IsNullOrEmpty(q.Body) || string.IsNullOrEmpty(q.From) || string.IsNullOrEmpty(q.To) ? "no body or two bases" : null;
            return why == null ? q : null;
        }
    }
}
