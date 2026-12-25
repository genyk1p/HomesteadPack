using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The work queues of the nodes (ECONOMY_draft.txt 24.5, Р33, Р40, Р42–Р47; stage 7, portion 7-1г): «Распаковать» — a batch of
    /// packed modules of the node's warehouse (Р34) the brigades put into the depot. The batch is checked as «развернуть как
    /// лагерь» checks it (CampDeploy.Check: its recipes, trial, bodies, one per biome, light, terminal, waste, the depot's sums
    /// together, Р33), without the camp's ceiling; its places leave the warehouse into the work. One CP account a node (Р44): the
    /// CP of every connected brigade go to the first work that may take them, the rest to the next (Core/JobRules.Give). A work's
    /// step «модуль» begins when it is the first that can go and a brigade stands at the node: then the depot holds the batch's
    /// inputs over what it gives itself (Р42, JobRules.Held) — none there, the work waits and the next may begin. It needs its
    /// tonnes in CP·days (Р40); then the held part is given back and the whole batch joins the depot as one (CampDeploy.Join) —
    /// the modules stand, their output comes (Р47; with squares of the base's plan — only while they are free, JobsSlab.SquaresWait). A
    /// module heavier than the
    /// brigade lifts waits for a crane (Р52 б; cranes come with 7.3). Paused (Р45: no CP) a work keeps what it holds. Cancelled
    /// (Р46): its places back on the warehouse, what it holds given back, its CP·days gone. Checked once a second in every scene
    /// of ConstructionScenario; the CP come from Brigades (<see cref="Credit"/>). «Упаковать» (Р25, portion 7-1г-2) — a work of
    /// the same queue: JobsPack.cs. The squares of the base's plan and the slabs under the modules (7.2) — JobsSlab.cs; «Отнести» a
    /// vessel out of a square (Р92, 7-2в) — JobsCarry.cs; a ship of the colony's yard (7-6в-3) — JobsYard.cs; the berms of the
    /// buildings with people (8.5) — JobsBerm.cs; the maintenance of a ship (Э9г, Э9д) — JobsService.cs; a solar station taken
    /// down (7.5) — JobsStrip.cs; a road to another base (ДО-3) — JobsRoad.cs.
    /// </summary>
    internal static partial class Jobs
    {
        const float Every = 1f;
        static float _next;
        /// <summary>CP·days earned for a node's works since the last check that none took (a work finished in the middle of a
        /// brigade's count: at a high warp a second holds days) — the works that take CP after the check get them, in the queue's
        /// order (the next one begun there among them), else they are gone.</summary>
        static readonly Dictionary<string, double> _spare = new Dictionary<string, double>(StringComparer.Ordinal);
        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        static string Node(string body, string biome) => $"{body}:{biome}";

        static void SayOnce(string key, string text)
        {
            if (_said.Add(key)) Debug.LogError(text);
        }

        /// <summary>The scenario has (re)loaded its records.</summary>
        public static void Loaded()
        {
            _spare.Clear();
            _modulesChecked.Clear();
            _upkeepChecked.Clear();
            _roadsChecked.Clear();
            // a save's works have its own ids: a failure of a work of this save is said again, not hidden by one of the last
            _said.Clear();
            _pieceTried.Clear();   // a pack of this save before 0.8.127 is counted again
            Departments.ModuleBuilds.Loaded();
            _next = 0;
        }

        // ------------------------------------------------------------------ what the brigades ask

        /// <summary>The node's queue has a work that takes CP now (its step began, nothing pauses it, it is not done): the
        /// brigades there work (Brigades.StateOf), else they wait and take nothing of their own.</summary>
        public static bool HasWork(string body, string biome)
        {
            foreach (var j in ConstructionScenario.AllJobs)
                if (j.Goes && j.Body == body && j.Biome == biome) return true;
            return false;
        }

        /// <summary>Р44: CP·days a brigade of the node earned — to the node's works in their order (Brigades: its clock, or its
        /// Kerbalism steps).</summary>
        public static void Credit(string body, string biome, double cpDays)
        {
            if (!(cpDays > 0) || double.IsInfinity(cpDays)) return;
            var queue = ConstructionScenario.JobsOf(body, biome);
            double left = Give(queue, cpDays);
            if (left > 0)
            {
                string key = Node(body, biome);
                _spare.TryGetValue(key, out double was);
                _spare[key] = was + left;
            }
        }

        /// <summary>The CP a work may take now (Give): a ship of the yard, a module's build, a ship's maintenance, a road — up to its cap (РС7, ОТ28).</summary>
        static double WorkFor(JobRecord j) => j.IsYard || j.IsModule || j.IsService || j.IsRoad ? Math.Min(j.Work, Math.Max(0, j.YardCap)) : j.Work;

        static double Give(List<JobRecord> queue, double cpDays)
        {
            var works = queue.Select(j => new JobWork { Work = WorkFor(j), Done = j.Done, Goes = j.Goes }).ToList();
            double left = JobRules.Give(works, cpDays);
            for (int i = 0; i < queue.Count; i++) queue[i].Done = works[i].Done;
            return left;
        }

        // ------------------------------------------------------------------ the check

        /// <summary>
        /// Once a second: every node's queue — a finished work joins the depot (or waits, saying why); then, in the queue's order,
        /// each work is looked at: no brigade at the node, too heavy for its lift, behind a work that runs, or its step begins now
        /// (its inputs held), or it waits for them. CP·days no work took last second go to the works that take CP now.
        /// </summary>
        public static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Every;
            var all = ConstructionScenario.AllJobs;
            if (all.Count == 0)
            {
                _spare.Clear();
                return;
            }
            var reg = Routes.Fleets.Registry;
            if (reg == null) return;
            foreach (var (body, biome) in all.Select(j => (j.Body, j.Biome)).Distinct().ToList())
            {
                try
                {
                    TickNode(body, biome, reg);
                }
                catch (Exception e)
                {
                    SayOnce("tick " + Node(body, biome), $"[Homestead] jobs: the queue of {Node(body, biome)} not checked (logged once a node): {e}");
                }
            }
            _spare.Clear();
        }

        static void TickNode(string body, string biome, IDepotRegistry reg)
        {
            var queue = ConstructionScenario.JobsOf(body, biome);
            if (!reg.TryGetDepot(body, biome, out var depot) || depot == null)
            {
                foreach (var j in queue)
                {
                    j.Goes = false;
                    j.State = Localizer.Format("#LOC_Homestead_Store_DeployNoDepot", Node(body, biome));
                }
                return;
            }
            // each work on its own: one that fails must not stop the others (nor stay «taking CP» — its brigades would burn their
            // own power for nothing)
            foreach (var j in queue.Where(j => j.Started && j.Left <= JobWork.Eps).ToList())
            {
                try
                {
                    if (j.IsPack) FinishPack(j);
                    else if (j.IsSlab) FinishSlab(j);
                    else if (j.IsCarry) FinishCarry(j);
                    else if (j.IsCrane) FinishCrane(j);
                    else if (j.IsYard) FinishYard(j);
                    else if (j.IsModule) FinishModule(j, depot);
                    else if (j.IsBerm) FinishBerm(j, depot as Depot);
                    else if (j.IsService) FinishService(j, depot);
                    else if (j.IsStrip) FinishStrip(j, depot as Depot);
                    else if (j.IsLine) FinishLine(j);
                    else if (j.IsField) FinishField(j, depot as Depot);
                    else if (j.IsRoad) FinishRoad(j, depot);
                    else if (j.IsPadSoil) FinishPadSoil(j);
                    else if (j.IsPadPour) FinishPad(j, depot);
                    else Finish(j, depot);
                }
                catch (Exception e)
                {
                    Failed(j, "finish", e);
                }
            }
            queue = ConstructionScenario.JobsOf(body, biome);

            var here = ConstructionScenario.AllBrigades.Where(r => r.Body == body && r.Biome == biome && r.AwaySince < 0).ToList();
            double lift = Brigades.LiftAt(body, biome, out _);
            double cp = Brigades.WorkingCp(body, biome);
            bool noLimit = Unloading.NoWeightLimit(body, biome);
            double g = G(body);
            bool going = false, slabsFirst = SlabsFirst(queue, depot);
            foreach (var j in queue)
            {
                j.Goes = false;
                try
                {
                    going = LookAt(j, depot, reg, here.Count > 0 || _assumeBrigade, lift, cp, noLimit, g, going, slabsFirst);
                }
                catch (Exception e)
                {
                    Failed(j, "check", e);
                }
            }
            if (_spare.TryGetValue(Node(body, biome), out double spare) && spare > 0)
                Give(queue, spare);
        }

        /// <summary>One work of the queue in its order (TickNode): its state, whether it takes CP now (<see cref="JobRecord.Goes"/>);
        /// its step begins here when it may. Returns whether a work up to this one takes the CP (<paramref name="going"/>).</summary>
        static bool LookAt(JobRecord j, IDepot depot, IDepotRegistry reg, bool brigade, double lift, double cp, bool noLimit, double g, bool going, bool slabsFirst)
        {
            Describe(j);
            if (j.Started && j.Left <= JobWork.Eps)
                return going;   // Finish said why it waits
            if (j.IsYard)
                return LookAtYard(j, depot, reg, brigade, cp, going);
            if (j.IsModule)
                return LookAtModule(j, depot, reg, brigade, cp, going);
            if (j.IsSlab)
                return LookAtSlab(j, depot, brigade, cp, going);
            if (j.IsCarry)
                return LookAtCarry(j, brigade, lift, cp, noLimit, g, going);
            if (j.IsCrane)
                return LookAtCrane(j, brigade, cp, going);
            if (j.IsBerm)
                return LookAtBerm(j, depot, brigade, cp, going);
            if (j.IsService)
                return LookAtService(j, depot, brigade, cp, going);
            if (j.IsStrip)
                return LookAtStrip(j, depot, brigade, cp, going);
            if (j.IsLine)
                return LookAtLine(j, brigade, cp, going);
            if (j.IsField)
                return LookAtField(j, depot, brigade, cp, going);
            if (j.IsRoad)
                return LookAtRoad(j, depot, brigade, cp, going);
            if (j.IsPadWork)
                return LookAtPad(j, depot, brigade, cp, going, slabsFirst);
            if (j.IsPack && !PackModuleHere(j))
                return going;   // gone (the work went with it) or away: said there
            // 7.2: its slabs still to cast or setting, a vessel in a square (Р41, Р92)
            string squares = SquaresWait(j);
            if (squares != null)
            {
                j.State = squares;
                return going;
            }
            if (!brigade)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateNoBrigade");
                return going;
            }
            if (!noLimit && !(lift > 0))
            {
                // the brigades' lift did not read (Brigades.LiftAt said it in KSP.log): not «a crane», which would mislead
                j.State = Localizer.Format("#LOC_Homestead_Job_StateNoLift");
                return going;
            }
            // ПК15 (rules_pieces.txt; the player's ТК12 А; todo/pieces-tz.md П8): unpacking and packing lift a module by its piece
            // (Describe: the places' K, the pack's piece), not whole; the piece not counted (no list) — the whole module
            double weight = WarehouseRules.WeightKN(j.HeaviestT, g);
            CraneRecord take = null;
            if (noLimit || weight <= lift)
            {
                // light now (П8: its piece counted since it took a crane, a list of pieces changed, the brigades lift more): its
                // crane is free for the heavy works
                var held = CraneFixedTo(j.Id);
                if (held != null)
                {
                    held.Job = 0;
                    Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} ({j.HeaviestTitle}, {weight:0.#} kN) is within the brigades' lift " +
                              $"({lift:0.#} kN) — crane «{held.Vessel}» let go");
                }
            }
            else
            {
                // Р52 б: the brigade's lift does not carry it — a crane fixed to this work does (JobsHeavy)
                string heavy = HeavyWait(j, j.HeaviestTitle, weight, lift, going, out take);
                if (heavy != null)
                {
                    j.State = heavy;
                    return going;
                }
            }
            if (!j.Started)
            {
                if (going)
                {
                    j.State = Localizer.Format("#LOC_Homestead_Job_StateQueued");
                    return going;
                }
                string why = Start(j, depot);
                if (why != null)
                {
                    j.State = Localizer.Format("#LOC_Homestead_Job_StateInputs", why);
                    return going;
                }
            }
            // its step began (or it ran already): the crane it needs is its own from now on
            FixCrane(j, take, j.HeaviestTitle);
            j.Goes = true;
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(JobRules.DaysLeft(j.Left, cp)))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        /// <summary>A work whose check or end failed: it takes no CP, the window says so, KSP.log once a work.</summary>
        static void Failed(JobRecord j, string what, Exception e)
        {
            j.Goes = false;
            j.State = Localizer.Format("#LOC_Homestead_Job_StateFailed");
            SayOnce(what + " " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node}: the {what} failed — it takes no CP and waits (logged once a work): {e}");
        }

        static double G(string body)
        {
            var b = FlightGlobals.GetBodyByName(body);
            return b != null ? b.GeeASL * PhysicsGlobals.GravitationalAcceleration : 0;
        }

        static List<DeploySource> Sources(JobRecord j) => j.Places.Select(DeploySource.OfHeld).ToList();

        /// <summary>The work's batch checked again (its start, its end): with what the queueing found with the vessel there.</summary>
        static DeployPlan CheckAgain(JobRecord j) =>
            CampDeploy.Check(j.Body, j.Biome, Sources(j), string.IsNullOrEmpty(j.Waste) ? null : j.Waste, true, j.PlaceKey, j.TerminalOk);

        /// <summary>The titles, mass and heaviest module of a work's batch (read once).</summary>
        static void Describe(JobRecord j)
        {
            if (j.Titles != null) return;
            if (j.IsSlab)
            {
                j.Titles = Localizer.Format("#LOC_Homestead_Slab_Title", j.Where, T(j.SlabT));
                j.MassT = j.HeaviestT = 0;
                j.HeaviestTitle = j.Titles;
                return;
            }
            if (j.IsPack)
            {
                // П8: the work by the module's mass (Р40), the lift by its piece (ПК15)
                j.Titles = j.Title;
                j.MassT = j.PackT;
                j.HeaviestT = PieceRules.LiftT(j.PackPieceT, j.PackT);
                j.HeaviestIsPiece = PieceRules.IsPiece(j.PackPieceT);
                j.HeaviestTitle = j.Title;
                return;
            }
            if (j.IsCarry)
            {
                j.Titles = Localizer.Format("#LOC_Homestead_Carry_Title", j.Vessel);
                j.MassT = j.HeaviestT = j.CarryT;
                j.HeaviestTitle = j.Vessel;
                return;
            }
            if (j.IsYard)
            {
                // a ship of the yard at an orbital node: nothing to lift (JobsYard)
                var o = Yard.YardScenario.Instance?.Find(j.OrderId);
                j.Titles = Localizer.Format("#LOC_Homestead_Yard_JobTitle", o?.Name ?? j.OrderId);
                j.MassT = o?.DryT ?? 0;
                j.HeaviestT = 0;
                j.HeaviestTitle = j.Titles;
                return;
            }
            if (j.IsModule)
            {
                // a module built on the spot: nothing to lift, it appears on the warehouse (ОТ21)
                j.Titles = Localizer.Format("#LOC_Homestead_Dept_JobTitle", j.Build?.Name ?? "?");
                j.MassT = j.Build?.MassT ?? 0;
                j.HeaviestT = 0;
                j.HeaviestTitle = j.Titles;
                return;
            }
            if (j.IsBerm)
            {
                j.Titles = B(j.Material == Radiation.Core.BermMaterial.Water ? "TitleWater" : "Title", j.Title, T(j.BermT));
                j.MassT = j.HeaviestT = 0;
                j.HeaviestTitle = j.Titles;
                return;
            }
            if (j.IsService)
            {
                j.Titles = Localizer.Format("#LOC_Homestead_Upkeep_JobTitle", j.Upkeep?.Vessel ?? "?");
                j.MassT = j.Work;
                j.HeaviestT = 0;
                j.HeaviestTitle = j.Titles;
                return;
            }
            if (j.IsLine)
            {
                DescribeLine(j);
                return;
            }
            if (j.IsField)
            {
                DescribeField(j);
                return;
            }
            if (j.IsRoad)
            {
                DescribeRoad(j);
                return;
            }
            if (j.IsPadWork)
            {
                DescribePad(j);
                return;
            }
            if (j.IsStrip)
            {
                // taken apart where it stands: nothing to lift, its half falls on the warehouse
                j.Titles = H("JobTitle", j.Title);
                j.MassT = j.PackT;
                j.HeaviestT = 0;
                j.HeaviestTitle = j.Titles;
                return;
            }
            if (j.IsCrane)
            {
                // the crane raises itself: no weight to lift (JobsCrane)
                j.Titles = Localizer.Format(j.Kind == JobRecord.CraneUp ? "#LOC_Homestead_Crane_UpTitle" : "#LOC_Homestead_Crane_DownTitle", j.Vessel, Num(j.CraneKN));
                j.MassT = j.CraneT;
                j.HeaviestT = 0;
                j.HeaviestTitle = j.Titles;
                return;
            }
            var titles = new List<string>();
            double mass = 0, heaviest = 0;
            string heaviestTitle = null;
            bool heaviestIsPiece = false;
            foreach (var p in j.Places)
            {
                JoiningModule m = null;
                try
                {
                    m = JoiningModule.FromSnapshot(p.Part);
                }
                catch (Exception e)
                {
                    SayOnce("describe " + j.Id + "/" + p.Id, $"[Homestead] jobs: work {j.Id}: place {p.Id} ({p.PartName}) does not read as a module: {e}");
                }
                string title = m?.LongTitle ?? PartLoader.getPartInfoByName(p.PartName ?? "")?.title ?? p.PartName;
                titles.Add(WarehouseActions.Named(title, p.Quantity));
                double t = m?.MassT ?? 0;
                mass += t * Math.Max(1, p.Quantity);
                // П8 (ПК15): the brigade sets a module up piece by piece — the lift is the place's K (П4), not the module
                double lift = PieceRules.LiftT(p.PieceT, t);
                if (lift > heaviest)
                {
                    heaviest = lift;
                    heaviestTitle = title;
                    heaviestIsPiece = PieceRules.IsPiece(p.PieceT);
                }
            }
            j.Titles = string.Join(", ", titles.ToArray());
            j.MassT = mass;
            j.HeaviestT = heaviest;
            j.HeaviestTitle = heaviestTitle ?? j.Titles;
            j.HeaviestIsPiece = heaviestIsPiece;
        }

        /// <summary>Р42: the step «модуль» begins — the batch checked again, the depot holds its inputs over what it gives itself.
        /// Null — begun; else why it waits.</summary>
        static string Start(JobRecord j, IDepot depot)
        {
            if (j.IsPack)
            {
                // Р25: a pack takes nothing of the depot — only CP
                j.Started = true;
                j.StartedUT = Planetarium.GetUniversalTime();
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} began: pack {j.Title} (part {j.PartId}) into {j.Into}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Job_PackStarted", j.Node, j.Title));
                return null;
            }
            var plan = CheckAgain(j);
            string why = Blocked(plan);
            if (why != null) return why;
            var recipes = CampDeploy.AllRecipes(plan);
            var held = JobRules.Held(recipes.SelectMany(r => r.InputIngredients), recipes.SelectMany(r => r.OutputIngredients));
            Roads.RoadPosts.YardComes(depot, held, recipes.SelectMany(r => r.OutputIngredients.Keys));
            if (held.Count > 0 && depot.NegotiateConsumer(held) is FailedNegotiationResult failed)
                return CampDeploy.MissingText(failed.MissingResources);
            j.Started = true;
            j.StartedUT = Planetarium.GetUniversalTime();
            j.Booked.Clear();
            foreach (var kv in held) j.Booked[kv.Key] = kv.Value;
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} began ({j.Titles}, {j.Work:0.###} CP·days): held [{Brigades.BookedText(j.Booked)}]");
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Job_Started", j.Node, j.Titles,
                held.Count > 0 ? HeldText(held) : Localizer.Format("#LOC_Homestead_Job_HeldNone")));
            return null;
        }

        /// <summary>Why a checked batch may not join now: its refusal, a light to count, a waste route no longer there.</summary>
        internal static string Blocked(DeployPlan plan) =>
            plan.Refusal
            ?? (plan.LightFor != null ? Localizer.Format("#LOC_Homestead_Job_WaitsLight", plan.LightFor)
                : plan.AskRoutes != null ? Localizer.Format("#LOC_Homestead_Job_WaitsRoute")
                : null);

        static string HeldText(IDictionary<string, int> held) =>
            string.Join(", ", held.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => (Colonies.Units.VeinTitle(kv.Key) ?? kv.Key) + " " + HomesteadUnits.Format(kv.Value)).ToArray());

        /// <summary>
        /// Р42, Р47: the work's CP·days are done — what it holds is given back and the whole batch joins the depot at once
        /// (CampDeploy.Join: the modules stand, their output comes, the waste goes its way). Not joining (the depot changed: a module
        /// taken by the debt's valve, the route of the waste gone) — the depot holds what it held, exactly as before, and the work
        /// waits saying why (the next second tries again).
        /// </summary>
        static void Finish(JobRecord j, IDepot depot)
        {
            j.Goes = false;
            // Р47: the copies stand up only on free squares
            string squares = SquaresWait(j);
            if (squares != null)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateEnd", squares);
                return;
            }
            var streams = depot.GetResources();
            var before = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in j.Booked)
            {
                var s = streams.FirstOrDefault(x => x.ResourceName == kv.Key);
                if (s != null) before[kv.Key] = s.Outgoing;
            }
            Brigades.Release(j.Booked, j.Node, "work " + j.Id, depot);
            string why = null;
            List<string> messages = null;
            bool joined = false;
            DeployPlan plan = null;
            JobRecord next = null;
            try
            {
                plan = CheckAgain(j);
                why = Blocked(plan);
                if (why == null)
                {
                    messages = CampDeploy.Join(plan, out joined);
                    if (!joined) why = messages.FirstOrDefault();
                }
            }
            finally
            {
                if (!joined)
                    foreach (var kv in before)
                    {
                        var s = streams.FirstOrDefault(x => x.ResourceName == kv.Key);
                        if (s != null) s.Outgoing = kv.Value;
                    }
                else
                {
                    // in the depot from here, whatever fails after: the work goes, else the next second would release its booking
                    // again and join the batch twice
                    j.Booked.Clear();
                    next = ConstructionScenario.JobsOf(j.Body, j.Biome).SkipWhile(w => w != j).Skip(1).FirstOrDefault();
                    ConstructionScenario.RemoveJob(j);
                    // with squares (7.2) — on them; without (queued before 0.8.91, or with the construction off) — round the depot (Р88)
                    if (j.Squares.Count > 0) StandOnSquares(j);
                    else if (plan != null)
                        BasePlan.PlaceJoined(j.Body, j.Biome, plan.Items.SelectMany(i => Enumerable.Repeat(i.Module, Math.Max(1, i.Quantity))));
                }
            }
            if (!joined)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateEnd", why ?? Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                SayOnce("finish " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node} is done but does not join: {why} — it waits, " +
                                          "what it held is held again (logged once a work; the window says the reason now)");
                return;
            }
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done after {j.Work:0.###} CP·days: {j.Titles}");
            foreach (var line in messages)
                Messenger.DisplayMessage(line);
            // 8.5 (РД6): the fourth step — the berms of its buildings with people, in its place in the queue
            QueueBermsOf(plan, next);
        }

        // ------------------------------------------------------------------ the player's buttons

        /// <summary>
        /// Р33, Р34: why the batch <paramref name="sources"/> may not be queued at body:biome (places of the warehouse only), and
        /// what the press asks first (a light to count, a waste route) — CampDeploy.Check without the camp's ceiling. The tab asks
        /// it twice a second.
        /// </summary>
        public static DeployPlan Check(string body, string biome, IList<DeploySource> sources, string wasteChoice = null) =>
            CampDeploy.Check(body, biome, sources, wasteChoice, true);

        /// <summary>
        /// <see cref="Check"/> and the squares and slabs of the batch (7.2) with the concrete from <see cref="Source"/>: their refusal
        /// becomes the plan's when it has none of its own; <paramref name="slabs"/> — null when the node has no squares.
        /// </summary>
        public static DeployPlan Check(string body, string biome, IList<DeploySource> sources, out SlabPlan slabs, string wasteChoice = null,
                                       IList<PickedSquare> squares = null)
        {
            var plan = Check(body, biome, sources, wasteChoice);
            slabs = plan.Refusal == null && plan.LightFor == null && plan.AskRoutes == null ? SlabsOf(plan, Source, squares) : null;
            if (slabs?.Refusal != null) plan.Refusal = slabs.Refusal;
            return plan;
        }

        /// <summary>
        /// «Распаковать» / «Распаковать партию»: checked again; a solar station's light not kept — counting starts; a waste route
        /// to pick — asked, the choice queues again. Then the places leave the warehouse into a new work at the end of the node's
        /// queue. Returns the messages for the player (none while a dialog asks).
        /// </summary>
        /// <paramref name="squares"/> — the batch's squares the player set on the plan's window (7-2б); none — picked by themselves.
        public static List<string> Queue(string body, string biome, IList<DeploySource> sources, string wasteChoice = null,
                                         IList<PickedSquare> squares = null)
        {
            var plan = Check(body, biome, sources, out var slabs, wasteChoice, squares);
            if (plan.LightFor != null && plan.Refusal == null)
            {
                var wait = Solar.SolarSites.Request(plan.Vessel, body, biome, Routes.Fleets.Registry, plan.LightFor);
                if (wait != null && wait == Loc.T("#LOC_Homestead_SOLAR_STARTED_MESSAGE", plan.LightFor))
                    wait = Localizer.Format("#LOC_Homestead_Job_LightStarted", plan.LightFor);
                if (wait != null) return new List<string> { wait };
                plan = Check(body, biome, sources, out slabs, wasteChoice, squares);
                if (plan.LightFor != null)
                    return new List<string> { Localizer.Format("#LOC_Homestead_SOLAR_FAILED_MESSAGE", $"{body}:{biome}") };
            }
            if (plan.Refusal != null)
                return new List<string> { Localizer.Format("#LOC_Homestead_Job_No", plan.Refusal) };
            if (plan.AskRoutes != null)
            {
                var again = sources.ToList();
                Waste.WasteSites.AskRoute(plan.AskRoutes, sig =>
                {
                    // called by the dialog's button: nothing above it would catch or say a failure
                    try
                    {
                        foreach (var line in Queue(body, biome, again, sig, squares))
                            Messenger.DisplayMessage(line);
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[Homestead] jobs: queueing at {body}:{biome} after the waste route was picked failed: {e}");
                        Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                    }
                });
                return new List<string>();
            }
            double work = JobRules.WorkOf(plan.MassT);
            if (!(work > 0))
            {
                Debug.LogError($"[Homestead] jobs: the batch {plan.Titles} at {body}:{biome} has no mass ({plan.MassT}) — not queued");
                return new List<string> { Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain") };
            }
            var job = new JobRecord
            {
                Body = body, Biome = biome, Work = work, QueuedUT = Planetarium.GetUniversalTime(),
                Waste = plan.Waste != null && plan.Waste.UsesRoutes ? Waste.WasteSites.Signature(plan.Waste) : "",
                PlaceKey = plan.PlaceKey ?? "", TerminalOk = plan.Terminals.Count > 0,
            };
            // the places leave the warehouse into the work; one that will not — the ones taken go back, nothing is queued
            foreach (var item in plan.Items)
            {
                var p = ConstructionScenario.Find(item.Source.PlaceId);
                if (p == null || !ConstructionScenario.Remove(p.Id))
                {
                    foreach (var back in job.Places) ConstructionScenario.Restore(back);
                    Debug.LogError($"[Homestead] jobs: place {item.Source.PlaceId} at {body}:{biome} would not leave the warehouse — not queued");
                    return new List<string> { Localizer.Format("#LOC_Homestead_Store_SlotGone") };
                }
                job.Places.Add(p);
            }
            if (!ConstructionScenario.AddJob(job))
            {
                foreach (var back in job.Places) ConstructionScenario.Restore(back);
                return new List<string> { Localizer.Format("#LOC_Homestead_Store_TabNotLoaded") };
            }
            // 7.2: its squares, the works of its new slabs before it, the tanks' concrete taken; a failure — the batch and its slabs
            // back, nothing queued
            List<string> slabMessages;
            try
            {
                slabMessages = QueueSlabs(job, slabs);
            }
            catch (Exception e)
            {
                foreach (var w in ConstructionScenario.JobsOf(body, biome).Where(w => w.IsSlab && w.ForJob == job.Id).ToList())
                    ConstructionScenario.RemoveJob(w);
                ConstructionScenario.RemoveJob(job);
                foreach (var back in job.Places) ConstructionScenario.Restore(back);
                Debug.LogError($"[Homestead] jobs: the slabs of the batch {job.Titles ?? plan.Titles} at {body}:{biome} not queued — the batch is " +
                               $"back on the warehouse: {e}");
                return new List<string> { Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain") };
            }
            Describe(job);
            Debug.Log($"[Homestead] jobs: work {job.Id} queued at {job.Node}: {job.Titles} ({job.MassT:0.###} t, {job.Work:0.###} CP·days), " +
                      $"places [{string.Join(", ", job.Places.Select(p => p.Id.ToString()).ToArray())}], waste «{job.Waste}»");
            _next = 0;   // looked at in this frame's check

            var messages = new List<string>();
            double cp = Brigades.WorkingCp(body, biome);
            double brigadeCp = cp > 0 ? cp : Brigades.CpHere(body, biome);
            messages.Add(Localizer.Format("#LOC_Homestead_Job_Queued", job.Node, job.Titles, Tonnes(job.Work))
                         + (brigadeCp > 0 ? " " + Localizer.Format("#LOC_Homestead_Job_QueuedDays", Num(brigadeCp), Days(JobRules.DaysLeft(job.Work, brigadeCp))) : ""));
            if (brigadeCp <= 0)
                messages.Add(Localizer.Format("#LOC_Homestead_Job_QueuedNoBrigade"));
            string heavy = HeavyNote(body, biome, job.HeaviestT, job.HeaviestTitle, false, job.HeaviestIsPiece);
            if (heavy != null) messages.Add(heavy);
            messages.AddRange(slabMessages);
            messages.AddRange(plan.Notes);
            messages.AddRange(Waste.WasteSites.Describe(plan.Waste));
            return messages;
        }

        /// <summary>П8 (ПК15): what unpacking <paramref name="i"/> lifts, t — its place's K (П4), a vessel's slot by its snapshot;
        /// not counted — the whole module.</summary>
        internal static double LiftOf(DeployItem i, out bool piece)
        {
            piece = false;
            if (i?.Module == null) return 0;
            var place = i.Source?.Held ?? (i.Source != null && i.Source.PlaceId > 0 ? ConstructionScenario.Find(i.Source.PlaceId) : null);
            double k = place != null ? place.PieceT
                : i.Snapshot != null ? PlacePieces.PieceOf(i.Snapshot, "a slot to unpack") : double.NaN;
            piece = PieceRules.IsPiece(k);
            return PieceRules.LiftT(k, i.Module.MassT);
        }

        /// <summary>Р52 б: a module whose piece weighs <paramref name="massT"/> t (П8: unpacking and packing lift by the piece;
        /// <paramref name="piece"/> false — the piece not counted, the whole module) heavier than the node's brigades lift — the work
        /// waits for a crane; null — not heavier (or no weight there; no brigade connected — its lift not known).</summary>
        internal static string HeavyNote(string body, string biome, double massT, string title, bool pack = false, bool piece = true)
        {
            if (Unloading.NoWeightLimit(body, biome)) return null;
            double lift = Brigades.LiftAt(body, biome, out _);
            if (!(lift > 0)) return null;
            double weight = WarehouseRules.WeightKN(massT, G(body));
            return weight > lift
                ? Localizer.Format((pack ? "#LOC_Homestead_Job_PackQueuedHeavy" : "#LOC_Homestead_Job_QueuedHeavy") + (piece ? "Piece" : ""), title, Unloading.Kn(weight),
                                   Unloading.Kn(lift), Cranes.QueueHint(body, biome, weight))
                : null;
        }

        /// <summary>Р46: the work goes — its places back on the warehouse, what it holds given back, its CP·days gone. The message.</summary>
        public static string Cancel(int id)
        {
            var j = ConstructionScenario.Job(id);
            if (j == null) return Localizer.Format("#LOC_Homestead_Job_Gone");
            Describe(j);
            if (j.IsYard)
            {
                // РС8: the order cancelled — its money and reserves back, its work gone
                string said = Yard.YardOrders.CancelJob(j);
                _next = 0;
                return said;
            }
            if (j.IsModule)
            {
                // ОТ30: 100 % of what it paid back, its reserves back, its work gone
                string said = Departments.ModuleBuilds.CancelJob(j);
                _next = 0;
                return said;
            }
            if (j.IsSlab)
            {
                // Р41: its concrete is gone; the batch it was for goes back to the warehouse
                ConstructionScenario.RemoveJob(j);
                var more = CancelSlabLinks(j);
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} cancelled after {j.Done:0.###} of {j.Work:0.###} CP·days: slab {j.SlabT:0.###} t " +
                          $"at {j.Where} ({j.TankT + j.GotT:0.###} t of concrete gone)");
                _next = 0;
                more.Insert(0, Localizer.Format("#LOC_Homestead_Slab_Cancelled", j.Where, j.Node, T(j.TankT + j.GotT)));
                return string.Join(" ", more.ToArray());
            }
            if (j.IsBerm)
                return CancelBerm(j);
            if (j.IsPadWork)
                return CancelPad(j);
            if (j.IsStrip)
                return CancelStrip(j);
            if (j.IsLine)
                return CancelLine(j);
            if (j.IsField)
                return CancelField(j);
            if (j.IsRoad)
            {
                _next = 0;
                return Roads.RoadBuilds.Cancel(j);
            }
            if (j.IsService)
            {
                string said = DropService(j, null);
                _next = 0;
                return said;
            }
            if (j.IsCrane)
            {
                // the crane stays as it was: nothing to give back
                ConstructionScenario.RemoveJob(j);
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} cancelled after {j.Done:0.###} of {j.Work:0.###} CP·days: {j.Kind} «{j.Vessel}» (part {j.PartId})");
                _next = 0;
                return Localizer.Format(j.Kind == JobRecord.CraneUp ? "#LOC_Homestead_Crane_UpCancelled" : "#LOC_Homestead_Crane_DownCancelled", j.Vessel, j.Node);
            }
            if (j.IsCarry)
            {
                // the vessel never moved: nothing to give back
                ConstructionScenario.RemoveJob(j);
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} cancelled after {j.Done:0.###} of {j.Work:0.###} CP·days: carry «{j.Vessel}» ({j.VesselId:N})");
                _next = 0;
                return Localizer.Format("#LOC_Homestead_Carry_Cancelled", j.Vessel, j.Node);
            }
            var slabsLeft = j.IsPack ? new List<string>() : CancelSlabLinks(j);
            if (j.IsPack)
            {
                // the module never left its vessel: nothing to give back
                ConstructionScenario.RemoveJob(j);
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} cancelled after {j.Done:0.###} of {j.Work:0.###} CP·days: pack {j.Title} (part {j.PartId})");
                _next = 0;
                return Localizer.Format("#LOC_Homestead_Job_PackCancelled", j.Title, j.Node);
            }
            if (j.Booked.Count > 0)
            {
                var reg = Routes.Fleets.Registry;
                if (reg != null && reg.TryGetDepot(j.Body, j.Biome, out var depot) && depot != null)
                    Brigades.Release(j.Booked, j.Node, "work " + j.Id, depot);
                else
                {
                    ConstructionScenario.AddPendingRelease(j.Body, j.Biome, j.Booked);
                    Debug.LogError($"[Homestead] jobs: work {j.Id}: no depot {j.Node} now — what it held [{Brigades.BookedText(j.Booked)}] " +
                                   "kept to give back when the depot is there");
                }
                j.Booked.Clear();
            }
            ConstructionScenario.RemoveJob(j);
            foreach (var p in j.Places)
                ConstructionScenario.Restore(p);
            Roads.RoadPosts.YardGone(j);
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} cancelled after {j.Done:0.###} of {j.Work:0.###} CP·days: {j.Titles} back on the warehouse");
            _next = 0;
            return string.Join(" ", new[] { Localizer.Format("#LOC_Homestead_Job_Cancelled", j.Node, j.Titles) }.Concat(slabsLeft).ToArray());
        }

        /// <summary>Р44: the work goes before the one above it in its queue. The message, or null — done.</summary>
        public static string Up(int id)
        {
            var j = ConstructionScenario.Job(id);
            if (j == null) return Localizer.Format("#LOC_Homestead_Job_Gone");
            // ТС11: a road the player moves up himself is a work like any other from now on; another work moved over it — it gives way again
            var over = ConstructionScenario.JobsOf(j.Body, j.Biome).TakeWhile(x => x != j).LastOrDefault();
            if (ConstructionScenario.MoveUp(j))
            {
                if (j.IsRoad) j.Way.Raised = true;
                else if (over?.IsRoad == true) over.Way.Raised = false;
            }
            _next = 0;
            return null;
        }

        /// <summary>
        /// Р33 «окно предлагает партию»: a batch with the place <paramref name="placeId"/> that the depot's sums close — while
        /// the depot lacks resources, the warehouse's module that gives the most of what is lacking joins the batch
        /// (Core/JobRules.BestCover). Null with <paramref name="why"/> — no module of the warehouse closes it.
        /// </summary>
        public static List<DeploySource> Pick(string body, string biome, int placeId, out string why)
        {
            why = null;
            var start = ConstructionScenario.Find(placeId);
            if (start == null || start.Body != body || start.Biome != biome)
            {
                why = Localizer.Format("#LOC_Homestead_Store_SlotGone");
                return null;
            }
            var batch = new List<DeploySource> { DeploySource.OfPlace(start) };
            var gives = new Dictionary<int, IDictionary<string, int>>();
            for (int step = 0; step < 16; step++)
            {
                var plan = Check(body, biome, batch);
                if (plan.Refusal == null) return batch;
                if (plan.Missing == null || plan.Missing.Count == 0)
                {
                    why = plan.Refusal;
                    return null;
                }
                var left = ConstructionScenario.PlacesOf(body, biome).Where(p => batch.All(b => b.PlaceId != p.Id) && CampDeploy.IsModule(p.Part) && !Halves.IsHalf(p.Part)).ToList();
                var offers = left.Select(p => gives.TryGetValue(p.Id, out var g) ? g : gives[p.Id] = Gives(p, body, biome)).ToList();
                int best = JobRules.BestCover(plan.Missing, offers);
                if (best < 0)
                {
                    why = plan.Refusal;
                    return null;
                }
                batch.Add(DeploySource.OfPlace(left[best]));
            }
            why = Check(body, biome, batch).Refusal;
            return null;
        }

        /// <summary>What a place's module gives on this body (its recipe's outputs × its stack); empty — none, or not read.</summary>
        static IDictionary<string, int> Gives(Place p, string body, string biome)
        {
            var gives = new Dictionary<string, int>(StringComparer.Ordinal);
            try
            {
                var m = JoiningModule.FromSnapshot(p.Part);
                var recipe = m == null ? null : Homestead_ConverterModule.RecipeOnBody(m, body, out _, out _, false, biome, Routes.Fleets.Registry);
                if (recipe != null)
                    foreach (var kv in recipe.OutputIngredients)
                        gives[kv.Key] = kv.Value * Math.Max(1, p.Quantity);
            }
            catch (Exception e)
            {
                SayOnce("gives " + p.Id, $"[Homestead] jobs: what place {p.Id} ({p.PartName}) gives not read — not picked: {e}");
            }
            return gives;
        }

        // ------------------------------------------------------------------ for the window

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        static string Num(double v) => UI.Core.NumberFormat.Number(v, Math.Abs(v - Math.Round(v)) < 0.005 ? 0 : 1, Ru);

        /// <summary>«4,5 т» — tonnes to a tenth (a work's CP·days are its tonnes, Р40).</summary>
        internal static string Tonnes(double t) => Colonies.Units.Tonnes(Math.Round(Math.Max(0, t) * 10) * 100);

        /// <summary>«1,5 сут»; «—» for none at all.</summary>
        internal static string Days(double days) =>
            double.IsInfinity(days) || double.IsNaN(days) ? "—"
                : Localizer.Format("#LOC_Homestead_Job_Days", UI.Core.NumberFormat.Number(days, days < 10 && Math.Abs(days - Math.Round(days)) >= 0.05 ? 1 : 0, Ru));

        /// <summary>The line of a work in the tab: its number in the queue, the batch, its tonnes unpacked of all.</summary>
        internal static string Line(JobRecord j, int number)
        {
            Describe(j);
            if (j.IsPack)
                return Localizer.Format("#LOC_Homestead_Job_PackLine", number, j.Title, IntoText(j.Into), Tonnes(j.Done), Tonnes(j.Work));
            if (j.IsCarry)
                return Localizer.Format("#LOC_Homestead_Carry_Line", number, j.Vessel, Tonnes(j.Done), Tonnes(j.Work));
            if (j.IsLine)
                return P("JobLine", number, j.Titles, UI.Core.NumberFormat.Number(Math.Floor(j.Work > 0 ? Math.Min(1, j.Done / j.Work) * 100 : 0), 0, Ru));
            if (j.IsRoad)
                return RoadLine(j, number);
            if (j.IsPadWork)
                return PadLine(j, number);
            if (j.IsStrip)
                return H("Line", number, j.Titles, Tonnes(j.Done), Tonnes(j.Work));
            if (j.IsCrane)
                return Localizer.Format("#LOC_Homestead_Crane_Line", number, j.Titles, Tonnes(j.Done), Tonnes(j.Work));
            if (j.IsYard)
                return Localizer.Format("#LOC_Homestead_Yard_Line", number, j.Titles, Tonnes(j.Done), Tonnes(j.Work),
                    UI.Core.NumberFormat.Number(Math.Floor(YardShare(j) * 100), 0, Ru));
            if (j.IsModule)
                return Localizer.Format("#LOC_Homestead_Dept_Line", number, j.Titles, Tonnes(j.Done), Tonnes(j.Work),
                    UI.Core.NumberFormat.Number(Math.Floor(ModuleShare(j) * 100), 0, Ru));
            if (j.IsService)
                return Localizer.Format("#LOC_Homestead_Upkeep_Line", number, j.Titles, Service.FlightService.Number(j.Done * 1000), Service.FlightService.Number(j.Work * 1000),
                    UI.Core.NumberFormat.Number(Math.Floor(UpkeepShare(j) * 100), 0, Ru),
                    Localizer.Format(j.Upkeep?.IsShop == true ? "#LOC_Homestead_Upkeep_ByShop" : "#LOC_Homestead_Upkeep_ByYard"));
            if (j.IsBerm)
                return B("Line", number, j.Titles, Tonnes(j.Work > 0 ? j.BermT * Math.Min(1, j.Done / j.Work) : 0), Tonnes(j.BermT));
            if (j.IsSlab)
                return Localizer.Format("#LOC_Homestead_Slab_Line", number, j.Titles,
                    Tonnes(j.Work > 0 ? j.SlabT * Math.Min(1, j.Done / j.Work) : 0), Tonnes(j.SlabT));
            return Localizer.Format("#LOC_Homestead_Job_Line", number, j.Titles, Tonnes(j.Done), Tonnes(j.Work));
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>
        /// Test (MCP; the bridge's «wolf_jobs», ТЗ З9): the works, a line each — id, node, kind, CP·days done of work, begun (when),
        /// takes CP now, held of the depot, the waste's way, the places (id part ×stack), the heaviest module, the state the window
        /// says; and the CP·days no work took this second. <paramref name="node"/> — a part of «body:biome» (case ignored); "" — all.
        /// </summary>
        public static string McpJobs(string node)
        {
            if (!ConstructionScenario.IsLoaded) return "ConstructionScenario not loaded";
            string want = node ?? "";
            var list = ConstructionScenario.AllJobs.Where(j => j.Node.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var lines = new List<string> { $"{list.Count} of {ConstructionScenario.AllJobs.Count} works; spare [{string.Join(", ", _spare.Select(kv => $"{kv.Key} {kv.Value:0.######}").ToArray())}]" };
            foreach (var j in list)
            {
                Describe(j);
                lines.Add($"work {j.Id} {j.Kind} {j.Node} done={j.Done:0.######}/{j.Work:0.######} started={j.Started}" +
                          (j.Started ? $"@{j.StartedUT:0}" : "") + $" goes={j.Goes} held=[{Brigades.BookedText(j.Booked)}] waste=«{j.Waste}» " +
                          $"places=[{string.Join(", ", j.Places.Select(p => $"{p.Id} {p.PartName} ×{p.Quantity}").ToArray())}] " +
                          $"mass={j.MassT:0.###} t heaviest={j.HeaviestT:0.###} t «{j.HeaviestTitle}»" +
                          (j.IsPack ? $" part={j.PartId} {j.PartName} vessel=«{j.Vessel}» into={j.Into}" : "") +
                          (j.IsSlab ? $" slab={j.SlabT:0.###} t at {j.Where} angle={j.Angle:0.#} tank={j.TankT:0.###} stream={j.StreamT:0.###} got={j.GotT:0.######} " +
                                      $"flow={j.Flow}@{j.FlowUT:0} for={j.ForJob}" : "") +
                          (j.IsPadWork ? $" pad at {j.PadLat:0.000000},{j.PadLon:0.000000} top={j.PadTop:0.000} reach={j.PadReach:0.0} cells={j.PadCells.Count} soil={j.PadSoilT:0.###}" : "") +
                          (j.IsPadPour ? $" concrete={j.SlabT:0.###} tank={j.TankT:0.###} stream={j.StreamT:0.###} got={j.GotT:0.######} flow={j.Flow}@{j.FlowUT:0} for={j.ForJob}" : "") +
                          (j.IsBerm ? $" module={j.ModuleId} {Radiation.Core.BermRules.Key(j.Material)} {j.BermT:0.###} t got={j.GotT:0.######} " +
                                      $"flow={j.Flow}@{j.FlowUT:0} in={j.BermIn}" : "") +
                          (j.IsCarry ? $" vessel=«{j.Vessel}» {j.VesselId:N} mass={j.CarryT:0.###} t for={j.ForJob}" : "") +
                          (j.IsCrane ? $" part={j.PartId} {j.PartName} vessel=«{j.Vessel}» kn={j.CraneKN:0.##} mass={j.CraneT:0.###} t" : "") +
                          (j.IsYard ? $" order={j.OrderId} cap={j.YardCap:0.######} materials={YardShare(j):0.######}" : "") +
                          (j.IsModule ? $" build=«{j.Build?.Part} {j.Build?.RecipeKey}» paid={j.Build?.Paid:F2} cap={j.YardCap:0.######} " +
                                        $"materials={ModuleShare(j):0.######}" : "") +
                          (j.IsService && j.Upkeep != null ? $" by={j.Upkeep.Place} vessel=«{j.Upkeep.Vessel}» nodes=[{string.Join(", ", j.Upkeep.Nodes.Select(x => x.Part + "/" + x.Type).ToArray())}] " +
                                        $"paid={j.Upkeep.Paid:F2} kits={j.Upkeep.Kits} maint={j.Upkeep.Maint} rate={j.Upkeep.Rate:0.###} cap={j.YardCap:0.######} stocks=[" +
                                        string.Join("; ", j.Upkeep.Stocks.Values.Select(s => $"{s.Name} {s.Got:0.######}/{s.Need:0.######} flow {s.Flow}").ToArray()) + "]" : "") +
                          (j.Blocker != null ? $" blocker=«{j.Blocker.Name}» {j.Blocker.Id:N} crewed={j.Blocker.Crewed} active={j.Blocker.Active}" : "") +
                          (j.Squares.Count > 0 ? " squares=[" + string.Join("; ", j.Squares.Select(q =>
                              $"{q.Where}{(q.Field.Count > 0 ? "+" + q.Field.Count : "")} slab={q.NeedsSlab} slabJob={q.SlabJob} cell={q.CellId}").ToArray()) + "]" : "") +
                          $" | {j.Titles} | {j.State ?? "-"}");
            }
            return string.Join("\n", lines);
        }

        static List<DeploySource> Places(string ids)
        {
            var list = new List<DeploySource>();
            foreach (var raw in (ids ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(raw.TrimStart('p'), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                    throw new ArgumentException($"place «{raw}»: a place id");
                list.Add(new DeploySource { PlaceId = id });
            }
            return list;
        }

        /// <summary>Test (MCP): the check of «Распаковать» for places «12,13» of body:biome — its refusal, or what the press does.</summary>
        public static string McpCheck(string body, string biome, string places)
        {
            var plan = Check(body, biome, Places(places), out _);
            return string.Concat(plan.Notes.Select(n => "note: " + n + "\n").ToArray())
                   + (plan.Refusal != null ? "refused: " + plan.Refusal + (plan.Missing != null ? $" [missing {Brigades.BookedText(plan.Missing)}]" : "")
                       : plan.LightFor != null ? "light to count: " + plan.LightFor
                       : plan.AskRoutes != null ? $"asks a waste route ({plan.AskRoutes.Count})"
                       : $"ok: {plan.Titles}, {plan.MassT.ToString("0.###", CultureInfo.InvariantCulture)} t");
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): «Распаковать» places «12,13» of body:biome; <paramref name="wasteChoice"/> —
        /// a waste plan's signature, or empty. The messages.</summary>
        public static string McpQueue(string body, string biome, string places, string wasteChoice)
        {
            var lines = Queue(body, biome, Places(places), string.IsNullOrEmpty(wasteChoice) ? null : wasteChoice);
            return lines.Count == 0 ? "(a dialog asks)" : string.Join("\n", lines.ToArray());
        }

        /// <summary>Test (MCP, god mode): cancels a work.</summary>
        public static string McpCancel(int id) => Cancel(id);

        /// <summary>Test (MCP): a work up its queue.</summary>
        public static string McpUp(int id) => Up(id) ?? $"work {id} up";

        /// <summary>Test (MCP, god mode, mcp_* saves): adds <paramref name="cpDays"/> to a work's CP·days (ТЗ З9 «сдвинуть
        /// прогресс работы»), then checks at once.</summary>
        public static string McpProgress(int id, double cpDays)
        {
            var j = ConstructionScenario.Job(id);
            if (j == null) return $"no work {id}";
            j.Done = Math.Max(0, j.Done + cpDays);
            _next = 0;
            Tick();
            return ConstructionScenario.Job(id) == null ? $"work {id} done" : McpJobs(j.Node);
        }

        /// <summary>Test (MCP): «подобрать партию» for place <paramref name="placeId"/> of body:biome.</summary>
        public static string McpPick(string body, string biome, int placeId)
        {
            var batch = Pick(body, biome, placeId, out string why);
            return batch == null ? "none: " + why : "batch: " + string.Join(", ", batch.Select(b => "p" + b.PlaceId).ToArray());
        }

        /// <summary>Test (MCP): the queues checked now.</summary>
        public static string McpTick()
        {
            _next = 0;
            Tick();
            return McpJobs("");
        }
    }
}
