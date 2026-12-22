using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The frames of a ship as the game holds them, read into <see cref="FrameItem"/>s (todo/departments-tz.md, D-9): a craft
    /// (the list's ship, its rollout), the editor's parts (the queueing, Ф-11) and the items of an inventory (a stored part is
    /// a snapshot node: STOREDPARTS / STOREDPART / PART, at any depth). The game's own inventory checks its frames' volume and
    /// mass by the prefabs of the items it takes (and not at all when items move in flight): the real limit is this one, at
    /// every door where a ship with frames goes on — <see cref="Test"/> among the pre-flight tests.
    /// </summary>
    internal static class FrameCargo
    {
        const string FrameModule = nameof(Homestead_ModuleFrame);
        const string Inventory = "ModuleInventoryPart";
        const string RecipeChanger = nameof(Homestead_RecipeOptionController);
        const int Lines = 6;

        /// <summary>Why the frames of a craft may not go (one line a frame, at most <see cref="Lines"/>), or null.</summary>
        public static string OfCraft(ConfigNode craft)
        {
            if (craft == null) return null;
            try
            {
                return Text(FrameRules.Overloads(craft.GetNodes("PART").Select(n => FromNode(n, 1, true))));
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] frames: the frames of the craft «{craft.GetValue("ship")}» could not be read — it goes " +
                               $"unchecked: {e}");
                return null;
            }
        }

        /// <summary>The same for the parts of a ship in the editor or in flight.</summary>
        public static string OfParts(IEnumerable<Part> parts)
        {
            if (parts == null) return null;
            try
            {
                return Text(FrameRules.Overloads(parts.Select(FromPart)));
            }
            catch (Exception e)
            {
                var first = parts.FirstOrDefault(p => p != null);
                string ship = first?.vessel != null ? first.vessel.vesselName : first?.ship?.shipName;
                Debug.LogError($"[Homestead] frames: the frames of the ship «{ship}» could not be read — it goes unchecked: {e}");
                return null;
            }
        }

        /// <summary>A part of a vessel or of the editor: its frame and what its inventory holds.</summary>
        public static FrameItem FromPart(Part p)
        {
            if (p == null) return null;
            var item = new FrameItem { Name = p.partInfo?.title ?? p.name };
            var frame = p.Modules.GetModule<Homestead_ModuleFrame>();
            if (frame != null)
            {
                item.IsFrame = true;
                item.LimitT = frame.limitT;
                item.OwnT = frame.tareT;
            }
            var inv = p.Modules.GetModule<ModuleInventoryPart>();
            if (inv?.storedParts != null)
                foreach (var sp in inv.storedParts.Values)
                {
                    if (sp?.snapshot == null) continue;
                    var node = new ConfigNode("PART");
                    sp.snapshot.Save(node);
                    item.Items.Add(FromNode(node, sp.quantity, false));
                }
            return item;
        }

        /// <summary>A PART node: a part of a craft (<paramref name="craftPart"/>: its name is «part = name_id», its own mass is not
        /// counted — only frames and what they hold are) or a stored item's snapshot (name, mass, RESOURCE nodes).</summary>
        public static FrameItem FromNode(ConfigNode n, int quantity, bool craftPart)
        {
            string name = craftPart ? CraftPartName(n.GetValue("part")) : n.GetValue("name");
            var info = string.IsNullOrEmpty(name) ? null : PartLoader.getPartInfoByName(name);
            var item = new FrameItem { Name = info?.title ?? name ?? "?", Quantity = Math.Max(1, quantity) };
            if (!craftPart && LineKits.IsKit(n)) item.Name = LineKits.Title(n, item.Name);
            if (!craftPart && Halves.IsHalf(n)) item.Name = KSP.Localization.Localizer.Format("#LOC_Homestead_Half_Title", item.Name);
            ConfigNode frame = null, inventory = null, changer = null;
            foreach (var m in n.GetNodes("MODULE"))
            {
                string mn = m.GetValue("name");
                if (mn == FrameModule) frame = m;
                else if (mn == Inventory) inventory = m;
                else if (mn == RecipeChanger) changer = m;
            }
            if (frame != null || info?.partPrefab?.Modules.GetModule<Homestead_ModuleFrame>() != null)
            {
                item.IsFrame = true;
                // the step saved with the frame; a saved frame without it (a renamed field) gets 0 — refused with a line in the
                // log, not passed at the top step's limit of the prefab
                item.LimitT = Saved(frame, "limitT", name);
                item.OwnT = Saved(frame, "tareT", name);
            }
            else if (!craftPart)
                item.OwnT = OwnMass(n, info, changer);
            var stored = inventory?.GetNode("STOREDPARTS");
            if (stored != null)
                foreach (var sp in stored.GetNodes("STOREDPART"))
                {
                    var pn = sp.GetNode("PART");
                    if (pn == null) continue;
                    int q = 1;
                    sp.TryGetValue("quantity", ref q);
                    item.Items.Add(FromNode(pn, q, false));
                }
            return item;
        }

        /// <summary>A stored item's own mass, t (D-9): a module of a colony — its recipe's (А2, the recipe its snapshot saved);
        /// any other — the snapshot's mass (with its modules' and a container's items, as the game saves it) and resources.</summary>
        static double OwnMass(ConfigNode n, AvailablePart info, ConfigNode changer)
        {
            var prefab = info?.partPrefab;
            if (prefab != null && changer != null && prefab.Modules.GetModule<Homestead_RecipeOptionController>() != null)
            {
                var options = prefab.FindModulesImplementing<Homestead_RecipeOption>();
                int i = 0;
                changer.TryGetValue(Homestead_RecipeOptionController.SelectedRecipeField, ref i);
                i = Homestead_RecipeOptionController.ResolveRecipe(options, i, changer.GetValue(Homestead_RecipeOptionController.SelectedRecipeKeyField));
                // 7.5: a half of a solar station taken down weighs half of it
                if (i < options.Count && options[i].ModuleMass > 0) return options[i].ModuleMass * (Halves.IsHalf(n) ? 0.5 : 1);
            }
            double t = Num(n, "mass", prefab?.mass ?? 0);
            foreach (var r in n.GetNodes("RESOURCE"))
            {
                var def = PartResourceLibrary.Instance?.GetDefinition(r.GetValue("name"));
                if (def != null) t += Num(r, "amount", 0) * def.density;
            }
            return t;
        }

        /// <summary>A field of the frame's saved module; missing or unreadable — 0 and a warning (the refusal shows the 0).</summary>
        static double Saved(ConfigNode frame, string key, string part)
        {
            double v = Num(frame, key, double.NaN);
            if (!double.IsNaN(v)) return v;
            // the warehouse tab and the parcels window read a place twice a second: said once a part and field
            if (_savedSaid.Add(part + "|" + key))
                Debug.LogWarning($"[Homestead] frames: {part}: no {key} saved with the frame ({nameof(Homestead_ModuleFrame)}) — taken as 0 (logged once)");
            return 0;
        }

        static readonly System.Collections.Generic.HashSet<string> _savedSaid = new System.Collections.Generic.HashSet<string>();

        static double Num(ConfigNode n, string key, double fallback)
        {
            string v = n?.GetValue(key);
            return v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;
        }

        /// <summary>«Homestead.ModuleFrame.250_4290012345» -> «Homestead.ModuleFrame.250» (a craft's part = name_cid; the game's part
        /// names have «.» for the config's «_»).</summary>
        static string CraftPartName(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            int i = value.LastIndexOf('_');
            return i > 0 && value.Substring(i + 1).All(char.IsDigit) ? value.Substring(0, i) : value;
        }

        static string Text(List<FrameOverload> over)
        {
            if (over.Count == 0) return null;
            var lines = over.Take(Lines).Select(o =>
            {
                // an overload under 5 kg rounds to the limit: then to the kilogram, so the two numbers differ
                bool close = Math.Round(o.LoadT, 2) == Math.Round(o.LimitT, 2);
                return Localizer.Format("#LOC_Homestead_Frame_OverLine", o.Name, close ? Kg(o.LoadT) : Tonnes(o.LoadT),
                    close ? Kg(o.LimitT) : Tonnes(o.LimitT));
            }).ToList();
            if (over.Count > Lines) lines.Add(Localizer.Format("#LOC_Homestead_Frame_OverMore", over.Count - Lines));
            return string.Join("\n", lines);
        }

        /// <summary>Tonnes to 0,01 t, as the frame's window shows them.</summary>
        public static string Tonnes(double t) => Colonies.Units.Tonnes(Math.Round(t * 100) * 10);

        static string Kg(double t) => Colonies.Units.Tonnes(Math.Round(t * 1000));

        /// <summary>The frames as one of the game's pre-flight tests: an overloaded frame may not be passed.</summary>
        public static PreFlightTests.IPreFlightTest Test(string overloaded) => new FramesTest(overloaded);

        sealed class FramesTest : PreFlightTests.IPreFlightTest
        {
            readonly string overloaded;
            public FramesTest(string overloaded) => this.overloaded = overloaded;
            public bool Test() => overloaded == null;
            public string GetWarningTitle() => Localizer.Format("#LOC_Homestead_Frame_OverTitle");
            public string GetWarningDescription() => Localizer.Format("#LOC_Homestead_Frame_OverText", overloaded ?? "");
            public string GetProceedOption() => null;
            public string GetAbortOption() => Localizer.Format("#LOC_Homestead_Ships_AskClose");
        }
    }
}
