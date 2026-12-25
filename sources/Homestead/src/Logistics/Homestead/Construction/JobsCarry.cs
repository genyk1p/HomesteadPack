using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// «Отнести» (ECONOMY_draft.txt 24.11, Р89, Р92; stage 7, portion 7-2в): a vessel with no kerbal aboard, or debris, standing in a
    /// square of a work of the node's queue (or on a landing pad or a mark: ПЛ16) pauses that work (JobsSlab.SquaresWait, LookAtSlab — the window's button under it); the
    /// brigades carry it «по координатам» to the nearest place outside the works where every cell it holds is free and dry (Core/CarryRules,
    /// within 300 m, inside the base's circle). A vessel afloat is not carried (the brigades carry off the ground). The work: the vessel's tonnes in CP·days (Р40 «время = масса ÷ CP»), heavier than the
    /// brigades lift — it waits for a crane (Р52 б). A vessel with kerbals aboard goes by itself (no carry); so does the active one (the
    /// player's). No collision: the vessel's place is set, not driven (BasePlan.Carry). The work goes by itself when the vessel is no
    /// more, has left the ground of the base, or no longer stands in a square.
    /// </summary>
    internal static partial class Jobs
    {
        /// <summary>Р92: how far a vessel is carried at most, cells (as the plan's «доцентровка», 300 m: a shift's length, not a square's
        /// side).</summary>
        const int CarryRings = 30;

        /// <summary>Р92: the state of a work a vessel pauses, by who it is — kerbals aboard, the player's, carried by a work of the queue, or one
        /// to carry («Отнести» under it); kept in <see cref="JobRecord.Blocker"/> for the window's button.</summary>
        static string Blocked(JobRecord j, BasePlan.PlanVessel v)
        {
            j.Blocker = v;
            if (v.Crewed) return Localizer.Format("#LOC_Homestead_Job_StateVesselCrew", v.Name);
            if (v.Active) return Localizer.Format("#LOC_Homestead_Job_StateVesselActive", v.Name);
            if (v.Splashed) return Localizer.Format("#LOC_Homestead_Job_StateVessel", v.Name);
            if (CarryOf(v.Id) != null) return Localizer.Format("#LOC_Homestead_Job_StateVesselCarried", v.Name);
            return Localizer.Format("#LOC_Homestead_Job_StateVesselCarry", v.Name);
        }

        /// <summary>The work of the queue carrying vessel <paramref name="id"/>; null — none.</summary>
        internal static JobRecord CarryOf(Guid id) => ConstructionScenario.AllJobs.FirstOrDefault(w => w.IsCarry && w.VesselId == id);

        /// <summary>Why vessel <paramref name="v"/> may not be carried at body:biome now; null — it may. <paramref name="mass"/> — its
        /// mass, t.</summary>
        internal static string CarryRefusal(string body, string biome, BasePlan.PlanVessel v, out double mass)
        {
            mass = double.NaN;
            if (v == null) return Localizer.Format("#LOC_Homestead_Store_SlotGone");
            if (v.Crewed) return Localizer.Format("#LOC_Homestead_Carry_Crewed", v.Name);
            if (v.Active) return Localizer.Format("#LOC_Homestead_Carry_Active", v.Name);
            if (v.Splashed) return Localizer.Format("#LOC_Homestead_Carry_Splashed", v.Name);
            if (CarryOf(v.Id) != null) return Localizer.Format("#LOC_Homestead_Carry_Already", v.Name);
            if (!BasePlan.InTheWay(body, biome, v)) return Localizer.Format("#LOC_Homestead_Carry_NotInSquare", v.Name);
            var (live, proto) = BasePlan.Locate(v.Id);
            mass = BasePlan.MassOf(live, proto);
            if (!(mass > 0) || double.IsInfinity(mass))
            {
                SayOnce("carry mass " + v.Id, $"[Homestead] jobs: the mass of «{v.Name}» ({v.Id:N}) does not read ({mass}) — it is not carried");
                return Localizer.Format("#LOC_Homestead_Carry_NoMass", v.Name);
            }
            return null;
        }

        /// <summary>
        /// «Отнести»: the vessel <paramref name="id"/> standing in a square of a work of body:biome is carried by the brigades — a work
        /// before <paramref name="forJob"/> (the work it is in the way of; none — before the first work not begun). The messages.
        /// </summary>
        public static List<string> Carry(string body, string biome, Guid id, int forJob)
        {
            if (!ConstructionScenario.IsLoaded) return new List<string> { Localizer.Format("#LOC_Homestead_Store_TabNotLoaded") };
            var site = BasePlan.SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            var v = site == null || b == null ? null : BasePlan.VesselsOn(b, site).FirstOrDefault(x => x.Id == id);
            if (v == null) return new List<string> { Localizer.Format("#LOC_Homestead_Carry_No", Localizer.Format("#LOC_Homestead_Carry_NotHere")) };
            string why = CarryRefusal(body, biome, v, out double mass);
            if (why != null) return new List<string> { Localizer.Format("#LOC_Homestead_Carry_No", why) };
            double work = JobRules.WorkOf(mass);
            // what the messages say, counted before the work is queued (a failure here queues nothing)
            double cp = Brigades.WorkingCp(body, biome);
            double brigadeCp = cp > 0 ? cp : Brigades.CpHere(body, biome);
            double lift = Unloading.NoWeightLimit(body, biome) ? double.PositiveInfinity : Brigades.LiftAt(body, biome, out _);
            double weight = WarehouseRules.WeightKN(mass, G(body));
            var job = new JobRecord
            {
                Kind = JobRecord.Carry, Body = body, Biome = biome, Work = work, QueuedUT = Planetarium.GetUniversalTime(), VesselId = id,
                Vessel = v.Name, CarryT = mass, ForJob = ConstructionScenario.Job(forJob)?.Node == $"{body}:{biome}" ? forJob : 0,
            };
            var queue = ConstructionScenario.JobsOf(body, biome);
            var before = job.ForJob > 0 ? ConstructionScenario.Job(job.ForJob) : queue.FirstOrDefault(w => !w.Started);
            if (!ConstructionScenario.InsertJob(job, before)) return new List<string> { Localizer.Format("#LOC_Homestead_Store_TabNotLoaded") };
            Describe(job);
            Debug.Log($"[Homestead] jobs: work {job.Id} queued at {job.Node}: carry «{job.Vessel}» ({id:N}, {mass:0.###} t, {work:0.###} CP·days) " +
                      $"for work {job.ForJob}, cells {string.Join(" ", v.Cells.Select(c => c.ToString()).ToArray())}");
            _next = 0;
            var messages = new List<string>();
            messages.Add(Localizer.Format("#LOC_Homestead_Carry_Queued", job.Node, job.Vessel, Tonnes(job.Work))
                         + (brigadeCp > 0 ? " " + Localizer.Format("#LOC_Homestead_Carry_QueuedDays", Num(brigadeCp), Days(JobRules.DaysLeft(job.Work, brigadeCp))) : ""));
            if (brigadeCp <= 0) messages.Add(Localizer.Format("#LOC_Homestead_Job_QueuedNoBrigade"));
            if (lift > 0 && !double.IsInfinity(lift) && weight > lift)
                messages.Add(Localizer.Format("#LOC_Homestead_Carry_QueuedHeavy", job.Vessel, Unloading.Kn(weight), Unloading.Kn(lift),
                                              Cranes.QueueHint(body, biome, weight)));
            return messages;
        }

        /// <summary>Where the vessel of a carry is now on the plan of its node. Null with <paramref name="gone"/> — the work goes (the
        /// vessel is no more, is not on the ground of the base, no longer stands in a square); null with <paramref name="wait"/> — a
        /// loaded vessel off the ground (bouncing as it is unpacked, taking off), or the node has no plan now (bases with coordinates
        /// switched off, the body not found): the work waits, its CP·days kept.</summary>
        static BasePlan.PlanVessel CarryVessel(JobRecord j, out string gone, out string wait)
        {
            gone = wait = null;
            var (live, proto) = BasePlan.Locate(j.VesselId);
            // a vessel loading is for a moment not on the plan (Brigades.Gone): the carry waits a few seconds before it goes
            string key = "carry " + j.Id;
            if (live == null && proto == null)
            {
                if (Brigades.GoneKey(key)) gone = Localizer.Format("#LOC_Homestead_Carry_GoneVessel");
                else wait = Localizer.Format("#LOC_Homestead_Carry_StateOffGround", j.Vessel);
                return null;
            }
            if (live != null && live.loaded && !live.LandedOrSplashed)
            {
                wait = Localizer.Format("#LOC_Homestead_Carry_StateOffGround", j.Vessel);
                return null;
            }
            var site = BasePlan.SiteOf(j.Body, j.Biome);
            var b = FlightGlobals.GetBodyByName(j.Body);
            if (site == null || b == null)
            {
                SayOnce("carry plan " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node}: no plan of the base now ({(b == null ? "no body " + j.Body : "bases with coordinates off, or the base gone")}) — the carry waits");
                wait = Localizer.Format("#LOC_Homestead_Plan_NoPlan", j.Node);
                return null;
            }
            var v = BasePlan.VesselsOn(b, site).FirstOrDefault(x => x.Id == j.VesselId);
            if (v == null)
            {
                if (Brigades.GoneKey(key)) gone = Localizer.Format("#LOC_Homestead_Carry_GoneAway");
                else wait = Localizer.Format("#LOC_Homestead_Carry_StateOffGround", j.Vessel);
                return null;
            }
            Brigades.SeenKey(key);
            if (!BasePlan.InTheWay(j.Body, j.Biome, v))
            {
                gone = Localizer.Format("#LOC_Homestead_Carry_GoneFree");
                return null;
            }
            return v;
        }

        /// <summary>The carry is not needed (the vessel gone, away, out of the squares): the work goes, said.</summary>
        static void CarryGone(JobRecord j, string why)
        {
            j.Goes = false;
            ConstructionScenario.RemoveJob(j);
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} goes: carry «{j.Vessel}» ({j.VesselId:N}) — {why}, after {j.Done:0.###} of {j.Work:0.###} CP·days");
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Carry_Gone", j.Vessel, j.Node, why));
        }

        /// <summary>A carry of the queue in its order (TickNode): the vessel still there and in a square, nobody aboard, a brigade, its
        /// weight within their lift, then the brigades' CP in the queue's order. Returns whether a work up to this one takes the CP.</summary>
        static bool LookAtCarry(JobRecord j, bool brigade, double lift, double cp, bool noLimit, double g, bool going)
        {
            if (!Brigades.Ready())
            {
                // the vessels are not there yet after a scene's load: not «gone»
                j.State = j.State ?? Localizer.Format("#LOC_Homestead_Job_StateQueued");
                return going;
            }
            var v = CarryVessel(j, out string gone, out string wait);
            if (gone != null)
            {
                CarryGone(j, gone);
                return going;
            }
            if (v == null)
            {
                j.State = wait;
                return going;
            }
            if (v.Crewed)
            {
                j.State = Localizer.Format("#LOC_Homestead_Carry_StateCrewed", v.Name);
                return going;
            }
            if (!brigade)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateNoBrigade");
                return going;
            }
            if (!noLimit && !(lift > 0))
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateNoLift");
                return going;
            }
            double weight = WarehouseRules.WeightKN(j.CarryT, g);
            CraneRecord take = null;
            if (!noLimit && weight > lift)
            {
                // Р52 б «кран по весу»: a crane fixed to this work (JobsHeavy)
                string heavy = HeavyWait(j, j.Vessel, weight, lift, going, out take);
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
                j.Started = true;
                j.StartedUT = Planetarium.GetUniversalTime();
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} began: carry «{j.Vessel}» ({j.VesselId:N})");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Carry_Started", j.Node, j.Vessel));
            }
            FixCrane(j, take, j.Vessel);
            j.Goes = true;
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(JobRules.DaysLeft(j.Left, cp)))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        /// <summary>
        /// Р92: a carry's CP·days are done — the vessel (still in a square, nobody aboard, not the active one) goes to the nearest place
        /// where every cell it holds is free and inside the circle (BasePlan.Carry). Not now — the work waits saying why (the next second
        /// tries again).
        /// </summary>
        static void FinishCarry(JobRecord j)
        {
            j.Goes = false;
            if (!Brigades.Ready()) return;
            var v = CarryVessel(j, out string gone, out string wait);
            if (gone != null)
            {
                CarryGone(j, gone);
                return;
            }
            if (v == null)
            {
                CarryWait(j, wait);
                return;
            }
            if (v.Crewed)
            {
                CarryWait(j, Localizer.Format("#LOC_Homestead_Carry_Crewed", v.Name));
                return;
            }
            if (v.Active)
            {
                CarryWait(j, Localizer.Format("#LOC_Homestead_Carry_Active", v.Name));
                return;
            }
            if (v.Splashed)
            {
                CarryWait(j, Localizer.Format("#LOC_Homestead_Carry_Splashed", v.Name));
                return;
            }
            var site = BasePlan.SiteOf(j.Body, j.Biome);
            var b = FlightGlobals.GetBodyByName(j.Body);
            var taken = BasePlan.TakenOf(j.Body, j.Biome, site, b, j.VesselId);
            var shift = CarryRules.Shift(v.Cells, c => PlanGrid.Inside(c, site.Radius) && taken.Free(c) && !taken.Marks.Contains(c) && !BasePlan.Wet(b, site, c), CarryRings);
            if (shift == null)
            {
                CarryWait(j, Localizer.Format("#LOC_Homestead_Carry_NoRoom", v.Name));
                return;
            }
            var (live, proto) = BasePlan.Locate(j.VesselId);
            bool moved;
            string why;
            double lat, lon;
            try
            {
                moved = BasePlan.Carry(live, proto, site, b, shift.Value, out lat, out lon, out why);
            }
            catch (Exception e)
            {
                moved = false;
                lat = lon = double.NaN;
                why = e.ToString();
            }
            if (!moved)
            {
                SayOnce("carry move " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node}: «{j.Vessel}» not carried by {shift.Value} cells: {why} (logged once a work)");
                CarryWait(j, Localizer.Format("#LOC_Homestead_Carry_MoveFailed", v.Name));
                return;
            }
            ConstructionScenario.RemoveJob(j);
            double m = Math.Sqrt((double)shift.Value.X * shift.Value.X + (double)shift.Value.Y * shift.Value.Y) * PlanGrid.CellM;
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: «{j.Vessel}» ({j.VesselId:N}, loaded {v.Loaded}) carried by {shift.Value} cells " +
                      $"({m:0} m) to {lat:0.######}, {lon:0.######}");
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Carry_Done", j.Node, j.Vessel, Num(m)));
        }

        static void CarryWait(JobRecord j, string why) => j.State = Localizer.Format("#LOC_Homestead_Carry_StateEnd", why);

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP, god mode, mcp_* saves): «Отнести» the vessel named <paramref name="vessel"/> (or its id) on the plan of
        /// body:biome, for work <paramref name="forJob"/> (0 — none). The messages.</summary>
        public static string McpCarry(string body, string biome, string vessel, int forJob)
        {
            var site = BasePlan.SiteOf(body, biome);
            var b = FlightGlobals.GetBodyByName(body);
            if (site == null || b == null) return $"no plan at {body}:{biome}";
            var v = BasePlan.VesselsOn(b, site).FirstOrDefault(x => x.Name == vessel || x.Id.ToString("N") == vessel);
            if (v == null) return $"no vessel «{vessel}» on the plan of {body}:{biome}";
            return string.Join("\n", Carry(body, biome, v.Id, forJob).ToArray());
        }
    }
}
