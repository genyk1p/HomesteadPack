using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Finance;
using Homestead.Service;
using Homestead.UI.Core;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The maintenance of a ship in the node's queue (todo/eng-tz.md Э9г, Э9д): the work «service» of its order (Service.ServiceOrder in the
    /// work; placed by Service/NodeUpkeep). By the yard — as a ship of it: one account of CP with the node's other works, the CP
    /// within what its materials allow (<see cref="JobRecord.YardCap"/>), the ship within the yard's limit (РС36). By the node's workshops —
    /// no CP: its tonnes go by the clock at the rate of the Maintenance booked for it, within its materials too; it never holds the queue.
    /// The ship leaves the node, docks or is gone — the work is dropped (<see cref="DropService"/>). Done — the nodes as new on the live
    /// modules or in the ship's record (Service/NodeReset), what it booked given back.
    /// </summary>
    internal static partial class Jobs
    {
        static string U(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Upkeep_" + key, args);

        /// <summary>The ship away from the node this long is gone from it, s of the game; not in the game this long, s of the clock (the first
        /// moments of a scene have not all the ships).</summary>
        const double AwayGrace = 60;
        const float GoneGrace = 10;

        static readonly HashSet<int> _upkeepChecked = new HashSet<int>();

        static void GatherUpkeep(JobRecord j, IDepot depot)
        {
            var o = j.Upkeep;
            try
            {
                if (_upkeepChecked.Add(j.Id)) YardOrders.CheckReserves(o, depot);
                YardOrders.Gather(o, depot);
                o.Failed = false;
            }
            catch (Exception e)
            {
                o.Failed = true;
                SayOnce("gather " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node}: the materials of the maintenance of «{o.Vessel}» not gathered (logged once a work): {e}");
            }
        }

        /// <summary>The ship is not there any more: why (the work is to be dropped), or null — it is, or not known yet.</summary>
        static string ShipLeft(JobRecord j, ServiceOrder o, out Vessel ship)
        {
            ship = NodeUpkeep.Find(o.VesselId);
            if (ship == null)
            {
                if (o.GoneSince < 0) o.GoneSince = Time.realtimeSinceStartup;
                return Time.realtimeSinceStartup - o.GoneSince > GoneGrace ? U("ShipGone", o.Vessel) : null;
            }
            o.GoneSince = -1;
            bool? at = Brigades.AtNode(ship, j.Body, j.Biome, out _);
            double now = Planetarium.GetUniversalTime();
            if (at != false)
            {
                o.AwaySince = -1;
                return null;
            }
            if (o.AwaySince < 0 || o.AwaySince > now) o.AwaySince = now;
            return now - o.AwaySince > AwayGrace ? U("ShipLeft", o.Vessel, j.Node) : null;
        }

        /// <summary>The work in its order (TickNode): as a module's build (LookAtModule) for the yard; the workshops' goes by the clock.
        /// Returns whether a work up to this one holds the queue's CP.</summary>
        static bool LookAtService(JobRecord j, IDepot depot, bool brigade, double cp, bool going)
        {
            var o = j.Upkeep;
            if (o == null)
            {
                j.YardCap = 0;
                j.State = Localizer.Format("#LOC_Homestead_Job_StateFailed");
                return going;
            }
            string left = ShipLeft(j, o, out var ship);
            if (left != null)
            {
                Messenger.DisplayMessage(DropService(j, left));
                return going;
            }
            GatherUpkeep(j, depot);
            double was = j.YardCap, now = Planetarium.GetUniversalTime();
            j.YardCap = YardStockRules.WorkCap(j.Work, o.Stocks.Values);
            double days = o.WorkedUT >= 0 && o.WorkedUT <= now && Routes.Fleets.DaySeconds > 0 ? (now - o.WorkedUT) / Routes.Fleets.DaySeconds : 0;
            o.WorkedUT = now;   // a time it stands (switched off, failed, the ship away) is not worked later
            if (o.Failed)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateFailed");
                return going;
            }
            if (!ServiceData.On)
            {
                j.State = U("StateOff");
                return going;
            }
            if (ship == null || o.AwaySince >= 0)
            {
                j.State = U("StateAway");
                return going;
            }
            if (o.IsShop)
            {
                j.Done = Math.Max(j.Done, Math.Min(j.YardCap, j.Done + o.Rate * days));
                if (j.Left <= JobWork.Eps) return going;   // the next check ends it
                // its streams are booked to bring the materials just in the time of the work, so the work always stands at its cap:
                // it lags only when they need longer than the work
                double work = j.Left / o.Rate, materials = YardOrders.MaterialsDays(o);
                j.State = materials > work * 1.01 + 0.01 ? YardOrders.LagText(o) ?? Localizer.Format("#LOC_Homestead_Job_StateStalled")
                    : U("StateShop", o.Maint, Days(Math.Max(work, materials)));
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
                j.State = YardOrders.LagText(o) ?? Localizer.Format("#LOC_Homestead_Job_StateStalled");
                return going;
            }
            j.Goes = true;
            if (lagging)
            {
                j.State = YardOrders.LagText(o);
                return going;
            }
            j.State = going ? Localizer.Format("#LOC_Homestead_Job_StateQueued")
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(Math.Max(JobRules.DaysLeft(j.Left, cp), YardOrders.MaterialsDays(o))))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        /// <summary>The work is done (TickNode): with all its materials in and the ship at the node — its nodes as new, the work gone.</summary>
        static void FinishService(JobRecord j, IDepot depot)
        {
            j.Goes = false;
            var o = j.Upkeep;
            if (o == null)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StateFailed");
                return;
            }
            string left = ShipLeft(j, o, out var ship);
            if (left != null)
            {
                Messenger.DisplayMessage(DropService(j, left));
                return;
            }
            if (ship == null || o.AwaySince >= 0)
            {
                j.State = U("StateAway");
                return;
            }
            GatherUpkeep(j, depot);
            if (YardStockRules.WorkCap(j.Work, o.Stocks.Values) < j.Work - JobWork.Eps)
            {
                j.State = YardOrders.LagText(o) ?? Localizer.Format("#LOC_Homestead_Job_StateStalled");
                return;
            }
            // the work goes first: whatever fails after must not renew the ship again every second
            if (!ConstructionScenario.RemoveJob(j)) return;
            var failed = new List<string>();
            int done = NodeReset.Do(ship, o.Nodes, Planetarium.GetUniversalTime(), failed, out int gone);
            EndUpkeep(o, depot);
            Debug.Log($"[Homestead] service: {ship.vesselName} at {j.Node} (work {j.Id}, {o.Place}, {(ship.loaded ? "loaded" : "in its record")}): {done} nodes as new, " +
                      $"{j.Work:0.####} t; {gone} parts not on the ship any more" + (failed.Count > 0 ? "; failed: " + string.Join(", ", failed.ToArray()) : ""));
            Diagnostics.CareerEvents.Fire("node_service", () => Diagnostics.CareerEvents.F("node", j.Node, "vessel", ship.vesselName, "by", o.Place, "nodes", done,
                "work_t", j.Work, "paid", o.Paid, "kits", o.Kits, "ship_id", Diagnostics.CareerEvents.ShipId(ship)));
            Messenger.DisplayMessage(failed.Count + gone == 0 ? U("Done", ship.vesselName, j.Node, done) : U("DonePartly", ship.vesselName, j.Node, done, failed.Count + gone));
        }

        /// <summary>What the maintenance booked of the node's streams given back.</summary>
        static void EndUpkeep(ServiceOrder o, IDepot depot)
        {
            YardOrders.EndReserves(o);
            if (o.Maint <= 0) return;
            var booked = new Dictionary<string, int>(StringComparer.Ordinal) { [ServiceOrder.Maintenance] = o.Maint };
            if (depot != null) Brigades.Release(booked, o.Body + ":" + o.Biome, $"maintenance of «{o.Vessel}»", depot);
            else
            {
                ConstructionScenario.AddPendingRelease(o.Body, o.Biome, booked);
                Debug.LogError($"[Homestead] service: no depot {o.Body}:{o.Biome} now — {o.Maint} Maintenance of «{o.Vessel}» kept to give back when the depot is there");
            }
            o.Maint = 0;
        }

        /// <summary>
        /// The maintenance dropped (the player's cancel, or <paramref name="why"/>: the ship left, docked, is gone): its reserves back at
        /// once; the yard — all its money; a workshop — the part of the tanks' materials not worked in yet, as much as the ship's tanks
        /// take, and its repair kits on the node's warehouse. The message.
        /// </summary>
        internal static string DropService(JobRecord j, string why)
        {
            var o = j.Upkeep;
            if (o == null)
            {
                ConstructionScenario.RemoveJob(j);
                return Localizer.Format("#LOC_Homestead_Job_Gone");
            }
            bool refunded = !(o.Paid > 0) || FinanceScenario.Instance != null && FinanceScenario.Instance.YardRefund(o.Paid, o.Vessel, FinanceScenario.ServiceArticle);
            if (!refunded && why == null) return Localizer.Format("#LOC_Homestead_Yard_NoFunds");
            ConstructionScenario.RemoveJob(j);
            IDepot depot = null;
            Routes.Fleets.Registry?.TryGetDepot(j.Body, j.Biome, out depot);
            var said = new List<string> { why ?? U("Cancelled", o.Vessel, j.Node) };
            try
            {
                EndUpkeep(o, depot);
                if (o.Paid > 0 && refunded) said.Add(U("MoneyBack", NumberFormat.Number(o.Paid, 0, Ru)));
                double undone = j.Work > 0 ? Math.Max(0, 1 - j.Done / j.Work) : 1;
                var ship = NodeUpkeep.Find(o.VesselId);
                double back = NodeUpkeep.GiveBack(ship, o.Tanks.ToDictionary(kv => kv.Key, kv => kv.Value * undone), out double lost);
                if (back > 0) said.Add(U("TanksBack", NumberFormat.Number(back * 1000, 0, Ru)));
                if (lost > 1e-6) said.Add(U("TanksLost", NumberFormat.Number(lost * 1000, 0, Ru)));
                if (o.Kits > 0)
                    said.Add(U(NodeUpkeep.KitsToStore(j.Body, j.Biome, o.Kits, o.Vessel) ? "KitsBack" : "KitsLost", o.Kits));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] service: the maintenance of «{o.Vessel}» at {j.Node} (work {j.Id}) dropped, but not all of it given back: {e}");
            }
            Debug.Log($"[Homestead] service: the maintenance of «{o.Vessel}» at {j.Node} (work {j.Id}, {o.Place}) dropped after {j.Done:0.####} of {j.Work:0.####} t" +
                      (why == null ? " by the player" : ": " + why) + $"; paid {o.Paid:F2} {(refunded ? "back" : "NOT given back")}, kits {o.Kits}");
            return string.Join(" ", said.ToArray());
        }

        /// <summary>The question of the queue's tab before a cancel.</summary>
        internal static string ServiceCancelText(JobRecord j) =>
            U(j.Upkeep?.IsShop == true ? "CancelTextShop" : "CancelText", j.Upkeep?.Vessel ?? "?", j.Node, NumberFormat.Number(j.Upkeep?.Paid ?? 0, 0, Ru), j.Upkeep?.Kits ?? 0);

        static double UpkeepShare(JobRecord j) => j.Upkeep == null ? 0 : YardStockRules.MinShare(j.Upkeep.Stocks.Values);
    }
}
