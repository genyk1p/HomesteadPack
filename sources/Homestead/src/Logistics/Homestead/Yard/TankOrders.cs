using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction;
using Homestead.UI.Core;
using Homestead.Yard.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// Tanks a node fills from its free streams, each from a reserve of its own the player sets (РС23): a ship in the yard's roster (<see cref="YardOrder"/>) and
    /// a visiting ship at a fuel port (Ports/PortFill; todo/freight-tz.md Ф4-2). <see cref="TankOrders"/> takes either.
    /// </summary>
    public interface ITankOrder
    {
        /// <summary>A key unique among the orders (KSP.log says a failure once a key).</summary>
        string Key { get; }
        string Body { get; }
        string Biome { get; }
        /// <summary>The ship's name in the player's messages.</summary>
        string Title { get; }
        /// <summary>What KSP.log calls it: «yard «Name»», «fuel port of «Name»».</summary>
        string What { get; }
        /// <summary>By resource; their steps set (<see cref="TankOrders.SetStep"/>).</summary>
        Dictionary<string, YardTank> Tanks { get; }
        /// <summary>For the window: what is in the ship's tanks of the resource and what they hold, units.</summary>
        double InTanks(YardTank t);
        double TanksHold(YardTank t);
        /// <summary>A text of the messages by the key of the yard's (#LOC_Homestead_Yard_&lt;key&gt;), with its own words where the yard's do not fit.</summary>
        string Text(string key, params object[] args);
    }

    /// <summary>The refuelling of an <see cref="ITankOrder"/>: the reserves set and given back, «Авто», the filling by the clock (РС23; until 0.9.40 in
    /// YardOrders, for the roster alone).</summary>
    public static class TankOrders
    {
        internal static IDepot DepotOf(ITankOrder o)
        {
            IDepot depot = null;
            Routes.Fleets.Registry?.TryGetDepot(o.Body, o.Biome, out depot);
            return depot;
        }

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        /// <summary>The reserves the refuelling holds of the node's streams, steps a day by stream.</summary>
        internal static Dictionary<string, int> Reserved(ITankOrder o)
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in o.Tanks.Values)
                if (t.Stock.Flow > 0)
                {
                    d.TryGetValue(t.Stream, out int was);
                    d[t.Stream] = was + t.Stock.Flow;
                }
            return d;
        }

        /// <summary>Units of the tank's resource one step of its stream gives (0 — the stream has no step or the resource no
        /// density: it does not fill; KSP.log says why, once).</summary>
        internal static void SetStep(ITankOrder o, YardTank t)
        {
            bool known = Colonies.Units.Table.TryGet(t.Stream, out var info);
            t.Stock.PerStep = known ? RosterRules.UnitsPerStep(t.Stream == t.Resource, info.StepOfUnit, info.StepKg, t.DensityT) : 0;
            if (!(t.Stock.PerStep > 0))
                YardOrders.SayOnce("tankstep " + o.Key + t.Resource, $"[Homestead] {o.What}: {t.Resource} cannot be refuelled — " +
                    (!known ? $"no depot step of {t.Stream} (Economy/Units.cfg)" : $"{t.Stream} step {info.StepKg} kg, {t.Resource} density {t.DensityT} t"));
        }

        /// <summary>
        /// РС23: the order's <paramref name="resource"/> is refuelled with <paramref name="pour"/> units more (up
        /// to its tanks' capacity) from its stream at <paramref name="steps"/> steps a day (at least 1, at most what is free — the
        /// caller reads the flow that stood; a refuelling going on — its target and flow change; NaN — the target of the refuelling
        /// going on kept, only the flow changes: up to full when none goes on). Null — done; else why not (nothing changed).
        /// </summary>
        public static string Refuel(ITankOrder o, string resource, double pour, int steps)
        {
            if (string.IsNullOrEmpty(resource) || !o.Tanks.TryGetValue(resource, out var t))
                return o.Text("NoTank", YardOrders.ResTitle(resource), o.Title);
            var depot = DepotOf(o);
            if (depot == null) return Messenger.MISSING_DEPOT_MESSAGE;
            Gather(o, depot);
            if (!(t.Stock.PerStep > 0)) return o.Text("RefuelNoStep", YardOrders.ResTitle(resource), YardOrders.ResTitle(t.Stream));
            // NaN: the target as it is (gathered just now — a pour of «what was left» would raise it by what came since the last tick)
            double target = double.IsNaN(pour) ? (t.Refuelling ? t.Stock.Need : t.Capacity) : RosterRules.Target(t.Stock.Got, t.Capacity, pour);
            if (!(target > t.Stock.Got + RosterRules.Eps)) return o.Text("TankFull", YardOrders.ResTitle(resource));
            var stream = depot.GetResources()?.FirstOrDefault(x => x.ResourceName == t.Stream);
            int free = Math.Max(0, stream?.Available ?? 0);
            int own = Math.Max(0, t.Stock.Flow);
            if (free + own <= 0)
                return o.Text("RefuelNoFlow", YardOrders.ResTitle(t.Stream), Amount(t, target - t.Stock.Got), YardOrders.ResTitle(resource));
            double wasNeed = t.Stock.Need;
            t.Stock.Need = target;
            int delta = YardStockRules.Change(t.Stock, Math.Max(1, steps), free, out int flow);
            if (delta > 0 && depot.NegotiateConsumer(new Dictionary<string, int>(StringComparer.Ordinal) { [t.Stream] = delta }) is FailedNegotiationResult)
            {
                t.Stock.Need = wasNeed;
                return o.Text("FlowShort", YardOrders.ResTitle(t.Stream), StreamAmount(t, free));
            }
            if (delta < 0)
                Brigades.Release(new Dictionary<string, int>(StringComparer.Ordinal) { [t.Stream] = -delta }, o.Body + ":" + o.Biome,
                    o.What, depot);
            int was = t.Stock.Flow;
            t.Stock.Flow = flow;
            t.Stock.FlowUT = YardOrders.Now;
            Debug.Log($"[Homestead] {o.What} at {o.Body}:{o.Biome}: refuels {resource} up to {target:0.###} of {t.Capacity:0.###} units " +
                      $"(in {t.Stock.Got:0.###}) from {t.Stream}: reserve {was} -> {flow} steps a day (asked {steps}, free was {free}), " +
                      $"{t.Stock.PerStep:0.######} units a step");
            return null;
        }

        /// <summary>РС23: the refuelling of <paramref name="resource"/> stops — what was filled stays, the reserve goes back.</summary>
        public static string Stop(ITankOrder o, string resource)
        {
            if (string.IsNullOrEmpty(resource) || !o.Tanks.TryGetValue(resource, out var t))
                return o.Text("NoTank", YardOrders.ResTitle(resource), o.Title);
            var depot = DepotOf(o);
            if (depot != null) Gather(o, depot);
            t.Stock.Need = t.Stock.Got;
            EndReserve(o, t, depot);
            Debug.Log($"[Homestead] {o.What} at {o.Body}:{o.Biome}: the refuelling of {resource} stopped at {t.Stock.Got:0.###} units");
            return null;
        }

        /// <summary>
        /// «Авто» of the refuelling (РС23, РС38: the same as the materials', no brigades): the steps a day each refuelled resource
        /// would get to pour <paramref name="pour"/> units (by resource; a resource not given — what is still empty) — the slowest
        /// all its free flow, the others a margin faster. Nothing is set. Null with <paramref name="why"/>.
        /// </summary>
        public static AutoResult Auto(ITankOrder o, IDictionary<string, double> pour, out string why)
        {
            why = null;
            var depot = DepotOf(o);
            if (depot == null)
            {
                why = Messenger.MISSING_DEPOT_MESSAGE;
                return null;
            }
            double margin = YardParts.Table?.AutoMargin ?? double.NaN;
            if (!(margin >= 0))
            {
                why = o.Text("RefuseNoTables");
                return null;
            }
            Gather(o, depot);
            var streams = depot.GetResources();
            // РС23: a resource with no stream at the node (or no step) cannot be refuelled at all — it is named, but it does not set
            // the term, or every other tank would get its whole free stream. Tanks of one stream (the cabin's Nitrogen and LqdNitrogen
            // tanks) share its free steps: one material for AutoFlow, its flow split by what each pours.
            var need = new Dictionary<string, double>(StringComparer.Ordinal);
            var groups = new Dictionary<string, List<YardTank>>(StringComparer.Ordinal);
            string noFlow = null;
            foreach (var t in o.Tanks.Values)
            {
                double q = pour != null && pour.TryGetValue(t.Resource, out double p) ? Math.Max(0, Math.Min(p, t.Room)) : t.Room;
                // AutoFlow counts in tonnes and kg a step: the units to pour as their mass
                need[t.Resource] = q * t.DensityT;
                if (!(need[t.Resource] > 0)) continue;
                int free = Math.Max(0, streams?.FirstOrDefault(x => x.ResourceName == t.Stream)?.Available ?? 0)
                           + o.Tanks.Values.Where(x => x.Stream == t.Stream).Sum(x => Math.Max(0, x.Stock.Flow));
                if (free <= 0 || !(t.Stock.PerStep > 0) || !(StreamStepKg(t.Stream) > 0))
                {
                    noFlow = noFlow ?? t.Resource;
                    continue;
                }
                if (!groups.TryGetValue(t.Stream, out var g)) groups[t.Stream] = g = new List<YardTank>();
                g.Add(t);
            }
            var list = groups.Select(kv => new AutoMaterial
            {
                Name = kv.Key, NeedT = kv.Value.Sum(t => need[t.Resource]), StepKg = StreamStepKg(kv.Key),
                FreeSteps = Math.Max(0, streams?.FirstOrDefault(x => x.ResourceName == kv.Key)?.Available ?? 0)
                            + o.Tanks.Values.Where(x => x.Stream == kv.Key).Sum(x => Math.Max(0, x.Stock.Flow)),
            }).ToList();
            var a = AutoFlow.Fill(list, 0, 0, margin);
            var r = new AutoResult { Days = a.Days, BrigadeDays = a.BrigadeDays, NoFlow = noFlow };
            foreach (var t in o.Tanks.Values)
                r.FlowSteps[t.Resource] = 0;
            foreach (var kv in groups)
            {
                a.FlowSteps.TryGetValue(kv.Key, out int flow);
                double all = kv.Value.Sum(t => need[t.Resource]);
                int left = flow;
                // by share of what each pours, the remainder to the largest; a tank of a flowing stream gets a step at least
                foreach (var t in kv.Value.OrderBy(t => need[t.Resource]))
                {
                    int f = t == kv.Value.OrderBy(x => need[x.Resource]).Last() ? left
                        : Math.Min(left, Math.Max(flow > 0 ? 1 : 0, (int)Math.Floor(flow * need[t.Resource] / all)));
                    r.FlowSteps[t.Resource] = f;
                    left -= f;
                }
                if (kv.Key == a.Bottleneck) r.Bottleneck = kv.Value.OrderBy(t => need[t.Resource]).Last().Resource;
            }
            return r;
        }

        static double StreamStepKg(string stream) =>
            Colonies.Units.Table.TryGet(stream, out var info) && info.StepKg > 0 ? info.StepKg : 0;

        /// <summary>The refuelling of the ship's tanks by the clock (Tick): each tank with a reserve gets its steps since it was counted
        /// last; a tank at its target gives its reserve back. The last refuelling ended — a message.</summary>
        internal static void Gather(ITankOrder o, IDepot depot)
        {
            double now = YardOrders.Now;
            bool before = o.Tanks.Values.Any(t => t.Refuelling);
            foreach (var t in o.Tanks.Values)
            {
                var s = t.Stock;
                if (s.Flow > 0 && !s.In && s.PerStep > 0)
                {
                    double days = YardOrders.DaySeconds > 0 && s.FlowUT >= 0 && s.FlowUT <= now ? (now - s.FlowUT) / YardOrders.DaySeconds : 0;
                    s.Got = YardStockRules.Gather(s.Got, s.Need, s.Flow, s.PerStep, days);
                    s.FlowUT = now;
                }
                else if (s.Flow > 0 && !(s.PerStep > 0))
                    YardOrders.SayOnce("tankstep " + o.Key + t.Resource, $"[Homestead] {o.What}: no depot step of {t.Stream} — {t.Resource} does not fill");
                if (s.In && s.Flow > 0)
                {
                    s.Got = s.Need;
                    int flow = s.Flow;
                    try
                    {
                        EndReserve(o, t, depot);
                        Debug.Log($"[Homestead] {o.What} at {o.Body}:{o.Biome}: {t.Resource} filled to {s.Got:0.###} of {t.Capacity:0.###} " +
                                  $"units — its reserve of {flow} steps a day of {t.Stream} ended");
                    }
                    catch (Exception e)
                    {
                        // tried again every second while the reserve is held: said once
                        YardOrders.SayOnce("tankend " + o.Key + t.Resource, $"[Homestead] {o.What}: {t.Resource} filled, but its reserve of {flow} steps " +
                                                                 $"a day of {t.Stream} not given back (tried again every second): {e}");
                    }
                }
            }
            if (before && !o.Tanks.Values.Any(t => t.Refuelling))
                Messenger.DisplayMessage(o.Text("RefuelDone", o.Body + ":" + o.Biome, o.Title));
        }

        /// <summary>A tank's reserve back to its stream (or kept to give back when the depot is there).</summary>
        internal static void EndReserve(ITankOrder o, YardTank t, IDepot depot)
        {
            if (t.Stock.Flow <= 0) return;
            var booked = new Dictionary<string, int>(StringComparer.Ordinal) { [t.Stream] = t.Stock.Flow };
            if (depot != null)
                Brigades.Release(booked, o.Body + ":" + o.Biome, o.What, depot);
            else if (ConstructionScenario.IsLoaded)
            {
                ConstructionScenario.AddPendingRelease(o.Body, o.Biome, booked);
                Debug.LogError($"[Homestead] {o.What}: no depot {o.Body}:{o.Biome} now — its refuelling reserve ({t.Stock.Flow} steps a " +
                               $"day of {t.Stream}) kept to give back when the depot is there");
            }
            else
                Debug.LogError($"[Homestead] {o.What}: no depot {o.Body}:{o.Biome} and no construction scenario now — its refuelling reserve " +
                               $"({t.Stock.Flow} steps a day of {t.Stream}) is NOT given back (the stream's outgoing keeps it)");
            t.Stock.Flow = 0;
        }

        /// <summary>All the ship's refuelling reserves back (a scrap, a launch 7-6д; a ship that left its fuel port).</summary>
        internal static void EndReserves(ITankOrder o)
        {
            if (o.Tanks.Values.All(t => t.Stock.Flow <= 0)) return;
            var depot = DepotOf(o);
            foreach (var t in o.Tanks.Values)
                try
                {
                    EndReserve(o, t, depot);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] {o.What} at {o.Body}:{o.Biome}: the refuelling reserve of {t.Stock.Flow} steps a day of " +
                                   $"{t.Stream} not given back: {e}");
                }
        }

        /// <summary>Б18: the order's refuelling reserves are in its depot's streams (else KSP.log says so).</summary>
        internal static void Check(ITankOrder o, IDepot depot)
        {
            var streams = depot.GetResources();
            foreach (var kv in Reserved(o))
            {
                var s = streams.FirstOrDefault(x => x.ResourceName == kv.Key);
                if (s == null || s.Outgoing < kv.Value)
                    Debug.LogError($"[Homestead] {o.What} at {o.Body}:{o.Biome} refuels with {kv.Value} steps a day of {kv.Key}, " +
                                   $"but the stream's outgoing is {(s == null ? "none (no stream)" : s.Outgoing.ToString())} — the save's sums differ");
            }
        }

        /// <summary>«1,20 кг» / «959 ед.» — an amount of a tank in its measure: kg for Nitrogen (the cabin's nitrogen is counted by
        /// mass, РС22 д), units otherwise.</summary>
        internal static string Amount(YardTank t, double units)
        {
            if (t.Resource == ResourceClass.Nitrogen && t.DensityT > 0)
                return Localizer.Format("#LOC_Homestead_Yard_Kg", NumberFormat.Number(Math.Max(0, units) * t.DensityT * 1000, units * t.DensityT * 1000 < 10 ? 3 : 1, Ru) ?? "0");
            return Localizer.Format("#LOC_Homestead_Yard_Units", YardOrders.Num3(units));
        }

        /// <summary>The stream's steps a day in the tank's measure («0,8 кг» of the cabin's nitrogen for its LqdNitrogen).</summary>
        internal static string StreamAmount(YardTank t, int steps) => Amount(t, Math.Max(0, steps) * t.Stock.PerStep);
    }
}
