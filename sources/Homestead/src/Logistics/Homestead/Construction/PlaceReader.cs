using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// A slot's snapshot (a PART node of ModuleInventoryPart's STOREDPART, at any depth) read into <see cref="PlaceFacts"/> — what
    /// the warehouse checks (ECONOMY_draft.txt 24.4, Р30–Р32, Р37): the full mass of one piece, science inside, a resource that
    /// decays by itself, an «advanced» module inside.
    /// </summary>
    internal static class PlaceReader
    {
        /// <summary>Modules of tanks that keep a resource only cold or powered, or in which it decays (Р31 б): the cryogenic tanks
        /// of CryoTanks and SystemHeat (BOILOFFCONFIG), the cryostats of KSPIE / IFS, the radioactive decay of KSPIE, KSPIE's
        /// antimatter traps.</summary>
        static readonly string[] BoiloffTanks = { "ModuleCryoTank", "ModuleSystemHeatCryoTank" };
        static readonly string[] Cryostats = { "ModuleStorageCryostat", "FNModuleCryostat" };
        static readonly string[] Decays = { "ModuleElementRadioactiveDecay", "FNRadioactiveDecay" };
        static readonly string[] Traps = { "AntimatterStorageTank" };

        /// <summary>A cryostat's resource counts as cryogenic below this boiling point, K (0 °C): KSPIE puts cryostats on tanks of
        /// water, hydrazine, kerosene, HTP too, with boiling points far above any ground's day — they keep those without power.</summary>
        const double CryogenicK = 273.15;

        /// <summary>Resources some part surely keeps by such a module in this build: missing from every part — a mod renamed its
        /// modules or fields, and the check would take what boils off (a warning once).</summary>
        static readonly string[] Anchors = { "LqdHydrogen", "Antimatter" };

        static readonly Dictionary<string, HashSet<string>> _byPart = new Dictionary<string, HashSet<string>>();
        static bool _anchorsChecked;

        /// <summary>
        /// The resources that boil off, decay or need power in the part <paramref name="partName"/> itself (Р31 б), from its config
        /// (the modules of the part, not a list over the whole game: one part's cryostat with a wrong boiling point — KSPIE's
        /// ArcjetInlineRcs gives HTP 150 K — must not mark the resource in every tank): a cryogenic tank's fuel with a boil-off
        /// rate above 0; a cryostat's resource that boils off by the hour or boils below 0 °C; a decaying resource (not KSPIE's
        /// power buffers that «decay» into waste heat); antimatter. A part without such modules keeps its resources as they are
        /// in the game too.
        /// </summary>
        public static HashSet<string> DecayingIn(string partName)
        {
            CheckAnchors();
            if (string.IsNullOrEmpty(partName)) return new HashSet<string>();
            if (_byPart.TryGetValue(partName, out var set)) return set;
            set = new HashSet<string>();
            try
            {
                var config = PartLoader.getPartInfoByName(partName)?.partConfig;
                if (config != null)
                    foreach (var m in config.GetNodes("MODULE"))
                        Collect(m, set);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] warehouse: the config of {partName} could not be read for decaying resources — the warehouse takes its resources: {e}");
            }
            return _byPart[partName] = set;
        }

        /// <summary>Once: the anchors are kept by some part's module (else a warning: a mod changed its modules).</summary>
        static void CheckAnchors()
        {
            if (_anchorsChecked) return;
            _anchorsChecked = true;
            try
            {
                var all = new HashSet<string>();
                foreach (var ap in PartLoader.LoadedPartsList ?? new List<AvailablePart>())
                    if (ap?.partConfig != null)
                        foreach (var m in ap.partConfig.GetNodes("MODULE"))
                            Collect(m, all);
                var missing = Anchors.Where(a => !all.Contains(a)).ToList();
                if (missing.Count > 0)
                    Debug.LogWarning($"[Homestead] warehouse: no part keeps {string.Join(", ", missing)} by a cryogenic, decay or antimatter module — " +
                                     $"a mod renamed its modules? The warehouse would take them. Kept by some part: {string.Join(", ", all.OrderBy(x => x, StringComparer.Ordinal))}");
                else
                    Debug.Log($"[Homestead] warehouse: resources some part boils off, decays or keeps by power: {string.Join(", ", all.OrderBy(x => x, StringComparer.Ordinal))}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] warehouse: the parts' configs could not be looked through for decaying resources: {e}");
            }
        }

        static void Collect(ConfigNode m, HashSet<string> set)
        {
            // a module renamed by a patch may keep its old «name» too (FNRadioactiveDecay): every name of the node counts
            var names = m.GetValues("name");
            if (names.Any(n => Array.IndexOf(BoiloffTanks, n) >= 0))
                foreach (var b in m.GetNodes("BOILOFFCONFIG"))
                {
                    string fuel = b.GetValue("FuelName");
                    if (!string.IsNullOrEmpty(fuel) && Num(b, "BoiloffRate", 0) > 0) set.Add(fuel);
                }
            string res = m.GetValue("resourceName");
            if (string.IsNullOrEmpty(res)) return;
            if (names.Any(n => Array.IndexOf(Cryostats, n) >= 0)
                && (Num(m, "boiloffPercentPerHour", 0) > 0 || Num(m, "boilOffTemp", double.MaxValue) < CryogenicK))
                set.Add(res);
            else if (names.Any(n => Array.IndexOf(Decays, n) >= 0) && m.GetValue("decayProduct") != "WasteHeat")
                set.Add(res);
            else if (names.Any(n => Array.IndexOf(Traps, n) >= 0))
                set.Add(res);
        }

        /// <summary>The place a slot holds: <paramref name="part"/> — its snapshot (a PART node), <paramref name="quantity"/> — its
        /// stack.</summary>
        public static PlaceFacts Read(ConfigNode part, int quantity)
        {
            var item = FrameCargo.FromNode(part, 1, false);
            var facts = new PlaceFacts { Title = item.Name, PieceT = FrameRules.WeightT(item), Quantity = Math.Max(1, quantity) };
            facts.Advanced = AdvancedModule(part);
            facts.AdvancedIsPlace = facts.Advanced != null;
            Walk(part, facts);
            return facts;
        }

        /// <summary>The part and the items stored in it, at any depth: science, decaying resources, advanced modules.</summary>
        static void Walk(ConfigNode part, PlaceFacts facts)
        {
            if (facts.Advanced == null) facts.Advanced = AdvancedModule(part);
            if (!facts.HasModule) facts.HasModule = facts.Advanced != null || IsColonyModule(part);
            if (facts.Decaying == null)
                foreach (var r in part.GetNodes("RESOURCE"))
                {
                    string name = r.GetValue("name");
                    if (!string.IsNullOrEmpty(name) && Num(r, "amount", 0) > 0 && DecayingIn(part.GetValue("name")).Contains(name))
                    {
                        facts.Decaying = name;
                        break;
                    }
                }
            foreach (var m in part.GetNodes("MODULE"))
            {
                if (!facts.Science && HasScience(m)) facts.Science = true;
                var stored = m.GetValue("name") == "ModuleInventoryPart" ? m.GetNode("STOREDPARTS") : null;
                if (stored == null) continue;
                foreach (var sp in stored.GetNodes("STOREDPART"))
                {
                    var pn = sp.GetNode("PART");
                    if (pn != null) Walk(pn, facts);
                }
            }
        }

        /// <summary>A stock ScienceData node anywhere in a module's node (experiments and science containers keep their data so; a
        /// container's items are walked as parts). Kerbalism keeps its drives' files out of the part — by flightId in its vessel
        /// data (VesselData.parts), only for the parts of a vessel: an item in an inventory has none (seen in the game); a part
        /// taken whole is asked there (WholeParts, 7-1б-3).</summary>
        static bool HasScience(ConfigNode n)
        {
            if (n.HasNode("ScienceData")) return true;
            foreach (ConfigNode c in n.nodes)
                if (c.name != "STOREDPARTS" && HasScience(c)) return true;
            return false;
        }

        /// <summary>The title of the part if it is a module of a colony of no camp type (Р37: an «advanced» module — the model's
        /// list of what deploys at once is the camp, construction_r3.py camp_type), else null. The depot (always deployable, Р3)
        /// and a module without a recipe key (the route connector and transporter) are no such modules. The camp rules unread —
        /// every module of a colony counts as advanced (a lock must not open by a broken config; KSP.log says why).</summary>
        static string AdvancedModule(ConfigNode part)
        {
            string name = part.GetValue("name");
            var info = string.IsNullOrEmpty(name) ? null : PartLoader.getPartInfoByName(name);
            var prefab = info?.partPrefab;
            var module = prefab?.FindModuleImplementing<Homestead_AbstractPartModule>();
            if (module == null || module is Homestead_DepotModule) return null;
            string key = module.RecipeKey;
            var changer = part.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == nameof(Homestead_RecipeOptionController));
            var title = info.title;
            // a snapshot without the changer (the part had one recipe when it was saved: the Science Module before 0.9.1) — recipe 0
            if (prefab.Modules.GetModule<Homestead_RecipeOptionController>() != null)
            {
                var options = prefab.FindModulesImplementing<Homestead_RecipeOption>();
                int i = 0;
                changer?.TryGetValue(Homestead_RecipeOptionController.SelectedRecipeField, ref i);
                i = Homestead_RecipeOptionController.ResolveRecipe(options, i, changer?.GetValue(Homestead_RecipeOptionController.SelectedRecipeKeyField));
                if (i >= 0 && i < options.Count)
                {
                    key = options[i].RecipeKey;
                    if (!string.IsNullOrEmpty(options[i].DisplayName)) title = $"{info.title} ({options[i].DisplayName})";
                }
            }
            if (string.IsNullOrEmpty(key)) return null;
            var rules = CampSites.Rules;
            return rules == null || !rules.IsCamp(key) ? title : null;
        }

        /// <summary>The part is a module of a colony of any type — a camp's too (not the depot, not a module without a recipe key:
        /// the route connector and transporter), as <see cref="AdvancedModule"/> takes it before the camp's rules.</summary>
        static bool IsColonyModule(ConfigNode part)
        {
            string name = part.GetValue("name");
            var prefab = string.IsNullOrEmpty(name) ? null : PartLoader.getPartInfoByName(name)?.partPrefab;
            var module = prefab?.FindModuleImplementing<Homestead_AbstractPartModule>();
            return module != null && !(module is Homestead_DepotModule) &&
                   (!string.IsNullOrEmpty(module.RecipeKey) || prefab.Modules.GetModule<Homestead_RecipeOptionController>() != null);
        }

        static double Num(ConfigNode n, string key, double fallback)
        {
            string v = n?.GetValue(key);
            return v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;
        }
    }
}
