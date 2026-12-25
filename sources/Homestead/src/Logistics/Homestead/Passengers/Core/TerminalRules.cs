using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;

// Pure logic of passenger terminals and landing pads (ECONOMY.md Б15, passenger_proposals_r4.txt П10–П19; several pads a node, of a kit or of
// concrete, and marks — rules_pad.txt ПЛ1–ПЛ4, ПЛ13, ПЛ18). No KSP or Unity types here: compiled into Homestead.Tests too.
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

    /// <summary>What a landing pad is made of (ПЛ1).</summary>
    public enum PadKind
    {
        /// <summary>The plates of a kit: ready at once.</summary>
        Kit,
        /// <summary>Concrete cast by a brigade: ready when it has set and its surface was made once near a vessel.</summary>
        Concrete,
    }

    /// <summary>A landing pad of a ground node (П10): a 20 × 20 m square around its centre, sides north–south and east–west, its top level and
    /// hard (ПЛ19; Construction/SitePads).</summary>
    public sealed class Pad
    {
        /// <summary>Its number in the save (pads and marks have one count); 0 — not given yet.</summary>
        public int Id;
        public string Body;
        public string Biome;
        public double Latitude;
        public double Longitude;
        public double DeployedUT;
        public PadKind Kind;
        /// <summary>The top, m over the sea level, written once by the drawn ground; NaN — a pad of before 0.9.48 whose ground was not felt yet.
        /// Bottom — the foot of its ramps.</summary>
        public double Top = double.NaN, Bottom = double.NaN;
        /// <summary>How far the ramps go from the square, m.</summary>
        public double ReachM;
        /// <summary>The least and the most detail of the body's ground when the top was written: another detail — another ground.</summary>
        public int PqsMin, PqsMax;
        /// <summary>When the concrete has set, universal time.</summary>
        public double CuredUT;
        /// <summary>A pad of before 0.9.48 on ground that takes no hard one (too steep, or a ramp does not come down): a cloth on the ground for good (ПЛ21).</summary>
        public bool Soft;
        /// <summary>The surface was made and a ray found it where it should be. Once so — for good.</summary>
        public bool Checked;
        /// <summary>The cells of the base's plan under the pad and its ramps; none — not counted (a pad of before 0.9.48).</summary>
        public List<GridCell> Cells = new List<GridCell>();

        public bool HasTop => !double.IsNaN(Top) && !double.IsNaN(Bottom);

        /// <summary>ПЛ13: it opens the lock of the advanced modules and serves a terminal — a kit's at once, concrete that has set and was checked.</summary>
        public bool Ready(double now) => Kind == PadKind.Kit || CuredUT <= now && Checked;
    }

    /// <summary>A mark of a landing place (ПЛ1): only a record — free, no lock is opened by it, no terminal stands by it.</summary>
    public sealed class PadMark
    {
        public int Id;
        public string Body;
        public string Biome;
        public double Latitude;
        public double Longitude;
    }

    /// <summary>Why a node has no pad ready.</summary>
    public enum NoReadyPad
    {
        /// <summary>One is ready.</summary>
        None,
        /// <summary>There is no pad at all.</summary>
        NoPad,
        /// <summary>The concrete sets.</summary>
        Setting,
        /// <summary>It has set, its surface was never made near a vessel.</summary>
        NotChecked,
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

        /// <summary>A landed vessel at a ground node off Kerbin's stock sites with the pads <paramref name="pads"/>: <paramref name="onPadOnly"/> — the
        /// setting «прямо на стол» (else «в радиусе 2,5 км»), any of them does (ПЛ18). <paramref name="distanceM"/> — from the centre of the
        /// nearest (NaN without a pad).</summary>
        public static Landing AtPad(bool onPadOnly, IEnumerable<Pad> pads, double lat, double lon, double bodyRadius, out double distanceM)
        {
            distanceM = double.NaN;
            var near = Nearest(pads, lat, lon, bodyRadius);
            if (near == null)
                return Landing.NoPad;
            distanceM = Bases.Core.BaseGeometry.SurfaceDistance(near.Latitude, near.Longitude, lat, lon, bodyRadius);
            if (onPadOnly)
                return pads.Any(p => OnPad(p, lat, lon, bodyRadius)) ? Landing.Ok : Landing.OffPad;
            return distanceM <= NearM ? Landing.Ok : Landing.TooFar;
        }

        /// <summary>The pad whose centre is the nearest to the point; null — none.</summary>
        public static Pad Nearest(IEnumerable<Pad> pads, double lat, double lon, double bodyRadius) =>
            pads?.Where(p => p != null).OrderBy(p => Bases.Core.BaseGeometry.SurfaceDistance(p.Latitude, p.Longitude, lat, lon, bodyRadius)).FirstOrDefault();

        /// <summary>
        /// ПЛ13: why none of a node's pads is ready — the one closest to it speaks: the first to set of those that do, else one never checked.
        /// <paramref name="pad"/> — that one; null — there is none, or one is ready.
        /// </summary>
        public static NoReadyPad WhyNoPad(IEnumerable<Pad> pads, double now, out Pad pad)
        {
            pad = null;
            var all = pads.Where(p => p != null).ToList();
            if (all.Count == 0) return NoReadyPad.NoPad;
            if (all.Any(p => p.Ready(now))) return NoReadyPad.None;
            // one look at a pad that has set is quicker than any that sets still
            pad = all.FirstOrDefault(p => p.CuredUT <= now);
            if (pad != null) return NoReadyPad.NotChecked;
            pad = all.OrderBy(p => p.CuredUT).First();
            return NoReadyPad.Setting;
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
