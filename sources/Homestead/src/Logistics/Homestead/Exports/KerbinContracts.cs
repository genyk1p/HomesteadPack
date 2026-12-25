using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Homestead.Exports.Core;
using Homestead.Finance;
using Homestead.UI.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Exports
{
    /// <summary>
    /// Kerbin's contracts for rare goods (todo/contracts-tz.md; rules_contracts.txt): a base on Kerbin's surface gives so much of a good a day for ever, funds come for it every
    /// month. The more is given in all, the less a kilogram pays, and the whole pay still grows. The lines live in the registry (ScenarioPersister.Exports), the money goes by the
    /// payday (FinanceScenario.Exports); this is the table of the goods, their texts, and the one door the window and the MCP bridge use (<see cref="Sign"/>). Not a contract of the
    /// stock game: no reputation, no term, not in its list.
    /// </summary>
    public static class KerbinContracts
    {
        static List<Good> goods;

        /// <summary>The goods of Contracts.cfg the game has a definition and a step for, in the order of the file; empty — the table did not read (said once in KSP.log).</summary>
        public static IReadOnlyList<Good> Goods => goods ?? (goods = Load());

        static List<Good> Load()
        {
            try
            {
                var nodes = GameDatabase.Instance?.GetConfigNodes(GoodsTable.NodeName);
                if (nodes == null || nodes.Length != 1)
                    throw new FormatException($"{nodes?.Length ?? 0} {GoodsTable.NodeName} nodes in GameData (need one, GameData/Homestead/Economy/Contracts.cfg)");
                var list = GoodsTable.Parse(Trials.TrialsScenario.ToRaw(nodes[0]));
                foreach (var g in list.ToList())
                {
                    if (g.Same.Count > 0) Debug.LogWarning($"[Homestead] contracts: {g.Resource}: «same» is not used by this version of the mod");
                    g.StepKg = Supply.Supplies.StepKg(g.Resource) ?? 0;
                    if (g.StepKg > 0 && PartResourceLibrary.Instance?.GetDefinition(g.Resource) != null) continue;
                    Debug.LogError($"[Homestead] contracts: {g.Resource} has no definition or no step in this game — Kerbin does not buy it");
                    list.Remove(g);
                }
                return list;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] contracts: {e.Message} — Kerbin buys nothing (run KSPMods/Homestead/tools/gen_contracts.py)");
                return new List<Good>();
            }
        }

        public static Good GoodOf(string resource) => Goods.FirstOrDefault(g => g.Resource == resource);

        /// <summary>Days of Kerbin in a finance month (the model's); 30 while the finance module has no numbers — nothing is paid then.</summary>
        public static double MonthDays => Finances.Model?.MonthDays ?? 30;

        /// <summary>Steps a day of the resource free in the depot.</summary>
        public static int Free(IDepot depot, string resource) =>
            Math.Max(0, depot?.GetResources().FirstOrDefault(r => r.ResourceName == resource)?.Available ?? 0);

        // ------------------------------------------------------------------ texts

        internal static string L(string key, params object[] args) => UI.HsText.Format("#LOC_Homestead_Contracts_" + key, args);
        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
        /// <summary>The good's name for the player: its own («Гелий-3»), else the resource's.</summary>
        public static string Title(string resource) =>
            Localizer.TryGetStringByTag("#LOC_Homestead_Contracts_Good_" + resource, out string own) ? own : Supply.Supplies.Title(resource);

        /// <summary>A mass a day for the player: grams up to a kilogram («45 г», «4,5 г»), then kilograms, then tonnes.</summary>
        public static string Mass(double kg)
        {
            double g = kg * 1000;
            if (g < 1000) return L("Grams", NumberFormat.Number(g, g < 0.995 ? 2 : g < 9.95 ? 1 : 0, Ru));
            return kg < 1000 ? L("Kilograms", NumberFormat.Number(kg, kg < 9.95 ? 2 : kg < 99.5 ? 1 : 0, Ru)) : Colonies.Units.Tonnes(Math.Round(kg));
        }

        /// <summary>«45 г».</summary>
        public static string Grams(Good g, double steps) => Mass(steps * g.StepKg);
        /// <summary>«45 г (762)»: the steps beside it, as the window «Перевозки» asks them.</summary>
        public static string Amount(Good g, int steps) => L("WithSteps", Grams(g, steps), NumberFormat.Whole(steps, Ru));

        /// <summary>ЗК9: why no more may be signed: what the next stage brings against what its way costs.</summary>
        internal static string LossText(Good g, int have, int limit, int free, double fundsPerKg, bool withLimit = true)
        {
            int piece = Math.Max(1, Math.Min(g.StageSteps, free - limit));
            double gain = ExportMath.Gain(g, (double)have + limit, piece, MonthDays), road = ExportMath.Kg(g, piece, MonthDays) * fundsPerKg;
            string text = L("Loss", NumberFormat.Number(gain, 1, Ru), NumberFormat.Number(road, 1, Ru));
            return limit > 0 && withLimit ? L("LossUpTo", Amount(g, limit)) + " " + text : text;
        }

        // ------------------------------------------------------------------ signing

        /// <summary>Signs <paramref name="steps"/> steps a day more of the good at the base, for ever; answers what the player reads (done, or why not).</summary>
        public static string Sign(string body, string biome, string resource, int steps, out bool changed)
        {
            changed = false;
            var reg = Routes.Fleets.Registry;
            if (reg == null)
            {
                Debug.LogError($"[Homestead] contracts: {resource} at {body}:{biome} — no colonies' registry in this scene (the Homestead scenario not loaded)");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            try
            {
                return reg.SignContract(body, biome, resource, steps, out changed);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] contracts: {resource} at {body}:{biome}, {steps} steps a day failed: {e}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
        }

        /// <summary>Test (MCP): <see cref="Sign"/>; <paramref name="steps"/> −1 — all that may be signed («Всё свободное»).</summary>
        public static string McpSign(string body, string biome, string resource, int steps)
        {
            if (steps == -1)
            {
                var reg = Routes.Fleets.Registry;
                var g = GoodOf(resource);
                if (reg == null || g == null || !reg.TryGetDepot(body, biome, out var depot)) return "no registry, good or depot";
                steps = ExportMath.Limit(g, reg.ContractSteps(resource), Free(depot, resource), reg.CheapestKgInto(body, biome, resource), MonthDays);
            }
            return Sign(body, biome, resource, steps, out bool changed) + (changed ? " [signed]" : " [nothing changed]");
        }

        /// <summary>Test (MCP): the lines, the clock, what is earned and paid, and for every good at every base on Kerbin's surface — free, the limit, the way's price.</summary>
        public static string McpState()
        {
            var inv = CultureInfo.InvariantCulture;
            var reg = Routes.Fleets.Registry;
            var fin = FinanceScenario.Instance;
            if (reg == null) return "no registry";
            var sb = new StringBuilder();
            sb.Append($"on {FinanceScenario.ContractsOn}, accrue {fin?.ContractsAccrue}, read {reg.ContractsRead}, booked UT {reg.ContractsBookedUT.ToString("F1", inv)}, pay {reg.ContractPay().ToString("F1", inv)} a month, rate " +
                      $"{(fin?.ContractRate() ?? 0).ToString("F1", inv)}, month [{string.Join(", ", (fin?.ContractMonth ?? new Dictionary<string, double>()).Select(kv => kv.Key + " " + kv.Value.ToString("F2", inv)))}]");
            foreach (var l in reg.ContractLines) sb.Append($"\nline {l.DepotKey} {l.Resource} {l.Steps}");
            foreach (var g in Goods)
            {
                int have = reg.ContractSteps(g.Resource);
                sb.Append($"\ngood {g.Resource}: {have} steps, {reg.ContractPay(g.Resource).ToString("F1", inv)} a month, price share {ExportMath.PriceShare(g, have, MonthDays).ToString("F4", inv)}");
                foreach (var d in reg.GetDepots().Where(d => Colonies.Places.IsHomeSurfaceDepot(d.Body, d.Biome)))
                {
                    int free = Free(d, g.Resource);
                    double road = reg.CheapestKgInto(d.Body, d.Biome, g.Resource);
                    if (free > 0 || reg.ContractSteps(d.Body, d.Biome, g.Resource) > 0)
                        sb.Append($"; {d.Body}:{d.Biome} free {free}, limit {ExportMath.Limit(g, have, free, road, MonthDays)}, way {road.ToString("F3", inv)} f/kg");
                }
            }
            foreach (var d in reg.GetDepots().Where(d => Colonies.Places.IsHomeSurfaceDepot(d.Body, d.Biome)))
                foreach (var r in reg.ContractRoutes(d.Body, d.Biome))
                    sb.Append($"\nroute {r.Route.OriginBody}:{r.Route.OriginBiome} -> {d.Body}:{d.Biome}: {(r.Alone ? $"only contracts, {r.Percent} %, {r.PerMonth.ToString("F1", inv)} a month" : "other cargo too")}; contracts here pay {reg.ContractPayAt(d.Body, d.Biome).ToString("F1", inv)}");
            return sb.ToString();
        }
    }
}
