using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// Р52 б (ECONOMY_draft.txt 24.6; stage 7, portion 7-3б): a work whose load is heavier than the brigades lift — an unpack (the
    /// heaviest piece of its modules, П8; the whole batch, Р33), a pack (the module's piece, П8), a carry (the vessel) — goes only with a
    /// crane fixed to it while it is heavy (a work light now lets its crane go, Jobs.LookAt): one heavy work a crane, the
    /// other heavy ones wait in the queue. A crane is taken when the work's turn comes (its step begins or it runs), never by a work
    /// still waiting behind another, nor by an unpack whose step cannot begin (its inputs short): the weakest free crane with its effect
    /// that lifts the load alone (Core/CraneRules.Pick). Fixed, it stays the work's while its vessel is away or its operator off (the work
    /// pauses, Р45); it is free again when the work is no more (done, cancelled, gone — ConstructionScenario.RemoveJob; a work missing
    /// from the save — Cranes.Check).
    /// </summary>
    internal static partial class Jobs
    {
        /// <summary>A work as the player knows it — its title (the queue numbers works by their place, not by id); its id if it is gone.</summary>
        internal static string TitleOf(int id)
        {
            var j = ConstructionScenario.Job(id);
            if (j == null) return id.ToString();
            Describe(j);
            return string.IsNullOrEmpty(j.Titles) ? id.ToString() : j.Titles;
        }

        /// <summary>The crane fixed to work <paramref name="id"/>; null — none.</summary>
        internal static CraneRecord CraneFixedTo(int id) => id > 0 ? ConstructionScenario.AllCranes.FirstOrDefault(c => c.Job == id) : null;

        /// <summary>
        /// Р52 б: whether heavy work <paramref name="j"/> (its load <paramref name="weightKN"/> kN, more than the brigades' <paramref name="liftKN"/>)
        /// may go on now: null — its crane lifts, or a free one will (<paramref name="take"/>: the caller fixes it with
        /// <see cref="FixCrane"/> once the work goes — an unpack after its step began), or the work is not at its turn yet
        /// (<paramref name="going"/>, not begun: the queue's own state says so, no crane is taken); else the state it waits in.
        /// </summary>
        static string HeavyWait(JobRecord j, string title, double weightKN, double liftKN, bool going, out CraneRecord take)
        {
            take = null;
            var crane = CraneFixedTo(j.Id);
            if (crane != null && !(crane.KN >= weightKN))
            {
                // a crane weaker than the load (the work's load read heavier since it was fixed): not this work's
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node}: crane «{crane.Vessel}» ({crane.KN:0.#} kN) is weaker than its {weightKN:0.#} kN — let go");
                crane.Job = 0;
                crane = null;
            }
            if (crane != null)
                return crane.Effect ? null
                    : Localizer.Format("#LOC_Homestead_Job_StateCraneOff", title, crane.Vessel, Cranes.Lifting(crane));
            if (!j.Started && going) return null;
            var here = ConstructionScenario.AllCranes.Where(c => c.Body == j.Body && c.Biome == j.Biome).ToList();
            int i = CraneRules.Pick(here.Select(c => new CraneLift(c.KN, c.Effect, c.Job, CraneJobOf(c.PartId)?.Kind == JobRecord.CraneDown)).ToList(),
                                    weightKN);
            if (i < 0)
                // an unpack or a pack lifts a module's piece (П8); a carry — the whole vessel; a piece not counted — the whole module
                return Localizer.Format(j.HeaviestIsPiece && !j.IsCarry ? "#LOC_Homestead_Job_StateHeavyPiece" : "#LOC_Homestead_Job_StateHeavy", title,
                           Unloading.Kn(weightKN), Unloading.Kn(liftKN))
                       + "; " + Cranes.HeavyHint(j.Body, j.Biome, weightKN, j.Id);
            take = here[i];
            return null;
        }

        /// <summary>Р52 б: crane <paramref name="crane"/> (<see cref="HeavyWait"/>'s pick) is fixed to work <paramref name="j"/> — said.</summary>
        static void FixCrane(JobRecord j, CraneRecord crane, string title)
        {
            if (crane == null || crane.Job == j.Id) return;
            crane.Job = j.Id;
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} ({title}): crane «{crane.Vessel}» (part {crane.PartId}, {crane.KN:0.#} kN) fixed to it");
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Crane_FixedMessage", crane.Vessel, j.Node, j.Titles ?? title));
        }
    }
}
