using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The crane's deployment and folding (ECONOMY_draft.txt 24.6, Р49, Р54, Р55; ТЗ З5; stage 7, portion 7.3): works of the node's
    /// queue, the crane's tonnes in CP·days (construction_r3_out.csv «6 кран: деталь» deploy_days_1brig = mass ÷ CP; the same to fold,
    /// Р54). Queued with the part's button at the node its vessel stands at — on the ground (Р55: on an orbit it is not deployed, nor
    /// needed: no weight; on Kerbin's ground the warehouse and the works have no weight limit either). The crane raises itself: its
    /// own weight needs no lift. «Развернуть» goes before the first work not begun (the heavy ones wait for it), «Свернуть» — last.
    /// Both wait while the crane's vessel is away from the node (the crane is put up and taken down at its vessel); the folding waits
    /// too while the crane is fixed to a work (Р52 б, Р54). The end: the CRANE record made (Cranes) or dropped.
    /// </summary>
    internal static partial class Jobs
    {
        /// <summary>The queue's work deploying or folding the crane of part <paramref name="partId"/>; null — none.</summary>
        internal static JobRecord CraneJobOf(uint partId) => ConstructionScenario.AllJobs.FirstOrDefault(w => w.IsCrane && w.PartId == partId);

        /// <summary>Why the crane of <paramref name="m"/> may not be deployed or folded where its vessel is now; null — it may, at
        /// body:biome.</summary>
        static string CraneRefusal(Homestead_ModuleCrane m, out string body, out string biome)
        {
            body = biome = null;
            var vessel = m?.part?.vessel;
            if (vessel == null || !HighLogic.LoadedSceneIsFlight) return Localizer.Format("#LOC_Homestead_Crane_NotFlight");
            if (!ConstructionScenario.IsLoaded) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            string where = Brigades.Where(vessel, out body, out biome);
            if (where != null) return where;
            // Р55: no weight on an orbit — no crane; Kerbin's ground lifts without a limit too (Р38)
            if (Unloading.NoWeightLimit(body, biome)) return Localizer.Format("#LOC_Homestead_Crane_NoNeed", $"{body}:{biome}");
            if (!vessel.Landed) return Localizer.Format("#LOC_Homestead_Crane_NotLanded");
            return null;
        }

        /// <summary>«Развернуть кран»: the brigades of the node the vessel stands at deploy it — a work before the first one not begun.
        /// The message.</summary>
        public static string CraneUp(Homestead_ModuleCrane m)
        {
            uint id = m?.part?.persistentId ?? 0;
            var deployed = ConstructionScenario.CraneOf(id);
            if (deployed != null) return Localizer.Format("#LOC_Homestead_Crane_Already", deployed.Node);
            if (CraneJobOf(id) != null) return Localizer.Format("#LOC_Homestead_Crane_Queued", CraneJobOf(id).Node);
            string why = CraneRefusal(m, out string body, out string biome);
            if (why != null) return Localizer.Format("#LOC_Homestead_Crane_UpNo", Clause(why));
            return QueueCrane(m, JobRecord.CraneUp, body, biome);
        }

        /// <summary>«Свернуть кран» (Р54): the brigades of the node it is deployed at fold it — the last work of the queue; not while
        /// it is fixed to a work, nor with its vessel away. The message.</summary>
        public static string CraneDown(Homestead_ModuleCrane m)
        {
            uint id = m?.part?.persistentId ?? 0;
            var r = ConstructionScenario.CraneOf(id);
            if (r == null) return Localizer.Format("#LOC_Homestead_Crane_NotDeployed");
            if (CraneJobOf(id) != null) return Localizer.Format("#LOC_Homestead_Crane_Queued", CraneJobOf(id).Node);
            if (r.Job > 0) return Localizer.Format("#LOC_Homestead_Crane_DownNo", Localizer.Format("#LOC_Homestead_Crane_FixedTo", TitleOf(r.Job)));
            // away from its node first: «there is no depot here» would say nothing of where the crane is
            if (Brigades.AtNode(m?.part?.vessel, r.Body, r.Biome, out _) == false)
                return Localizer.Format("#LOC_Homestead_Crane_DownNo", Localizer.Format("#LOC_Homestead_Crane_ElseWhere", r.Node));
            string why = CraneRefusal(m, out string body, out string biome);
            if (why == null && (body != r.Body || biome != r.Biome)) why = Localizer.Format("#LOC_Homestead_Crane_ElseWhere", r.Node);
            if (why != null) return Localizer.Format("#LOC_Homestead_Crane_DownNo", Clause(why));
            return QueueCrane(m, JobRecord.CraneDown, body, biome);
        }

        /// <summary>A refusal as a clause after «Кран не развернуть:» — the game's own sentences end with a full stop (the message adds
        /// its own) and begin with a capital.</summary>
        static string Clause(string why)
        {
            why = (why ?? "").Trim().TrimEnd('.');
            return why.Length > 1 && char.IsUpper(why[0]) && !char.IsUpper(why[1]) ? char.ToLower(why[0]) + why.Substring(1) : why;
        }

        static string QueueCrane(Homestead_ModuleCrane m, string kind, string body, string biome)
        {
            double kn = m.KN, mass = m.MassT;
            double work = JobRules.WorkOf(mass);
            if (!(work > 0))
            {
                Debug.LogError($"[Homestead] cranes: {m.part?.partInfo?.name}: baseT {m.baseT}, tPerKN {m.tPerKN}, capacityKN {m.capacityKN} " +
                               $"(lifts {kn} kN) give a mass of {mass} t — no work queued");
                return Localizer.Format("#LOC_Homestead_Crane_BadPart");
            }
            // what the message says, counted before the work is queued (a failure here queues nothing)
            double cp = Brigades.WorkingCp(body, biome);
            double brigadeCp = cp > 0 ? cp : Brigades.CpHere(body, biome);
            var job = new JobRecord
            {
                Kind = kind, Body = body, Biome = biome, Work = work, QueuedUT = Planetarium.GetUniversalTime(), PartId = m.part.persistentId,
                PartName = m.part.partInfo?.name ?? "", Vessel = m.part.vessel.vesselName ?? "", CraneKN = kn, CraneT = mass,
            };
            bool up = kind == JobRecord.CraneUp;
            var before = up ? ConstructionScenario.JobsOf(body, biome).FirstOrDefault(w => !w.Started) : null;
            if (!(before != null ? ConstructionScenario.InsertJob(job, before) : ConstructionScenario.AddJob(job)))
                return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            Describe(job);
            Debug.Log($"[Homestead] jobs: work {job.Id} queued at {job.Node}: {kind} «{job.Vessel}» (part {job.PartId} {job.PartName}, " +
                      $"{kn:0.##} kN, {mass:0.###} t, {work:0.###} CP·days)");
            _next = 0;
            string text = Localizer.Format(up ? "#LOC_Homestead_Crane_UpQueued" : "#LOC_Homestead_Crane_DownQueued", job.Node, job.Vessel, Num(kn), Tonnes(work))
                          + (brigadeCp > 0 ? " " + Localizer.Format("#LOC_Homestead_Crane_QueuedDays", Num(brigadeCp), Days(JobRules.DaysLeft(work, brigadeCp))) : "");
            return brigadeCp > 0 ? text : text + " " + Localizer.Format("#LOC_Homestead_Job_QueuedNoBrigade");
        }

        /// <summary>The crane's vessel now — at the node or not; null with <paramref name="gone"/> — the part is no more (the work goes);
        /// null with <paramref name="wait"/> — the vessels are not there yet, or where it is is not known now.</summary>
        static Vessel CraneVessel(JobRecord j, out bool here, out string gone, out string wait)
        {
            here = false;
            gone = wait = null;
            var found = Brigades.Locate(new[] { j.PartId });
            if (!found.TryGetValue(j.PartId, out var at))
            {
                // not seen for a moment (its vessel loading, Brigades.Gone): where it is is not known now
                if (Brigades.Gone(j.PartId)) gone = Localizer.Format("#LOC_Homestead_Crane_GonePart");
                else wait = Localizer.Format("#LOC_Homestead_Crane_StateWhere", j.Vessel);
                return null;
            }
            var module = at.Part != null ? at.Part.FindModuleImplementing<Homestead_ModuleCrane>() : Cranes.Prefab(at.Snap.partName);
            if (module == null)
            {
                gone = Localizer.Format("#LOC_Homestead_Crane_GonePart");
                return null;
            }
            var vessel = at.Part != null ? at.Part.vessel : at.Snap.pVesselRef?.vesselRef;
            bool? at0 = Brigades.AtNode(vessel, j.Body, j.Biome, out _);
            if (at0 == null)
            {
                wait = Localizer.Format("#LOC_Homestead_Crane_StateWhere", j.Vessel);
                return null;
            }
            here = at0.Value && (vessel == null || !vessel.loaded || vessel.Landed);
            return vessel;
        }

        static void CraneGone(JobRecord j, string why)
        {
            Describe(j);
            j.Goes = false;
            ConstructionScenario.RemoveJob(j);
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} goes: {j.Kind} «{j.Vessel}» (part {j.PartId}) — {why}, after {j.Done:0.###} of {j.Work:0.###} CP·days");
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Crane_WorkGone", j.Titles, j.Node, why));
        }

        /// <summary>Why a crane's work waits now (other than a brigade and the queue's order); null — it may go. A work no longer
        /// needed goes here (the crane deployed or folded meanwhile, the part gone): <paramref name="removed"/>.</summary>
        static string CraneWait(JobRecord j, out bool removed)
        {
            removed = false;
            var vessel = CraneVessel(j, out bool here, out string gone, out string wait);
            if (gone != null)
            {
                removed = true;
                CraneGone(j, gone);
                return null;
            }
            if (wait != null) return wait;
            var r = ConstructionScenario.CraneOf(j.PartId);
            if (j.Kind == JobRecord.CraneUp && r != null)
            {
                removed = true;
                CraneGone(j, Localizer.Format("#LOC_Homestead_Crane_Already", r.Node));
                return null;
            }
            if (j.Kind == JobRecord.CraneDown)
            {
                if (r == null)
                {
                    removed = true;
                    CraneGone(j, Localizer.Format("#LOC_Homestead_Crane_NotDeployed"));
                    return null;
                }
                if (r.Job > 0) return Localizer.Format("#LOC_Homestead_Crane_StateFixedWait", TitleOf(r.Job));
            }
            if (!here) return Localizer.Format("#LOC_Homestead_Crane_StateAwayWait", j.Vessel);
            return null;
        }

        /// <summary>A crane's work in the queue's order (TickNode): its part still there, its vessel at the node on the ground, a brigade,
        /// then the brigades' CP in the queue's order. Returns whether a work up to this one takes the CP.</summary>
        static bool LookAtCrane(JobRecord j, bool brigade, double cp, bool going)
        {
            if (!Brigades.Ready())
            {
                // the vessels are not there yet after a scene's load: not «gone»
                j.State = j.State ?? Localizer.Format("#LOC_Homestead_Job_StateQueued");
                return going;
            }
            string wait = CraneWait(j, out bool removed);
            if (removed) return going;
            if (wait != null)
            {
                j.State = wait;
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
                j.StartedUT = Planetarium.GetUniversalTime();
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} began: {j.Kind} «{j.Vessel}» (part {j.PartId})");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Crane_Started", j.Node, j.Titles));
            }
            j.Goes = true;
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(JobRules.DaysLeft(j.Left, cp)))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        /// <summary>A crane's CP·days are done: deployed — the CRANE record made; folded — dropped. Not now (the vessel away, the crane
        /// fixed to a work) — the work waits saying why (the next second tries again).</summary>
        static void FinishCrane(JobRecord j)
        {
            j.Goes = false;
            if (!Brigades.Ready()) return;
            string wait = CraneWait(j, out bool removed);
            if (removed) return;
            if (wait != null)
            {
                j.State = Localizer.Format("#LOC_Homestead_Crane_StateEnd", wait);
                return;
            }
            double now = Planetarium.GetUniversalTime();
            if (j.Kind == JobRecord.CraneUp)
            {
                var r = new CraneRecord
                {
                    PartId = j.PartId, PartName = j.PartName ?? "", Body = j.Body, Biome = j.Biome, Vessel = j.Vessel ?? "", KN = j.CraneKN,
                    MassT = j.CraneT, Since = now,
                };
                if (!ConstructionScenario.AddCrane(r))
                {
                    j.State = Localizer.Format("#LOC_Homestead_Crane_StateEnd", Localizer.Format("#LOC_Homestead_Store_TabNotLoaded"));
                    return;
                }
                ConstructionScenario.RemoveJob(j);
                Cranes.Poke();
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: crane «{j.Vessel}» (part {j.PartId}, {j.CraneKN:0.##} kN) deployed");
                Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Crane_Deployed", j.Vessel, j.Node, Num(j.CraneKN)));
                return;
            }
            var rec = ConstructionScenario.CraneOf(j.PartId);
            if (rec != null) ConstructionScenario.RemoveCrane(rec);
            ConstructionScenario.RemoveJob(j);
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: crane «{j.Vessel}» (part {j.PartId}) folded");
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Crane_Folded", j.Vessel, j.Node));
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP, mcp_* saves): «Развернуть» (<paramref name="up"/>) or «Свернуть» the crane of the vessel named
        /// <paramref name="vessel"/> (loaded; its first crane part). The message.</summary>
        public static string McpCrane(string vessel, bool up)
        {
            var v = FlightGlobals.Vessels.FirstOrDefault(x => x != null && x.loaded && x.vesselName == vessel);
            if (v == null) return $"no loaded vessel «{vessel}»";
            var m = v.parts.Select(p => p.FindModuleImplementing<Homestead_ModuleCrane>()).FirstOrDefault(x => x != null);
            if (m == null) return $"«{vessel}» has no crane";
            return up ? CraneUp(m) : CraneDown(m);
        }
    }
}
