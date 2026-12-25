using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Roads.Core;
using UnityEngine;

namespace Homestead.Roads
{
    /// <summary>The network of a body as it is now (Core/RoadNet): the pieces of the save, the yards' streams of the depots, everything that goes over the roads.</summary>
    internal static class RoadNets
    {
        static readonly HashSet<string> _said = new HashSet<string>(StringComparer.Ordinal);

        internal static void Loaded() => _said.Clear();

        internal static bool Has(string body) => RoadsScenario.Pieces.Any(p => p.Body == body);

        /// <summary>Null — no numbers of the roads, or the body is gone from the game (its pieces stay in the save). <paramref name="without"/> — as if this haul (it is led anew) or parcel were not there.</summary>
        internal static RoadNet Of(string body, object without = null)
        {
            var rules = RoadSites.Rules;
            var cb = FlightGlobals.GetBodyByName(body);
            if (rules == null) return null;
            if (cb == null)
            {
                if (_said.Add(body)) Debug.LogWarning($"[Homestead] roads: no body {body} in the game — its roads carry nothing (logged once)");
                return null;
            }
            var pieces = RoadsScenario.Pieces.Where(p => p.Body == body)
                .Select(p => new NetPiece { Id = p.Id, A = p.A, B = p.B, Kind = p.Kind, Km = p.Km, Lanes = p.Lanes, Ready = p.Ready });
            var yards = new Dictionary<string, int[]>(StringComparer.Ordinal);
            foreach (var d in Routes.Fleets.Registry?.GetDepots() ?? Enumerable.Empty<IDepot>())
            {
                if (d.Body != body) continue;
                int road = Given(d, WayKind.Road), line = Given(d, WayKind.Line);
                if (road > 0 || line > 0) yards[d.Biome] = new[] { road, line };
            }
            return new RoadNet(rules, cb.GeeASL, pieces, yards, Flows(body, without));
        }

        /// <summary>The t·km a day the yards of the depot give, before the body's factor.</summary>
        internal static int Given(IDepot d, WayKind kind)
        {
            string stream = RoadRules.StreamOf(kind);
            return d.GetResources().Where(r => r.ResourceName == stream).Sum(r => r.Incoming);
        }

        static IEnumerable<NetFlow> Flows(string body, object without) =>
            RoadsScenario.Hauls.Where(h => h.Body == body && h != without).Select(h => Flow(h, h.From, h.Way, h.Km, h.Kg))
                .Concat(Construction.ConstructionScenario.AllParcels.Where(p => p.Road && p.FromBody == body && p != without).Select(p => Flow(p, p.FromBiome, p.Way, p.Km, p.F * 1000)))
                .Concat(RoadsScenario.Broken(RoadHaul.NodeName).Where(n => n.GetValue("body") == body).Select(Unread).Where(f => f != null))
                .Concat(Construction.ConstructionScenario.BrokenRoadParcels(body).Select(UnreadParcel).Where(f => f != null));

        static NetFlow Flow(object owner, string from, List<NetStep> way, double km, double kg)
        {
            double known = 0;
            bool lost = false;
            foreach (var s in way)
            {
                var p = RoadsScenario.Piece(s.Piece);
                if (p == null) lost = true;
                else known += p.Km;
            }
            return new NetFlow { Owner = owner, Way = way, Kg = kg, From = from, LostKm = lost ? Math.Max(0, km - known) : 0 };
        }

        /// <summary>A HAUL of the save that did not read holds the streams of its depots still: what can be read of it takes its t·km; null — its pieces or its cargo do not read
        /// (<see cref="Hidden"/>).</summary>
        static NetFlow Unread(ConfigNode n)
        {
            var way = NetStep.Read(n.GetValue("pieces"));
            if (way == null || way.Count == 0 || string.IsNullOrEmpty(n.GetValue("from"))) return null;
            double kg = 0;
            foreach (var r in n.GetNodes("RESOURCE"))
            {
                int steps = 0;
                if (r.TryGetValue("steps", ref steps) && steps > 0) kg += Routes.CargoRules.Kg(r.GetValue("name") ?? "", steps) ?? 0;
            }
            return kg > 0 ? Flow(n, n.GetValue("from"), way, 0, kg) : null;
        }

        /// <summary>A PARCEL over the roads that did not read: its place is safe in the save, its pieces stay taken by it.</summary>
        static NetFlow UnreadParcel(ConfigNode n)
        {
            var way = NetStep.Read(n.GetValue("pieces"));
            return way != null && way.Count > 0 && !string.IsNullOrEmpty(n.GetValue("from_biome"))
                   && double.TryParse(n.GetValue("f"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double f) && f > 0 && !double.IsInfinity(f)
                ? Flow(n, n.GetValue("from_biome"), way, 0, f * 1000) : null;
        }

        /// <summary>A HAUL or a PARCEL of the save on this body did not read so far that it is not known which pieces it goes by: none may be taken off.</summary>
        internal static bool Hidden(string body) => RoadsScenario.Broken(RoadHaul.NodeName).Any(n => n.GetValue("body") == body && Unread(n) == null)
            || Construction.ConstructionScenario.BrokenRoadParcels(body).Any(n => UnreadParcel(n) == null);
    }
}
