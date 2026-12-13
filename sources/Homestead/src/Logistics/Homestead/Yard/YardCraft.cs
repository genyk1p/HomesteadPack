using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Homestead.Finance;
using Homestead.Ships;
using Homestead.Ships.Core;
using Homestead.Yard.Core;
using UnityEngine;

namespace Homestead.Yard
{
    /// <summary>
    /// A craft file for the colony's yard in the game (todo/shipyard-roster-tz.md, Y-5, portion 7-6в-2а): the checks of РС4 on its
    /// parts and the things in its containers, then its copies counted from the file (<see cref="ShipCopies.YardCopies"/>: the VAB's
    /// masses and prices as it saved them — not a ShipConstruct loaded outside the editor: modules that set themselves up when
    /// their part starts, B9PartSwitch's tanks, InterstellarFuelSwitch, Kerbalism's Configure, give their mass and cost wrong
    /// there), the numbers — <see cref="YardOrderRules.Estimate"/>. Nothing is taken or saved: the placing (7-6в-2б) takes the
    /// money and keeps the order.
    /// </summary>
    public static class YardCraft
    {
        /// <summary>The yard's module (Y-0, config name Homestead_Shipyard): its recipe's ShipyardMass is the limit a module gives, t (РС36).</summary>
        public const string ModulePart = "Homestead.Shipyard";   // the game's name: «_» of the config is «.»

        static double perModule = double.NaN;

        /// <summary>The copies of the last counted craft (MCP).</summary>
        static List<YardCopy> lastCopies = new List<YardCopy>();

        /// <summary>The limit one module gives, t: the ShipyardMass of the module's recipe (balance.toml [yard] limit_t_per_module,
        /// written by gen_economy.py); NaN — the part or its number not found (logged once).</summary>
        public static double PerModuleT
        {
            get
            {
                if (!double.IsNaN(perModule)) return perModule;
                try
                {
                    var conv = PartLoader.getPartInfoByName(ModulePart)?.partPrefab?.FindModuleImplementing<Homestead_AbstractPartModule>();
                    var cells = (conv?.OutputResources ?? "").Split(',');
                    for (int i = 0; i + 1 < cells.Length; i += 2)
                        if (cells[i].Trim() == Shipyard.LimitResource &&
                            double.TryParse(cells[i + 1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0)
                            return perModule = v;
                    Debug.LogError($"[Homestead] yard: no {Shipyard.LimitResource} in the recipe of {ModulePart} — «more modules» unknown");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] yard: the recipe of {ModulePart} not read: {e}");
                }
                return perModule = 0;
            }
        }

        /// <summary>
        /// The yard's numbers of <paramref name="craft"/> at a node of limit <paramref name="limitT"/> (Shipyard.LimitT of its depot).
        /// A refusal by parts or by an old file comes first and without numbers; OverLimit and NoModule come with them.
        /// </summary>
        public static YardEstimate Estimate(ConfigNode craft, double limitT)
        {
            var e = new YardEstimate();
            var table = YardParts.Table;
            var model = Finances.Model;
            if (table == null || model == null || !(PerModuleT > 0))
            {
                e.Refusal = YardRefusal.NoTables;   // the module's limit unread: «0 t a module» would mislead (KSP.log says why)
                return e;
            }
            if (craft == null)
            {
                e.Refusal = YardRefusal.LoadFailed;
                return e;
            }
            if (RefusedByParts(craft, e)) return e;
            var pns = craft.GetNodes("PART");
            var parents = CraftTree.Parents(pns.Select(pn => pn.GetValue("part")).ToList(),
                pns.Select(pn => (IList<string>)pn.GetValues("link")).ToList(), out bool dangling);
            var tree = TreeProblem.Unreachable;
            if (dangling || CraftTree.Order(parents, out tree) == null)
            {
                e.Refusal = YardRefusal.BrokenTree;
                e.Names.Add(dangling ? "a link to no part" : tree.ToString());
                return e;
            }
            var r = ShipCopies.YardCopies(craft, model, FinanceScenario.Instance);
            if (r.Parts == 0)
            {
                e.Refusal = YardRefusal.LoadFailed;
                return e;
            }
            if (r.NoMarkup.Count > 0)
            {
                e.Refusal = YardRefusal.OldCraft;
                e.Names.AddRange(r.NoMarkup);
                return e;
            }
            lastCopies = r.Copies;
            var est = YardOrderRules.Estimate(table, ShipRules.From(model), r.Copies, r.DryMassT, r.Parts, limitT, PerModuleT);
            est.CopyList = r.Copies;
            return est;
        }

        /// <summary>РС4: parts and things the game has not, hidden ones, ones not open in the career's tree, launch clamps; the first
        /// kind found refuses, with its names.</summary>
        static bool RefusedByParts(ConfigNode craft, YardEstimate e)
        {
            var names = ShipCopies.CraftNames(craft);
            var missing = new SortedSet<string>();
            var hidden = new SortedSet<string>();
            var locked = new SortedSet<string>();
            var clamps = new SortedSet<string>();
            bool career = HighLogic.CurrentGame != null && HighLogic.CurrentGame.Mode != Game.Modes.SANDBOX &&
                          ResearchAndDevelopment.Instance != null;
            foreach (var n in names)
            {
                var ap = string.IsNullOrEmpty(n) ? null : PartLoader.getPartInfoByName(n);
                if (ap?.partPrefab == null)
                {
                    missing.Add(n ?? "(no name)");
                    continue;
                }
                if (ap.TechHidden) hidden.Add(ap.name);
                else if (career && !ResearchAndDevelopment.PartModelPurchased(ap) && !ResearchAndDevelopment.IsExperimentalPart(ap))
                    locked.Add(ap.name);
                if (ap.partPrefab.HasModuleImplementing<LaunchClamp>()) clamps.Add(ap.name);
            }
            foreach (var (set, why) in new[] { (missing, YardRefusal.MissingParts), (hidden, YardRefusal.HiddenParts),
                                               (locked, YardRefusal.LockedParts), (clamps, YardRefusal.LaunchClamps) })
                if (set.Count > 0)
                {
                    e.Refusal = why;
                    e.Names.AddRange(set);
                    return true;
                }
            return false;
        }

        // ------------------------------------------------------------------ MCP (reflect_invoke static:Homestead.Yard.YardCraft)

        /// <summary>The numbers of a craft file (absolute or relative to the game's folder) at the node body:biome (empty — no
        /// node, limit 0: the refusal NoModule comes with the numbers).</summary>
        public static string McpEstimate(string path, string body, string biome)
        {
            string full = Path.IsPathRooted(path) ? path : Path.Combine(KSPUtil.ApplicationRootPath, path);
            if (!File.Exists(full)) return $"no file {full}";
            var craft = ConfigNode.Load(full);
            double limit = 0;
            if (!string.IsNullOrEmpty(body))
            {
                var reg = Routes.Fleets.Registry;
                if (reg == null || !reg.TryGetDepot(body, biome, out var depot) || depot == null) return $"no depot {body}:{biome}";
                limit = Shipyard.LimitT(depot);
            }
            var e = Estimate(craft, limit);
            var sb = new StringBuilder();
            sb.AppendLine($"{Path.GetFileName(full)}: refusal {e.Refusal}{(e.Names.Count > 0 ? " — " + string.Join(", ", e.Names) : "")}");
            if (e.Materials == null) return sb.ToString().TrimEnd();
            sb.AppendLine($"dry {F(e.DryMassT)} t, {e.Parts} parts, {e.Copies} copies; work {F(e.WorkT)} t");
            sb.AppendLine($"limit {F(e.LimitT)} t (a module {F(PerModuleT)} t): short {F(e.ShortT)} t, modules more {e.ModulesMore}");
            sb.AppendLine($"work funds {F(e.WorkFunds)} at multiplier 1; price {F(e.Price)} (Shielding and Ablator {F(e.ShieldAblatorFunds)})");
            double mat = YardParts.Cost(e.Materials, out string noPrice);
            sb.AppendLine($"materials {(noPrice == null ? F(mat) : "no price of " + noPrice)} funds; by material:");
            foreach (var kv in e.Materials.Tonnes)
                sb.AppendLine($"  {kv.Key}: {F(kv.Value)} t");
            sb.AppendLine($"  {e.Materials.Uranium}: {F(e.Materials.UraniumUnits)} units");
            sb.AppendLine($"outside the tables: {e.Materials.OutsideT.Count}" +
                          (e.Materials.OutsideT.Count > 0 ? " — " + string.Join(", ", e.Materials.OutsideT.Select(kv => $"{kv.Key} {F(kv.Value)} t")) : ""));
            sb.Append("heaviest copies (own dry t / own dry price / share / multiplier): " + string.Join("; ", lastCopies
                .GroupBy(c => c.Name).Select(g => new { g.Key, N = g.Sum(c => Math.Max(1, c.Quantity)), C = g.First() })
                .OrderByDescending(x => x.C.OwnMassT * x.N).Take(12)
                .Select(x => $"{x.Key} ×{x.N}: {F(x.C.OwnMassT)} / {F(x.C.OwnDry)} / {F(x.C.LaborShare)} / {F(x.C.Mult)}")));
            return sb.ToString();
        }

        static string F(double v) => double.IsNaN(v) ? "NaN" : v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
