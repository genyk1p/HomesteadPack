using System;
using System.Reflection;
using System.Text;
using MuMech;
using SCANsat;
using SCANsat.SCAN_Data;
using SurveyedLanding.Core;

namespace SurveyedLanding
{
    /// <summary>
    /// Test procedures for the MCP bridge (reflect_invoke static:SurveyedLanding.Mcp): set SCANsat survey of a region, open the
    /// window, choose a biome, press «Set», read the count. Not called by the mod itself.
    /// </summary>
    public static class Mcp
    {
        /// <summary>
        /// Sets (on) or clears SCANsat's scan bits (type: AltimetryHiRes, AltimetryLoRes, Biome…) of every cell whose centre is
        /// in the box, then SCANsat's coverage percentages are recounted. Returns the coverage of the type after.
        /// </summary>
        public static string McpSurvey(string bodyName, string type, double latMin, double latMax, double lonMin, double lonMax, bool on)
        {
            CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
            if (body == null)
                return $"no body {bodyName}";
            SCANdata data = SCANUtil.getData(body);
            if (data == null)
                return $"SCANsat has no data of {bodyName}";
            short bits = (short)SCANUtil.GetSCANtype(type);
            int cells = 0;
            for (int ilat = 0; ilat < 180; ilat++)
            {
                double lat = Geo.CellCentreLat(ilat);
                if (lat < latMin || lat > latMax)
                    continue;
                for (int ilon = 0; ilon < 360; ilon++)
                {
                    double lon = Geo.CellCentreLon(ilon);
                    bool inside = lonMin <= lonMax ? lon >= lonMin && lon <= lonMax : lon >= lonMin || lon <= lonMax;
                    if (!inside)
                        continue;
                    if (on)
                        data.Coverage[ilon, ilat] |= bits;
                    else
                        data.Coverage[ilon, ilat] &= (short)~bits;
                    cells++;
                }
            }
            MethodInfo update = typeof(SCANdata).GetMethod("updateCoverage", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            update?.Invoke(data, null);
            if (Sites.Current != null && Sites.Current.Body == body)
                Sites.Recount();
            return $"{(on ? "set" : "cleared")} {type} in {cells} cells of {bodyName}, coverage now {SCANUtil.GetCoverage(bits, body):F1} %" +
                   (update == null ? " (no updateCoverage: the percentage is old)" : "");
        }

        private static SiteWindow Window()
        {
            MechJebCore core = FlightGlobals.ActiveVessel?.GetMasterMechJeb();
            return core?.GetComputerModule<SiteWindow>();
        }

        /// <summary>Shows or hides the window of the active vessel.</summary>
        public static string McpWindow(bool show)
        {
            SiteWindow window = Window();
            if (window == null)
                return "the active vessel has no MechJeb or no window";
            window.Enabled = show;
            return $"window {(show ? "shown" : "hidden")}";
        }

        /// <summary>Chooses a biome by its index in the body's biome map (as «biome» in <see cref="McpSites"/>).</summary>
        public static string McpChoose(int biome)
        {
            SiteWindow window = Window();
            if (window == null)
                return "the active vessel has no MechJeb or no window";
            window.Choose(biome);
            return $"biome {biome} chosen";
        }

        /// <summary>Presses «Set» at the spot (0 — the first) of the biome; returns the message the player sees.</summary>
        public static string McpSet(int biome, int spot)
        {
            SiteWindow window = Window();
            BodySites sites = Sites.Current;
            if (window == null || sites == null)
                return "no window or no count";
            foreach (BiomeSites b in sites.Biomes)
                if (b.Index == biome)
                {
                    if (b.Sites == null || spot < 0 || spot >= b.Sites.Count)
                        return $"biome {biome}: no spot {spot} ({(b.Sites == null ? "not searched yet" : b.Sites.Count + " spots")})";
                    return window.SetTarget(b, spot);
                }
            return $"biome {biome} has no surveyed ground";
        }

        /// <summary>The count of the window's body: survey, biomes, spots.</summary>
        public static string McpSites()
        {
            BodySites s = Sites.Current;
            if (s == null)
                return "no count (open the window)";
            var sb = new StringBuilder();
            sb.Append($"{s.Body.bodyName}: home {s.Home}, hi-res {s.HiResPercent:F1} %, biome {s.BiomePercent:F1} %, survey done {s.SurveyDone}, " +
                      $"done {s.Done}, failed {s.Failed}, any hi-res {s.AnyHiRes}, any surveyed {s.AnySurveyed}, biomes {s.Biomes.Count}, searched {s.Searched}");
            foreach (BiomeSites b in s.Biomes)
            {
                sb.Append($"\nbiome {b.Index} {b.Title}: share {b.Share * 100.0:F1} %, cells {b.Cells.Count}, spots ");
                if (b.Sites == null)
                {
                    sb.Append("not yet");
                    continue;
                }
                sb.Append(b.Sites.Count);
                foreach (Site site in b.Sites)
                    sb.Append(FormattableString.Invariant($"\n  {site.Lat:F4}, {site.Lon:F4}: h {site.Height:F0} m, slope {site.Slope:F1}°, rough {site.Rough:F1}°, edge {site.EdgeKm:F1} km, score {site.Score:F2}"));
            }
            return sb.ToString();
        }

        /// <summary>The survey problem of a point (null — an autopilot may land there).</summary>
        public static string McpProblem(string bodyName, double lat, double lon)
        {
            CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
            return body == null ? $"no body {bodyName}" : Survey.Problem(body, lat, lon) ?? "surveyed";
        }
    }
}
