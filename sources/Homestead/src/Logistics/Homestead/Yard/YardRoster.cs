using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Homestead.Construction;
using Homestead.Finance;
using Homestead.Passengers;
using Homestead.Passengers.Core;
using Homestead.UI.Core;
using Homestead.Yard.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// The roster of a node's yard (todo/shipyard-roster-tz.md, Y-7, Y-8, Y-12; rules_roster.txt РС13–РС17, РС22, РС23, РС25,
    /// РС30–РС32, РС47; portion 7-6г-1): a built order is a ship in the roster — a record, not a vessel. Its refuelled tanks (classes
    /// а, д of РС22) fill from the node's streams, each from a reserve of its own the player sets (F steps a day while the target
    /// is not reached; it ends by itself, no money — the stream is paid already), counted by the clock like the materials; the
    /// player lists who he wants aboard (the node's guests); «Разобрать» gives back 100 % of what the order paid, the filled and the
    /// materials are lost. A container (РС30) never comes to the roster: built, it falls on the node's warehouse with everything in
    /// it, its copies counted as flown (РС31, Е1), its money not given back any more (РС32). The thin public methods are the
    /// window's (7-6г-2) and MCP's. «Запустить» (7-6д) makes the ship's vessel on the node's orbit (YardSpawner) and ends the record.
    /// </summary>
    public static partial class YardOrders
    {
        /// <summary>
        /// The tanks of a ship in the roster set from its snapshot (once a load): a tank for each refuelled resource of the craft,
        /// with its capacity, stream and step; the save's state kept. A saved tank the craft no longer refuels (a hopper's list
        /// changed) stays with its reserve so it can end — its capacity is what it holds.
        /// </summary>
        internal static void Prepare(YardOrder o)
        {
            if (o.Prepared) return;
            o.Facts = YardTanks.Of(o.Craft);
            var made = YardTanks.Refuelled(o.Facts);
            foreach (var t in made.Values)
            {
                if (o.Tanks.TryGetValue(t.Resource, out var saved))
                {
                    saved.Capacity = t.Capacity;
                    saved.DensityT = t.DensityT;
                    if (saved.Stream != t.Stream)
                        SayOnce("stream " + o.Id + t.Resource, $"[Homestead] yard: «{o.Name}»: {t.Resource} was refuelled from {saved.Stream}, " +
                                                                 $"now from {t.Stream} — the saved reserve stays on {saved.Stream} until it ends");
                    if (saved.Stock.Got > t.Capacity + RosterRules.Eps)
                    {
                        Debug.LogError($"[Homestead] yard: «{o.Name}»: {t.Resource} filled {saved.Stock.Got} above its tanks' {t.Capacity} — cut to them");
                        saved.Stock.Got = t.Capacity;
                        saved.Stock.Need = Math.Min(saved.Stock.Need, t.Capacity);
                    }
                }
                else
                {
                    t.Stock.Name = t.Resource;
                    o.Tanks[t.Resource] = t;
                }
            }
            foreach (var t in o.Tanks.Values.Where(t => !made.ContainsKey(t.Resource)))
            {
                t.Capacity = Math.Max(t.Stock.Got, t.Stock.Need);
                t.DensityT = YardTanks.Density(t.Resource);
                SayOnce("gone " + o.Id + t.Resource, $"[Homestead] yard: «{o.Name}»: the save refuels {t.Resource}, the craft no longer — kept " +
                                                       "with its reserve until it ends");
            }
            foreach (var t in o.Tanks.Values)
                SetTankStep(o, t);
            o.Prepared = true;
        }

        /// <summary>Units of the tank's resource one step of its stream gives (0 — the stream has no step or the resource no
        /// density: it does not fill; KSP.log says why, once).</summary>
        static void SetTankStep(YardOrder o, YardTank t)
        {
            bool known = Colonies.Units.Table.TryGet(t.Stream, out var info);
            t.Stock.PerStep = known ? RosterRules.UnitsPerStep(t.Stream == t.Resource, info.StepOfUnit, info.StepKg, t.DensityT) : 0;
            if (!(t.Stock.PerStep > 0))
                SayOnce("tankstep " + o.Id + t.Resource, $"[Homestead] yard: «{o.Name}»: {t.Resource} cannot be refuelled — " +
                    (!known ? $"no depot step of {t.Stream} (Economy/Units.cfg)" : $"{t.Stream} step {info.StepKg} kg, {t.Resource} density {t.DensityT} t"));
        }

        /// <summary>A ship of the roster by id, its tanks prepared; null with <paramref name="why"/>. <paramref name="container"/> — a
        /// built container is taken too (one that did not fall on the warehouse can be scrapped: its money is not lost).</summary>
        static YardOrder Roster(string id, out string why, bool container = false)
        {
            why = null;
            var sc = YardScenario.Instance;
            if (sc == null)
            {
                why = L("NotHere");
                return null;
            }
            var o = sc.Find(id);
            if (o == null) why = L("NoOrder");
            else if (!o.Built) why = L("NotBuilt", o.Name);
            else if (o.Container && !container) why = L("ContainerNoRoster", o.Name);
            if (why != null) return null;
            if (!o.Container) Prepare(o);
            return o;
        }

        static IDepot DepotOf(YardOrder o)
        {
            IDepot depot = null;
            Routes.Fleets.Registry?.TryGetDepot(o.Body, o.Biome, out depot);
            return depot;
        }

        // ------------------------------------------------------------------ refuelling (Y-8, РС23)

        /// <summary>
        /// РС23: the ship <paramref name="id"/>'s <paramref name="resource"/> is refuelled with <paramref name="pour"/> units more (up
        /// to its tanks' capacity) from its stream at <paramref name="steps"/> steps a day (at least 1, at most what is free — the
        /// caller reads the flow that stood; a refuelling going on — its target and flow change; NaN — the target of the refuelling
        /// going on kept, only the flow changes: up to full when none goes on). Null — done; else why not (nothing changed).
        /// </summary>
        public static string Refuel(string id, string resource, double pour, int steps)
        {
            var o = Roster(id, out string why);
            if (o == null) return why;
            if (string.IsNullOrEmpty(resource) || !o.Tanks.TryGetValue(resource, out var t))
                return L("NoTank", ResTitle(resource), o.Name);
            var depot = DepotOf(o);
            if (depot == null) return Messenger.MISSING_DEPOT_MESSAGE;
            GatherTanks(o, depot);
            if (!(t.Stock.PerStep > 0)) return L("RefuelNoStep", ResTitle(resource), ResTitle(t.Stream));
            // NaN: the target as it is (gathered just now — a pour of «what was left» would raise it by what came since the last tick)
            double target = double.IsNaN(pour) ? (t.Refuelling ? t.Stock.Need : t.Capacity) : RosterRules.Target(t.Stock.Got, t.Capacity, pour);
            if (!(target > t.Stock.Got + RosterRules.Eps)) return L("TankFull", ResTitle(resource));
            var stream = depot.GetResources()?.FirstOrDefault(x => x.ResourceName == t.Stream);
            int free = Math.Max(0, stream?.Available ?? 0);
            int own = Math.Max(0, t.Stock.Flow);
            if (free + own <= 0)
                return L("RefuelNoFlow", ResTitle(t.Stream), TankAmount(t, target - t.Stock.Got), ResTitle(resource));
            double wasNeed = t.Stock.Need;
            t.Stock.Need = target;
            int delta = YardStockRules.Change(t.Stock, Math.Max(1, steps), free, out int flow);
            if (delta > 0 && depot.NegotiateConsumer(new Dictionary<string, int>(StringComparer.Ordinal) { [t.Stream] = delta }) is FailedNegotiationResult)
            {
                t.Stock.Need = wasNeed;
                return L("FlowShort", ResTitle(t.Stream), StreamAmount(t, free));
            }
            if (delta < 0)
                Brigades.Release(new Dictionary<string, int>(StringComparer.Ordinal) { [t.Stream] = -delta }, o.Body + ":" + o.Biome,
                    "yard roster «" + o.Name + "»", depot);
            int was = t.Stock.Flow;
            t.Stock.Flow = flow;
            t.Stock.FlowUT = Now;
            Debug.Log($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome}: refuels {resource} up to {target:0.###} of {t.Capacity:0.###} units " +
                      $"(in {t.Stock.Got:0.###}) from {t.Stream}: reserve {was} -> {flow} steps a day (asked {steps}, free was {free}), " +
                      $"{t.Stock.PerStep:0.######} units a step");
            return null;
        }

        /// <summary>РС23: the refuelling of <paramref name="resource"/> stops — what was filled stays, the reserve goes back.</summary>
        public static string StopRefuel(string id, string resource)
        {
            var o = Roster(id, out string why);
            if (o == null) return why;
            if (string.IsNullOrEmpty(resource) || !o.Tanks.TryGetValue(resource, out var t))
                return L("NoTank", ResTitle(resource), o.Name);
            var depot = DepotOf(o);
            if (depot != null) GatherTanks(o, depot);
            t.Stock.Need = t.Stock.Got;
            EndTankReserve(o, t, depot);
            Debug.Log($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome}: the refuelling of {resource} stopped at {t.Stock.Got:0.###} units");
            return null;
        }

        /// <summary>
        /// «Авто» of the refuelling (РС23, РС38: the same as the materials', no brigades): the steps a day each refuelled resource
        /// would get to pour <paramref name="pour"/> units (by resource; a resource not given — what is still empty) — the slowest
        /// all its free flow, the others a margin faster. Nothing is set. Null with <paramref name="why"/>.
        /// </summary>
        public static AutoResult RefuelAuto(string id, IDictionary<string, double> pour, out string why)
        {
            var o = Roster(id, out why);
            if (o == null) return null;
            var depot = DepotOf(o);
            if (depot == null)
            {
                why = Messenger.MISSING_DEPOT_MESSAGE;
                return null;
            }
            double margin = YardParts.Table?.AutoMargin ?? double.NaN;
            if (!(margin >= 0))
            {
                why = L("RefuseNoTables");
                return null;
            }
            GatherTanks(o, depot);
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
        internal static void GatherTanks(YardOrder o, IDepot depot)
        {
            Prepare(o);
            double now = Now;
            bool before = o.Tanks.Values.Any(t => t.Refuelling);
            foreach (var t in o.Tanks.Values)
            {
                var s = t.Stock;
                if (s.Flow > 0 && !s.In && s.PerStep > 0)
                {
                    double days = DaySeconds > 0 && s.FlowUT >= 0 && s.FlowUT <= now ? (now - s.FlowUT) / DaySeconds : 0;
                    s.Got = YardStockRules.Gather(s.Got, s.Need, s.Flow, s.PerStep, days);
                    s.FlowUT = now;
                }
                else if (s.Flow > 0 && !(s.PerStep > 0))
                    SayOnce("tankstep " + o.Id + t.Resource, $"[Homestead] yard: «{o.Name}»: no depot step of {t.Stream} — {t.Resource} does not fill");
                if (s.In && s.Flow > 0)
                {
                    s.Got = s.Need;
                    int flow = s.Flow;
                    try
                    {
                        EndTankReserve(o, t, depot);
                        Debug.Log($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome}: {t.Resource} filled to {s.Got:0.###} of {t.Capacity:0.###} " +
                                  $"units — its reserve of {flow} steps a day of {t.Stream} ended");
                    }
                    catch (Exception e)
                    {
                        // tried again every second while the reserve is held: said once
                        SayOnce("tankend " + o.Id + t.Resource, $"[Homestead] yard: «{o.Name}»: {t.Resource} filled, but its reserve of {flow} steps " +
                                                                 $"a day of {t.Stream} not given back (tried again every second): {e}");
                    }
                }
            }
            if (before && !o.Tanks.Values.Any(t => t.Refuelling))
                Messenger.DisplayMessage(L("RefuelDone", o.Body + ":" + o.Biome, o.Name));
        }

        /// <summary>A tank's reserve back to its stream (or kept to give back when the depot is there).</summary>
        static void EndTankReserve(YardOrder o, YardTank t, IDepot depot)
        {
            if (t.Stock.Flow <= 0) return;
            var booked = new Dictionary<string, int>(StringComparer.Ordinal) { [t.Stream] = t.Stock.Flow };
            if (depot != null)
                Brigades.Release(booked, o.Body + ":" + o.Biome, "yard roster «" + o.Name + "»", depot);
            else if (ConstructionScenario.IsLoaded)
            {
                ConstructionScenario.AddPendingRelease(o.Body, o.Biome, booked);
                Debug.LogError($"[Homestead] yard: no depot {o.Body}:{o.Biome} now — the refuelling reserve of «{o.Name}» ({t.Stock.Flow} steps a " +
                               $"day of {t.Stream}) kept to give back when the depot is there");
            }
            else
                Debug.LogError($"[Homestead] yard: no depot {o.Body}:{o.Biome} and no construction scenario now — the refuelling reserve of " +
                               $"«{o.Name}» ({t.Stock.Flow} steps a day of {t.Stream}) is NOT given back (the stream's outgoing keeps it)");
            t.Stock.Flow = 0;
        }

        /// <summary>All the ship's refuelling reserves back (a scrap; a launch, 7-6д).</summary>
        internal static void EndTankReserves(YardOrder o)
        {
            if (o.Tanks.Values.All(t => t.Stock.Flow <= 0)) return;
            var depot = DepotOf(o);
            foreach (var t in o.Tanks.Values)
                try
                {
                    EndTankReserve(o, t, depot);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome}: the refuelling reserve of {t.Stock.Flow} steps a day of " +
                                   $"{t.Stream} not given back: {e}");
                }
        }

        /// <summary>Б18 for a ship in the roster: its refuelling reserves are in its depot's streams (else KSP.log says so).</summary>
        static void CheckTanks(YardOrder o, IDepot depot)
        {
            var streams = depot.GetResources();
            foreach (var kv in o.RefuelReserved())
            {
                var s = streams.FirstOrDefault(x => x.ResourceName == kv.Key);
                if (s == null || s.Outgoing < kv.Value)
                    Debug.LogError($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome} refuels with {kv.Value} steps a day of {kv.Key}, " +
                                   $"but the stream's outgoing is {(s == null ? "none (no stream)" : s.Outgoing.ToString())} — the save's sums differ");
            }
        }

        /// <summary>«1,20 кг» / «959 ед.» — an amount of a tank in its measure: kg for Nitrogen (the cabin's nitrogen is counted by
        /// mass, РС22 д), units otherwise.</summary>
        internal static string TankAmount(YardTank t, double units)
        {
            if (t.Resource == ResourceClass.Nitrogen && t.DensityT > 0)
                return L("Kg", NumberFormat.Number(Math.Max(0, units) * t.DensityT * 1000, units * t.DensityT * 1000 < 10 ? 3 : 1, Ru) ?? "0");
            return L("Units", Num3(units));
        }

        /// <summary>The stream's steps a day in the tank's measure («0,8 кг» of the cabin's nitrogen for its LqdNitrogen).</summary>
        static string StreamAmount(YardTank t, int steps) => TankAmount(t, Math.Max(0, steps) * t.Stock.PerStep);

        // ------------------------------------------------------------------ crew (РС17)

        /// <summary>РС17: who the list of the ship may offer — the node's guests without a ticket.</summary>
        public static List<string> CrewOffered(YardOrder o)
        {
            var guests = Guests.At(o.Body, o.Biome).Select(g => g.Name).ToList();
            var ticket = new HashSet<string>(guests.Where(g => Tickets.Of(g) != null), StringComparer.Ordinal);
            return CrewList.Offered(guests, ticket);
        }

        /// <summary>РС20 now: the listed kerbals who could not board (not a guest of the node, or holding a ticket), with why.</summary>
        public static List<KeyValuePair<string, CrewMissing>> CrewMissingNow(YardOrder o)
        {
            var guests = new HashSet<string>(Guests.At(o.Body, o.Biome).Select(g => g.Name), StringComparer.Ordinal);
            var ticket = new HashSet<string>(o.Crew.Where(k => Tickets.Of(k) != null), StringComparer.Ordinal);
            return CrewList.Missing(o.Crew, guests, ticket);
        }

        /// <summary>
        /// РС17: the ship's crew list set to <paramref name="names"/> — only the node's guests without a ticket, no more than the
        /// craft's seats (the rest refused by name). Null — done; else why not (nothing changed).
        /// </summary>
        public static string SetCrew(string id, IList<string> names)
        {
            var o = Roster(id, out string why);
            if (o == null) return why;
            var offered = new HashSet<string>(CrewOffered(o), StringComparer.Ordinal);
            var asked = (names ?? new List<string>()).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
            var not = asked.Where(n => !offered.Contains(n) && !o.Crew.Contains(n)).ToList();
            if (not.Count > 0) return L("CrewNotGuest", string.Join(", ", not.ToArray()), o.Body + ":" + o.Biome);
            int seats = o.Facts?.Seats ?? 0;
            if (asked.Count > seats) return L("CrewSeats", o.Name, seats);
            var list = CrewList.Clean(asked, seats);
            o.Crew.Clear();
            o.Crew.AddRange(list);
            Debug.Log($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome}: crew list [{string.Join(", ", list.ToArray())}] of {seats} seats");
            return null;
        }

        // ------------------------------------------------------------------ warnings (РС14)

        /// <summary>The window's warnings of a ship in the roster, as the player reads them.</summary>
        public static List<string> WarningTexts(YardOrder o)
        {
            Prepare(o);
            var f = o.Facts;
            var lines = new List<string>();
            var warnings = RosterRules.Warnings(o.Tanks.Values, f.Seats, o.Crew.Count, f.Probe, YardTanks.NuclearCapacity(f), YardTanks.LifeSupport);
            // with a crew listed the named empty tanks say it better than «no life support»
            if (warnings.Contains(RosterWarning.CrewShort)) warnings.Remove(RosterWarning.NoLifeSupport);
            foreach (var w in warnings)
                switch (w)
                {
                    case RosterWarning.EmptyTanks:
                        lines.Add(L("WarnEmpty", string.Join(", ", RosterRules.EmptyTanks(o.Tanks.Values).Select(ResTitle).ToArray())));
                        break;
                    case RosterWarning.NoLifeSupport: lines.Add(L("WarnNoLifeSupport")); break;
                    case RosterWarning.CrewShort:
                        lines.Add(L("WarnCrewShort", string.Join(", ", RosterRules.EmptyLifeSupport(o.Tanks.Values, YardTanks.LifeSupport).Select(ResTitle).ToArray())));
                        break;
                    case RosterWarning.ReactorEmpty: lines.Add(L("WarnReactor")); break;
                    case RosterWarning.Uncontrolled: lines.Add(L("WarnUncontrolled")); break;
                }
            return lines;
        }

        // ------------------------------------------------------------------ scrap (РС25)

        /// <summary>
        /// РС25: a ship in the roster scrapped — 100 % of what its order paid back (its copies' «paid», the items' too, and its
        /// Shielding and Ablator; never today's price), its refuelling reserves back; the materials and what was filled are lost, the
        /// crew list goes with the record. A built container that did not fall on the warehouse (Drop failed) is scrapped the same
        /// way: its money is not lost. Null — done; else why not (nothing changed).
        /// </summary>
        public static string Scrap(string id)
        {
            var o = Roster(id, out string why, true);
            if (o == null) return why;
            var sc = YardScenario.Instance;
            var fin = FinanceScenario.Instance;
            // the construction scenario keeps a reserve to give back when the depot is not there: without it the money would come
            // back and the reserve stay in the stream for ever
            if (fin == null || !ConstructionScenario.IsLoaded) return L("NotReady");
            if (!fin.YardRefund(o.Price, o.Name)) return L("NoFunds");
            // the money is back: whatever fails after must not leave the ship to be scrapped again
            sc.Remove(o);
            EndTankReserves(o);
            Debug.Log($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome} scrapped from the roster — {o.Price:F2} given back; filled lost: " +
                      string.Join(", ", o.Tanks.Values.Where(t => t.Stock.Got > 0).Select(t => $"{t.Resource} {t.Stock.Got:0.###}").ToArray()));
            return null;
        }

        /// <summary>The question before «Разобрать»: what comes back, what is lost.</summary>
        public static string ScrapText(YardOrder o) => L("ScrapText", o.Name, o.Body + ":" + o.Biome, NumberFormat.Number(o.Price, 0, Ru));

        // ------------------------------------------------------------------ launch (Y-9, Y-10, Y-11; РС20, РС21, РС26–РС29)

        /// <summary>
        /// РС26: the ship goes out, once — its vessel appears on the circular equatorial orbit of the node's anchor (at the point of
        /// РС27), with its listed guests aboard (РС21: they sit, their bookings go, their health as at any leaving, not «rescued»
        /// for Kerbalism), its tanks by РС22 and what was filled until now; its copies and items counted for experience now and
        /// marked flown (Y-11); no launch fee (РС29). The record leaves the roster, its refuelling reserves end. All or nothing
        /// (РС28): a failure leaves the record, the guests, their bookings and the experience as they were. Null — launched; else
        /// why not.
        /// </summary>
        public static string Launch(string id) => Launch(id, out _);

        internal static string Launch(string id, out ProtoVessel made)
        {
            made = null;
            var o = Roster(id, out string why);
            if (o == null) return why;
            var scene = HighLogic.LoadedScene;
            if (scene != GameScenes.SPACECENTER && scene != GameScenes.TRACKSTATION && scene != GameScenes.FLIGHT) return L("LaunchScene");
            // the experience needs the finances; a reserve the depot is not there to take back — the construction scenario
            if (YardScenario.Instance == null || FinanceScenario.Instance == null || !ConstructionScenario.IsLoaded
                || (o.Crew.Count > 0 && !PassengersScenario.IsLoaded))
            {
                Debug.LogError($"[Homestead] yard: «{o.Name}» not launched — a scenario is not loaded: yard {YardScenario.Instance != null}, " +
                               $"finance {FinanceScenario.Instance != null}, construction {ConstructionScenario.IsLoaded}, passengers " +
                               $"{PassengersScenario.IsLoaded} (needed with a crew)");
                return L("NotReady");
            }
            string node = o.Body + ":" + o.Biome;
            var missing = CrewMissingNow(o);
            if (missing.Count > 0)
                return L("LaunchCrewMissing", o.Name, string.Join("; ", missing.Select(kv =>
                    L(kv.Value == CrewMissing.Ticket ? "LaunchTicket" : "LaunchNotGuest", kv.Key)).ToArray()));
            var depot = DepotOf(o) as Depot;
            var body = FlightGlobals.GetBodyByName(o.Body);
            if (depot == null || body == null)
            {
                Debug.LogError($"[Homestead] yard: «{o.Name}» not launched — " + (body == null ? $"no body {o.Body} in the game" : $"no depot {node}"));
                return L("LaunchNoNode", o.Name, node);
            }
            double radius = depot.AnchorRadius;
            if (!(radius > 0)) return L("LaunchNoAnchor", o.Name, node);
            if (o.Craft == null) return L("LaunchFailed", o.Name, "no snapshot");
            var lost = o.Craft.GetNodes("PART").Where(pn => YardTanks.Info(pn) == null)
                .Select(YardTanks.PartName).Distinct().ToList();
            if (lost.Count > 0) return L("LaunchPartsMissing", o.Name, string.Join(", ", lost.ToArray()));
            double now = Now;
            double? point = YardSpawner.PickPoint(body, radius, now, out double nearest, out int crossing);
            if (point == null)
                return L("LaunchNoPoint", o.Name, node, NumberFormat.Number(YardSpawner.MinDistance / 1000, 1, Ru));

            // the crew: each a guest of the node (checked above), Available as a guest is
            var roster = HighLogic.CurrentGame.CrewRoster;
            var going = new List<KeyValuePair<Guest, ProtoCrewMember>>();
            foreach (var n in o.Crew)
            {
                var g = Guests.Of(n);
                var k = roster[n];
                if (g == null || k == null || k.rosterStatus != ProtoCrewMember.RosterStatus.Available)
                {
                    // a record left of a kerbal seated or lost by another way: the load of the save drops it (Guests.CheckAll)
                    Debug.LogWarning($"[Homestead] yard: «{o.Name}» not launched — {n} is " + (g == null ? "no guest" :
                                     k == null ? "a guest not in the roster" : $"a guest {k.rosterStatus}, not Available"));
                    return L("LaunchCrewMissing", o.Name, L("LaunchNotGuest", n));
                }
                going.Add(new KeyValuePair<Guest, ProtoCrewMember>(g, k));
            }

            // what was filled until now goes aboard (the clock may not have counted the last second)
            try
            {
                if (o.Tanks.Values.Any(t => t.Refuelling)) GatherTanks(o, depot);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard: «{o.Name}»: the refuelling not counted up to the launch — what was counted goes aboard: {e}");
            }
            // the share filled of the craft's own refuelled tanks (YardTanks.Refuelled): a saved tank the craft no longer refuels
            // keeps a capacity of what it held (Prepare) — its share would fill all the craft's tanks of it; such stays out (empty)
            var refuelled = YardTanks.Refuelled(o.Facts);
            var filled = o.Tanks.Values.Where(t => t.Stock.Got > 0 && refuelled.TryGetValue(t.Resource, out var r) && r.Capacity > RosterRules.Eps)
                .ToDictionary(t => t.Resource, t => Math.Min(1, t.Stock.Got / refuelled[t.Resource].Capacity), StringComparer.Ordinal);
            foreach (var t in o.Tanks.Values.Where(t => t.Stock.Got > 0 && !filled.ContainsKey(t.Resource)))
                Debug.LogWarning($"[Homestead] yard: «{o.Name}»: {t.Stock.Got:0.###} of {t.Resource} filled, but the craft no longer refuels " +
                                 "it (the hoppers' or the nuclear list changed) — its tanks go out as РС22 says, empty");

            // Y-10: their health before the vessel is made (Kerbalism must not take them as rescued). A copy kept at entering that
            // cannot be put back refuses the launch now, nothing changed: leaving drops the guest's record, the copy with it
            var health = new List<string>();
            foreach (var kv in going)
            {
                bool back = Guests.HealthAtLeaving(kv.Key, out bool rested, out bool kept);
                if (!back && kept && KerbalismHealth.Present)
                    return L("LaunchHealth", o.Name, kv.Value.displayName);
                health.Add($"{kv.Value.name} {(!back ? "health not put back" : rested ? "health reset (rested)" : kept ? "health as kept" : "health as Kerbalism has it")}");
            }
            var tally = new Ships.ShipCopies.PieceTally();
            ProtoVessel pv = null;
            try
            {
                // off the node's assignment and Assigned — the vessel's load seats them (a kerbal not Assigned is «found inside a part»)
                foreach (var kv in going)
                {
                    Routes.RouteCrew.OffAssignment(kv.Value);
                    kv.Value.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
                }
                pv = YardSpawner.Spawn(o.Craft, o.Name, body, radius, point.Value, going.Select(kv => kv.Value).ToList(), filled, tally);
                var seated = pv.GetVesselCrew();
                var left = going.Where(kv => !seated.Contains(kv.Value)).Select(kv => kv.Value.name).ToList();
                if (left.Count > 0)
                    throw new InvalidOperationException($"the vessel's load did not seat {string.Join(", ", left.ToArray())}");
            }
            catch (Exception e)
            {
                if (pv == null || YardSpawner.TakeOut(pv.vesselRef, pv.vesselID))
                {
                    foreach (var kv in going) Unseat(kv.Value);
                    Debug.LogError($"[Homestead] yard: «{o.Name}» at {node} not launched — it stays in the roster, its crew guests of the node: {e}");
                    return L("LaunchFailed", o.Name, e.Message);
                }
                // the vessel is in the game and cannot be taken out: the launch counts as done — else a second press would make a
                // second ship with the same kerbals; who it did not seat stays a guest
                var seated = pv.GetVesselCrew();
                foreach (var kv in going.Where(kv => !seated.Contains(kv.Value))) Unseat(kv.Value);
                going = going.Where(kv => seated.Contains(kv.Value)).ToList();
                Debug.LogError($"[Homestead] yard: «{o.Name}» at {node}: its vessel {pv.vesselID:N} failed after it was made and could not be taken " +
                               $"out — counted as launched with [{string.Join(", ", going.Select(kv => kv.Value.name).ToArray())}]: {e}");
            }

            // made: from here on only what the record, the guests and the experience need — a failure is said, the vessel stays
            made = pv;
            YardScenario.Instance.Remove(o);
            EndTankReserves(o);
            foreach (var kv in going)
                try
                {
                    // the vessel's load may have made Kerbalism's data anew: not «rescued» all the same
                    if (KerbalismHealth.Present) KerbalismHealth.Restore(kv.Value.name, null, false);
                    Guests.LeftAboard(kv.Key, o.Name);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] yard: «{o.Name}» launched with {kv.Value.name} aboard, but his guest's record or booking not ended: {e}");
                }
            try
            {
                if (tally.Pieces.Count > 0)
                {
                    FinanceScenario.Instance.AddPieces(tally.Pieces);
                    FinanceLog.Info($"experience: the ship «{o.Name}» launched from the yard {node}: +{tally.Total:0.###} pieces of " +
                                    $"{tally.Pieces.Count} parts from {tally.Copies} copies");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard: «{o.Name}» launched, but its experience ({tally.Total:0.###} pieces) not counted: {e}");
            }
            string crew = going.Count > 0 ? string.Join(", ", going.Select(kv => kv.Value.displayName).ToArray()) : L("LaunchNoCrew");
            double altKm = (radius - body.Radius) / 1000;
            Debug.Log($"[Homestead] yard: «{o.Name}» launched from {node} as vessel {pv.vesselID:N}: circle r {radius:F0} m (alt {altKm:F1} km), mean " +
                      $"anomaly {point.Value * 180 / Math.PI:F0}°, {crossing} vessels crossing the band, nearest " +
                      $"{(double.IsInfinity(nearest) ? "none" : nearest.ToString("F0") + " m")}; {pv.protoPartSnapshots.Count} parts; crew " +
                      $"[{string.Join("; ", health.ToArray())}]; filled {string.Join(", ", filled.Select(kv => $"{kv.Key} {kv.Value:P1}").ToArray())}; " +
                      $"experience {tally.Total:0.###} pieces; paid {o.Price:F2} stays paid");
            Messenger.DisplayMessage(L("Launched", node, o.Name, NumberFormat.Number(altKm, 0, Ru), crew));
            try
            {
                Routes.FleetVesselsRemoval.RefreshScene();
                if (!HighLogic.LoadedSceneIsFlight)
                    GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] yard: after the launch of «{o.Name}» the scene's list or the save not refreshed: {e.Message}");
            }
            return null;
        }

        /// <summary>A kerbal set aboard for a launch that did not happen: a guest of the node again (Available, on its assignment),
        /// no seat of the vessel taken out.</summary>
        static void Unseat(ProtoCrewMember k)
        {
            k.seat = null;
            k.seatIdx = -1;
            Routes.RouteCrew.OnAssignment(k);
        }

        /// <summary>The question before «Запустить»: where the ship appears, who goes, what is still going on.</summary>
        public static string LaunchText(YardOrder o)
        {
            IDepot depot = DepotOf(o);
            var body = FlightGlobals.GetBodyByName(o.Body);
            double r = (depot as Depot)?.AnchorRadius ?? 0;
            string alt = body != null && r > 0 ? NumberFormat.Number((r - body.Radius) / 1000, 0, Ru) : "?";
            var roster = HighLogic.CurrentGame?.CrewRoster;
            string crew = o.Crew.Count > 0 ? string.Join(", ", o.Crew.Select(n => roster?[n]?.displayName ?? n).ToArray()) : L("LaunchNoCrew");
            var text = new StringBuilder(L("LaunchText", o.Name, o.Body + ":" + o.Biome, alt, crew));
            if (o.Tanks.Values.Any(t => t.Refuelling)) text.Append("\n\n").Append(L("LaunchRefuelling"));
            var w = WarningTexts(o);
            if (w.Count > 0) text.Append("\n\n").Append(string.Join("\n", w.Select(x => "- " + x).ToArray()));
            return text.ToString();
        }

        // ------------------------------------------------------------------ container (Y-12, РС30–РС32)

        /// <summary>
        /// РС31: a built container falls on its node's warehouse with everything in it — its part as a snapshot of the game (the
        /// craft's modules and items, РС22 for the resources), «flown» (Е1: it never stood on Kerbin's ground), its copies and items
        /// counted for experience now (ФН33, ФН68); the order leaves the yard: its money is not given back any more (РС32). False —
        /// not dropped (KSP.log says why; the first time a message too — the window's «Разобрать» gives its money back): the order
        /// stays built and is tried again by Tick every <see cref="DropRetrySeconds"/>.
        /// </summary>
        internal static bool Drop(YardOrder o)
        {
            var sc = YardScenario.Instance;
            // no finance scenario — wait: its copies would be marked flown without their experience
            if (sc == null || !ConstructionScenario.IsLoaded || FinanceScenario.Instance == null) return false;
            var pn = o.Craft?.GetNodes("PART").FirstOrDefault();
            ConfigNode node;
            var tally = new Ships.ShipCopies.PieceTally();
            try
            {
                node = PlaceNode(pn);
                YardTanks.Empty(node, out _, out _);
                Ships.ShipCopies.MarkFlown(node, tally);
            }
            catch (Exception e)
            {
                DropFailed(o, e.ToString());
                return false;
            }
            var place = ConstructionScenario.Add(o.Body, o.Biome, node, 1, true, L("FromYard"));
            if (place == null)
            {
                DropFailed(o, "no construction scenario");
                return false;
            }
            sc.Remove(o);
            // the place is there and the order gone: what fails now is only said
            try
            {
                if (tally.Pieces.Count > 0)
                {
                    FinanceScenario.Instance.AddPieces(tally.Pieces);
                    FinanceLog.Info($"experience: the container «{o.Name}» of the yard {o.Body}:{o.Biome}: +{tally.Total:0.###} pieces of " +
                                    $"{tally.Pieces.Count} parts from {tally.Copies} copies");
                }
                Debug.Log($"[Homestead] yard: the container «{o.Name}» at {o.Body}:{o.Biome} fell on the warehouse as place {place.Id} " +
                          $"({place.PartName}), flown; its order (paid {o.Price:F2}) is gone");
                Messenger.DisplayMessage(L("ContainerDropped", o.Body + ":" + o.Biome, o.Name));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard: the container «{o.Name}» is on the warehouse of {o.Body}:{o.Biome} (place {place.Id}), but its " +
                               $"experience ({tally.Total:0.###} pieces) or message failed: {e}");
            }
            return true;
        }

        /// <summary>How often a built container that did not fall on the warehouse is tried again, s of real time.</summary>
        internal const float DropRetrySeconds = 30f;

        static void DropFailed(YardOrder o, string why)
        {
            if (!_said.Contains("drop " + o.Id))
                Messenger.DisplayMessage(L("ContainerStuck", o.Body + ":" + o.Biome, o.Name));
            SayOnce("drop " + o.Id, $"[Homestead] yard: the container «{o.Name}» at {o.Body}:{o.Biome} not put on the warehouse (tried again every " +
                                     $"{DropRetrySeconds:0} s, logged once; «Разобрать» gives back {o.Price:F2}): {why}");
        }

        /// <summary>
        /// A part of a craft (a PART node of a craft file: «part = name_id», its MODULE and RESOURCE nodes) as a snapshot of the game
        /// for the warehouse: the prefab's snapshot with the craft's own module nodes in place of the prefab's of the same name
        /// (the k-th of a name for the k-th; its inventory, its record of what was paid, its variant) and the craft's resources.
        /// </summary>
        internal static ConfigNode PlaceNode(ConfigNode craftPart)
        {
            var info = craftPart == null ? null : YardTanks.Info(craftPart);
            if (info?.partPrefab == null) throw new InvalidOperationException($"no part «{craftPart?.GetValue("part")}» in the game");
            var node = new ConfigNode("PART");
            new ProtoPartSnapshot(info.partPrefab, null).Save(node);
            var craftModules = craftPart.GetNodes("MODULE");
            var used = new HashSet<int>();
            var mine = node.GetNodes("MODULE");
            node.RemoveNodes("MODULE");
            var resources = node.GetNodes("RESOURCE");
            node.RemoveNodes("RESOURCE");
            foreach (var m in mine)
            {
                string name = m.GetValue("name");
                int at = -1;
                for (int i = 0; i < craftModules.Length; i++)
                    if (!used.Contains(i) && craftModules[i].GetValue("name") == name)
                    {
                        at = i;
                        break;
                    }
                if (at >= 0)
                {
                    used.Add(at);
                    node.AddNode(craftModules[at].CreateCopy());
                }
                else
                    node.AddNode(m);
            }
            var craftResources = craftPart.GetNodes("RESOURCE");
            foreach (var r in craftResources.Length > 0 ? craftResources.Select(r => r.CreateCopy()).ToArray() : resources)
                node.AddNode(r);
            // the modules' cost and mass as the craft saved them (its items with their resources: ModuleInventoryPart counts them so);
            // the markup of experience the record added in the editor is not a snapshot's (outside the editor it adds nothing:
            // Homestead_PartRecord.markup), else the warehouse and the experience would see the container dearer than it is
            var record = node.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == Ships.ShipCopies.ModuleName);
            double markup = Num(record?.GetValue("markup"));
            double modCost = Num(craftPart.GetValue("modCost")) - markup, modMass = Num(craftPart.GetValue("modMass"));
            node.SetValue("modCost", modCost.ToString("R", System.Globalization.CultureInfo.InvariantCulture), true);
            node.SetValue("modMass", modMass.ToString("R", System.Globalization.CultureInfo.InvariantCulture), true);
            node.SetValue("mass", (info.partPrefab.mass + modMass).ToString("R", System.Globalization.CultureInfo.InvariantCulture), true);
            record?.SetValue("markup", "0", true);
            return node;
        }

        static double Num(string text) =>
            double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) &&
            !double.IsNaN(v) && !double.IsInfinity(v) ? v : 0;

        /// <summary>РС32: the warning before a container is placed — built, it falls on the warehouse and its money does not come
        /// back; null — the craft is no container.</summary>
        public static string ContainerNote(ConfigNode craft) => YardTanks.Of(craft).IsContainer ? L("ContainerNote") : null;

        // ------------------------------------------------------------------ messages (РС14, РС47)

        /// <summary>«корабль готов» (РС14) and the routes that still carry to the node (РС47: the fee goes by the cargo assigned).</summary>
        static string BuiltText(YardOrder o)
        {
            string text = L("BuiltRoster", o.Body + ":" + o.Biome, o.Name);
            try
            {
                var reg = Routes.Fleets.Registry;
                if (reg != null)
                {
                    reg.IntoNode(o.Body, o.Biome, out double kg, out double fees);
                    if (kg > 0)
                        text += "\n" + L("BuiltRoutes", NumberFormat.Number(kg / 1000, kg < 10000 ? 2 : 1, Ru),
                            NumberFormat.Number(fees, 0, Ru));
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard: the routes into {o.Body}:{o.Biome} not counted for the message of «{o.Name}»: {e}");
            }
            return text;
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Yard.YardOrders)

        /// <summary>Test (MCP, god mode, mcp_* saves): the order's materials all gathered and its work done now — built through the
        /// queue's own path (the work finished, YardOrders.Built).</summary>
        public static string McpFinish(string id)
        {
            var o = YardScenario.Instance?.Find(id);
            if (o == null) return "no order " + id;
            if (o.Built) return "built already";
            foreach (var s in o.Stocks.Values)
                s.Got = s.Need;
            var job = JobOf(o);
            if (job == null) return "no work in the queue";
            Construction.Jobs.McpFinishYard(job);
            return McpRoster(id);
        }

        /// <summary>Test (MCP): a ship of the roster — its tanks, crew, warnings, facts.</summary>
        public static string McpRoster(string id)
        {
            var o = YardScenario.Instance?.Find(id);
            if (o == null) return "no order " + id + " (scrapped, dropped or never there)";
            if (!o.Built) return $"«{o.Name}» still in the queue";
            Prepare(o);
            var f = o.Facts;
            var sb = new StringBuilder();
            sb.Append($"«{o.Name}» at {o.Body}:{o.Biome}: container {o.Container}, parts {f.Parts}, seats {f.Seats}, probe {f.Probe}, " +
                      $"command {f.Command}, price {o.Price:F2}, nuclear {YardTanks.NuclearCapacity(f):0.###}; crew [{string.Join(", ", o.Crew.ToArray())}], " +
                      $"offered [{string.Join(", ", CrewOffered(o).ToArray())}], missing [{string.Join(", ", CrewMissingNow(o).Select(kv => kv.Key + " " + kv.Value).ToArray())}]");
            foreach (var t in o.Tanks.Values)
                sb.Append($"\n  {t.Resource} from {t.Stream}: {t.Stock.Got:0.######}/{t.Capacity:0.######} units, target {t.Stock.Need:0.######}, " +
                          $"flow {t.Stock.Flow}@{t.Stock.FlowUT:0}, {t.Stock.PerStep:0.#########} units a step, density {t.DensityT:0.#########}; " +
                          $"{TankAmount(t, t.Stock.Got)}");
            foreach (var w in WarningTexts(o))
                sb.Append("\n  ! " + w);
            sb.Append("\n  all capacities: " + string.Join(", ", f.Capacity.Select(kv => $"{kv.Key} {kv.Value:0.###} ({YardTanks.ClassOf(kv.Key)})").ToArray()));
            return sb.ToString();
        }

        public static string McpRefuel(string id, string resource, double pour, int steps) => (Refuel(id, resource, pour, steps) ?? "ok") + "\n" + McpRoster(id);

        public static string McpStopRefuel(string id, string resource) => (StopRefuel(id, resource) ?? "ok") + "\n" + McpRoster(id);

        /// <summary>Test (MCP): what «Авто» of the refuelling would put into the fields (everything still empty poured).</summary>
        public static string McpRefuelAuto(string id)
        {
            var a = RefuelAuto(id, null, out string why);
            return a == null ? "none: " + why : $"bottleneck {a.Bottleneck ?? "-"} {a.Days:0.###} days; noFlow {a.NoFlow ?? "-"}; flows [" +
                                                string.Join(", ", a.FlowSteps.Select(kv => $"{kv.Key} {kv.Value}").ToArray()) + "]";
        }

        /// <summary>Test (MCP): the crew list set to «Jebediah Kerman,Bill Kerman» (empty — none).</summary>
        public static string McpCrew(string id, string names) =>
            (SetCrew(id, (names ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(n => n.Trim()).ToList()) ?? "ok") + "\n" + McpRoster(id);

        public static string McpScrap(string id)
        {
            double before = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            string why = Scrap(id);
            double after = Funding.Instance != null ? Funding.Instance.Funds : double.NaN;
            return why != null ? "refused: " + why : $"scrapped, funds {before:F2} -> {after:F2}";
        }

        /// <summary>Test (MCP): «Запустить» of a ship of the roster — «launched as …» with the vessel's orbit and crew, or the refusal.</summary>
        public static string McpLaunch(string id)
        {
            string why = Launch(id, out var pv);
            return why != null ? "refused: " + why : "launched as " + McpVessel(pv);
        }

        /// <summary>Test (MCP, god mode, mcp_* saves; РТ1): any craft file made a vessel on the node's circle as a launch makes it —
        /// no order, no crew, the tanks by РС22 with nothing filled, experience not counted. «made …» or why not.</summary>
        public static string McpSpawnFile(string path, string body, string biome)
        {
            string full = System.IO.Path.IsPathRooted(path) ? path : System.IO.Path.Combine(KSPUtil.ApplicationRootPath, path);
            if (!System.IO.File.Exists(full)) return $"no file {full}";
            var craft = ConfigNode.Load(full);
            IDepot depot = null;
            Routes.Fleets.Registry?.TryGetDepot(body, biome, out depot);
            var b = FlightGlobals.GetBodyByName(body);
            double r = (depot as Depot)?.AnchorRadius ?? 0;
            if (b == null || !(r > 0)) return $"no node with an anchor at {body}:{biome}";
            var lost = craft.GetNodes("PART").Where(pn => YardTanks.Info(pn) == null).Select(YardTanks.PartName).Distinct().ToList();
            if (lost.Count > 0) return "parts not in the game: " + string.Join(", ", lost.ToArray());
            double? point = YardSpawner.PickPoint(b, r, Now, out double nearest, out int crossing);
            if (point == null) return $"no point: nearest {nearest:F0} m, {crossing} vessels crossing";
            try
            {
                var pv = YardSpawner.Spawn(craft, craft.GetValue("ship") ?? "yard test", b, r, point.Value, null, null, new Ships.ShipCopies.PieceTally());
                Routes.FleetVesselsRemoval.RefreshScene();
                return $"made {McpVessel(pv)}; point {point.Value * 180 / Math.PI:F0}°, nearest {nearest:F0} m, {crossing} crossing";
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] yard: MCP test: {full} not made: {e}");
                return "failed: " + e.Message;
            }
        }

        /// <summary>Test (MCP, god mode, mcp_* saves — a node with guests and no yard module): a craft file put straight into the
        /// node's roster as a built ship (no module, no materials, nothing paid). Its id, or why not.</summary>
        public static string McpRosterFile(string path, string body, string biome)
        {
            string full = System.IO.Path.IsPathRooted(path) ? path : System.IO.Path.Combine(KSPUtil.ApplicationRootPath, path);
            if (!System.IO.File.Exists(full)) return $"no file {full}";
            var sc = YardScenario.Instance;
            if (sc == null) return "no yard scenario";
            var craft = ConfigNode.Load(full);
            var o = new YardOrder
            {
                Id = Guid.NewGuid().ToString("N"), Body = body, Biome = biome, Name = craft.GetValue("ship") ?? "yard test",
                Placed = Now, BuiltUT = Now, Craft = craft, Parts = craft.GetNodes("PART").Length,
            };
            sc.Add(o);
            Prepare(o);
            Debug.Log($"[Homestead] yard: MCP test: «{o.Name}» put into the roster of {body}:{biome} as {o.Id} (nothing paid)");
            return o.Id;
        }

        static string McpVessel(ProtoVessel pv)
        {
            if (pv == null) return "no vessel";
            var o = pv.vesselRef?.orbit;
            return $"«{pv.vesselName}» {pv.vesselID:N}, {pv.protoPartSnapshots.Count} parts, stage {pv.stage}, sit {pv.situation}; " +
                   (o == null ? "no orbit" : $"sma {o.semiMajorAxis:F1} m, e {o.eccentricity:G3}, inc {o.inclination:G3}°") +
                   $"; crew [{string.Join(", ", pv.GetVesselCrew().Select(k => $"{k.name} {k.rosterStatus} inactive {k.inactive}").ToArray())}]";
        }

        /// <summary>Test (MCP): whether a craft file is a container and the facts the roster reads of it.</summary>
        public static string McpFacts(string path)
        {
            string full = System.IO.Path.IsPathRooted(path) ? path : System.IO.Path.Combine(KSPUtil.ApplicationRootPath, path);
            if (!System.IO.File.Exists(full)) return $"no file {full}";
            var f = YardTanks.Of(ConfigNode.Load(full));
            return $"parts {f.Parts}, seats {f.Seats}, probe {f.Probe}, command {f.Command}, slots {f.InventorySlots}, cargo {f.Cargo}, " +
                   $"container {f.IsContainer}; tanks " + string.Join(", ", f.Capacity.Select(kv => $"{kv.Key} {kv.Value:0.###} ({YardTanks.ClassOf(kv.Key)})").ToArray());
        }
    }
}
