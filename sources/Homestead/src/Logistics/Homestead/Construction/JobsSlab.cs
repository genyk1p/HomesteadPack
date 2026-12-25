using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>The squares and slabs of a batch to be queued (Jobs.SlabsOf): where each module stands, the concrete of the new slabs
    /// from the source the player picked, why not, and what the tab says of it.</summary>
    internal sealed class SlabPlan
    {
        public List<PickedSquare> Squares = new List<PickedSquare>();
        /// <summary>The squares that need a new slab (indexes into <see cref="Squares"/>) and their concrete, in that order.</summary>
        public readonly List<int> NewSlabs = new List<int>();
        public ConcreteSplit Split;
        public double TanksT, StreamTPerDay;
        public string Refusal, Note;
    }

    /// <summary>
    /// The slabs of the queue (ECONOMY_draft.txt 24.5, 24.7: Р41, Р43–Р47, Р58, Р60, Р63, Р92; 24.10 Н2, Н8; stage 7, portion 7.2). With
    /// «Стройка базы» on, on the ground off Kerbin's: every module of a batch «Распаковать» gets its square of the base's plan when it is
    /// queued (BasePlan.Pick), a module of a recipe on a slab (Р58) — a slab: an empty one of the plan, or a new one cast by a work of its
    /// own («slab»). Its concrete comes from the source the player picked (Р60): of the tanks of the vessels at the base — taken at once
    /// (Н8) — and by the node's free stream: the slab books it (all that is free, one slab after another, Н2) and gathers its tonnes, then
    /// gives it back. With its concrete all there the slab is the brigades' work, 0,2 CP·day a tonne (Р41, Р63); done, the cell holds it
    /// and it sets 3 days. The new slabs go before the first work not begun that is no slab (Р44 «по умолчанию — плиты наперёд»). The
    /// batch begins its step «модуль» only once the slabs of its squares have set; a vessel in a square pauses a work (Р92), the batch
    /// joins only with its squares free (Р47). Cancelled: a slab's concrete is gone (Р41) and the batch it is for goes back to the
    /// warehouse; a batch cancelled leaves its slabs' works to go on, their slabs empty (a later module on one needs none).
    /// </summary>
    internal static partial class Jobs
    {
        /// <summary>Р60: where the concrete of the slabs comes from — the tab's choice for this session (not saved).</summary>
        internal static ConcreteSource Source = ConcreteSource.Mix;

        static double Now => Planetarium.GetUniversalTime();

        static double DaySeconds => Routes.Fleets.DaySeconds;

        /// <summary>
        /// The squares of a checked batch at its node and the concrete of its new slabs from <paramref name="source"/>; null — no
        /// squares there (the switch off, an orbit, Kerbin's ground). A refusal: no room on the plan, the ground unread, the tanks short,
        /// no stream of concrete at the node (free, or booked by the slabs before them — it comes back to the next). Asked by the tab
        /// twice a second: a cell's tonnes are counted once a session (BasePlan).
        /// </summary>
        /// <paramref name="fixedSquares"/> — the squares the player set on the plan's window (a module each, in the batch's order):
        /// checked again (BasePlan.Recheck) instead of picked.
        internal static SlabPlan SlabsOf(DeployPlan plan, ConcreteSource source, IList<PickedSquare> fixedSquares = null)
        {
            if (plan == null || plan.Depot == null || !BasePlan.Slabs(plan.Body, plan.Biome)) return null;
            var rules = CampSites.Rules;
            if (rules?.Slab == null) return new SlabPlan { Refusal = Localizer.Format("#LOC_Homestead_Build_RulesUnread") };
            var modules = new List<SquareWant>();
            foreach (var item in plan.Items)
                for (int n = 0; n < Math.Max(1, item.Quantity); n++)
                    modules.Add(new SquareWant(item.Module, rules.NeedsSlab(item.Module.Key)));
            var sp = new SlabPlan();
            bool hasPlan = BasePlan.SiteOf(plan.Body, plan.Biome) != null;
            // no plan and no slab: a square would say nothing
            if (!hasPlan && modules.All(m => !m.Slab)) return null;
            string refusal = null;
            if (fixedSquares != null && hasPlan)
            {
                bool same = fixedSquares.Count == modules.Count && !fixedSquares.Where((q, i) => q.NeedsSlab != modules[i].Slab).Any();
                // what each is to the reactors' zones — the batch's, not the window's word
                for (int i = 0; same && i < fixedSquares.Count; i++)
                {
                    fixedSquares[i].Key = modules[i].Key;
                    fixedSquares[i].Kind = modules[i].Kind;
                }
                refusal = same ? BasePlan.Recheck(plan.Body, plan.Biome, fixedSquares) : Localizer.Format("#LOC_Homestead_Plan_BatchChanged");
                sp.Squares = refusal == null ? fixedSquares.ToList() : null;
            }
            else
                sp.Squares = BasePlan.Pick(plan.Body, plan.Biome, modules, plan.Vessel, out refusal);
            if (sp.Squares == null)
            {
                sp.Refusal = refusal;
                sp.Squares = new List<PickedSquare>();
                return sp;
            }
            if (!hasPlan) sp.Squares = sp.Squares.Where(q => q.NeedsSlab).ToList();
            var needs = new List<double>();
            for (int i = 0; i < sp.Squares.Count; i++)
                if (sp.Squares[i].NeedsSlab && sp.Squares[i].CellId == 0)
                {
                    sp.NewSlabs.Add(i);
                    needs.Add(sp.Squares[i].SlabT);
                }
            sp.TanksT = BasePlan.TanksT(plan.Body, plan.Biome);
            // Н2: the stream the slabs of the queue have booked comes back to the next one — it is the node's stream as well; the new
            // slabs gather after what the slabs before them still lack
            var slabs = ConstructionScenario.JobsOf(plan.Body, plan.Biome).Where(j => j.IsSlab).ToList();
            // ПЛ12 а: the landing pads give the slabs their stream — it is free to them, and nothing the pads lack is ahead of them
            double booked = ConstructionScenario.JobsOf(plan.Body, plan.Biome).Where(j => j.IsSlab || j.IsPadPour).Sum(j => j.Flow) * BasePlan.StepT;
            double ahead = slabs.Sum(j => Math.Max(0, j.StreamT - j.GotT));
            sp.StreamTPerDay = BasePlan.StreamTPerDay(plan.Depot, out _) + booked;
            sp.Split = SlabRules.Split(needs, source, sp.TanksT, sp.StreamTPerDay);
            if (sp.Split.StreamT > SlabRules.Eps && sp.StreamTPerDay > 0)
                sp.Split.StreamDays = (ahead + sp.Split.StreamT) / sp.StreamTPerDay;
            int reused = sp.Squares.Count(q => q.NeedsSlab && q.CellId > 0);
            if (sp.NewSlabs.Count == 0)
            {
                sp.Note = reused > 0 ? Localizer.Format("#LOC_Homestead_Slab_NoteReused", reused) : null;
                return sp;
            }
            if (sp.Split.Short == ConcreteShort.Tanks)
                sp.Refusal = Localizer.Format("#LOC_Homestead_Slab_TanksShort", T(sp.Split.NeedT), T(sp.TanksT), T(sp.Split.ShortT));
            else if (sp.Split.Short == ConcreteShort.Stream)
                sp.Refusal = Localizer.Format(source == ConcreteSource.Stream ? "#LOC_Homestead_Slab_NoStream" : "#LOC_Homestead_Slab_NoStreamMix",
                    T(sp.Split.NeedT), T(sp.TanksT), T(sp.Split.ShortT));
            double work = needs.Sum(t => SlabRules.Work(rules.Slab, t));
            string from = sp.Split.StreamT <= SlabRules.Eps ? Localizer.Format("#LOC_Homestead_Slab_NoteFromTanks", T(sp.Split.TankT))
                : sp.Split.TankT <= SlabRules.Eps ? Localizer.Format("#LOC_Homestead_Slab_NoteFromStream", T(sp.Split.StreamT), Days(sp.Split.StreamDays))
                : Localizer.Format("#LOC_Homestead_Slab_NoteFromBoth", T(sp.Split.TankT), T(sp.Split.StreamT), Days(sp.Split.StreamDays));
            double cp = Brigades.CpHere(plan.Body, plan.Biome);
            sp.Note = Localizer.Format("#LOC_Homestead_Slab_Note", sp.NewSlabs.Count, T(sp.Split.NeedT), from, Num(rules.Slab.CureDays))
                      + (cp > 0 ? " " + Localizer.Format("#LOC_Homestead_Slab_NoteDays", Num(cp), Days(JobRules.DaysLeft(work, cp))) : "")
                      + (reused > 0 ? " " + Localizer.Format("#LOC_Homestead_Slab_NoteReused", reused) : "");
            return sp;
        }

        /// <summary>«12,5 т».</summary>
        static string T(double t) => Colonies.Units.Tonnes(Math.Round(Math.Max(0, t) * 10) * 100);

        /// <summary>
        /// Queues the squares and slabs of a batch just queued (<paramref name="job"/>, its places off the warehouse): the squares on
        /// the work, a work «slab» for each new slab before the first work not begun that is no slab (Р44), the tanks' concrete taken
        /// (Н8). Returns the messages.
        /// </summary>
        static List<string> QueueSlabs(JobRecord job, SlabPlan sp)
        {
            var messages = new List<string>();
            if (sp == null || sp.Squares.Count == 0) return messages;
            var rules = CampSites.Rules;
            foreach (var q in sp.Squares)
                job.Squares.Add(new JobRecord.Square { HasCell = q.HasCell, X = q.Cell.X, Y = q.Cell.Y, NeedsSlab = q.NeedsSlab, Title = q.Title, CellId = q.CellId,
                    Key = q.Key ?? "", People = q.Kind?.People == true, Field = q.Field });
            // the marks under the squares go when the batch is sure to stay: Queue takes it back at a failure
            void Drop() => BasePlan.DropMarks(job.Body, job.Biome, job.Squares.SelectMany(q => q.Cells));
            if (sp.NewSlabs.Count == 0)
            {
                Drop();
                return messages;
            }
            // РД6: the berm of living quarters stays before them; ПЛ12 а: before a landing pad, one begun too
            var before = ConstructionScenario.JobsOf(job.Body, job.Biome).FirstOrDefault(w => w.IsPadWork || !w.IsSlab && !w.Started && !IsHabitatBerm(w));
            double tanks = 0;
            // a failure here: Queue takes the batch and its slabs back (the tanks are touched last)
            for (int k = 0; k < sp.NewSlabs.Count; k++)
            {
                var q = job.Squares[sp.NewSlabs[k]];
                var (tank, stream) = sp.Split.Slabs[k];
                double t = sp.Squares[sp.NewSlabs[k]].SlabT, angle = sp.Squares[sp.NewSlabs[k]].Angle;
                var slab = new JobRecord
                {
                    Kind = JobRecord.Slab, Body = job.Body, Biome = job.Biome, QueuedUT = Now, HasCell = q.HasCell, X = q.X, Y = q.Y,
                    SlabT = t, Angle = angle, TankT = tank, StreamT = stream, Work = SlabRules.Work(rules.Slab, t), ForJob = job.Id,
                };
                if (!ConstructionScenario.InsertJob(slab, before))
                    throw new InvalidOperationException($"the slab at {q.Where} of work {job.Id} was not queued (the scenario not loaded)");
                q.SlabJob = slab.Id;
                tanks += tank;
                Describe(slab);
                Debug.Log($"[Homestead] jobs: work {slab.Id} queued at {slab.Node}: slab {t:0.###} t at {slab.Where} for work {job.Id} " +
                          $"(tanks {tank:0.###} t, stream {stream:0.###} t, {slab.Work:0.###} CP·days)");
            }
            if (tanks > SlabRules.Eps)
            {
                double took = BasePlan.TakeTanks(job.Body, job.Biome, tanks);
                if (took < tanks - 1e-4)
                {
                    // the tanks changed since the check (a hopper, another press): the rest is gathered by the stream
                    double lack = tanks - took;
                    Debug.LogError($"[Homestead] jobs: the tanks at {job.Node} gave {took:0.###} of {tanks:0.###} t — {lack:0.###} t by the stream instead");
                    messages.Add(Localizer.Format("#LOC_Homestead_Slab_TanksLess", T(took), T(tanks), T(lack)));
                    foreach (var slab in ConstructionScenario.JobsOf(job.Body, job.Biome).Where(w => w.IsSlab && w.ForJob == job.Id).Reverse())
                    {
                        if (lack <= SlabRules.Eps) break;
                        double move = Math.Min(lack, slab.TankT);
                        slab.TankT -= move;
                        slab.StreamT += move;
                        lack -= move;
                    }
                }
                messages.Add(Localizer.Format("#LOC_Homestead_Slab_TanksTaken", T(took)));
            }
            messages.Add(sp.Note);
            Drop();
            return messages;
        }

        // ------------------------------------------------------------------ the check, once a second

        /// <summary>
        /// A slab of the queue in its order (TickNode): its concrete gathered by the stream (booked while it gathers), then — all there,
        /// a brigade at the node, nothing in its square — the brigades' CP in the queue's order. Returns whether a work up to this one
        /// takes the CP.
        /// </summary>
        static bool LookAtSlab(JobRecord j, IDepot depot, bool brigade, double cp, bool going)
        {
            j.Blocker = null;
            Gather(j, depot);
            if (!j.ConcreteIn)
            {
                double left = j.StreamT - j.GotT;
                double perDay = j.Flow * BasePlan.StepT;
                j.State = j.Flow > 0
                    ? Localizer.Format("#LOC_Homestead_Slab_StateGathering", T(j.TankT + j.GotT), T(j.SlabT), Days(perDay > 0 ? left / perDay : double.PositiveInfinity))
                    : Localizer.Format("#LOC_Homestead_Slab_StateNoStream", T(j.TankT + j.GotT), T(j.SlabT));
                return going;
            }
            var vessel = j.HasCell ? BasePlan.VesselIn(j.Body, j.Biome, new[] { j.Cell }) : null;
            if (vessel != null)
            {
                j.State = Blocked(j, vessel);
                return going;
            }
            if (!brigade)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateNoBrigade");
                return going;
            }
            if (!j.Started)
            {
                if (going)
                {
                    j.State = Localizer.Format("#LOC_Homestead_Job_StateQueued");
                    return going;
                }
                j.Started = true;
                j.StartedUT = Now;
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} began: slab {j.SlabT:0.###} t at {j.Where}");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Slab_Started", j.Node, j.Where, T(j.SlabT)));
            }
            j.Goes = true;
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(JobRules.DaysLeft(j.Left, cp)))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        /// <summary>Н2: the slab gathers its concrete by the stream — books what is free when it has nothing booked, gathers by the
        /// clock, gives the booking back once it has all. In every scene of the scenario: the UT counts, not the frames.</summary>
        static void Gather(JobRecord j, IDepot depot)
        {
            if (j.ConcreteIn || j.StreamT <= SlabRules.Eps)
            {
                // all in (a save's sums a hair off): nothing more to gather — no booking may outlive it
                if (j.Flow > 0) ReleaseFlow(j, depot);
                return;
            }
            double now = Now;
            if (j.Flow > 0)
            {
                double days = DaySeconds > 0 && j.FlowUT >= 0 ? (now - j.FlowUT) / DaySeconds : 0;
                j.GotT = SlabRules.Gather(j.GotT, j.StreamT, j.Flow * BasePlan.StepT, days);
                j.FlowUT = now;
                if (j.GotT >= j.StreamT - SlabRules.Eps)
                {
                    j.GotT = j.StreamT;
                    ReleaseFlow(j, depot);
                    Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Slab_Gathered", j.Node, j.Where, T(j.SlabT)));
                }
                return;
            }
            BasePlan.StreamTPerDay(depot, out int free);
            if (free <= 0) return;
            var want = new Dictionary<string, int>(StringComparer.Ordinal) { [BasePlan.Concrete] = free };
            if (depot.NegotiateConsumer(want) is FailedNegotiationResult) return;
            j.Flow = free;
            j.FlowUT = now;
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node}: the slab at {j.Where} books {free} steps a day of concrete to gather " +
                      $"{j.StreamT - j.GotT:0.###} t");
        }

        /// <summary>The booking of the stream of a slab (or a berm: JobsBerm, a landing pad: JobsPad) back to the depot (or kept to give back when it is
        /// there).</summary>
        static void ReleaseFlow(JobRecord j, IDepot depot)
        {
            if (j.Flow <= 0) return;
            string res = FlowResource(j), what = j.IsBerm ? $"the berm of «{j.Title}»" : j.IsPadPour ? "the landing pad" : "the slab at " + j.Where;
            double all = j.IsBerm ? j.BermT : j.StreamT;
            var booked = new Dictionary<string, int>(StringComparer.Ordinal) { [res] = j.Flow };
            if (depot != null)
            {
                Brigades.Release(booked, j.Node, "work " + j.Id, depot);
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node}: {what} gives back {j.Flow} steps a day of {res} ({j.GotT:0.###} of {all:0.###} t gathered)");
            }
            else
            {
                ConstructionScenario.AddPendingRelease(j.Body, j.Biome, booked);
                Debug.LogError($"[Homestead] jobs: work {j.Id}: no depot {j.Node} now — its booking of {j.Flow} steps a day of {res} kept to give back when the depot is there");
            }
            j.Flow = 0;
        }

        /// <summary>Р41: the slab's work is done — the cell holds the slab, set <see cref="SlabNumbers.CureDays"/> later; the batch it is
        /// for stands on it.</summary>
        static void FinishSlab(JobRecord j)
        {
            j.Goes = false;
            if (j.Flow > 0)
            {
                // Gather gives it back once the concrete is in: a booking still here is a sum off in the save
                Debug.LogError($"[Homestead] jobs: work {j.Id} at {j.Node} is cast with {j.Flow} steps a day of concrete still booked — given back now");
                IDepot depot = null;
                Routes.Fleets.Registry?.TryGetDepot(j.Body, j.Biome, out depot);
                ReleaseFlow(j, depot);
            }
            var rules = CampSites.Rules;
            double cure = (rules?.Slab?.CureDays ?? 0) * DaySeconds;
            var cell = new PlanCell
            {
                Body = j.Body, Biome = j.Biome, HasCell = j.HasCell, X = j.X, Y = j.Y, SlabT = j.SlabT, Angle = j.Angle, CuredUT = Now + cure,
            };
            if (!ConstructionScenario.AddCell(cell))
            {
                j.State = Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
                return;
            }
            var batch = j.ForJob > 0 ? ConstructionScenario.Job(j.ForJob) : null;
            var square = batch?.Squares.FirstOrDefault(q => q.SlabJob == j.Id);
            if (square != null)
            {
                square.SlabJob = 0;
                square.CellId = cell.Id;
            }
            ConstructionScenario.RemoveJob(j);
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: slab {j.SlabT:0.###} t at {j.Where} (cell {cell.Id}), set at {cell.CuredUT:0}" +
                      (square != null ? $", for work {batch.Id}" : ""));
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Slab_Done", j.Node, j.Where, Days(rules?.Slab?.CureDays ?? 0)));
        }

        /// <summary>
        /// Р41, Р92: why a batch on squares may not begin its step «модуль» now — a slab still to cast or setting, a vessel in a square
        /// (kept in <see cref="JobRecord.Blocker"/> for «Отнести»); null — it may. Begun already: only a vessel in a square pauses it.
        /// </summary>
        static string SquaresWait(JobRecord j)
        {
            j.Blocker = null;
            if (j.IsPack || j.IsCarry || j.IsCrane || j.IsBerm || j.IsPadWork || j.Squares.Count == 0) return null;
            if (!j.Started)
            {
                double now = Now;
                double setting = 0;
                int toCast = 0;
                foreach (var q in j.Squares.Where(q => q.NeedsSlab))
                {
                    if (q.SlabJob > 0)
                    {
                        // its slab's work not there (a JOB of the save that did not read): no slab will come
                        if (ConstructionScenario.Job(q.SlabJob)?.IsSlab != true)
                            return Lost(j, q, $"its slab's work {q.SlabJob} is not in the queue");
                        toCast++;
                        continue;
                    }
                    var cell = q.CellId > 0 ? ConstructionScenario.CellRecord(q.CellId) : null;
                    if (cell == null || !cell.HasSlab)
                        return Lost(j, q, cell == null ? $"no record {q.CellId} of the plan" : $"the plan's record {q.CellId} holds no slab");
                    if (cell.CuredUT > now) setting = Math.Max(setting, cell.CuredUT - now);
                }
                if (toCast > 0) return Localizer.Format("#LOC_Homestead_Slab_StateWaitsSlabs", toCast);
                if (setting > 0) return Localizer.Format("#LOC_Homestead_Slab_StateSetting", Days(DaySeconds > 0 ? setting / DaySeconds : 0));
            }
            var vessel = BasePlan.VesselIn(j.Body, j.Biome, j.Squares.SelectMany(q => q.Cells));
            return vessel != null ? Blocked(j, vessel) : null;
        }

        /// <summary>A square whose slab will not come — a record of the save that did not read (a cancel takes its batch with it):
        /// KSP.log once a work, the state says what to do.</summary>
        static string Lost(JobRecord j, JobRecord.Square q, string why)
        {
            SayOnce("lost " + j.Id + " " + q.Where, $"[Homestead] jobs: work {j.Id} at {j.Node}: the square {q.Where} of «{q.Title}» waits " +
                                                    $"for a slab that will not come — {why} (a JOB or CELL of the save that did not read?)");
            return Localizer.Format("#LOC_Homestead_Slab_StateLost", q.Title, q.Where);
        }

        /// <summary>Р47: the batch stood up — its squares hold its modules on the plan (a slab's record gets its module).</summary>
        static void StandOnSquares(JobRecord j)
        {
            double now = Now;
            foreach (var q in j.Squares)
            {
                var cell = q.CellId > 0 ? ConstructionScenario.CellRecord(q.CellId) : null;
                if (cell != null)
                {
                    cell.Module = q.Title;
                    cell.ModuleUT = now;
                    cell.Field = q.Field;
                }
                else if (q.HasCell)
                {
                    cell = new PlanCell { Body = j.Body, Biome = j.Biome, HasCell = true, X = q.X, Y = q.Y, Field = q.Field, Module = q.Title, ModuleUT = now };
                    if (!ConstructionScenario.AddCell(cell)) cell = null;
                }
                if (cell != null) Valve.DebtValve.Stood(j.Body, j.Biome, q.Title, cell.Id);
            }
        }

        /// <summary>Р41, Р46: a slab cancelled — its booking back, its concrete gone; the batch it was for back on the warehouse (its
        /// square has no slab now). A batch cancelled — its slabs' works go on alone (said: the player may cancel them too). Returns
        /// the messages.</summary>
        static List<string> CancelSlabLinks(JobRecord j)
        {
            var said = new List<string>();
            if (j.IsSlab)
            {
                IDepot depot = null;
                var reg = Routes.Fleets.Registry;
                if (j.Flow > 0 && reg != null) reg.TryGetDepot(j.Body, j.Biome, out depot);
                ReleaseFlow(j, depot);
                if (j.ForJob > 0 && ConstructionScenario.Job(j.ForJob) is JobRecord batch && !batch.Started)
                    said.Add(Cancel(batch.Id));
                return said;
            }
            int left = 0;
            foreach (var slab in ConstructionScenario.JobsOf(j.Body, j.Biome).Where(w => w.IsSlab && w.ForJob == j.Id))
            {
                slab.ForJob = 0;
                left++;
            }
            if (left > 0) said.Add(Localizer.Format("#LOC_Homestead_Slab_LeftAlone", left));
            return said;
        }

        /// <summary>Test (MCP): the concrete's source of the slabs — «tanks», «stream» or «mix».</summary>
        public static string McpSource(string source)
        {
            if (!Enum.TryParse(source ?? "", true, out ConcreteSource s)) return $"source «{source}»: tanks, stream or mix";
            Source = s;
            return "the slabs' concrete from " + s;
        }

        /// <summary>Test (MCP): what «Распаковать» of places «12,13» would do with the slabs — the squares, the concrete, why not.</summary>
        public static string McpSlabs(string body, string biome, string places)
        {
            var plan = Check(body, biome, Places(places));
            var sp = SlabsOf(plan, Source);
            if (sp == null) return $"no squares ({(plan.Refusal ?? "slabs do not bind here")})";
            var lines = new List<string> { $"source {Source}; tanks {sp.TanksT:0.###} t, free stream {sp.StreamTPerDay:0.###} t/day; refusal: {sp.Refusal ?? "-"}" };
            foreach (var q in sp.Squares)
                lines.Add($"square {q.Where} field [{AreaRules.Text(q.Field)}] slab={q.NeedsSlab} new {q.SlabT:0.###} t angle {q.Angle:0.#} reuse cell {q.CellId} «{q.Title}»");
            if (sp.Split != null)
                lines.Add($"concrete {sp.Split.NeedT:0.###} t: tanks {sp.Split.TankT:0.###}, stream {sp.Split.StreamT:0.###} ({sp.Split.StreamDays:0.###} days)");
            lines.Add("note: " + (sp.Note ?? "-"));
            return string.Join("\n", lines);
        }
    }
}
