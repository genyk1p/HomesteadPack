using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Finance;
using Homestead.Finance.Core;
using Homestead.Routes.Core;
using Homestead.Ships.Core;
using Homestead.Ships.Series.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Ships.Series
{
    /// <summary>
    /// What the VAB found of a one-way route's rocket at queueing (todo/serial-tz.md Н-21; СЕР16, СЕР17): its launcher (the cut),
    /// LauncherRating's rating of it without the cargo, the launcher of the series it is, the numbers of a trip, the craft for
    /// the rocket folder. Kept by the finance scenario under the id of the ship of the list (ROUTE_DRAFTS) until the sample is
    /// scored or the ship is gone (Cr2-15).
    /// </summary>
    public sealed class RouteDraft
    {
        public const string Fits = "fits", NotFit = "notfit", NoRating = "norating";

        public string ShipId = "";
        public string Name = "";
        /// <summary><see cref="Fits"/> — a one-way route may start with it; else why not in <see cref="Why"/>.</summary>
        public string Verdict = NotFit;
        public string Why = "";
        /// <summary>LauncherRating's tonnes of the launcher without the cut (−1 — none).</summary>
        public int Tonnes = -1;
        /// <summary>The launcher of the series the cut launcher is (СЕР11); "" — none.</summary>
        public string MatchKey = "";
        /// <summary>Not a launcher of the series, but its copies carry the mark of this one (Br2-3: an edit of it); "" — none.</summary>
        public string EditOf = "";
        /// <summary>The cut launcher is a marked copy of <see cref="MatchKey"/> as a whole: the sample's liftoff counts it (СЕР4).</summary>
        public bool Marked;
        /// <summary>The top of the launcher's stack (persistentId, Cr2-14): the root of the file in the rocket folder.</summary>
        public uint Top;
        /// <summary>The fingerprint of the whole rocket (part, scale, tanks, links; СЕР15, Cr2-6): checked again at A.</summary>
        public string RocketKey = "";
        public OneWayTrip Trip = new OneWayTrip();
        /// <summary>The rocket's craft without the cut (only with <see cref="Fits"/>): written into the folder at the scoring.</summary>
        public ConfigNode Craft;

        public bool Good => Verdict == Fits;

        public void Save(ConfigNode n)
        {
            n.AddValue("ship", ShipId);
            n.AddValue("name", Name);
            n.AddValue("verdict", Verdict);
            n.AddValue("why", Why.Replace("\n", " "));
            n.AddValue("tonnes", Tonnes.ToString(CultureInfo.InvariantCulture));
            n.AddValue("match", MatchKey);
            n.AddValue("editOf", EditOf);
            n.AddValue("marked", Marked.ToString());
            n.AddValue("top", Top.ToString(CultureInfo.InvariantCulture));
            n.AddValue("rocket", RocketKey);
            Trip.Save((k, v) => n.AddValue(k, v));
            if (Craft != null) n.AddNode("CRAFT", Craft.CreateCopy());
        }

        /// <summary>Null — not read (logged by the caller).</summary>
        public static RouteDraft Load(ConfigNode n, out string error)
        {
            error = null;
            var d = new RouteDraft
            {
                ShipId = n.GetValue("ship") ?? "", Name = n.GetValue("name") ?? "", Verdict = n.GetValue("verdict") ?? NotFit,
                Why = n.GetValue("why") ?? "", MatchKey = n.GetValue("match") ?? "", EditOf = n.GetValue("editOf") ?? "",
                Marked = n.GetValue("marked") == "True", RocketKey = n.GetValue("rocket") ?? "",
                Craft = n.GetNode("CRAFT")?.CreateCopy(),
            };
            if (d.ShipId.Length == 0) error = "no ship";
            else if (!int.TryParse(n.GetValue("tonnes"), NumberStyles.Integer, CultureInfo.InvariantCulture, out d.Tonnes)) error = "tonnes";
            else if (!uint.TryParse(n.GetValue("top"), NumberStyles.Integer, CultureInfo.InvariantCulture, out d.Top)) error = "top";
            else if (d.Good && d.Craft == null) error = "a fitting rocket without its craft";
            else if (d.Good && d.RocketKey.Length == 0) error = "a fitting rocket without its fingerprint";
            else if (d.Good && !d.Trip.Load(n.GetValue)) error = "a fitting rocket without its trip: " + string.Join(", ", d.Trip.LoadErrors);
            else if (!d.Good) d.Trip.Load(n.GetValue);   // shown only
            return error == null ? d : null;
        }
    }

    /// <summary>The cut of a one-way route's rocket in the VAB (Н-21): <see cref="Analyze"/>.</summary>
    internal static class RouteRockets
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_OneWay_" + key, args);

        /// <summary>
        /// The rocket <paramref name="ship"/> of the editor as a one-way route's rocket (СЕР16, СЕР17): null — no container, not a
        /// cargo rocket. <paramref name="plan"/> — the launcher pieces of the ship (SeriesRegistry.Refresh). <paramref name="counting"/>
        /// — LauncherRating has no stages yet (the stock Δv counts after every change): ask again in a second (Cr2-16).
        /// </summary>
        public static RouteDraft Analyze(ShipConstruct ship, SeriesRegistry.Plan plan, out bool counting)
        {
            counting = false;
            var parts = ship?.parts?.Where(p => p != null).ToList();
            var m = Finances.Model;
            var sc = FinanceScenario.Instance;
            if (parts == null || parts.Count == 0 || m == null || sc == null) return null;
            var cutParts = parts.Select(p => new CutPart
            {
                Parent = p.parent != null ? parts.IndexOf(p.parent) : -1,
                Container = p.Modules.GetModule<Homestead_CargoModule>() != null,
                CargoBay = p.Modules.GetModule<ModuleCargoBay>() != null,
                Engine = p.Modules.GetModule<ModuleEngines>() != null,
            }).ToList();
            var why = RocketCut.Cut(cutParts, out var cutIdx, out var launcherIdx);
            if (why == CutWhy.NoContainers) return null;
            var d = new RouteDraft { Name = ship.shipName ?? "" };
            if (why != CutWhy.None)
            {
                d.Why = L("Cut_" + why);
                return d;
            }
            var launcher = launcherIdx.Select(i => parts[i]).ToList();
            var cut = cutIdx.Select(i => parts[i]).ToList();
            // СЕР9 on the rest: no payload in a launcher
            foreach (var p in launcher)
            {
                string sign = ShipCopies.PayloadSign(p.partInfo, m);
                if (sign.Length > 0)
                {
                    d.Why = Localizer.Format("#LOC_Homestead_Serial_SignPart", p.partInfo.title, ShipCopies.PayloadSignText(sign));
                    return d;
                }
            }
            var piece = ShipCopies.SeriesOfParts(launcher, m);
            var l = SeriesRegistry.Find(sc, piece, m.SerialFpTol);
            if (l != null)
            {
                d.MatchKey = l.Key;
                // the sample's liftoff counts the copy if the whole cut launcher is one marked copy of it (stage 2's pieces)
                var set = new HashSet<int>(launcherIdx);
                d.Marked = plan?.Instances.Any(i => i.Launcher.Key == l.Key && i.Piece.Copies.Count == set.Count
                                                    && i.Piece.Copies.All(set.Contains)) == true;
            }
            else
            {
                // Br2-3: not a launcher of the series, but marked as one — an edit of it (the heaviest mark by work, as a file)
                d.EditOf = launcher.Select(p => p.Modules.GetModule<Homestead_PartRecord>()?.launcher ?? "")
                    .Where(k => k.Length > 0 && sc.SeriesLauncher(k) != null)
                    .GroupBy(k => k).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => g.Key).FirstOrDefault() ?? "";
            }
            d.Top = TopOf(launcher, cut);
            d.RocketKey = Fingerprint.Key(ShipCopies.SeriesOfParts(parts, m));
            Trip(ship, parts, new HashSet<Part>(launcher), cut, m, sc, d.Trip);

            if (!LauncherApi.Available)
            {
                d.Verdict = RouteDraft.NoRating;
                d.Why = Localizer.Format("#LOC_Homestead_Serial_NoLauncherRating");
                return d;
            }
            int tonnes = LauncherApi.RateCarried(ship, cut);
            if (tonnes < 0)
            {
                string w = LauncherApi.LastWhy();
                counting = w == Localizer.Format("#LauncherRating_Counting");
                d.Verdict = RouteDraft.NoRating;
                d.Why = w;
                return d;
            }
            d.Tonnes = tonnes;
            d.Verdict = RouteDraft.Fits;
            d.Craft = CraftWithout(ship, cut);
            return d;
        }

        /// <summary>The top of the launcher's stack (Cr2-14): of the launcher's parts next to the cut, the highest in the VAB (the
        /// containers stand on it); none next to it — the highest of the launcher.</summary>
        static uint TopOf(List<Part> launcher, List<Part> cut)
        {
            var cutSet = new HashSet<Part>(cut);
            var edge = launcher.Where(p => cutSet.Contains(p.parent) || p.children.Any(cutSet.Contains)).ToList();
            var from = edge.Count > 0 ? edge : launcher;
            return from.OrderByDescending(p => p.transform.position.y).First().persistentId;
        }

        /// <summary>The numbers of a trip (СЕР18, СЕР21): the price parts, the work, the pieces, the fee.</summary>
        static void Trip(ShipConstruct ship, List<Part> parts, HashSet<Part> launcher, List<Part> cut, FinanceModel m,
                         FinanceScenario sc, OneWayTrip t)
        {
            var rules = ShipRules.From(m);
            FinanceScenario.ShipNumbers(ship, out double price, out _, out double full, out _);
            double ownMarkup = 0, lift = 0, launcherDry = 0, restDry = 0;
            var groups = new Dictionary<string, TripGroup>();
            foreach (var p in parts)
            {
                // what Homestead adds to the stock price now (its work at the counter and the series): taken out of the stock price
                double all = ShipCopies.EditorCost(p, out _, out _, out double items);
                ownMarkup += all - items;
                double dryBase = ShipCopies.DryBase(p);
                lift += Math.Max(0, -dryBase);
                bool isLauncher = launcher.Contains(p);
                string key = ShipCopies.Key(p);
                string gk = key + (isLauncher ? "|L" : "|-");
                if (!groups.TryGetValue(gk, out var g)) groups[gk] = g = new TripGroup { Key = key, Launcher = isLauncher };
                g.Work += m.LaborShare(p.partInfo.name) * Math.Max(0, dryBase);
                g.Pieces += ShipCopies.PieceShare(m, p.partInfo, dryBase,
                    p.Modules.GetModule<Homestead_RecipeOptionController>()?.SelectedRecipeIndex ?? 0);
                double dry = ShipCopies.SeriesOf(p, m).Mass;
                if (isLauncher) launcherDry += dry;
                else if (p.Modules.GetModule<Homestead_CargoModule>() == null) restDry += dry;   // a box's mass is cargo (СЕР21)
            }
            t.Groups.Clear();
            t.Groups.AddRange(groups.Values);
            t.StockCost = Math.Max(0, price - ownMarkup);
            t.Lift = lift;
            t.FullMass = full;
            t.LaunchFee = LaunchFees.Rates.Fee(full, false);
            t.LauncherWork = rules.BuildWork(launcherDry, launcher.Count);
            t.RestWork = rules.BuildWork(restDry, cut.Count);
            t.PadWork = rules.PadWork(full);
            t.Containers = cut.Count(p => p.Modules.GetModule<Homestead_CargoModule>() != null);
            t.LauncherKey = "";
        }

        /// <summary>The editor's craft without the cut parts (LauncherRating drops the links to them when it writes the file).</summary>
        static ConfigNode CraftWithout(ShipConstruct ship, List<Part> cut)
        {
            var craft = ship.SaveShip();
            var ids = new HashSet<string>(cut.Select(p => p.persistentId.ToString(Inv)));
            foreach (var pn in craft.GetNodes("PART"))
                if (ids.Contains(pn.GetValue("persistentId") ?? "")) craft.RemoveNode(pn);
            return craft;
        }

        /// <summary>A reason set into a sentence of its own: without its closing period (the template puts one; a reason may be
        /// a whole sentence of LauncherRating or of Homestead, «… или новее.»).</summary>
        public static string Reason(string why) => (why ?? "").TrimEnd(' ', '.');

        /// <summary>The line of the window «Строить» (СЕР16): the launcher of the series, a new one, an edit, or why not.</summary>
        public static string Line(RouteDraft d, FinanceScenario sc)
        {
            if (d == null) return null;
            if (!d.Good) return L("LineNot", Reason(d.Why));
            var l = sc?.SeriesLauncher(d.MatchKey);
            if (l != null) return L("LineMatch", l.Name, FinTab.N(l.K, 2));
            var e = sc?.SeriesLauncher(d.EditOf);
            if (e != null) return L("LineEdit", e.Name, d.Tonnes);
            return L("LineNew", d.Tonnes);
        }
    }
}
