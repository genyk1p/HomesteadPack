using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction;
using Homestead.Valve.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Solar
{
    /// <summary>
    /// The fields of solar stations (7.5; construction_proposals_r1.txt С32–С36, r3 Р96): a circle of ground with its own light — a hill over
    /// a dark crater, a peak of eternal light — where the brigades of one node put solar stations; a power line joins it to its node. Not a
    /// depot: it has no streams, no people, no reward. A station of a field is a module of the node (ModuleRecord.Field names its field): its
    /// power at the field's light comes to the node, its Maintenance is taken of the node, no more power than the lines between carry (С33).
    /// The circle is a BaseSite with an owner, kept by BaseCatalog beside the bases and never met with one: neither bases nor fields overlap
    /// (С46). The stations stand in it as they fit by their area; the field has no plan of its own.
    /// </summary>
    internal static class SolarFields
    {
        internal static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Field_" + key, args);

        /// <summary>The fields of the node.</summary>
        internal static List<BaseSite> Of(string body, string biome) =>
            BasesScenario.Catalog.Fields.Where(f => f.Body == body && f.Owner == biome).ToList();

        /// <summary>The field of this name; null — none (a depot's name, or nothing).</summary>
        internal static BaseSite Get(string body, string name) => BasesScenario.Catalog.Fields.FirstOrDefault(f => f.Body == body && f.Name == name);

        /// <summary>How the player reads an end of a line: «Poles, поле 2» of a field, a node's own name.</summary>
        internal static string TitleOf(string body, string name) => Get(body, name) is BaseSite f ? Title(f) : name;

        internal static string Title(BaseSite f) => L("Title", f.Biome, f.Number);

        /// <summary>The stations that stand in the field.</summary>
        internal static List<ModuleRecord> StationsIn(BaseSite f) =>
            Valve.DebtValve.DepotOf(f.Body, f.Owner)?.Modules.Where(m => m.Field == f.Name).ToList() ?? new List<ModuleRecord>();

        /// <summary>What the field gives to its node, kW.</summary>
        internal static int PowerOf(BaseSite f) => StationsIn(f).Sum(m => m.Out.TryGetValue(SolarSites.PowerResource, out int kw) ? kw : 0);

        /// <summary>The cells of 10 × 10 m in the field's circle, and those its stations take (by their area on this body; at a pole a mast
        /// is one cell: BasePlan.FieldCells).</summary>
        internal static int Cells(BaseSite f) => (int)(Math.PI * f.Radius * f.Radius / 100);
        internal static int CellsOf(BaseSite f, string recipeKey) => 1 + BasePlan.FieldCells(f, recipeKey);
        internal static int Taken(BaseSite f) => StationsIn(f).Sum(m => CellsOf(f, m.Key))
            + ConstructionScenario.AllJobs.Where(j => j.IsField && j.Body == f.Body && j.FieldName == f.Name).Sum(j => CellsOf(f, j.RecipeKey) * j.Places.Sum(p => Math.Max(1, p.Quantity)));

        /// <summary>С35: the player marks a field of the node at a point: nothing is built and nothing is paid, its light is counted over the next
        /// frames. The message; <paramref name="field"/> — null when refused.</summary>
        internal static string Found(string body, string biome, double lat, double lon, out BaseSite field)
        {
            field = null;
            var cb = FlightGlobals.GetBodyByName(body);
            if (cb == null || !PowerLines.Founded(body, biome)) return L("NoNode");
            if (!BasesOptions.IsOn || !PowerLines.PointOf(body, biome, out double lat0, out double lon0)) return L("NoPoint");
            if (!(Math.Abs(lat) <= 90) || !(Math.Abs(lon) <= 360)) return L("BadPoint");
            lon = ((lon + 180) % 360 + 360) % 360 - 180;
            if (cb.ocean && cb.TerrainAltitude(lat, lon, true) < 1) return L("Water");
            double km = BaseGeometry.SurfaceDistance(lat0, lon0, lat, lon, cb.Radius) / 1000, most = LineKits.Rules?.MaxKm ?? 0;
            if (km > most) return L("TooFar", LineKits.N(km, 1), LineKits.N(most, 0));
            string ground = ScienceUtil.GetExperimentBiome(cb, lat, lon);
            string scan = ScanGate.Check(cb, ground, lat, lon);
            if (scan != null) return scan;
            var planned = BasesScenario.Catalog.PlanField(body, ground, lat, lon, BasesOptions.MinRadius, cb.Radius, biome, out var over);
            if (planned == null)
                return L("TooClose", TitleOf(body, over.Name), (BaseGeometry.SurfaceDistance(lat, lon, over.Latitude, over.Longitude, cb.Radius) / 1000).ToString("0.0"),
                    ((over.Radius + BasesOptions.MinRadius) / 1000).ToString("0.0"));
            BasesScenario.Catalog.AddField(planned);
            field = planned;
            Debug.Log($"[Homestead] fields: {planned} of {body}:{biome} marked, {km:0.###} km from it");
            SolarSites.OnFounded(planned, null);
            return L("Founded", Title(planned), LineKits.N(km, 1));
        }

        /// <summary>Why the field cannot be given up; null — it can: no station, no line, no work for it.</summary>
        internal static string RemoveRefusal(BaseSite f)
        {
            if (f == null) return L("Gone");
            if (StationsIn(f).Count > 0) return L("HasStations");
            if (PowerLines.Between(f.Body, f.Owner, f.Name) != null) return L("HasLine");
            return ConstructionScenario.AllJobs.Any(j => j.Body == f.Body && (j.IsField && j.FieldName == f.Name || j.IsLine && j.LineTo == f.Name)) ? L("HasWork") : null;
        }

        internal static string Remove(string body, string name)
        {
            var f = Get(body, name);
            string why = RemoveRefusal(f);
            if (why != null) return why;
            BasesScenario.Catalog.RemoveField(f);
            SolarSites.Drop(f);
            Debug.Log($"[Homestead] fields: {f} of {f.Owner} given up");
            return L("Removed", Title(f));
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP, god mode, mcp_* saves): a field of the node at a point.</summary>
        public static string McpFound(string body, string biome, double lat, double lon) => Found(body, biome, lat, lon, out _);

        public static string McpRemove(string body, string name) => Remove(body, name);

        /// <summary>Test (MCP): the fields of the node.</summary>
        public static string McpList(string body, string biome) => string.Join("\n", Of(body, biome).Select(f =>
            $"{f} owner {f.Owner} «{Title(f)}» light {f.Solar?.ToString() ?? "none"}; stations {StationsIn(f).Count}, {PowerOf(f)} kW, cells {Taken(f)} of {Cells(f)}").ToArray());
    }
}
