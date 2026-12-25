using System;
using System.Collections.Generic;

namespace Homestead.Routes.Core
{
    /// <summary>Service between flights of a class (8.3, Б3): base days. Its spare parts go by the ship's wear (<see cref="RouteService"/>).</summary>
    public struct ClassService
    {
        public double BaseDays;
    }

    /// <summary>
    /// The model's numbers of routes (Economy/Routes.cfg, written by tools/gen_economy.py from balance.toml [service] and
    /// [service_per_t]): service days per class plus days per tonne of dry mass.
    /// </summary>
    public sealed class RouteRules
    {
        public readonly Dictionary<ShipClass, ClassService> Service = new Dictionary<ShipClass, ClassService>();
        public double ServiceDaysPerTonne;
        /// <summary>The longest stay at B that counts in a flight when no window is waited for, days (balance.toml [routes.R2].wait; ГРВ7).</summary>
        public double StayMaxDays;

        /// <summary>Every class has its numbers.</summary>
        public bool Complete
        {
            get
            {
                foreach (ShipClass c in Enum.GetValues(typeof(ShipClass)))
                    if (!Service.ContainsKey(c))
                        return false;
                return true;
            }
        }
    }

    /// <summary>
    /// The cycle of a ship of a route (ECONOMY.md section 8, 8.3–8.4; econ.py t_serv, cycle_days): its service between
    /// flights, whether its two bodies need a launch window, and the cycle — flight plus service, rounded up to whole synodic
    /// periods when a window is needed. Days are days of the home world (the model's DAY_S). Pure: compiled into
    /// Homestead.Tests too.
    /// </summary>
    public static class RouteCycle
    {
        /// <summary>T_обсл = the class's base + days per tonne × dry mass (t).</summary>
        public static double ServiceDays(RouteRules rules, ShipClass c, double dryT) =>
            rules.Service[c].BaseDays + rules.ServiceDaysPerTonne * dryT;

        /// <summary>
        /// The two bodies whose phases a window waits for, or null — no window (8.4, R3B-7). <paramref name="chainA"/>,
        /// <paramref name="chainB"/>: the body of each depot, then its parent, and so on up to the root (the Sun in this build —
        /// Strange New Worlds hangs its Polaris stars on a barycenter going round the Sun, so a route to them waits for the
        /// window between Kerbin and that barycenter). Both are lifted to the children of their nearest common ancestor; a
        /// window is needed when these differ and neither is an ancestor of the other: Mun–Minmus, Kerbin–Duna, Kerbin
        /// orbit–Laythe (Kerbin–Jool); none for an orbit and the surface of one body or a planet and its moon.
        /// </summary>
        public static Tuple<string, string> WindowPair(IList<string> chainA, IList<string> chainB)
        {
            if (chainA == null || chainB == null || chainA.Count == 0 || chainB.Count == 0)
                return null;
            if (chainB.Contains(chainA[0]) || chainA.Contains(chainB[0]))
                return null;   // one is the other or its ancestor
            for (int i = 1; i < chainA.Count; i++)
            {
                int j = chainB.IndexOf(chainA[i]);
                if (j > 0)
                    return Tuple.Create(chainA[i - 1], chainB[j - 1]);
            }
            return null;   // no common ancestor (chains of two trees — not in this build): no phases to wait for
        }

        /// <summary>The synodic period of two orbits around one body, s: 1 ÷ |1/T_A − 1/T_B|; infinity for equal periods.</summary>
        public static double Synodic(double periodA, double periodB)
        {
            double d = Math.Abs(1 / periodA - 1 / periodB);
            return d > 0 ? 1 / d : double.PositiveInfinity;
        }

        /// <summary>
        /// The stay at B as a ship of the route would have it (ГМ15а, ГРВ7), days: as long as the sample's, but with no window — not over
        /// <paramref name="stayMax"/>; with one — not past the day the ship's own window back first opens after that
        /// (<paramref name="opensAfter"/>, days from the arrival; NaN — not found: whole windows missed are left out).
        /// <paramref name="synodic"/> null — no window (none needed, or «без окон»). In a route the fuel back gathers at B all the cycle.
        /// </summary>
        public static double StayDays(double stay, double stayMax, double? synodic, double opensAfter)
        {
            stay = Math.Max(0, stay);
            if (synodic == null || !(synodic.Value > 0) || double.IsInfinity(synodic.Value))
                return Math.Min(stay, stayMax);
            if (!double.IsNaN(opensAfter))
                return Math.Min(stay, Math.Max(stayMax, opensAfter));
            return stay - synodic.Value * Math.Floor(Math.Max(0, stay - stayMax) / synodic.Value);
        }

        /// <summary>The flight, days: the way out, the stay (<see cref="StayDays"/>), the way back.</summary>
        public static double FlightDays(double legOut, double stay, double legBack, double stayMax, double? synodic, double opensAfter) =>
            legOut + StayDays(stay, stayMax, synodic, opensAfter) + legBack;

        /// <summary>The bodies a leg may wait for its window at: from the depot's own (<paramref name="chain"/>, as for <see cref="WindowPair"/>) up to
        /// the window's <paramref name="body"/>, both included.</summary>
        public static List<string> UpTo(IList<string> chain, string body)
        {
            var list = new List<string>();
            foreach (string b in chain)
            {
                list.Add(b);
                if (b == body)
                    return list;
            }
            return list;
        }

        /// <summary>The cycle, days: flight + service, rounded up to whole synodic periods when <paramref name="synodicDays"/>
        /// is given (a window).</summary>
        public static double CycleDays(double flightDays, double serviceDays, double? synodicDays)
        {
            double t = flightDays + serviceDays;
            if (synodicDays == null || synodicDays.Value <= 0 || double.IsInfinity(synodicDays.Value))
                return t;
            double n = Math.Max(1, Math.Ceiling(t / synodicDays.Value - 1e-9));
            return n * synodicDays.Value;
        }

        /// <summary>The most a ship carries each way, t a day: its containers once a cycle (8.5: at most one flight a cycle).</summary>
        public static double MaxTonnesPerDay(double containersT, double cycleDays) =>
            cycleDays > 0 ? containersT / cycleDays : 0;
    }
}
