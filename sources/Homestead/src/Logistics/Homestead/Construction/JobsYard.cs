using System;
using Homestead.Construction.Core;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// A ship of the yard in the node's queue (todo/shipyard-roster-tz.md, Y-6; rules_roster.txt РС7, РС11, РС37; portion 7-6в-3):
    /// the work «yard» of an order of YardScenario — one account of CP with the node's other works, its place in the queue the
    /// player's. Its work is the order's (dry mass + 1 t a part, КЛВ2); it holds nothing of the depot (its materials gather by the
    /// order's own reserves, Yard/YardStocks.cs) and is begun at the queueing. Its body lacking a department the ship needs, or the
    /// departments switched off away from Kerbin (D-7; ОТ35, ОТ37) — it stands as below. It takes CP while its work done is below the whole ×
    /// the smallest share of a material gathered (<see cref="JobRecord.YardCap"/>, the CP never go over it): the materials lagging,
    /// it takes what they allow and the rest of the CP go on to the next work (it does not hold the queue); a material with no
    /// reserve at all — it stands. No brigade (РС11), the node's limit below the ship (a module lost, РС37), the yard switched off
    /// (Y-13) — it stands, keeping its work done; the materials still gather. Done with all its materials in — the order is built.
    /// </summary>
    internal static partial class Jobs
    {
        /// <summary>
        /// The ship's work in its order (TickNode): its cap of CP and its state; whether it takes CP now (<see cref="JobRecord.Goes"/>).
        /// Returns whether a work up to this one holds the queue's CP (<paramref name="going"/>): only a ship whose materials do
        /// not hold it back.
        /// </summary>
        static bool LookAtYard(JobRecord j, IDepot depot, IDepotRegistry reg, bool brigade, double cp, bool going)
        {
            var o = YardScenario.Instance?.Find(j.OrderId);
            if (o == null || o.Built)
            {
                j.YardCap = 0;
                j.State = Localizer.Format("#LOC_Homestead_Yard_StateNoOrder");
                SayOnce("yard " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node}: its yard order {j.OrderId} is " +
                                        (o == null ? "not there (an ORDER of the save that did not read?)" : "built already") +
                                        " — it takes no CP; a cancel drops it (logged once a work)");
                return going;
            }
            // the cap the CP of the last second saw: the materials gather between two looks, so the new cap is always a hair above
            // what was done — lagging is «the CP reached the cap they had»
            double was = j.YardCap;
            j.YardCap = YardStockRules.WorkCap(j.Work, o.Stocks.Values);
            if (o.Failed)
            {
                // its gathering failed (YardOrders.Tick said why in KSP.log): «about N days» would lie
                j.State = Localizer.Format("#LOC_Homestead_Job_StateFailed");
                return going;
            }
            if (!YardParameters.On)
            {
                j.State = Localizer.Format("#LOC_Homestead_Yard_StateOff");
                return going;
            }
            // D-7 (ОТ35, ОТ37): its body has the departments the ship needs now — else it stands, as a module's build does
            bool home = Departments.DepartmentPresence.IsHome(j.Body);
            var present = home ? Departments.Core.DeptSet.None : Departments.DepartmentPresence.On(j.Body, reg);
            switch (Departments.Core.ModuleBuildRules.Stops(Departments.DepartmentParameters.On, home, present, o.Needed, out var missing))
            {
                case Departments.Core.ModuleStop.Off:
                    j.State = Localizer.Format("#LOC_Homestead_Dept_StateOff");
                    return going;
                case Departments.Core.ModuleStop.Departments:
                    j.State = Localizer.Format("#LOC_Homestead_Dept_StateMissing", Departments.ModuleBuilds.Names(missing));
                    return going;
            }
            double limit = Shipyard.LimitT(depot);
            if (!YardRules.Fits(o.DryT, limit, YardCraft.PerModuleT, out _, out int more))
            {
                j.State = Localizer.Format("#LOC_Homestead_Yard_StateOverLimit", Tonnes(o.DryT), Tonnes(limit), more);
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
                // РС9: a material not in has no reserve — nothing comes, the ship stands
                j.State = YardOrders.LagText(o) ?? Localizer.Format("#LOC_Homestead_Job_StateStalled");
                return going;
            }
            j.Goes = true;
            if (lagging)
            {
                // РС7: the materials hold it back — it takes what they allow, the rest of the CP go on to the next work
                j.State = YardOrders.LagText(o);
                return going;
            }
            double days = Math.Max(JobRules.DaysLeft(j.Left, cp), YardOrders.MaterialsDays(o));
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(days))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        /// <summary>The ship's work is done (TickNode): with all its materials in — the order built, the work gone; else (a save's
        /// sums off) it waits for them.</summary>
        static void FinishYard(JobRecord j)
        {
            j.Goes = false;
            var o = YardScenario.Instance?.Find(j.OrderId);
            if (o != null && !o.Built && YardStockRules.WorkCap(j.Work, o.Stocks.Values) < j.Work - JobWork.Eps)
            {
                j.State = YardOrders.LagText(o) ?? Localizer.Format("#LOC_Homestead_Job_StateStalled");
                SayOnce("yard-end " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node} has all its work but not all the materials of " +
                                            $"«{o.Name}» — it waits for them (logged once a work)");
                return;
            }
            if (o == null || o.Built)
            {
                ConstructionScenario.RemoveJob(j);
                Debug.LogError($"[Homestead] jobs: work {j.Id} at {j.Node} done, but its yard order {j.OrderId} is {(o == null ? "not there" : "built")} — dropped");
                return;
            }
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done after {j.Work:0.###} CP·days: the ship «{o.Name}»");
            // the order built first (it marks itself before anything can fail): its work never goes while it is not
            try
            {
                YardOrders.Built(o);
            }
            finally
            {
                if (o.Built) ConstructionScenario.RemoveJob(j);
            }
        }

        /// <summary>The share of the ship's materials gathered, 0–1, for its line (no order — 0).</summary>
        static double YardShare(JobRecord j)
        {
            var o = YardScenario.Instance?.Find(j.OrderId);
            return o == null ? 0 : YardStockRules.MinShare(o.Stocks.Values);
        }

        /// <summary>
        /// Test (MCP, god mode, mcp_* saves): <paramref name="cpDays"/> CP·days given to the queue of body:biome as if a brigade of
        /// the node had earned them now — the queue looked at with a brigade there (no record is made), the CP in its order, then
        /// looked at again so (a work done ends there): the works' states as with a brigade. For the works that only a brigade lets
        /// go (a ship of the yard, its cap). The next check of the queue (a second later) sees it without the brigade again.
        /// </summary>
        public static string McpEarn(string body, string biome, double cpDays)
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null) return "no registry";
            _assumeBrigade = true;
            try
            {
                TickNode(body, biome, reg);
                Credit(body, biome, cpDays);
                TickNode(body, biome, reg);
                return McpJobs(body + ":" + biome);
            }
            finally
            {
                _assumeBrigade = false;
                _spare.Remove(Node(body, biome));
            }
        }

        /// <summary>Set by <see cref="McpEarn"/> only: the queue is looked at as if a brigade stood at the node.</summary>
        static bool _assumeBrigade;

        /// <summary>Test (MCP, god mode, mcp_* saves; YardOrders.McpFinish): the ship's work counted done and finished as the queue
        /// finishes it (its materials must be in — the caller sets them).</summary>
        internal static void McpFinishYard(JobRecord j)
        {
            j.YardCap = j.Work;
            j.Done = j.Work;
            FinishYard(j);
        }
    }
}
