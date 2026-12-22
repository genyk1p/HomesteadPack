using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Bases;
using Homestead.Bases.Core;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The power lines laid between two places of one body (7.5; Р95, r1 С37, С43, С48): a record of ConstructionScenario — one a pair of
    /// nodes (or a node and a field of solar stations of its own, Solar/SolarFields), however many lines lie between them. In the save:
    /// POWERLINE { id; body; a; b; count; km — the way from centre to centre; cable — all the cable in it, km of the kits' cable; flow }.
    /// </summary>
    public sealed class PowerLine
    {
        public const string NodeName = "POWERLINE";
        public int Id;
        public string Body, A, B;
        public int Count;
        public double Km, CableKm;
        /// <summary>What goes over the lines, kW: above 0 — from A to B, below 0 — from B to A. Booked at both nodes (С43). Always 0 to a field:
        /// its stations are the node's own modules.</summary>
        public int Flow;

        public bool Ends(string biome) => A == biome || B == biome;
        public string Other(string biome) => A == biome ? B : A;
        /// <summary>The flow as the node sees it: above 0 — it gives, below 0 — it is given.</summary>
        public int From(string biome) => A == biome ? Flow : -Flow;

        public void Save(ConfigNode parent)
        {
            var n = parent.AddNode(NodeName);
            n.AddValue("id", Id);
            n.AddValue("body", Body);
            n.AddValue("a", A);
            n.AddValue("b", B);
            n.AddValue("count", Count);
            n.AddValue("km", Km.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("cable", CableKm.ToString("R", CultureInfo.InvariantCulture));
            n.AddValue("flow", Flow);
        }

        public static PowerLine Load(ConfigNode n, out string error)
        {
            error = null;
            var l = new PowerLine { Body = n.GetValue("body"), A = n.GetValue("a"), B = n.GetValue("b") };
            if (!n.TryGetValue("id", ref l.Id) || l.Id <= 0) error = "no id";
            else if (string.IsNullOrEmpty(l.Body) || string.IsNullOrEmpty(l.A) || string.IsNullOrEmpty(l.B) || l.A == l.B) error = "no body or ends";
            else if (!n.TryGetValue("count", ref l.Count) || l.Count <= 0) error = $"count «{n.GetValue("count")}»";
            else if (!n.TryGetValue("km", ref l.Km) || !(l.Km > 0) || double.IsInfinity(l.Km)) error = $"km «{n.GetValue("km")}»";
            else if (!n.TryGetValue("cable", ref l.CableKm) || !(l.CableKm > 0) || double.IsInfinity(l.CableKm)) error = $"cable «{n.GetValue("cable")}»";
            else if (!n.TryGetValue("flow", ref l.Flow)) error = $"flow «{n.GetValue("flow")}»";
            return error == null ? l : null;
        }
    }

    /// <summary>
    /// What the lines do (С37, С43): a line carries up to 500 kW, loses nothing and needs nothing. The player sets the flow of a pair: the
    /// giving node holds it for good (a consumer of its Power), the other one is given it (a provider). Less flow — only when the node that
    /// was given it has as much power free; so no module is ever left without. A line is laid and rolled up by the brigades (JobsLine).
    /// </summary>
    internal static class PowerLines
    {
        const string Power = Solar.SolarSites.PowerResource;

        internal static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Line_" + key, args);

        internal static List<PowerLine> At(string body, string biome) =>
            ConstructionScenario.AllLines.Where(l => l.Body == body && l.Ends(biome)).ToList();

        internal static PowerLine Between(string body, string a, string b) =>
            ConstructionScenario.AllLines.FirstOrDefault(l => l.Body == body && (l.A == a && l.B == b || l.A == b && l.B == a));

        /// <summary>The lines of the pair that a queued work rolls up: they carry nothing any more.</summary>
        internal static int GoingDown(PowerLine l) => ConstructionScenario.AllJobs.Count(j => j.IsLineDown && j.LineId == l.Id);

        /// <summary>What the pair carries at most, kW.</summary>
        internal static int Capacity(PowerLine l) => Math.Max(0, l.Count - GoingDown(l)) * (LineKits.Rules?.CapacityKW ?? 0);

        /// <summary>The field of solar stations at an end of the pair; null — it joins two nodes.</summary>
        internal static BaseSite FieldOf(PowerLine l) => Solar.SolarFields.Get(l.Body, l.A) ?? Solar.SolarFields.Get(l.Body, l.B);

        /// <summary>What the pair carries now, kW: the player's flow, or all a field gives (С33).</summary>
        internal static int Carried(PowerLine l) => FieldOf(l) is BaseSite f ? Solar.SolarFields.PowerOf(f) : Math.Abs(l.Flow);

        /// <summary>A founded depot: a survey leaves a record of one that nobody founded yet (IDepot.IsEstablished).</summary>
        internal static bool Founded(string body, string biome) => Valve.DebtValve.DepotOf(body, biome)?.IsEstablished == true;

        /// <summary>A line of the node may end there: another depot of the body, or a field of its own.</summary>
        internal static bool MayEnd(string body, string biome, string to) =>
            biome != to && (Founded(body, to) || Solar.SolarFields.Get(body, to)?.Owner == biome);

        internal static string TitleOf(string body, string end) => Solar.SolarFields.TitleOf(body, end);

        /// <summary>What the node gives over its lines, kW (the valve's list of who holds its power).</summary>
        internal static int GivenBy(string body, string biome) => At(body, biome).Sum(l => Math.Max(0, l.From(biome)));

        /// <summary>The centre of a node on the ground; false — it has none (an orbit, a depot without coordinates).</summary>
        internal static bool PointOf(string body, string biome, out double lat, out double lon)
        {
            var site = BasesScenario.Catalog.Get(body, biome);
            lat = site?.Latitude ?? 0;
            lon = site?.Longitude ?? 0;
            return site != null || HomeSites.Sites.StockPoint(body, biome, out lat, out lon);
        }

        /// <summary>С41: the way between two nodes, km along the ground from centre to centre; NaN — none.</summary>
        internal static double Way(string body, string a, string b)
        {
            var cb = FlightGlobals.GetBodyByName(body);
            if (cb == null || !PointOf(body, a, out double lat1, out double lon1) || !PointOf(body, b, out double lat2, out double lon2)) return double.NaN;
            return BaseGeometry.SurfaceDistance(lat1, lon1, lat2, lon2, cb.Radius) / 1000;
        }

        /// <summary>Where a line of the node may go: its fields and the other nodes of the body, the nearest first.</summary>
        internal static List<KeyValuePair<string, double>> Near(string body, string biome) =>
            (Routes.Fleets.Registry?.GetDepots() ?? Enumerable.Empty<IDepot>()).Where(d => d.Body == body && d.Biome != biome && d.IsEstablished).Select(d => d.Biome)
            .Concat(Solar.SolarFields.Of(body, biome).Select(f => f.Name))
            .Select(to => new KeyValuePair<string, double>(to, Way(body, biome, to))).Where(x => x.Value > 0).OrderBy(x => x.Value).ToList();

        /// <summary>The line of the warehouse tab; null — the node has no point on the ground: neither a line nor a field.</summary>
        internal static string TabLine(string body, string biome)
        {
            var at = At(body, biome);
            if (at.Count > 0) return L("TabLines", at.Sum(l => l.Count), HomesteadUnits.Format(at.Sum(Carried)));
            return Founded(body, biome) && PointOf(body, biome, out _, out _) ? L("TabNone") : null;
        }

        static int Free(IDepot d) => d.GetResources().Where(r => r.ResourceName == Power).Sum(r => r.Available);

        /// <summary>С43: the flow of the pair as node <paramref name="from"/> sees it — above 0 it gives <paramref name="kw"/>, below 0 it is
        /// given. The message; nothing changes when an end cannot.</summary>
        internal static string SetFlow(int id, string from, int kw)
        {
            var l = ConstructionScenario.AllLines.FirstOrDefault(x => x.Id == id);
            if (l == null || !l.Ends(from)) return L("Gone");
            if (FieldOf(l) != null) return L("FieldFlow");
            int then = l.A == from ? kw : -kw, was = l.Flow, capacity = Capacity(l);
            if (Math.Abs((long)then) > capacity) return L("OverCapacity", HomesteadUnits.Format(capacity));
            if (then == was) return L("FlowSame");
            var a = Valve.DebtValve.DepotOf(l.Body, l.A);
            var b = Valve.DebtValve.DepotOf(l.Body, l.B);
            if (a == null || b == null) return L("Gone");
            var ends = new[] { (Depot: a, First: true), (Depot: b, First: false) };
            foreach (var (d, first) in ends)
            {
                LineRules.Change(was, then, first, out int more, out int taken);
                int lacks = taken - more - Free(d);
                if (lacks > 0 && taken - more > 0) return L("NoPower", d.Biome, HomesteadUnits.Format(taken - more), HomesteadUnits.Format(Math.Max(0, Free(d))));
            }
            foreach (var (d, first) in ends)
            {
                // what is given more first: what is taken of it then is there
                LineRules.Change(was, then, first, out int more, out int taken);
                if (more > 0) Book(d, more, true);
                if (taken > 0) Book(d, taken, false);
                else if (taken < 0) Brigades.Release(new Dictionary<string, int> { [Power] = -taken }, d.Body + ":" + d.Biome, "the line " + l.Id, d);   // whatever is free there
                if (more < 0) Book(d, more, true);
            }
            l.Flow = then;
            Debug.Log($"[Homestead] lines: {l.Body}: {l.A} – {l.B}: flow {was} -> {then} kW of {capacity}");
            int now = l.From(from);
            return now == 0 ? L("FlowNone", l.Other(from)) : L(now > 0 ? "FlowTo" : "FlowFrom", l.Other(from), HomesteadUnits.Format(Math.Abs(now)));
        }

        static void Book(Depot d, int kw, bool incoming)
        {
            var steps = new Dictionary<string, int> { [Power] = kw };
            var r = incoming ? d.NegotiateProvider(steps) : d.NegotiateConsumer(steps);
            if (!(r is OkNegotiationResult))
                Debug.LogError($"[Homestead] lines: {d.Body}:{d.Biome}: {kw} kW {(incoming ? "given" : "taken")} not booked ({r?.GetType().Name}) — the node's power is wrong by it");
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP): the lines of the node, the nodes near it and what a line to each takes.</summary>
        public static string McpList(string body, string biome)
        {
            LineKits.On(body, biome, out double km, out int sets);
            var lines = new List<string> { $"{body}:{biome}: cable {km:0.###} km, converters {sets}" };
            foreach (var l in At(body, biome))
                lines.Add($"line {l.Id} {l.A} – {l.B}: {l.Count} of {l.Km:0.###} km, cable {l.CableKm:0.###} km, flow {l.Flow}, capacity {Capacity(l)}");
            foreach (var n in Near(body, biome))
                lines.Add($"near {n.Key} {n.Value:0.###} km, cable {LineKits.Rules?.CableKm(n.Value) ?? double.NaN:0.###} km");
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): «Задать».</summary>
        public static string McpFlow(int id, string from, int kw) => SetFlow(id, from, kw);
    }
}
