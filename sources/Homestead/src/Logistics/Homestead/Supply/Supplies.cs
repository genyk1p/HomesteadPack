using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Supply.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Supply
{
    /// <summary>
    /// The supply by Kerbin (ECONOMY.md section 3 «Поставка по цене VAB»; stage 3, В7; todo/shipyard-roster-tz.md, Y-14, Y-17;
    /// stage 7, portion 7-6а): a depot on Kerbin's surface buys a resource of the list (Economy/Supply.cfg, from the model's
    /// kerbin_supply_out.csv) as a stream at the game's price — so many steps a day come into its stream, unitCost × units of a
    /// step × steps a day is the colony line «kerbin_supply» of the month, paid on payday (В1). A new or bigger supply is a new
    /// money obligation (В3, В4); a smaller one or none is allowed only while the depot does not go below zero without it. The
    /// lines live in the registry (ScenarioPersister.Supply); this is the list, the prices and the one door the window and the
    /// MCP bridge use (<see cref="Set"/>).
    /// </summary>
    public static class Supplies
    {
        public const string NodeName = "HOMESTEAD_SUPPLY";
        /// <summary>The colony line of the month report (FinanceScenario.AccrueWolf).</summary>
        public const string Line = "kerbin_supply";

        static List<string> sold;

        /// <summary>The resources a supply may buy, in the order of Supply.cfg: those the game has a definition, a price and a
        /// step of the model for (one missing — said once in KSP.log, left out).</summary>
        public static IList<string> Sold => sold ?? (sold = Load());

        static List<string> Load()
        {
            var list = new List<string>();
            var nodes = GameDatabase.Instance?.GetConfigNodes(NodeName);
            if (nodes == null || nodes.Length == 0)
            {
                Debug.LogError($"[Homestead] supply: no {NodeName} node (GameData/Homestead/Economy/Supply.cfg) — Kerbin sells nothing");
                return list;
            }
            if (nodes.Length > 1)
                Debug.LogError($"[Homestead] supply: {nodes.Length} {NodeName} nodes — the first is read");
            var missing = new List<string>();
            foreach (var name in nodes[0].GetValues("resource"))
            {
                if (string.IsNullOrEmpty(name) || list.Contains(name)) continue;
                if (PricePerStep(name) == null)
                {
                    missing.Add(name);
                    continue;
                }
                list.Add(name);
            }
            Debug.Log($"[Homestead] supply: Kerbin sells {list.Count} resources" +
                      (missing.Count > 0 ? $"; not in this game (no definition, price or step): {string.Join(", ", missing)}" : ""));
            return list;
        }

        /// <summary>Kerbin sells the resource in this game now: on the list, and Aevumin only while it works (РД16: not before its
        /// node is researched; a supply ordered before stays, SupplyMath.Check lets it be lowered).</summary>
        public static bool IsSold(string resource) => resource != null && Sold.Contains(resource) && ClosedReason(resource) == null;

        /// <summary>Why a resource of the list is not sold now (Aevumin: its setting, its node); null — it is.</summary>
        public static string ClosedReason(string resource) =>
            resource == Homestead.Aevumin.AevuminRules.Resource ? Homestead.Aevumin.AevuminRules.ClosedReason : null;

        /// <summary>A resource the player counts in doses of one gram, not in kilograms (Aevumin): its amounts in the window and in
        /// the messages are its steps.</summary>
        public static bool InDoses(string resource) => resource == Homestead.Aevumin.AevuminRules.Resource;

        /// <summary>The model's step of the resource, kg; null — none.</summary>
        public static double? StepKg(string resource) =>
            resource != null && Colonies.Units.Table.TryGet(resource, out var info) ? info.StepKg : (double?)null;

        /// <summary>Funds of one step of the resource: the game's unitCost × units of the game in a step; null — no definition,
        /// no step of the model or a price below zero.</summary>
        public static double? PricePerStep(string resource)
        {
            if (resource == null || !Colonies.Units.Table.TryGet(resource, out var info)) return null;
            var def = PartResourceLibrary.Instance?.GetDefinition(resource);
            if (def == null || def.unitCost < 0 || float.IsInfinity(def.unitCost)) return null;
            return def.unitCost * info.StepOfUnit;
        }

        /// <summary>The resource's name for the player (its displayName without the grammar tag).</summary>
        public static string Title(string resource)
        {
            var shown = PartResourceLibrary.Instance?.GetDefinition(resource)?.displayName;
            return string.IsNullOrEmpty(shown) ? resource : Localizer.Format(shown).LocalizeRemoveGender();
        }

        /// <summary>A depot's name for the player: its biome, «Kerbin, KSC».</summary>
        public static string DepotTitle(string body, string biome) => L("Depot", body, biome);

        static bool Ru => Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");

        internal static string L(string key, params object[] args) => UI.HsText.Format("#LOC_Homestead_Supply_" + key, args);

        /// <summary>Tonnes a day for the player: «2,5 т/сут».</summary>
        public static string PerDay(string resource, int steps)
        {
            if (InDoses(resource)) return L("DosesPerDay", UI.Core.NumberFormat.Whole(steps, Ru));
            double? kg = StepKg(resource);
            return kg == null ? L("StepsPerDay", UI.Core.NumberFormat.Whole(steps, Ru))
                : L("PerDay", Colonies.Units.Tonnes(SupplyMath.Tonnes(steps, kg.Value) * 1000));
        }

        /// <summary>Tonnes for a table cell: «2,5 т» (a resource without a step — its steps).</summary>
        public static string Tonnes(string resource, int steps)
        {
            if (InDoses(resource)) return L("Doses", UI.Core.NumberFormat.Whole(steps, Ru));
            double? kg = StepKg(resource);
            return kg == null ? UI.Core.NumberFormat.Whole(steps, Ru) : Colonies.Units.Tonnes(SupplyMath.Tonnes(steps, kg.Value) * 1000);
        }

        /// <summary>What a whole number typed into the window means, t a day: doses of a resource counted in them, else kilograms.</summary>
        public static double TypedTonnes(string resource, long typed) =>
            InDoses(resource) ? SupplyMath.Tonnes((int)Math.Min(int.MaxValue, typed), StepKg(resource) ?? 0) : typed / 1000d;

        /// <summary>Funds a month of the finance module («2 606 Кр.»).</summary>
        public static string FundsPerMonth(double fundsPerDay) =>
            Routes.Fleets.Funds(fundsPerDay * Finance.FinanceScenario.MonthSeconds / Routes.Fleets.DaySeconds);

        /// <summary>
        /// Sets the supply of <paramref name="resource"/> to the depot <paramref name="body"/>:<paramref name="biome"/> to
        /// <paramref name="tonnesPerDay"/> (0 — none) and answers what the player reads: done (with the new numbers) or why not.
        /// The window and the MCP bridge (reflect_invoke) both call this.
        /// </summary>
        public static string Set(string body, string biome, string resource, double tonnesPerDay)
        {
            var reg = Routes.Fleets.Registry;
            if (reg == null)
            {
                Debug.LogError($"[Homestead] supply: {resource} to {body}:{biome} — no colonies' registry in this scene (the Homestead " +
                               "scenario not loaded)");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
            // removing needs no step: a resource that lost its step of the model can still be removed
            double? kg = StepKg(resource);
            if (kg == null && tonnesPerDay != 0)
                return L("NotSold", Title(resource));
            int steps = tonnesPerDay == 0 ? 0 : SupplyMath.Steps(tonnesPerDay, kg.Value);
            if (steps < 0)
                return L("BadAmount");
            try
            {
                return reg.SetSupply(body, biome, resource, steps, out _);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] supply: {resource} to {body}:{biome} at {steps} steps a day failed: {e}");
                return Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain");
            }
        }
    }
}
