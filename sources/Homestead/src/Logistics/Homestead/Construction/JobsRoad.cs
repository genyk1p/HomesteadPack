using System;
using System.Linq;
using Homestead.Construction.Core;
using Homestead.Roads;
using Homestead.Roads.Core;
using Homestead.Yard;
using Homestead.Yard.Core;
using KSP.Localization;

namespace Homestead.Construction
{
    /// <summary>
    /// A road or a ropeway built by the node's brigades (todo/roads-tz.md, ДО-3; ТС9–ТС12): the work «road» of its queue. As a module built on the spot it is begun at the
    /// queueing, its materials gather by its own reserves, and it takes CP up to the smallest share gathered. It GIVES WAY: every other work of the node, whenever it was
    /// queued, goes before it (ConstructionScenario.EndOfQueue), until the player moves it up — and again once he moves another work over it. It stands — its materials still gather — while no freight yard of its kind is in the
    /// builder's network, or the builder is cut off from both its ends.
    /// </summary>
    internal static partial class Jobs
    {
        /// <summary>The roads checked against their depots since the save loaded (their reserves are in the streams).</summary>
        static readonly System.Collections.Generic.HashSet<int> _roadsChecked = new System.Collections.Generic.HashSet<int>();

        static void GatherRoad(JobRecord j, IDepot depot)
        {
            try
            {
                if (_roadsChecked.Add(j.Id)) YardOrders.CheckReserves(j.Way, depot);
                YardOrders.Gather(j.Way, depot);
                j.Way.Failed = false;
            }
            catch (Exception e)
            {
                j.Way.Failed = true;
                SayOnce("gather " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node}: the materials of the road {j.Way.PieceId} not gathered (logged once a work): {e}");
            }
        }

        /// <summary>Why the road stands, brigades and materials aside; null — nothing holds it.</summary>
        static string RoadStands(JobRecord j)
        {
            if (!RoadSites.On) return RoadBuilds.L("StateOff");
            var p = RoadsScenario.Piece(j.Way.PieceId);
            if (p == null) return RoadBuilds.L("StateNoPiece");
            var net = RoadNets.Of(j.Body);
            if (net == null) return Localizer.Format("#LOC_Homestead_Job_StateFailed");
            if (net.Have(p.Kind, j.Biome) <= 0) return RoadBuilds.L("StateNoYard_" + RoadRules.IdOf(p.Kind));
            var near = net.Component(j.Biome);
            return near.Contains(p.A) || near.Contains(p.B) ? null : RoadBuilds.L("StateApart");
        }

        static bool LookAtRoad(JobRecord j, IDepot depot, bool brigade, double cp, bool going)
        {
            GatherRoad(j, depot);
            double was = j.YardCap;
            j.YardCap = YardStockRules.WorkCap(j.Work, j.Way.Stocks.Values);
            string stands = j.Way.Failed ? Localizer.Format("#LOC_Homestead_Job_StateFailed") : RoadStands(j) ?? (brigade ? null : Localizer.Format("#LOC_Homestead_Job_StateNoBrigade"));
            if (stands != null)
            {
                j.State = stands;
                return going;
            }
            bool lagging = j.Done >= Math.Min(was, j.YardCap) - JobWork.Eps;
            if (lagging && !YardOrders.StillGathering(j.Way))
            {
                j.State = YardOrders.LagText(j.Way) ?? Localizer.Format("#LOC_Homestead_Job_StateStalled");
                return going;
            }
            j.Goes = true;
            if (lagging)
            {
                j.State = YardOrders.LagText(j.Way);
                return going;
            }
            j.State = going ? (j.Way.Raised ? Localizer.Format("#LOC_Homestead_Job_StateQueued") : RoadBuilds.L("StateWaits"))
                : cp > 0 ? Localizer.Format("#LOC_Homestead_Job_StateRunning", Num(cp), Days(Math.Max(JobRules.DaysLeft(j.Left, cp), YardOrders.MaterialsDays(j.Way))))
                : Localizer.Format("#LOC_Homestead_Job_StateStalled");
            return true;
        }

        static void FinishRoad(JobRecord j, IDepot depot)
        {
            j.Goes = false;
            GatherRoad(j, depot);
            if (YardStockRules.WorkCap(j.Work, j.Way.Stocks.Values) < j.Work - JobWork.Eps)
            {
                j.State = YardOrders.LagText(j.Way) ?? Localizer.Format("#LOC_Homestead_Job_StateStalled");
                return;
            }
            if (RoadsScenario.Piece(j.Way.PieceId) == null)
            {
                // its record did not read: the work keeps what is built until the save is mended, or the player cancels it
                j.State = RoadBuilds.L("StateNoPiece");
                return;
            }
            RoadBuilds.Built(j);
        }

        static void DescribeRoad(JobRecord j)
        {
            j.Titles = j.Way.Title;
            j.MassT = j.Way.Stocks.Values.Sum(s => s.Need);
            j.HeaviestT = 0;
            j.HeaviestTitle = j.Titles;
        }

        static string RoadLine(JobRecord j, int number)
        {
            var p = RoadsScenario.Piece(j.Way.PieceId);
            return RoadBuilds.L("Line", number, j.Titles, UI.Core.NumberFormat.Number(Math.Floor((p == null ? 0 : RoadBuilds.ShareOf(p)) * 100), 0, Ru),
                                UI.Core.NumberFormat.Number(Math.Floor(YardStockRules.MinShare(j.Way.Stocks.Values) * 100), 0, Ru));
        }

        /// <summary>Test (MCP): the queues looked at now.</summary>
        internal static void McpTickNow()
        {
            _next = 0;
            Tick();
        }
    }
}
