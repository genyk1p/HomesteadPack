using System;
using System.Collections.Generic;
using System.Globalization;
using Homestead.Colonies.Core;
using UnityEngine;

namespace Homestead.Colonies
{
    /// <summary>
    /// The steps of the economy model in the game: the HOMESTEAD_UNITS node of Economy/Units.cfg (tools/gen_economy.py), read once
    /// from the game database. Without the node (the config missing) the table is empty: routes carry nothing, a survey finds no
    /// vein — and KSP.log says why once.
    /// </summary>
    public static class Units
    {
        public const string NodeName = "HOMESTEAD_UNITS";
        static StepTable _table;

        public static StepTable Table => _table ?? (_table = Load());

        static StepTable Load()
        {
            var steps = new Dictionary<string, StepInfo>();
            var veins = new Dictionary<string, VeinInfo>();
            var bodyVeins = new List<BodyVein>();
            var nodes = GameDatabase.Instance?.GetConfigNodes(NodeName);
            if (nodes == null || nodes.Length == 0)
            {
                Debug.LogError($"[Homestead] no {NodeName} node (GameData/Homestead/Economy/Units.cfg): depot steps unknown — routes carry " +
                               "nothing, surveys find no vein");
                return StepTable.Empty;
            }
            if (nodes.Length > 1)
                Debug.LogError($"[Homestead] {nodes.Length} {NodeName} nodes: the first is read");
            var bad = new List<string>();
            foreach (var r in nodes[0].GetNodes("RESOURCE"))
            {
                var name = r.GetValue("name");
                if (string.IsNullOrEmpty(name) || !TryNumber(r, "stepKg", out var kg) || !TryNumber(r, "stepOfUnit", out var ofUnit)
                    || kg <= 0 || ofUnit <= 0)
                {
                    bad.Add("RESOURCE " + (name ?? "?"));
                    continue;
                }
                steps[name] = new StepInfo { StepKg = kg, StepOfUnit = ofUnit };
            }
            foreach (var v in nodes[0].GetNodes("VEIN"))
            {
                var name = v.GetValue("name");
                double step = 0;
                if (string.IsNullOrEmpty(name) || !TryNumber(v, "kgPerPoint", out var kg) || kg <= 0
                    || v.HasValue("stepKg") && (!TryNumber(v, "stepKg", out step) || step <= 0))
                {
                    bad.Add("VEIN " + (name ?? "?"));
                    continue;
                }
                var types = v.GetValue("harvestTypes");
                var typeList = string.IsNullOrEmpty(types) ? null : Array.ConvertAll(types.Split(','), t => t.Trim());
                // a name that is not KSP's HarvestTypes would never match: the vein is dropped, and the survey refused (Unread)
                if (typeList != null && Array.Exists(typeList, t => !Enum.IsDefined(typeof(HarvestTypes), t)))
                {
                    bad.Add("VEIN " + name + " harvestTypes " + types);
                    continue;
                }
                veins[name] = new VeinInfo { KgPerPoint = kg, StepKg = step, HarvestTypes = typeList };
            }
            // veins of whole bodies: ATMOSPHERE — the air (Y-16 а), found by a survey looking at the air; REGOLITH — He-3 of the
            // regolith (ВЭ2), found by a survey looking at the ground (StepTable.BodyVein)
            int air = 0, regolith = 0;
            foreach (var kind in new[] { "ATMOSPHERE", "REGOLITH" })
            {
                var from = kind == "ATMOSPHERE" ? HarvestTypes.Atmospheric.ToString() : HarvestTypes.Planetary.ToString();
                foreach (var a in nodes[0].GetNodes(kind))
                {
                    var body = a.GetValue("body");
                    var resource = a.GetValue("resource");
                    if (string.IsNullOrEmpty(body) || string.IsNullOrEmpty(resource)
                        || !int.TryParse(a.GetValue("steps"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bodySteps) || bodySteps <= 0)
                    {
                        bad.Add(kind + " " + (body ?? "?") + " " + (resource ?? "?"));
                        continue;
                    }
                    bodyVeins.Add(new BodyVein { Body = body, Resource = resource, Steps = bodySteps, From = from });
                    if (kind == "ATMOSPHERE") air++; else regolith++;
                }
            }
            if (bad.Count > 0)
                Debug.LogError($"[Homestead] {NodeName}: not read — {string.Join(", ", bad.ToArray())}");
            Debug.Log($"[Homestead] units of the economy model: {steps.Count} resources, {veins.Count} veins, {air} veins of air, " +
                      $"{regolith} veins of regolith");
            return new StepTable(steps, veins, bodyVeins, bad);
        }

        static bool TryNumber(ConfigNode node, string key, out double value)
        {
            return double.TryParse(node.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>ВЭ3: the player's name of a vein whose resource name would mislead — LqdHe3Vein is all the gases of the regolith
        /// (He-3, He-4, H2, water, CO2, methane, nitrogen), He-3 the least of them: «Газы реголита» / «Regolith volatiles»
        /// (Localization: #LOC_Homestead_VEIN_&lt;resource&gt;). Null — the vein has no such name (the windows show it as before).
        /// The name in the code, configs, saves and the model stays LqdHe3Vein.</summary>
        public static string VeinTitle(string resourceName)
        {
            if (resourceName == null || !resourceName.EndsWith(Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX))
                return null;
            var resource = resourceName.Substring(0, resourceName.Length - Homestead_DepotModule.HARVESTABLE_RESOURCE_SUFFIX.Length);
            return KSP.Localization.Localizer.TryGetStringByTag("#LOC_Homestead_VEIN_" + resource, out var title) ? title : null;
        }

        /// <summary>Kg for the player, in tonnes: «15 т», «0,25 т» (ru) — as many decimals as needed, three at most.</summary>
        public static string Tonnes(double kg)
        {
            var t = kg / 1000d;
            var decimals = 0;
            while (decimals < 3 && Math.Abs(t * Math.Pow(10, decimals) - Math.Round(t * Math.Pow(10, decimals))) > 1e-9)
                decimals++;
            var ru = KSP.Localization.Localizer.CurrentLanguage != null && KSP.Localization.Localizer.CurrentLanguage.StartsWith("ru");
            return KSP.Localization.Localizer.Format("#LOC_Homestead_UNITS_TONNES", UI.Core.NumberFormat.Number(t, decimals, ru));
        }
    }
}
