using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Finance;
using Homestead.Routes.Core;
using UnityEngine;

namespace Homestead.Routes
{
    /// <summary>
    /// When the launch window of a fleet's ship opens (П35; ГМ3): the passengers' flights and tickets (Passengers/Trips), the cargo of the
    /// routes and the parcels ask here. The window is the arc of phases of the ship's two bodies around the phase of its sample's own
    /// departure (FleetShip.WindowFrom, ArcBehind / ArcAhead).
    /// </summary>
    internal static class ShipWindow
    {
        static double DaySeconds => Fleets.DaySeconds;

        /// <summary>The leg from this end is the ship's leg A -> B (else B -> A).</summary>
        public static bool Outbound(FleetShip s, string fromBody, string fromBiome) => s.HomeBody == fromBody && s.HomeBiome == fromBiome;

        sealed class WindowState
        {
            public double At, Opens, Closes;
            public bool Found;
        }

        /// <summary>The windows worked out, by ship and leg: valid from when worked out until that opening closes (the bodies are
        /// on rails, the same times come again); one not found — for a step of the search.</summary>
        static readonly Dictionary<string, WindowState> _windows = new Dictionary<string, WindowState>();

        static readonly HashSet<string> _failed = new HashSet<string>();

        /// <summary>
        /// The ship's leg from <paramref name="fromBody"/>:<paramref name="fromBiome"/> waits for a launch window (true), and
        /// when it is next open from <paramref name="now"/>: <paramref name="opens"/> (≤ now — open now) and <paramref name="closes"/>
        /// (+∞ — every day), UT; NaN both — not found (no such bodies, the search failed: logged once).
        /// False — a leg without a window (no window pair, «без окон»): it leaves any day.
        /// </summary>
        public static bool Of(FleetShip s, string fromBody, string fromBiome, double now, out double opens, out double closes)
        {
            opens = closes = double.NaN;
            if (s == null || s.NoWindow || string.IsNullOrEmpty(s.WindowA) || string.IsNullOrEmpty(s.WindowB) || !(s.SynodicDays > 0))
                return false;
            bool outbound = Outbound(s, fromBody, fromBiome);
            int leg = outbound ? 0 : 1;
            string key = s.Id + (outbound ? ">" : "<");
            double periodS = s.SynodicDays * DaySeconds;
            if (_windows.TryGetValue(key, out var st) && st.At <= now
                && (st.Found ? now < st.Closes : now - st.At < periodS / LaunchWindow.StepsAPeriod))
            {
                opens = st.Opens;
                closes = st.Closes;
                return true;
            }
            st = new WindowState { At = now, Opens = double.NaN, Closes = double.NaN };
            try
            {
                Bodies(s, outbound, out var a, out var b);
                if (a?.orbit == null || b?.orbit == null)
                    throw new InvalidOperationException($"no bodies {s.WindowA} and {s.WindowB} with orbits");
                double sample = Homestead_TransporterModule.PhaseAt(a, b, s.WindowFrom(outbound));
                LaunchWindow.Arc(s.ArcBehind[leg], s.ArcAhead[leg], out double behind, out double ahead);
                st.Found = LaunchWindow.Next(ut => Homestead_TransporterModule.PhaseAt(a, b, ut), now, periodS, sample, behind, ahead,
                    out st.Opens, out st.Closes);
                if (!st.Found && _failed.Add(key))
                    Debug.LogError($"[Homestead] routes: the window of «{s.Name}» from {fromBody}:{fromBiome} ({s.WindowA}–{s.WindowB}, " +
                                   $"every {s.SynodicDays:F2} d) not found in one and a half periods");
            }
            catch (Exception e)
            {
                st.Found = false;
                st.Opens = st.Closes = double.NaN;
                if (_failed.Add(key))
                    Debug.LogError($"[Homestead] routes: the window of «{s.Name}» from {fromBody}:{fromBiome} not worked out: {e}");
            }
            _windows[key] = st;
            opens = st.Opens;
            closes = st.Closes;
            return true;
        }

        static void Bodies(FleetShip s, bool outbound, out CelestialBody from, out CelestialBody to)
        {
            from = FlightGlobals.GetBodyByName(outbound ? s.WindowA : s.WindowB);
            to = FlightGlobals.GetBodyByName(outbound ? s.WindowB : s.WindowA);
        }

        // ------------------------------------------------------------ for the MCP tests

        /// <summary>One ship's leg from this end: its way, its window from now, the phase now and its sample's.</summary>
        internal static string McpText(FleetShip s, string fromBody, string fromBiome, double now)
        {
            bool outbound = Outbound(s, fromBody, fromBiome);
            string way = $"«{s.Name}» leg {s.LegDays(outbound, DaySeconds):F3} d, cycle {s.CycleDays:F3} d (flight {s.FlightDays:F3})";
            if (!Of(s, fromBody, fromBiome, now, out double opens, out double closes))
                return way + ": no window";
            Bodies(s, outbound, out var a, out var b);
            string phases = a == null || b == null ? "no bodies" : $"phase now {Homestead_TransporterModule.PhaseAt(a, b, now) * 180 / Math.PI:F2}°, " +
                $"sample {Homestead_TransporterModule.PhaseAt(a, b, s.WindowFrom(outbound)) * 180 / Math.PI:F2}°";
            int leg = outbound ? 0 : 1;
            return $"{way}: {(opens <= now && now < closes ? "OPEN" : "closed")}: opens in {(opens - now) / DaySeconds:F3} d, closes in {(closes - now) / DaySeconds:F3} d; " +
                   $"{phases}; arc −{s.ArcBehind[leg] * 180 / Math.PI:F1}° +{s.ArcAhead[leg] * 180 / Math.PI:F1}°";
        }

        /// <summary>Test: the ways and windows of every ship of the pair's cargo fleet from this end.</summary>
        public static string McpWindow(string aBody, string aBiome, string bBody, string bBiome, string fromBody, string fromBiome)
        {
            var fleet = Fleets.Registry?.FleetRoute(aBody, aBiome, bBody, bBiome)?.Fleet;
            if (fleet == null || fleet.Ships.Count == 0)
                return "no cargo fleet";
            double now = FinanceScenario.Now();
            return string.Join("\n", fleet.Ships.Select(s => McpText(s, fromBody, fromBiome, now)).ToArray());
        }

        /// <summary>Test: give every ship of the pair's cargo fleet a window (<see cref="McpSet"/>).</summary>
        public static string McpSetWindow(string aBody, string aBiome, string bBody, string bBiome, string windowA, string windowB,
                                          double synodicDays, double behindDeg, double aheadDeg) =>
            McpSet(Fleets.Registry?.FleetRoute(aBody, aBiome, bBody, bBiome)?.Fleet, windowA, windowB, synodicDays, behindDeg, aheadDeg);

        /// <summary>Test: a window for every ship of the fleet — the bodies, the period (days), the arc of each leg (degrees; below 0 — not
        /// known); "" bodies — none. «ok».</summary>
        internal static string McpSet(RouteFleet fleet, string windowA, string windowB, double synodicDays, double behindDeg, double aheadDeg)
        {
            if (fleet == null)
                return "no fleet";
            foreach (var s in fleet.Ships)
            {
                s.NoWindow = false;
                s.WindowA = string.IsNullOrEmpty(windowA) ? null : windowA;
                s.WindowB = string.IsNullOrEmpty(windowB) ? null : windowB;
                s.SynodicDays = synodicDays;
                for (int leg = 0; leg < 2; leg++)
                {
                    s.ArcBehind[leg] = behindDeg < 0 ? double.NaN : behindDeg * Math.PI / 180;
                    s.ArcAhead[leg] = aheadDeg < 0 ? double.NaN : aheadDeg * Math.PI / 180;
                }
            }
            _windows.Clear();
            _failed.Clear();
            return "ok";
        }
    }
}
