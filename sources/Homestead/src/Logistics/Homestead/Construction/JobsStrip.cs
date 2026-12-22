using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Valve.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// A solar station taken down (7.5; the player's decision C5 «Б и шире»; construction_proposals_r3.txt Р79–Р82, r1 С26–С29): the work
    /// «strip» of the node's queue — the station by its record (ModuleRecord.Id), its whole mass in CP·days. Its step begins only with as
    /// much power free at the node as the station gives (Р79: free now, with the works' and the guests' bookings taken off); the work holds
    /// that power till its end, so nothing else of the node is left without it. Done — the station leaves the depot as the debt's valve
    /// takes a module off (its power, its Maintenance back, its record, its cells of the plan), and a half of it falls on the node's
    /// warehouse (<see cref="Halves"/>). No money. Cancelled — the station stands as it stood.
    /// </summary>
    internal static partial class Jobs
    {
        const string Power = Solar.SolarSites.PowerResource;

        static string H(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Half_" + key, args);

        static ModuleRecord StationOf(JobRecord j) => Valve.DebtValve.DepotOf(j.Body, j.Biome)?.Modules.FirstOrDefault(m => m.Id == j.ModuleId);

        static int PowerOf(ModuleRecord m) => m.Out.TryGetValue(Power, out int kw) ? kw : 0;

        static int FreePower(IDepot depot) => depot.GetResources().Where(r => r.ResourceName == Power).Sum(r => r.Available);

        /// <summary>The solar stations of the node that may be taken down, the queued ones left out — for the tab.</summary>
        internal static List<ModuleRecord> Stations(string body, string biome) =>
            Valve.DebtValve.DepotOf(body, biome)?.Modules.Where(m => Solar.SolarSites.IsStation(m.Key, out _)
                && !ConstructionScenario.JobsOf(body, biome).Any(j => j.IsStrip && j.ModuleId == m.Id)).ToList() ?? new List<ModuleRecord>();

        /// <summary>The nodes with a solar station that may be taken down.</summary>
        internal static IEnumerable<string> StationNodes() =>
            Routes.Fleets.Registry?.GetDepots().OfType<Depot>().Where(d => d.Modules.Any(m => Solar.SolarSites.IsStation(m.Key, out _))).Select(d => Node(d.Body, d.Biome))
            ?? Enumerable.Empty<string>();

        /// <summary>Р79: why the station may not be taken down now; null — it may. The works that wait to take down others of the node count:
        /// each needs its own power free.</summary>
        internal static string StripRefusal(string body, string biome, ModuleRecord m)
        {
            var depot = Valve.DebtValve.DepotOf(body, biome);
            if (depot == null || m == null) return H("Gone");
            if (Halves.PartOf(m.Key) == null) return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            int waiting = ConstructionScenario.JobsOf(body, biome).Where(j => j.IsStrip && !j.Started).Select(StationOf).Where(x => x != null).Sum(PowerOf);
            int free = FreePower(depot) - waiting, need = PowerOf(m);
            return free < need ? H("NoReserve", HomesteadUnits.Format(need), HomesteadUnits.Format(Math.Max(0, free))) : null;
        }

        /// <summary>The player's «Разобрать»: the work at the end of the node's queue. The message.</summary>
        internal static string QueueStrip(string body, string biome, int moduleId)
        {
            var m = Stations(body, biome).FirstOrDefault(x => x.Id == moduleId);
            if (m == null) return H("Gone");
            string why = StripRefusal(body, biome, m);
            if (why != null) return H("No", m.Title, why);
            double work = JobRules.WorkOf(m.MassT);
            if (!(work > 0))
            {
                Debug.LogError($"[Homestead] jobs: the station #{m.Id} «{m.Title}» at {body}:{biome} has no mass ({m.MassT}) — not taken down");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            var j = new JobRecord
            {
                Kind = JobRecord.Strip, Body = body, Biome = biome, QueuedUT = Now, Work = work, ModuleId = m.Id, Title = m.Title, RecipeKey = m.Key, PackT = m.MassT,
            };
            if (!ConstructionScenario.AddJob(j)) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            Describe(j);
            _next = 0;
            Debug.Log($"[Homestead] jobs: work {j.Id} queued at {j.Node}: take down #{m.Id} {m.Key} «{m.Title}» ({PowerOf(m)} kW), {work:0.###} CP·days");
            double cp = Brigades.CpHere(body, biome);
            return H("Queued", m.Title, j.Node) + (cp > 0 ? " " + Localizer.Format("#LOC_Homestead_Job_QueuedDays", Num(cp), Days(JobRules.DaysLeft(work, cp)))
                : " " + Localizer.Format("#LOC_Homestead_Job_QueuedNoBrigade"));
        }

        /// <summary>One «strip» of the queue in its order (LookAt). Returns whether a work up to this one takes the CP.</summary>
        static bool LookAtStrip(JobRecord j, IDepot depot, bool brigade, double cp, bool going)
        {
            var m = StationOf(j);
            if (m == null)
            {
                DropStrip(j, depot, "the station is not at the node");
                Messenger.DisplayMessage(H("Lost", j.Title, j.Node));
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
                int need = PowerOf(m);
                if (need > 0 && depot.NegotiateConsumer(new Dictionary<string, int> { [Power] = need }) is FailedNegotiationResult)
                {
                    j.State = H("NoReserve", HomesteadUnits.Format(need), HomesteadUnits.Format(Math.Max(0, FreePower(depot))));
                    return going;
                }
                j.Started = true;
                j.StartedUT = Now;
                j.Booked.Clear();
                if (need > 0) j.Booked[Power] = need;
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} began: take down #{m.Id} «{m.Title}», {need} kW held till its end");
                Messenger.DisplayMessage(H("Started", j.Node, j.Title));
            }
            j.Goes = true;
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(JobRules.DaysLeft(j.Left, cp)))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        /// <summary>The station is down: it leaves the depot, its half falls on the warehouse.</summary>
        static void FinishStrip(JobRecord j, Depot depot)
        {
            j.Goes = false;
            var m = StationOf(j);
            if (m == null || depot == null)
            {
                DropStrip(j, depot, "the station is not at the node");
                Messenger.DisplayMessage(H("Lost", j.Title, j.Node));
                return;
            }
            // the half first: what cannot be made leaves the station where it stands
            var half = Halves.Make(m.Key);
            if (half == null)
            {
                j.State = Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
                return;
            }
            ConstructionScenario.RemoveJob(j);
            Brigades.Release(j.Booked, j.Node, "work " + j.Id, depot);
            j.Booked.Clear();
            try
            {
                Valve.DebtValve.TakeDown(depot, m);
            }
            finally
            {
                var place = ConstructionScenario.Add(j.Body, j.Biome, half, 1, true, H("From"));
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: #{m.Id} «{m.Title}» taken down, its half is place {place?.Id.ToString() ?? "none"}");
            }
            Messenger.DisplayMessage(H("Done", j.Title, j.Node));
        }

        /// <summary>The message of a «strip» cancelled.</summary>
        static string CancelStrip(JobRecord j)
        {
            DropStrip(j, Valve.DebtValve.DepotOf(j.Body, j.Biome), "cancelled");
            _next = 0;
            return H("Cancelled", j.Title, j.Node);
        }

        static void DropStrip(JobRecord j, IDepot depot, string why)
        {
            if (j.Booked.Count > 0)
            {
                if (depot != null) Brigades.Release(j.Booked, j.Node, "work " + j.Id, depot);
                else ConstructionScenario.AddPendingRelease(j.Body, j.Biome, j.Booked);
                j.Booked.Clear();
            }
            ConstructionScenario.RemoveJob(j);
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node}: taking down #{j.ModuleId} «{j.Title}» dropped after {j.Done:0.###} of {j.Work:0.###} CP·days: {why}");
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP, god mode, mcp_* saves): «Разобрать» of the node's station <paramref name="moduleId"/>; 0 — the list.</summary>
        public static string McpStrip(string body, string biome, int moduleId) => moduleId > 0 ? QueueStrip(body, biome, moduleId)
            : string.Join("\n", Stations(body, biome).Select(m => $"#{m.Id} {m.Key} «{m.Title}» {PowerOf(m)} kW: {StripRefusal(body, biome, m) ?? "may be taken down"}").ToArray());
    }
}
