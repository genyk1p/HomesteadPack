using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Homestead.Construction;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.PartInfo
{
    /// <summary>
    /// П3 (todo/pieces-tz.md; rules_pieces.txt ПК18 а): the panel «Неразборный кусок» of every part's tooltip in the VAB, SPH and
    /// R&amp;D — added to AvailablePart.moduleInfos once a session (ConfigureRates calls it, after Kerbalism rebuilt the infos),
    /// no PartModule: configs, saves and the parts registry's fingerprints stay as they were. A part: its piece — the whole part
    /// (with a resource the game does not transfer, its piece with it), or panels of at most panel_t; no record — whole. A module
    /// of a colony: each recipe's piece (the tooltip is built on the prefab; the recipe chosen is shown by the recipe changer's
    /// menu in the editor). A cargo container: the largest piece it takes and the modules whose piece is larger.
    /// </summary>
    internal static class PieceInfo
    {
        static string L(string key, params object[] args) => Localizer.Format("#LOC_Homestead_Piece_" + key, args);

        /// <summary>Tonnes as the frame's window shows them (0,01 t), a part lighter than that to the kilogram (a light: «0,005 т»,
        /// not «0 т»).</summary>
        static string T(double t) => t > 0 && t < 0.01 ? Colonies.Units.Tonnes(Math.Round(t * 1000)) : FrameCargo.Tonnes(t);

        /// <summary>Resources not in the game's library, said once a session.</summary>
        static readonly HashSet<string> unknownSaid = new HashSet<string>(StringComparer.Ordinal);

        public static void Run()
        {
            try
            {
                if (!Localizer.TryGetStringByTag("#LOC_Homestead_Piece_Title", out _))
                {
                    Debug.LogWarning($"[Homestead] part info: no texts for the language {Localizer.CurrentLanguage}, no pieces in the tooltips");
                    return;
                }
                var table = PieceList.Table;
                string title = L("Title");
                List<KeyValuePair<string, double>> bigRecipes;
                try
                {
                    bigRecipes = RecipeTitles(table);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] part info: the recipes' titles for the containers' line not read — the line names none: {e}");
                    bigRecipes = new List<KeyValuePair<string, double>>();
                }
                int parts = 0, failed = 0;
                foreach (var ap in PartLoader.LoadedPartsList)
                {
                    if (ap?.partPrefab == null || ap.moduleInfos == null || Skipped(ap)) continue;
                    if (ap.moduleInfos.Any(x => x.moduleName == title)) continue;   // already there
                    try
                    {
                        string text = Text(ap, table, bigRecipes);
                        if (string.IsNullOrEmpty(text)) continue;
                        ap.moduleInfos.Add(new AvailablePart.ModuleInfo { moduleName = title, moduleDisplayName = title, info = text, primaryInfo = "" });
                        parts++;
                    }
                    catch (Exception e)
                    {
                        if (failed++ < 5) Debug.LogError($"[Homestead] part info: the piece of «{ap.name}» not added: {e}");
                    }
                }
                string said = $"[Homestead] part info: pieces added to {parts} parts" + (failed > 0 ? $", {failed} failed (the first 5 above)" : "") +
                              (table == null ? " — no list read: «no record» each" : "");
                if (failed > 0 || table == null) Debug.LogWarning(said);
                else Debug.Log(said);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] part info: pieces not added: {e}");
            }
        }

        /// <summary>Not a part that travels: a kerbal, a flag, an asteroid or a comet.</summary>
        static bool Skipped(AvailablePart ap)
        {
            var p = ap.partPrefab;
            return ap.name.StartsWith("kerbalEVA", StringComparison.Ordinal) || p.FindModuleImplementing<KerbalEVA>() != null ||
                   p.FindModuleImplementing<FlagSite>() != null || p.FindModuleImplementing<ModuleAsteroid>() != null ||
                   p.FindModuleImplementing<ModuleComet>() != null;
        }

        /// <summary>Every module's recipe with its piece and title («part (recipe)»), the heaviest first — the containers' line.</summary>
        static List<KeyValuePair<string, double>> RecipeTitles(PieceTable table)
        {
            var list = new List<KeyValuePair<string, double>>();
            if (table == null) return list;
            foreach (var r in table.AllRecipes())
            {
                var pair = Departments.ModuleBuilds.Resolve(r.Key.Key, r.Key.Value, out _);
                if (pair != null) list.Add(new KeyValuePair<string, double>(pair.Title, r.Value));
            }
            return list.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.CurrentCulture).ToList();
        }

        static string Text(AvailablePart ap, PieceTable table, List<KeyValuePair<string, double>> recipes)
        {
            var p = ap.partPrefab;
            var sb = new StringBuilder();
            var options = p.FindModulesImplementing<Homestead_RecipeOption>();
            var converter = p.FindModuleImplementing<Homestead_AbstractPartModule>();
            bool changer = options.Count > 0 && p.FindModuleImplementing<Homestead_RecipeOptionController>() != null;
            var ownRule = PieceRule.Whole;
            bool ownRecord = table != null && table.TryPart(ap.name, out ownRule, out _);
            if (changer && ownRecord)
            {
                // a part with recipes and a record of its own, not a module of a colony (the passenger terminal): the record's rule
                // on each recipe's mass (А2: the recipe is the part's mass)
                foreach (var o in options)
                    sb.AppendLine(L("Recipe", o.DisplayName, ownRule == PieceRule.Whole ? L("Whole", T(o.ModuleMass))
                        : L("Panel", T(PieceRules.PartPiece(true, ownRule, o.ModuleMass, 0, table.PanelT)), T(table.PanelT))));
            }
            else if (changer)
            {
                // a module of a colony: each recipe; without a record — the whole module, the recipe's mass (ТК10)
                foreach (var o in options)
                    sb.AppendLine(table != null && table.TryRecipe(ap.name, o.RecipeKey, out double t)
                        ? L("Recipe", o.DisplayName, T(t)) : L("RecipeNone", o.DisplayName, T(o.ModuleMass)));
            }
            else if (converter != null && table != null && table.IsModule(ap.name))
            {
                // a module without a recipe changer: its converter's one recipe
                sb.AppendLine(table.TryRecipe(ap.name, converter.RecipeKey, out double t) ? L("Module", T(t)) : L("None", T(p.mass)));
            }
            else
            {
                bool listed = false;
                PieceRule rule = PieceRule.Whole;
                double t = 0;
                if (table != null) listed = table.TryPart(ap.name, out rule, out t);
                // the part's own dry mass as the stock tooltip has it: the cfg mass and what its modules add (B9PartSwitch's default
                // variant, InterstellarFuelSwitch's tank; IPartMassModifier). The model's table took the
                // cfg mass — a part whose variant changes its mass differs there (todo/pieces-tz.md, «Ход реализации»).
                double dry = Math.Max(0.0, (double)p.mass + p.GetModuleMass(p.mass));
                // what the part ships with (solid fuel…) — in its piece; what ships empty (Kerbalism's Shielding of a cabin) — by
                // presence, as the place's piece (П4: amount > 1e-6; the economy's answer 5 of 2026-12-08): the piece without it, and a
                // line «с <resource> — K′» full
                var locked = new List<string>();
                var optional = new List<string>();
                double lockedT = 0, optionalT = 0;
                foreach (PartResource r in p.Resources)
                {
                    var def = PartResourceLibrary.Instance?.GetDefinition(r.resourceName);
                    if (def == null)
                    {
                        // П4: a resource the library has not counts as not transferable — but its mass is unknown: said once
                        if (unknownSaid.Add(r.resourceName))
                            Debug.LogWarning($"[Homestead] part info: resource {r.resourceName} of {ap.name} is not in the game's library — its mass unknown, not in the piece");
                    }
                    else if (def.resourceTransferMode != ResourceTransferMode.NONE) continue;
                    // ПК4 counts the ones with mass: KSPIE's Megajoules and WasteHeat (NONE, no density) are not cargo; one the
                    // library has not — its mass unknown, nothing to add
                    if (!(r.maxAmount > 1e-6) || def == null || !(def.density > 0)) continue;
                    if (r.amount > 1e-6)
                    {
                        lockedT += r.maxAmount * def.density;   // full, as the prefab carries it (solid fuel)
                        locked.Add(Yard.YardOrders.ResTitle(r.resourceName));
                    }
                    else
                    {
                        optionalT += r.maxAmount * def.density;
                        optional.Add(Yard.YardOrders.ResTitle(r.resourceName));
                    }
                }
                string with = string.Join(", ", locked.ToArray());
                if (!listed)
                    sb.AppendLine(L("None", T(PieceRules.PartPiece(false, rule, dry, lockedT, 0))));
                else if (rule == PieceRule.Whole)
                {
                    sb.AppendLine(L("Whole", T(dry)));
                    if (lockedT > 0) sb.AppendLine(L("WholeWith", with, T(dry + lockedT)));
                }
                else if (lockedT > 0)
                    sb.AppendLine(L("PanelWith", T(PieceRules.PartPiece(true, rule, dry, lockedT, table.PanelT)), with));
                else
                    sb.AppendLine(L("Panel", T(PieceRules.PartPiece(true, rule, dry, 0, table.PanelT)), T(table.PanelT)));
                if (optionalT > 0)
                    sb.AppendLine(L("WholeWith", string.Join(", ", locked.Concat(optional).ToArray()),
                        T(PieceRules.PartPiece(listed, rule, dry, lockedT + optionalT, table?.PanelT ?? 0))));
            }
            // a cargo container: the largest piece it takes (ПК9: K ≤ its payload), the modules whose piece is larger (ПК18 а, B9)
            var cargo = p.FindModuleImplementing<Homestead_CargoModule>();
            if (cargo != null && cargo.Payload > 0)
            {
                double payloadT = cargo.Payload / 1000.0;   // kg since 0.8.0
                sb.AppendLine(L("Box", T(payloadT)));
                if (table != null)
                {
                    var bigger = recipes.Where(r => !PieceRules.Fits(r.Value, payloadT)).Select(r => r.Key).Distinct().ToList();
                    sb.AppendLine(bigger.Count == 0 ? L("BoxAll") : L("BoxBigger", string.Join(", ", bigger.ToArray())));
                }
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>Test (MCP): the panel «Неразборный кусок» of a part (the game's name, dots) as its tooltip has it.</summary>
        public static string McpInfo(string part)
        {
            var ap = PartLoader.getPartInfoByName(part);
            if (ap == null) return "no part " + part;
            var info = ap.moduleInfos?.FirstOrDefault(x => x.moduleName == L("Title"));
            return info == null ? "no panel" : info.info;
        }

        /// <summary>The editor's menu of a module (Homestead_RecipeOptionController): the piece of the recipe chosen; null — not
        /// known (no list, no record — the tooltip says why).</summary>
        internal static string Selected(Part part, string recipeKey)
        {
            var table = PieceList.Table;
            if (part?.partInfo == null || table == null) return null;
            if (table.TryRecipe(part.partInfo.name, recipeKey, out double t)) return T(t);
            // a part with recipes and its own record (the passenger terminal): the record on the recipe's mass
            if (!table.TryPart(part.partInfo.name, out var rule, out _)) return null;
            var option = part.FindModulesImplementing<Homestead_RecipeOption>().FirstOrDefault(o => o.RecipeKey == recipeKey);
            return option == null ? null : T(PieceRules.PartPiece(true, rule, option.ModuleMass, 0, table.PanelT));
        }
    }
}
