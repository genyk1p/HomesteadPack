using System;
using System.Collections.Generic;
using Homestead.Construction.Core;
using Homestead.Departments;
using Homestead.Departments.Core;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;

namespace Homestead.Construction
{
    /// <summary>
    /// A module built on the spot in the node's queue (todo/departments-tz.md, D-4, D-5; rules_departments.txt ОТ21, ОТ28–ОТ30,
    /// ОТ35, ОТ37): the work «module» of its order (Departments.ModuleOrder in the work) — one account of CP with the node's other
    /// works, its place in the queue the player's. Its work is its mass in CP·days; it holds nothing of the depot (its materials
    /// gather by its own reserves, the yard's function, ОТ25) and is begun at the queueing. Its condition, before the brigades: the
    /// body has the departments it needs (ОТ35) and the switch «Отделы» is on away from Kerbin (ОТ37) — else it stands, keeping its
    /// work done, its materials still gather and its reserves end by themselves, a cancel gives 100 % back (ОТ12, ОТ30). Then, as a
    /// ship of the yard: it takes CP while its work done is below the whole × the smallest share of a material gathered (ОТ28,
    /// <see cref="JobRecord.YardCap"/>). Done with all its materials in — the module falls on the warehouse (ModuleBuilds.Built).
    /// </summary>
    internal static partial class Jobs
    {
        /// <summary>The queues are looked at in this frame's check (a placing, a cancel elsewhere).</summary>
        internal static void Poke() => _next = 0;

        /// <summary>The builds checked against their depots since the save loaded (Б18: their reserves are in the streams).</summary>
        static readonly HashSet<int> _modulesChecked = new HashSet<int>();

        /// <summary>The build's materials gathered by the clock now (each second, as the yard's orders): its failure is said once
        /// and marks it failed (its line says so).</summary>
        static void GatherModule(JobRecord j, IDepot depot)
        {
            var o = j.Build;
            try
            {
                if (_modulesChecked.Add(j.Id)) YardOrders.CheckReserves(o, depot);
                YardOrders.Gather(o, depot);
                o.Failed = false;
            }
            catch (Exception e)
            {
                o.Failed = true;
                SayOnce("gather " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node}: the materials of «{o.Name}» not gathered (logged once a work): {e}");
            }
        }

        /// <summary>
        /// The build's work in its order (TickNode): its materials gathered, its cap of CP, its state; whether it takes CP now
        /// (<see cref="JobRecord.Goes"/>). Returns whether a work up to this one holds the queue's CP (<paramref name="going"/>): only a
        /// build whose materials do not hold it back.
        /// </summary>
        static bool LookAtModule(JobRecord j, IDepot depot, IDepotRegistry reg, bool brigade, double cp, bool going)
        {
            var o = j.Build;
            if (o == null)
            {
                j.YardCap = 0;
                j.State = Localizer.Format("#LOC_Homestead_Job_StateFailed");
                return going;
            }
            GatherModule(j, depot);
            double was = j.YardCap;
            j.YardCap = YardStockRules.WorkCap(j.Work, o.Stocks.Values);
            if (o.Failed)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateFailed");
                return going;
            }
            // ОТ35, ОТ37: the departments of its body now (the same registry as this check's), before the brigades
            bool home = DepartmentPresence.IsHome(j.Body);
            var present = home ? DeptSet.None : DepartmentPresence.On(j.Body, reg);
            switch (ModuleBuildRules.Stops(DepartmentParameters.On, home, present, o.Needed, out var missing))
            {
                case ModuleStop.Off:
                    j.State = Localizer.Format("#LOC_Homestead_Dept_StateOff");
                    return going;
                case ModuleStop.Departments:
                    j.State = Localizer.Format("#LOC_Homestead_Dept_StateMissing", ModuleBuilds.Names(missing));
                    return going;
            }
            if (!brigade)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateNoBrigade");
                return going;
            }
            bool lagging = j.Done >= Math.Min(was, j.YardCap) - JobWork.Eps;
            if (lagging && !YardOrders.StillGathering(o))
            {
                // a material not in has no reserve — nothing comes, the build stands
                j.State = YardOrders.LagText(o) ?? Localizer.Format("#LOC_Homestead_Job_StateStalled");
                return going;
            }
            j.Goes = true;
            if (lagging)
            {
                // ОТ28: the materials hold it back — it takes what they allow, the rest of the CP go on to the next work
                j.State = YardOrders.LagText(o);
                return going;
            }
            double days = Math.Max(JobRules.DaysLeft(j.Left, cp), YardOrders.MaterialsDays(o));
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(days))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        /// <summary>The build's work is done (TickNode): with all its materials in — the module falls on the warehouse, the work goes
        /// (ModuleBuilds.Built); else (a save's sums off) it waits for them, gathering.</summary>
        static void FinishModule(JobRecord j, IDepot depot)
        {
            j.Goes = false;
            var o = j.Build;
            if (o == null)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateFailed");
                return;
            }
            GatherModule(j, depot);
            if (YardStockRules.WorkCap(j.Work, o.Stocks.Values) < j.Work - JobWork.Eps)
            {
                j.State = YardOrders.LagText(o) ?? Localizer.Format("#LOC_Homestead_Job_StateStalled");
                SayOnce("module-end " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node} has all its work but not all the materials of " +
                                              $"«{o.Name}» — it waits for them (logged once a work)");
                return;
            }
            if (!ModuleBuilds.Built(j))
                j.State = Localizer.Format("#LOC_Homestead_Dept_StateStuck");
        }

        /// <summary>The share of the build's materials gathered, 0–1, for its line (no order — 0).</summary>
        static double ModuleShare(JobRecord j) => j.Build == null ? 0 : YardStockRules.MinShare(j.Build.Stocks.Values);

        /// <summary>Test (MCP, god mode, mcp_* saves): the build's work counted done (its materials must be in — ModuleBuilds.McpGathered)
        /// and finished as the queue finishes it.</summary>
        public static string McpFinishModule(int id)
        {
            var j = ConstructionScenario.Job(id);
            if (j == null || !j.IsModule) return $"no build {id}";
            var reg = Routes.Fleets.Registry;
            if (reg == null || !reg.TryGetDepot(j.Body, j.Biome, out var depot) || depot == null) return "no depot";
            j.Done = j.Work;
            FinishModule(j, depot);
            return ConstructionScenario.Job(id) == null ? $"work {id} done" : $"work {id} waits: {j.State}";
        }
    }
}
