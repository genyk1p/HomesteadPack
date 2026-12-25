using System;
using System.Collections.Generic;

namespace Homestead.Routes.Core
{
    /// <summary>A node of a route's ship for its service between flights.</summary>
    public sealed class RouteNode
    {
        /// <summary>What its whole renewal takes, t (Service/Core/ServiceCost at the share 1).</summary>
        public double MassT;
        /// <summary>An engine's (the window says engines apart).</summary>
        public bool Engine;
        /// <summary>Its wear in the sample; null — a node of the calendar, or one not looked at.</summary>
        public NodeWear Wear;
        /// <summary>A node whose wear is measured; else it goes by the calendar: <see cref="MtbfDays"/>.</summary>
        public bool Measured;
        public double MtbfDays;
        /// <summary>The part's battery: its wear is materials (<see cref="RouteService.Work"/>), not a share of the part's price — on Kerbin a maintenance puts a
        /// new one in for the least share (БТ15 (4)).</summary>
        public bool Battery;
        /// <summary>The part it is on (its price — <see cref="RouteCopy"/>).</summary>
        public uint Part;
    }

    /// <summary>A copy of a part of the ship (or of a thing in a container: part 0), its price dry.</summary>
    public struct RouteCopy
    {
        public uint Part;
        public double Cost;
    }

    /// <summary>What the service after a flight takes, kg of MaterialKits (ГМ13): engines, the other nodes, the parts that did not come back.</summary>
    public struct RouteWork
    {
        public double EnginesKg, OthersKg, LostKg;
        public double Kg => EnginesKg + OthersKg + LostKg;
        public double WorkT => Kg / 1000;
    }

    /// <summary>
    /// The service of a route's ship between flights (ГМ13–ГМ15; todo/freight-tz.md Ф3-3, Ф3-4; econ.py route_service): by the wear of its nodes in the sample —
    /// MaterialKits of depot A, or, with an end on Kerbin's surface, money as for a repeat flight from the list. Pure: compiled into Homestead.Tests too.
    /// </summary>
    public static class RouteService
    {
        /// <summary>A failure comes no sooner than this share of the mean time between failures after a maintenance (Kerbalism's Reliability).</summary>
        public const double CalendarHalf = 0.5;

        /// <summary>The share of a node's life a flight takes. Measured: what it wore in the sample (no least share: away from Kerbin a ship is not serviced
        /// after every flight; above 1 — it was renewed on the way and worn again). By the calendar: <paramref name="least"/> — the share of one maintenance —
        /// every half of its mean time between failures, for a cycle. A critical failure in the sample — the whole node.</summary>
        public static double Share(RouteNode n, double ratioOut, double ratioBack, double cycleDays, double least)
        {
            double share = n.Measured ? n.Wear?.Share(ratioOut, ratioBack) ?? 0
                : n.MtbfDays > 0 && cycleDays > 0 ? Math.Min(1, least * cycleDays / (CalendarHalf * n.MtbfDays)) : 0;
            if (double.IsNaN(share) || double.IsInfinity(share) || share < 0)
                share = 0;
            return n.Wear != null && n.Wear.Critical ? Math.Max(1, share) : share;
        }

        public static RouteWork Work(IEnumerable<RouteNode> nodes, double lostT, double ratioOut, double ratioBack, double cycleDays, double least)
        {
            var w = new RouteWork { LostKg = Math.Max(0, lostT) * 1000 };
            foreach (var n in nodes)
            {
                double kg = Math.Max(0, n.MassT) * 1000 * Share(n, ratioOut, ratioBack, cycleDays, least);
                if (n.Engine)
                    w.EnginesKg += kg;
                else
                    w.OthersKg += kg;
            }
            return w;
        }

        /// <summary>ГМ15: the days of service — the class's, but not less than the work at <paramref name="tPerDay"/> of a workshop.</summary>
        public static double Days(double classDays, double workT, double tPerDay) => tPerDay > 0 ? Math.Max(classDays, workT / tPerDay) : classDays;

        /// <summary>ГМ14: the money a flight, as a repeat flight from the list: of every copy's price the larger of <paramref name="least"/> and what its nodes
        /// wore in the sample (the most worn; a battery's wear is not of the price), a critical failure — all of it; and all of the price of what did not come back.</summary>
        public static double Funds(IEnumerable<RouteCopy> copies, IEnumerable<RouteNode> nodes, double lostFunds, double ratioOut, double ratioBack, double least)
        {
            var wear = new Dictionary<uint, double>();
            foreach (var n in nodes)
            {
                if (n.Battery)
                    continue;
                // the calendar is in the least share
                double s = n.Measured || n.Wear != null && n.Wear.Critical ? Share(n, ratioOut, ratioBack, 0, least) : 0;
                wear.TryGetValue(n.Part, out double was);
                wear[n.Part] = Math.Max(was, s);
            }
            double funds = Math.Max(0, lostFunds);
            foreach (var c in copies)
                funds += Math.Max(0, c.Cost) * Math.Max(least, c.Part != 0 && wear.TryGetValue(c.Part, out double w) ? w : 0);
            return funds;
        }
    }
}
