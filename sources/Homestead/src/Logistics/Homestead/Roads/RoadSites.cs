using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Homestead.Bases;
using Homestead.Construction;
using Homestead.Radiation;
using Homestead.Radiation.Core;
using Homestead.Roads.Core;
using Homestead.Trials;
using Debug = UnityEngine.Debug;

namespace Homestead.Roads
{
    /// <summary>The game's side of a way before it is ordered (todo/roads-tz.md, ДО-2): the numbers of the config, the ground of a body, how long a brigade may stay at
    /// the builder's base.</summary>
    internal static class RoadSites
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static RoadRules _rules;
        static bool _tried;

        /// <summary>The numbers of the roads (Economy/Roads.cfg); null — they did not read (KSP.log says why, once): no road is laid, what is laid carries.</summary>
        internal static RoadRules Rules
        {
            get
            {
                if (_tried || GameDatabase.Instance == null) return _rules;
                _tried = true;
                try
                {
                    var nodes = GameDatabase.Instance.GetConfigNodes(RoadRules.NodeName);
                    if (nodes == null || nodes.Length != 1)
                        throw new FormatException($"{nodes?.Length ?? 0} {RoadRules.NodeName} nodes in GameData (need one, GameData/Homestead/Economy/Roads.cfg)");
                    _rules = RoadRules.Parse(TrialsScenario.ToRaw(nodes[0]));
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] roads: the numbers of the roads not read — no road can be laid: {e.Message}");
                }
                return _rules;
            }
        }

        static bool _on;

        /// <summary>The difficulty setting «Дороги» (ТС44). While the settings' window is open it is not believed: a press there may still be taken back.</summary>
        internal static bool On
        {
            get
            {
                if (!BermSites.SettingsOpen) _on = BasesOptions.RoadsOn && BasesOptions.IsOn;
                return _on;
            }
        }

        /// <summary>Why a module of this recipe may not be deployed there: a freight yard with the roads switched off (ТС44), at an orbital node, or of trucks where wheels have too little grip
        /// (ТС2: no road would ever start from it — thrown away money). Null — it may, or it is no yard.</summary>
        internal static string YardRefusal(IRecipe recipe, string body, string biome)
        {
            if (recipe?.OutputIngredients == null || !recipe.OutputIngredients.Keys.Any(RoadRules.IsHaul)) return null;
            if (!On) return RoadBuilds.L("YardOff");
            if (biome != null && biome.StartsWith("Orbit", StringComparison.Ordinal)) return RoadBuilds.L("YardOrbit");
            var cb = FlightGlobals.GetBodyByName(body);
            return cb != null && Rules != null && recipe.OutputIngredients.ContainsKey(RoadRules.StreamOf(WayKind.Road)) && !Rules.Allowed(WayKind.Road, cb.GeeASL)
                ? RoadBuilds.L("YardLight", RoadBuilds.N(cb.GeeASL, 2), RoadBuilds.N(Rules.GMin, 2)) : null;
        }

        /// <summary>The ground as the search asks for it. Not surveyed ground is closed (ТС39) by the same rule and switch as a base's founding.</summary>
        internal static RoadGround Ground(CelestialBody body) => new RoadGround
        {
            RadiusM = body.Radius, Ocean = body.ocean, Height = Terrain.Height(body), Scanned = ScanGate.Altimetry(body),
        };

        const string YardPart = "Homestead.FreightYard";
        static readonly int[] _yardHaul = new int[2];

        /// <summary>The t·km a day one freight yard of this kind gives before the body's factor: its recipe's output (Economy/Recipes.cfg).</summary>
        internal static int YardHaul(WayKind kind)
        {
            if (_yardHaul[(int)kind] > 0) return _yardHaul[(int)kind];
            string stream = RoadRules.StreamOf(kind);
            foreach (var o in PartLoader.getPartInfoByName(YardPart)?.partPrefab?.FindModulesImplementing<Homestead_RecipeOption>() ?? new List<Homestead_RecipeOption>())
            {
                var bits = (o.OutputResources ?? "").Split(',');
                for (int i = 0; i + 1 < bits.Length; i += 2)
                    if (bits[i].Trim() == stream && int.TryParse(bits[i + 1], NumberStyles.Integer, Inv, out int v)) _yardHaul[(int)kind] = v;
            }
            return _yardHaul[(int)kind];
        }

        const string BrigadePart = "Homestead.BrigadeModule";

        /// <summary>
        /// ТС14: how many days an ordinary brigade without stars, come from home, may work at the node and still fly back: the less of its dose (as the brigade's window
        /// counts it, Construction/TripWindow: the kept level of the node, Hohmann's way in a ship with its Shielding full, no walls) and of its stress (its module's
        /// cabin on firm ground). NaN — nothing to count by (no Kerbalism, no kept level); infinity — nothing limits it; 0 — the ways there and back alone take all of the dose.
        /// </summary>
        internal static double ShiftDays(string body, string biome)
        {
            var level = BermSites.LevelOf(body, biome);
            if (level?.Ok != true) return double.NaN;
            var to = BrigadeTrips.WayTo(body, biome);
            var prefab = PartLoader.getPartInfoByName(BrigadePart)?.partPrefab;
            if (to == null || prefab == null) return double.NaN;
            KerbalismRules.Radiation(out double worst, out double danger);
            var trip = new BrigadeTrip
            {
                Place = level, LowOrbit = to.LowOrbit, WorkDays = 1, DayHours = BrigadeTrips.DaySeconds / 3600, WayDays = to.HohmannDays, Way = BrigadeTrips.Space(to, false),
                HomeBelts = to.HomeBelts, PlaceBelts = to.Belts, Shielding = KerbalismRules.ShieldingEfficiency(1), Walls = WallShare.None, Worst = worst, Danger = danger,
            };
            double dose = Math.Max(0, trip.Shifts(0, global::Homestead.Passengers.Core.GuestRules.RestDays).Alone);
            var k = KerbalismRules.Stress();
            Walls.Size(prefab, out double volume, out _);
            double perDay = k.PerDay(volume / Math.Max(1, prefab.CrewCapacity), k.Comfort(true, false, false), 0, BrigadeTrips.DaySeconds);
            return Math.Min(dose, perDay > 0 ? k.Danger / perDay : double.PositiveInfinity);
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>MCP (god mode, mcp_* saves): the setting «Дороги» on or off.</summary>
        public static string McpSwitch(bool on)
        {
            var p = HighLogic.CurrentGame?.Parameters?.CustomParams<BasesOptions>();
            if (p == null) return "no game";
            p.Roads = on;
            return "Roads=" + On;
        }

        static CelestialBody Body(string name) => FlightGlobals.GetBodyByName(name) ?? throw new ArgumentException("no body " + name);

        /// <summary>A place of a test: «latitude,longitude» or a node of the body.</summary>
        static double[] Point(string body, string text)
        {
            var p = text.Split(',');
            if (p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, Inv, out double lat) && double.TryParse(p[1], NumberStyles.Float, Inv, out double lon))
                return new[] { lat, lon };
            return PowerLines.PointOf(body, text, out lat, out lon) ? new[] { lat, lon } : throw new ArgumentException($"{body}:{text} is no point on the ground");
        }

        /// <summary>MCP (T-rd-2): the slopes of the body at <paramref name="n"/> random points by heights <paramref name="stepKm"/> apart: the slope half of the points
        /// are below, nine tenths of them, the share over 20 degrees.</summary>
        public static string McpSlopes(string bodyName, int n, double stepKm)
        {
            var body = Body(bodyName);
            var height = Terrain.Height(body);
            var random = new Random(1);
            double half = stepKm * 1000 / 2 / body.Radius * 180 / Math.PI;
            var slopes = new List<double>();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            {
                double lat = Math.Asin(2 * random.NextDouble() - 1) * 180 / Math.PI, lon = random.NextDouble() * 360 - 180;
                if (Math.Abs(lat) > 89) continue;
                double east = half / Math.Cos(lat * Math.PI / 180);
                double x = height(lat, lon + east) - height(lat, lon - east), y = height(lat + half, lon) - height(lat - half, lon);
                slopes.Add(Math.Atan(Math.Sqrt(x * x + y * y) / (stepKm * 1000)) * 180 / Math.PI);
            }
            double ms = watch.Elapsed.TotalMilliseconds;
            slopes.Sort();
            return string.Format(Inv, "{0}: {1} points, step {2} km: half below {3:F1} deg, nine tenths below {4:F1}, over 20 deg {5:P1}; {6:F0} ms, {7:F2} µs a height",
                                 body.name, slopes.Count, stepKm, slopes[slopes.Count / 2], slopes[slopes.Count * 9 / 10], slopes.Count(s => s > 20) / (double)slopes.Count,
                                 ms, ms * 1000 / 4 / slopes.Count);
        }

        /// <summary>MCP (T-rd-3, T-rd-4): the way between two places of the body (nodes or «lat,lon»), at once; <paramref name="kind"/> — road, line; <paramref name="via"/> —
        /// the player's points «lat,lon;lat,lon» or "".</summary>
        public static string McpPath(string bodyName, string a, string b, string kind, string via)
        {
            var body = Body(bodyName);
            if (Rules == null) return "no rules";
            if (!RoadRules.TryKind(kind, out var way)) return "no kind " + kind;
            var points = new List<double[]> { Point(bodyName, a) };
            points.AddRange((via ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(v => Point(bodyName, v)));
            points.Add(Point(bodyName, b));
            var path = new RoadPath(Rules, way, Ground(body), points);
            var watch = Stopwatch.StartNew();
            double longest = 0;
            for (bool done = false; !done;)
            {
                double at = watch.Elapsed.TotalMilliseconds;
                done = path.Step(8);
                longest = Math.Max(longest, watch.Elapsed.TotalMilliseconds - at);
            }
            var sb = new StringBuilder();
            sb.AppendFormat(Inv, "{0} {1} -> {2}, {3} (allowed {4}, scan needed {5}): {6}; straight {7:F1} km; {8} heights, {9} searches, {10:F0} ms, longest portion {11:F1} ms",
                            body.name, a, b, kind, Rules.Allowed(way, body.GeeASL), ScanGate.Altimetry(body) != null, path.Verdict, path.StraightKm, path.Heights, path.Searches,
                            watch.Elapsed.TotalMilliseconds, longest);
            if (path.Where != null) sb.AppendFormat(Inv, "; a base about {0:F2}, {1:F2}", path.Where[0], path.Where[1]);
            if (path.Verdict != PathVerdict.Ok) return sb.ToString();
            var cost = RoadCost.Of(Rules, way, body.GeeASL, path.Km, path.LevelKm, path.TunnelKm, path.BridgeKm);
            double shift = ShiftDays(bodyName, a);
            sb.AppendFormat(Inv, "\n{0:F1} km (x{1:F2}), level km {2:F1} (x{3:F2}), tunnel {4:F2}, bridge {5:F2}; work {6:F0} CP·days, {7:F0} days of one brigade, a shift of {8:F0} days -> {9} shifts; " +
                                 "MaterialKits {10:F2} t, Metals {11:F2} t; {12} points",
                            path.Km, path.Km / path.StraightKm, path.LevelKm, path.LevelKm / path.StraightKm, path.TunnelKm, path.BridgeKm, cost.Work, cost.Days(Rules, 1), shift,
                            cost.Shifts(Rules, shift), cost.KitsT, cost.MetalsT, path.Track.Count);
            foreach (var d in path.Digs)
                sb.AppendFormat(Inv, "\n{0} {1:F3},{2:F3} - {3:F3},{4:F3}", d.Tunnel ? "tunnel" : "bridge", d.Lat1, d.Lon1, d.Lat2, d.Lon2);
            return sb.ToString();
        }

        /// <summary>MCP (T-rd-4): <paramref name="n"/> random pairs of flat dry places so many km apart: how many have a way, its length and work against the straight.</summary>
        public static string McpPaths(string bodyName, int n, double km, string kind)
        {
            var body = Body(bodyName);
            if (Rules == null || !RoadRules.TryKind(kind, out var way)) return "no rules or kind";
            var ground = Ground(body);
            ground.Scanned = null;
            var random = new Random(7);
            double step = 2000 / body.Radius * 180 / Math.PI;
            bool Flat(double lat, double lon)
            {
                double h = ground.Height(lat, lon), east = step / Math.Cos(lat * Math.PI / 180);
                if (body.ocean && h < 1) return false;
                double x = ground.Height(lat, lon + east) - ground.Height(lat, lon - east), y = ground.Height(lat + step, lon) - ground.Height(lat - step, lon);
                return Math.Sqrt(x * x + y * y) / 4000 < 0.1;
            }
            var sb = new StringBuilder();
            var length = new List<double>();
            var work = new List<double>();
            double all = 0;
            for (int i = 0, tries = 0; i < n && tries < 5000; tries++)
            {
                double lat = Math.Asin(1.8 * random.NextDouble() - 0.9) * 180 / Math.PI, lon = random.NextDouble() * 360 - 180, turn = random.NextDouble() * 2 * Math.PI;
                double arc = km * 1000 / body.Radius, a = lat * Math.PI / 180;
                double lat2 = Math.Asin(Math.Sin(a) * Math.Cos(arc) + Math.Cos(a) * Math.Sin(arc) * Math.Cos(turn));
                double lon2 = lon + Math.Atan2(Math.Sin(turn) * Math.Sin(arc) * Math.Cos(a), Math.Cos(arc) - Math.Sin(a) * Math.Sin(lat2)) * 180 / Math.PI;
                lat2 *= 180 / Math.PI;
                if (Math.Abs(lat2) > 85 || !Flat(lat, lon) || !Flat(lat2, lon2)) continue;
                i++;
                var path = new RoadPath(Rules, way, ground, new[] { new[] { lat, lon }, new[] { lat2, lon2 } });
                var watch = Stopwatch.StartNew();
                while (!path.Step(1000)) { }
                double ms = watch.Elapsed.TotalMilliseconds;
                all += ms;
                sb.AppendFormat(Inv, "\n{0:F2},{1:F2} - {2:F2},{3:F2}: {4} {5:F1} km, x{6:F2}, work x{7:F2}, tunnel {8:F1}, bridge {9:F1}; {10} heights, {11} searches, {12:F0} ms",
                                lat, lon, lat2, lon2, path.Verdict, path.Km, path.Km / km, path.LevelKm / km, path.TunnelKm, path.BridgeKm, path.Heights, path.Searches, ms);
                if (path.Verdict != PathVerdict.Ok) continue;
                length.Add(path.Km / km);
                work.Add(path.LevelKm / km);
            }
            return string.Format(Inv, "{0}, {1} km, {2}: {3} of {4} with a way; length x{5:F3} (worst x{6:F2}), work x{7:F2} (worst x{8:F2}); {9:F0} ms in all", body.name, km, kind,
                                 length.Count, n, length.DefaultIfEmpty(0).Average(), length.DefaultIfEmpty(0).Max(), work.DefaultIfEmpty(0).Average(),
                                 work.DefaultIfEmpty(0).Max(), all) + sb;
        }
    }
}
