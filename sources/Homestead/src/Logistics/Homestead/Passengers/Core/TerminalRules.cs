using System;
using System.Collections.Generic;
using System.Linq;

// Pure logic of passenger terminals and landing pads (ECONOMY.md Б15, passenger_proposals_r4.txt П10–П19). No KSP or Unity
// types here: compiled into Homestead.Tests too.
namespace Homestead.Passengers.Core
{
    /// <summary>A terminal deployed into a node (П15): its recipe and its two numbers. Terminals of a node add up.</summary>
    public sealed class NodeTerminal
    {
        public string Body;
        /// <summary>The node's depot «biome» (a base name, "Orbit", "KSC" …).</summary>
        public string Biome;
        /// <summary>The recipe it was deployed with (TERMINAL_SMALL …).</summary>
        public string Key;
        /// <summary>F — kerbals one flight carries out of or into this node (П16).</summary>
        public int Seats;
        /// <summary>Q — kerbals in flight at once on the flights that left this node (П16).</summary>
        public int InFlight;
        /// <summary>Universal time it was deployed.</summary>
        public double DeployedUT;
    }

    /// <summary>A landing pad of a ground node (П10): a 20 × 20 m square around its centre, sides north–south and east–west.</summary>
    public sealed class Pad
    {
        public string Body;
        public string Biome;
        public double Latitude;
        public double Longitude;
        public double DeployedUT;
    }

    /// <summary>Where a vessel stands against its node's terminal (П12, П25, П43, П44).</summary>
    public enum Landing
    {
        /// <summary>At the terminal: on the pad or table, within 2.5 km of it, or in the band of the orbital node.</summary>
        Ok,
        /// <summary>Not landed (flying, sub-orbital) at a ground node.</summary>
        NotLanded,
        /// <summary>A ground node outside Kerbin's stock sites with no pad.</summary>
        NoPad,
        /// <summary>«On the pad» is set and the vessel is off the pad's square.</summary>
        OffPad,
        /// <summary>«Within 2.5 km» is set and the vessel is farther from the pad's centre.</summary>
        TooFar,
        /// <summary>«On the pad» is set, a stock site of Kerbin, and the vessel is not on its launch pad or runway.</summary>
        OffStockPad,
    }

    public static class TerminalRules
    {
        /// <summary>Half the side of a pad, m (20 × 20 m, П10).</summary>
        public const double PadHalfSideM = 10;

        /// <summary>«Within 2.5 km» of the pad's centre (П12).</summary>
        public const double NearM = 2500;

        /// <summary>F and Q of a node: its terminals added up (П15). Zero — no terminal.</summary>
        public static void Totals(IEnumerable<NodeTerminal> terminals, string body, string biome, out int seats, out int inFlight)
        {
            seats = inFlight = 0;
            if (terminals == null)
                return;
            foreach (var t in terminals.Where(t => t != null && t.Body == body && t.Biome == biome))
            {
                seats += Math.Max(0, t.Seats);
                inFlight += Math.Max(0, t.InFlight);
            }
        }

        public static bool HasTerminal(IEnumerable<NodeTerminal> terminals, string body, string biome) =>
            terminals != null && terminals.Any(t => t != null && t.Body == body && t.Biome == biome);

        /// <summary>The point's offset from the pad's centre along the surface, m: north and east (a small square, so the local
        /// flat approximation; longitude wraps at ±180°).</summary>
        public static void Offset(double padLat, double padLon, double lat, double lon, double bodyRadius, out double northM, out double eastM)
        {
            const double toRad = Math.PI / 180d;
            double dLon = lon - padLon;
            while (dLon > 180) dLon -= 360;
            while (dLon < -180) dLon += 360;
            northM = (lat - padLat) * toRad * bodyRadius;
            eastM = dLon * toRad * bodyRadius * Math.Cos(padLat * toRad);
        }

        /// <summary>Inside the pad's 20 × 20 m square (П12 «прямо на стол / площадку» off Kerbin).</summary>
        public static bool OnPad(Pad pad, double lat, double lon, double bodyRadius)
        {
            if (pad == null)
                return false;
            Offset(pad.Latitude, pad.Longitude, lat, lon, bodyRadius, out var n, out var e);
            return Math.Abs(n) <= PadHalfSideM && Math.Abs(e) <= PadHalfSideM;
        }

        /// <summary>A landed vessel at a ground node off Kerbin's stock sites: <paramref name="onPadOnly"/> — the setting «прямо на
        /// стол» (else «в радиусе 2,5 км»). <paramref name="distanceM"/> — from the pad's centre (NaN without a pad).</summary>
        public static Landing AtPad(bool onPadOnly, Pad pad, double lat, double lon, double bodyRadius, out double distanceM)
        {
            distanceM = double.NaN;
            if (pad == null)
                return Landing.NoPad;
            distanceM = Bases.Core.BaseGeometry.SurfaceDistance(pad.Latitude, pad.Longitude, lat, lon, bodyRadius);
            if (onPadOnly)
                return OnPad(pad, lat, lon, bodyRadius) ? Landing.Ok : Landing.OffPad;
            return distanceM <= NearM ? Landing.Ok : Landing.TooFar;
        }

        /// <summary>A vessel at one of Kerbin's stock sites (its landedAt is not empty — the depot of the site): «on the pad» needs
        /// its launch pad or runway (П12); «within 2.5 km» — the site itself (its statics lie within that).</summary>
        public static Landing AtStockSite(bool onPadOnly, string landedAt)
        {
            if (!onPadOnly)
                return Landing.Ok;
            return IsStockPadOrRunway(landedAt) ? Landing.Ok : Landing.OffStockPad;
        }

        /// <summary>The landedAt of a launch pad or runway of a stock site (KSC_LaunchPad_Platform, Runway, IslandAirfield,
        /// Desert_Airfield, Desert_LaunchSite, Woomerang_LaunchSite …).</summary>
        public static bool IsStockPadOrRunway(string landedAt)
        {
            if (string.IsNullOrEmpty(landedAt))
                return false;
            foreach (var word in new[] { "LaunchPad", "Runway", "Airfield", "LaunchSite" })
                if (landedAt.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }
    }
}
