using System.Collections.Generic;
using Homestead.Routes.Core;

namespace Homestead.Routes
{
    /// <summary>
    /// What carries cargo between two depots for good (todo/roads-tz.md, ДО-4): a route of ships (<see cref="Route"/>) or a haul over the roads
    /// (Roads/RoadHaul). The window «Перевозки», the arrivals and the «on the way» lines work with either; the fleets, the parcels by ship, the save's list of routes — with
    /// routes only: a haul is never an IRoute.
    /// </summary>
    public interface ICargoWay
    {
        /// <summary>Its name in the window (kept while the window lives); one of its own for every way.</summary>
        string Key { get; }
        /// <summary>As the player reads it: from where, to where, by what.</summary>
        string Title { get; }
        string OriginBody { get; }
        string OriginBiome { get; }
        string DestinationBody { get; }
        string DestinationBiome { get; }
        /// <summary>Null — the depot is not in the game (any more).</summary>
        IDepot OriginDepot { get; }
        IDepot DestinationDepot { get; }
        CargoOrders OnWay { get; }
        Dictionary<string, int> GetResources();
        /// <summary>Kg a day it may take more, and all it carries at most.</summary>
        double FreeKg { get; }
        double WholeKg { get; }
        /// <summary>What the player reads before he gives so many steps more: when they come, by what way — or why they do not go; "" — nothing to say.</summary>
        string PlanText(string resource, int steps, double now);
        NegotiationResult AddResource(string resource, int steps);
        NegotiationResult RemoveResource(string resource, int steps);
    }

    /// <summary>What no way carries, by ship or by road.</summary>
    internal static class CargoRules
    {
        /// <summary>
        /// Kg a day of so many steps of the resource; null — it is not carried: abstract, a vein, unknown to the model (no step). Nor what is only where its module stands (Y-0
        /// РВ1 Б; D-0 ОТ14; ДО-0 ТС29): the yard's limit, a department's stream, what a freight yard hauls, an academy's places (ШК-0 ТУ4) — they have no step either; said here so that a step added later
        /// keeps it so. Every cargo given in play is asked here: the transfers window, the waste sites, the MCP tests.
        /// </summary>
        internal static double? Kg(string resource, int steps) =>
            resource == Yard.Shipyard.LimitResource || Departments.Core.DepartmentRules.OfStream(resource) != Departments.Core.DeptSet.None
            || Homestead.Roads.Core.RoadRules.IsHaul(resource) || resource == Homestead.Training.Core.CourseTable.Places ? null : Colonies.Units.Table.MassKg(resource, steps);
    }
}
