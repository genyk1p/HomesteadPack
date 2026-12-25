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
    /// The materials of the yard's orders (todo/shipyard-roster-tz.md, Y-2; rules_roster.txt РС7, РС8, РС9, РС12, РС38; portion
    /// 7-6в-3). Every order gathers from the moment it is placed, each material from its own reserve of the node's stream — F
    /// steps a day the depot holds for it (NegotiateConsumer: off what is free, «Available»; a provider cannot leave from under a
    /// reserve, Depot.cs). The reserve holds while the material is not in and ends by itself; F may change at any moment (more only
    /// of what is free, less frees at once — <see cref="SetFlow"/>). Gathered by the clock (the UT, not the frames) once a second in
    /// every scene of the yard (<see cref="Tick"/>); the ship's work in the node's queue (JobRecord «yard», Jobs) takes CP while its
    /// work done is below the whole × the smallest share gathered. A cancel gives the reserves back at once; what was gathered is
    /// gone (РС8). The debt's valve sees a reserve as a consumer of the stream (it is the stream's Outgoing).
    /// </summary>
    public static partial class YardOrders
    {
        internal static double Now => Planetarium.GetUniversalTime();

        internal static double DaySeconds => Routes.Fleets.DaySeconds;

        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The orders checked against their depots since the save loaded (Б18).</summary>
        static readonly HashSet<string> _checked = new HashSet<string>(StringComparer.Ordinal);

        internal static void SayOnce(string key, string text)
        {
            if (_said.Add(key)) Debug.LogError(text);
        }

        /// <summary>YardScenario has (re)loaded its orders: each is checked again against its depot, its failures said again.</summary>
        internal static void Loaded()
        {
            _checked.Clear();
            _said.Clear();
        }

        /// <summary>
        /// The step of each stock in its measure (Economy/Units.cfg: t a step — stepKg ÷ 1000; the uranium — units a step, its
        /// stepOfUnit). The resources without a step — their names, comma-separated (null — all have one): those do not gather.
        /// </summary>
        internal static string SetSteps(IMaterialOrder o)
        {
            var missing = new List<string>();
            foreach (var s in o.Stocks.Values)
            {
                if (!Colonies.Units.Table.TryGet(s.Name, out var info) || !(info.StepKg > 0) || !(info.StepOfUnit > 0))
                {
                    s.PerStep = 0;
                    missing.Add(s.Name);
                    continue;
                }
                s.PerStep = s.Name == o.UraniumName ? info.StepOfUnit : info.StepKg / 1000;
            }
            return missing.Count == 0 ? null : string.Join(", ", missing.ToArray());
        }

        /// <summary>Free steps a day of each of <paramref name="names"/> at the depot (no stream — 0).</summary>
        internal static Dictionary<string, int> Free(IDepot depot, IEnumerable<string> names)
        {
            var streams = depot?.GetResources();
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var name in names)
                d[name] = Math.Max(0, streams?.FirstOrDefault(x => x.ResourceName == name)?.Available ?? 0);
            return d;
        }

        /// <summary>A resource's title as the game shows it (its definition's displayName, without the gender mark: «Монотопливо^N»
        /// put into a message cuts the rest of it off — seen in the game), its name without one.</summary>
        internal static string ResTitle(string name)
        {
            var def = string.IsNullOrEmpty(name) ? null : PartResourceLibrary.Instance?.GetDefinition(name);
            string title = def != null && !string.IsNullOrEmpty(def.displayName) ? Localizer.Format(def.displayName).LocalizeRemoveGender() : null;
            return string.IsNullOrEmpty(title) ? name : title;
        }

        /// <summary>«0,08 т» or «2,71 ед.» — an amount of a stock in its measure.</summary>
        internal static string Amount(IMaterialOrder o, YardStock s, double v) =>
            L(s.Name == o.UraniumName ? "Units" : "Tonnes", Num3(v));

        internal static string Num3(double v) => NumberFormat.Number(Math.Max(0, v), v < 1 ? 3 : v < 10 ? 2 : 1, Ru) ?? "0";

        /// <summary>
        /// РС9: the materials of <paramref name="o"/> with no free stream at all at the node — the refusal of the placing, a line
        /// each with what is needed and where it comes from; null — every one has some.
        /// </summary>
        static string NoFlowText(IMaterialOrder o, IDictionary<string, int> free)
        {
            var lines = new List<string>();
            foreach (var s in o.Stocks.Values.Where(s => !s.In && free[s.Name] <= 0))
                lines.Add("  " + L(s.Name == o.UraniumName ? "NoFlowUranium" : "NoFlowMaterial", ResTitle(s.Name), Amount(o, s, s.Need)));
            return lines.Count == 0 ? null : o.Text("RefuseNoFlow") + "\n" + string.Join("\n", lines.ToArray());
        }

        /// <summary>
        /// «Авто» (РС38) for the order at its depot: the steps a day of each stock still gathering — AutoFlow over what each still
        /// needs, what is free of its stream (with the order's own reserve given back) and the CP of the brigades at the node.
        /// Null with <paramref name="why"/> — the table's margin not read, or a step unknown.
        /// </summary>
        internal static AutoResult Auto(IMaterialOrder o, IDepot depot, double workLeftT, out string why)
        {
            why = null;
            double margin = YardParts.Table?.AutoMargin ?? double.NaN;
            if (!(margin >= 0))
            {
                why = o.Text("RefuseNoTables");
                return null;
            }
            string noStep = SetSteps(o);
            if (noStep != null)
            {
                why = o.Text("NoStep", noStep);
                return null;
            }
            var free = Free(depot, o.Stocks.Keys);
            var list = new List<AutoMaterial>();
            foreach (var s in o.Stocks.Values)
            {
                Colonies.Units.Table.TryGet(s.Name, out var info);
                // AutoFlow counts in tonnes and kg a step: a stock in units (the uranium) as the mass of its steps
                double needT = s.In ? 0 : s.Left / s.PerStep * info.StepKg / 1000;
                list.Add(new AutoMaterial { Name = s.Name, NeedT = needT, StepKg = info.StepKg, FreeSteps = free[s.Name] + Math.Max(0, s.Flow) });
            }
            return AutoFlow.Fill(list, Math.Max(0, workLeftT), Brigades.CpHere(o.Body, o.Biome), margin);
        }

        /// <summary>
        /// Once a second (YardScenario): each order still in the queue gathers its materials by the clock, each ship of the roster
        /// refuels (YardRoster.cs, GatherTanks), a built container that did not fall on the warehouse is tried again now and then
        /// (Drop); once after a load each is checked against its depot (Б18: the stream holds at least its reserves; an order's work
        /// is in the node's queue).
        /// </summary>
        internal static void Tick(YardScenario sc)
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null || !ConstructionScenario.IsLoaded) return;
            foreach (var o in sc.Orders.ToList())
            {
                try
                {
                    // РС31: a built container not on the warehouse yet (its drop failed) — tried again now and then
                    if (o.Built && o.Container)
                    {
                        if (Time.realtimeSinceStartup >= o.NextDrop)
                        {
                            o.NextDrop = Time.realtimeSinceStartup + DropRetrySeconds;
                            Drop(o);
                        }
                        continue;
                    }
                    if (!reg.TryGetDepot(o.Body, o.Biome, out var depot) || depot == null)
                    {
                        SayOnce("depot " + o.Id, $"[Homestead] yard: no depot {o.Body}:{o.Biome} now — «{o.Name}» does not " +
                                                  (o.Built ? "refuel" : "gather") + " (logged once an order); its reserves wait for the depot");
                        continue;
                    }
                    if (o.Built)
                    {
                        // a ship in the roster: its refuelling by the clock (Y-8, РС23)
                        Prepare(o);
                        if (_checked.Add(o.Id)) TankOrders.Check(o, depot);
                        GatherTanks(o, depot);
                        o.Failed = false;
                        continue;
                    }
                    if (_checked.Add(o.Id)) Check(o, depot);
                    Gather(o, depot);
                    o.Failed = false;
                }
                catch (Exception e)
                {
                    // the queue's line says so (JobsYard): its «about N days» would lie
                    o.Failed = true;
                    SayOnce("tick " + o.Id, $"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome} " +
                                             (o.Built ? "not refuelled (or its tanks not read)" : "not gathered") + $" (logged once an order): {e}");
                }
            }
        }

        /// <summary>Б18: the order's reserves are in its depot's streams — else KSP.log says so (nothing is changed: a fix of the
        /// save is the player's; a cancel gives the money and the reserves back). An order still in the queue with no work there
        /// (placed by 0.8.103, before the queue) gets its work again at the end of the queue, from nothing done — unless a JOB of
        /// the save that did not read is its (kept as it is: a fixed save brings it back).</summary>
        static void Check(YardOrder o, IDepot depot)
        {
            CheckReserves(o, depot);
            if (JobOf(o) != null) return;
            if (ConstructionScenario.HasBrokenJob(JobRecord.Yard, "order", o.Id))
            {
                Debug.LogError($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome}: its work is a JOB of the save that did not read — " +
                               "the ship is not built until it reads; a cancel gives the money and the reserves back");
                return;
            }
            double now = Now;
            var job = new JobRecord
            {
                Kind = JobRecord.Yard, Body = o.Body, Biome = o.Biome, Work = o.WorkT, Started = true, QueuedUT = now, StartedUT = now,
                OrderId = o.Id,
            };
            if (o.WorkT > 0 && ConstructionScenario.AddJob(job))
                Debug.LogError($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome} had no work in the node's queue (an order of 0.8.103?) — " +
                               $"queued again as work {job.Id}, {o.WorkT:0.###} t from nothing done");
            else
                Debug.LogError($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome} has no work in the node's queue and none could be queued " +
                               $"(work {o.WorkT}) — a cancel gives the money and the reserves back");
        }

        /// <summary>Б18: the reserves of <paramref name="o"/> are in its depot's streams — else KSP.log says so (nothing changed).</summary>
        internal static void CheckReserves(IMaterialOrder o, IDepot depot)
        {
            var streams = depot.GetResources();
            foreach (var st in o.Stocks.Values.Where(x => x.Flow > 0))
            {
                var s = streams.FirstOrDefault(x => x.ResourceName == st.Name);
                if (s == null || s.Outgoing < st.Flow)
                    Debug.LogError($"[Homestead] {o.What} at {o.Body}:{o.Biome} reserves {st.Flow} steps a day of {st.Name}, " +
                                   $"but the stream's outgoing is {(s == null ? "none (no stream)" : s.Outgoing.ToString())} — the save's sums differ");
            }
        }

        /// <summary>The order's work in its node's queue; null — none.</summary>
        internal static JobRecord JobOf(YardOrder o) =>
            ConstructionScenario.AllJobs.FirstOrDefault(j => j.IsYard && j.OrderId == o.Id);

        /// <summary>
        /// РС9: the order's materials gathered by the clock — each stock with a reserve gets its steps a day since it was gathered
        /// last; a material in gives its reserve back (it ends by itself). All in — a message once.
        /// </summary>
        internal static void Gather(IMaterialOrder o, IDepot depot)
        {
            if (o.Stocks.Values.Any(s => !(s.PerStep > 0)))
            {
                string noStep = SetSteps(o);
                if (noStep != null)
                    SayOnce("step " + o.Key + noStep, $"[Homestead] {o.What}: no depot step of {noStep} (Economy/Units.cfg) — it does not gather");
            }
            double now = Now;
            bool before = o.Stocks.Values.All(s => s.In);
            foreach (var s in o.Stocks.Values)
            {
                // no step known: nothing gathers, and its time is not spent — it is counted once the step is there
                if (s.Flow > 0 && !s.In && s.PerStep > 0)
                {
                    // a UT ahead of now: the clock went back (a save loaded over) — counted from now on
                    double days = DaySeconds > 0 && s.FlowUT >= 0 && s.FlowUT <= now ? (now - s.FlowUT) / DaySeconds : 0;
                    s.Got = YardStockRules.Gather(s.Got, s.Need, s.Flow, s.PerStep, days);
                    s.FlowUT = now;
                }
                if (s.In)
                {
                    s.Got = s.Need;
                    if (s.Flow > 0)
                    {
                        Debug.Log($"[Homestead] {o.What} at {o.Body}:{o.Biome}: {s.Name} gathered ({s.Need:0.######}) — its " +
                                  $"reserve of {s.Flow} steps a day ends");
                        EndReserve(o, s, depot);
                    }
                }
            }
            if (!before && o.Stocks.Values.All(s => s.In))
                Messenger.DisplayMessage(o.Text("Gathered", o.Body + ":" + o.Biome, o.Title));
        }

        /// <summary>A stock's reserve back to the depot's stream (or kept to give back when the depot is there).</summary>
        static void EndReserve(IMaterialOrder o, YardStock s, IDepot depot)
        {
            if (s.Flow <= 0) return;
            var booked = new Dictionary<string, int>(StringComparer.Ordinal) { [s.Name] = s.Flow };
            if (depot != null)
                Brigades.Release(booked, o.Body + ":" + o.Biome, o.What, depot);
            else if (ConstructionScenario.IsLoaded)
            {
                ConstructionScenario.AddPendingRelease(o.Body, o.Biome, booked);
                Debug.LogError($"[Homestead] no depot {o.Body}:{o.Biome} now — the reserve of {o.What} ({s.Flow} steps a day of " +
                               $"{s.Name}) kept to give back when the depot is there");
            }
            else
                Debug.LogError($"[Homestead] no depot {o.Body}:{o.Biome} and no construction scenario now — the reserve of {o.What} " +
                               $"({s.Flow} steps a day of {s.Name}) is NOT given back (the stream's outgoing keeps it)");
            s.Flow = 0;
        }

        /// <summary>РС8: all the order's reserves back (a cancel, or a ship built with one left).</summary>
        internal static void EndReserves(IMaterialOrder o)
        {
            if (o.Stocks.Values.All(s => s.Flow <= 0)) return;
            IDepot depot = null;
            Routes.Fleets.Registry?.TryGetDepot(o.Body, o.Biome, out depot);
            foreach (var s in o.Stocks.Values)
                try
                {
                    EndReserve(o, s, depot);
                }
                catch (Exception e)
                {
                    // one stream that fails must not keep the others' reserves for ever
                    Debug.LogError($"[Homestead] {o.What} at {o.Body}:{o.Biome}: the reserve of {s.Flow} steps a day of {s.Name} " +
                                   $"not given back: {e}");
                }
        }

        /// <summary>
        /// РС9: the reserve of the order <paramref name="id"/>'s material <paramref name="resource"/> set to <paramref name="steps"/>
        /// steps a day — more only of what is free of the stream now, less freed at once; a material gathered takes none. What was
        /// gathered up to now stays. Null — done; else why not (nothing changed).
        /// </summary>
        public static string SetFlow(string id, string resource, int steps)
        {
            var sc = YardScenario.Instance;
            if (sc == null) return L("NotHere");
            var o = sc.Find(id);
            if (o == null) return L("NoOrder");
            if (o.Built) return L("AlreadyBuilt", o.Name);
            return SetFlowOf(o, resource, steps);
        }

        /// <summary><see cref="SetFlow(string, string, int)"/> of an order of either kind, still gathering (the caller checked).</summary>
        internal static string SetFlowOf(IMaterialOrder o, string resource, int steps)
        {
            if (string.IsNullOrEmpty(resource) || !o.Stocks.TryGetValue(resource, out var s)) return o.Text("NoMaterial", ResTitle(resource), o.Title);
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.TryGetDepot(o.Body, o.Biome, out var depot) || depot == null) return Messenger.MISSING_DEPOT_MESSAGE;
            Gather(o, depot);
            if (s.In) return L("MaterialIn", ResTitle(resource));
            int free = Free(depot, new[] { resource })[resource];
            int delta = YardStockRules.Change(s, steps, free, out int flow);
            if (delta > 0)
            {
                var more = new Dictionary<string, int>(StringComparer.Ordinal) { [resource] = delta };
                if (depot.NegotiateConsumer(more) is FailedNegotiationResult)
                    return L("FlowShort", ResTitle(resource), Amount(o, s, free * s.PerStep));
            }
            else if (delta < 0)
                Brigades.Release(new Dictionary<string, int>(StringComparer.Ordinal) { [resource] = -delta }, o.Body + ":" + o.Biome,
                    o.What, depot);
            int was = s.Flow;
            s.Flow = flow;
            s.FlowUT = Now;
            Debug.Log($"[Homestead] {o.What} at {o.Body}:{o.Biome}: {resource} reserve {was} -> {flow} steps a day (asked {steps}, " +
                      $"free was {free}); gathered {s.Got:0.######} of {s.Need:0.######}");
            return null;
        }

        /// <summary>РС38 «Авто» for an order in the queue, set at once (the window will only fill its fields with it): each
        /// material's reserve as <see cref="Auto"/> says. Null — done; else why not.</summary>
        public static string SetAuto(string id)
        {
            var sc = YardScenario.Instance;
            var o = sc?.Find(id);
            if (sc == null) return L("NotHere");
            if (o == null) return L("NoOrder");
            if (o.Built) return L("AlreadyBuilt", o.Name);
            var job = JobOf(o);
            return SetAutoOf(o, job != null ? job.Left : o.WorkT);
        }

        /// <summary><see cref="SetAuto(string)"/> of an order of either kind, still gathering (the caller checked), with
        /// <paramref name="workLeftT"/> of its work left in the queue.</summary>
        internal static string SetAutoOf(IMaterialOrder o, double workLeftT)
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.TryGetDepot(o.Body, o.Biome, out var depot) || depot == null) return Messenger.MISSING_DEPOT_MESSAGE;
            Gather(o, depot);
            var auto = Auto(o, depot, workLeftT, out string why);
            if (auto == null) return why;
            if (auto.NoFlow != null)
            {
                // РС9: a material with nothing free and no reserve of its own — «Авто» would give the others all their free flow
                // for a ship that cannot be built
                var lacking = o.Stocks[auto.NoFlow];
                return o.Text("RefuseNoFlow") + "\n  " + L(lacking.Name == o.UraniumName ? "NoFlowUranium" : "NoFlowMaterial",
                    ResTitle(lacking.Name), Amount(o, lacking, lacking.Left));
            }
            // less first: what one material frees is not another's, but a failure halfway must not hold more than before
            foreach (var kv in auto.FlowSteps.OrderBy(kv => kv.Value - o.Stocks[kv.Key].Flow))
            {
                string w = o.Stocks[kv.Key].In ? null : SetFlowOf(o, kv.Key, kv.Value);
                if (w != null) return w;
            }
            return null;
        }

        /// <summary>The ship's work is done and all its materials are in (Jobs: the work «yard» finished): the order is built — a
        /// reserve still held goes back. A ship goes to the roster (its tanks set from the snapshot, the message with the routes
        /// still carrying to the node, РС47); a container falls on the node's warehouse (РС31; a failure — tried again every
        /// second by Tick).</summary>
        internal static void Built(YardOrder o)
        {
            // built first: whatever fails after, the order is not left in the queue without its work
            o.BuiltUT = Now;
            EndReserves(o);
            Debug.Log($"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome} built after {o.WorkT:0.###} t of work (placed at {o.Placed:0})" +
                      (o.Container ? " — a container: it falls on the warehouse" : " — in the roster"));
            if (o.Container)
            {
                o.NextDrop = Time.realtimeSinceStartup + DropRetrySeconds;
                Drop(o);
                return;
            }
            Messenger.DisplayMessage(BuiltText(o));
            try
            {
                Prepare(o);
            }
            catch (Exception e)
            {
                // the ship is in the roster; its tanks are read again at the next tick (Prepared stays false)
                SayOnce("prepare " + o.Id, $"[Homestead] yard: «{o.Name}» at {o.Body}:{o.Biome} built, but its tanks not read (tried again " +
                                            $"every second, logged once): {e}");
            }
        }

        /// <summary>«ждёт материалы: Synthetics 12,0 из 30,0 т, ещё около 5 сут» — the material that holds the ship back (the
        /// smallest share gathered), as the queue's state says it; null — none holds it.</summary>
        internal static string LagText(IMaterialOrder o)
        {
            var s = o.Stocks.Values.Where(x => !x.In).OrderBy(x => x.Share).FirstOrDefault();
            if (s == null) return null;
            string what = ResTitle(s.Name);
            string got = Amount(o, s, s.Got), need = Amount(o, s, s.Need);
            return s.Flow > 0
                ? L(o is Service.ServiceOrder ? "StateLagService" : "StateLag", what, got, need, Jobs.Days(YardStockRules.DaysLeft(s)))
                : L("StateNoFlow", what, got, need);
        }

        /// <summary>The longest term of the order's materials still gathering, days (0 — all in).</summary>
        internal static double MaterialsDays(IMaterialOrder o) => YardStockRules.SlowestDays(o.Stocks.Values, out _);

        /// <summary>Every material not in has a reserve and a step: the ship's cap still grows.</summary>
        internal static bool StillGathering(IMaterialOrder o) => o.Stocks.Values.All(s => s.In || s.Flow > 0 && s.PerStep > 0);

        /// <summary>The question of the queue's tab before a cancel of the ship's work (РС8): what comes back, what is lost.</summary>
        internal static string CancelText(JobRecord j)
        {
            var o = YardScenario.Instance?.Find(j.OrderId);
            return o == null || o.Built
                ? L("CancelTextAlone", j.Node)
                : L("CancelText", o.Name, j.Node, NumberFormat.Number(o.Price, 0, Ru), Jobs.Tonnes(j.Done));
        }
    }
}
