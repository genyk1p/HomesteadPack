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
    /// П4 (todo/pieces-tz.md; rules_pieces.txt ПК7, ПК8): the K of a place on a warehouse — its heaviest piece and whose it is —
    /// counted when the warehouse takes the place (ConstructionScenario.Add) and whenever its snapshot changes («вложить вещь»,
    /// «вынуть вещь», «Упаковать» into a container place — ContainerPlaces.Add / Remove), and on every load of the save (the list
    /// and the game's parts may have changed since). Kept with the place for the warehouse's window and written with it
    /// (piece_t, piece_of, piece_recipe, piece_no_record); a parcel (П6) counts K anew from the snapshot and the list of the
    /// moment it goes (ПК8: the list may change with the mod).
    /// </summary>
    internal static class PlacePieces
    {
        /// <summary>Resources not in the game's library, parts and pairs without a record — said once a session.</summary>
        static readonly HashSet<string> said = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>K of the place into <see cref="Place.PieceT"/>, <see cref="Place.PieceOf"/>, <see cref="Place.PieceRecipe"/>.
        /// No list (П1) or a snapshot that does not read — NaN and null (the window says «not counted»; KSP.log why).</summary>
        public static void Count(Place place)
        {
            if (place == null) return;
            place.PieceT = double.NaN;
            place.PieceOf = place.PieceRecipe = null;
            place.PieceNoRecord = false;
            var table = PieceList.Table;
            if (table == null || place.Part == null) return;   // PieceList said why
            try
            {
                var k = PieceRules.OfPlace(FromNode(place.Part, 1), table);
                place.PieceT = k.T;
                place.PieceOf = k.Of;
                place.PieceRecipe = k.Recipe;
                place.PieceNoRecord = k.NoRecord;
                SayMissing(k, $"place {place.Id} on {place.Body}:{place.Biome}");
            }
            catch (Exception e)
            {
                // the place's node, part and reason: a save loaded later numbers its places from 1 again
                if (said.Add($"place {place.Id} {place.Body}:{place.Biome} {place.PartName} {e.Message}"))
                    Debug.LogError($"[Homestead] pieces: the piece of place {place.Id} ({place.PartName}) on {place.Body}:{place.Biome} " +
                                   $"not counted — the window says so: {e}");
            }
        }

        static void SayMissing(PlacePiece k, string where)
        {
            foreach (var m in k.Missing)
                if (said.Add("record " + m))
                    Debug.LogWarning($"[Homestead] pieces: no record of {m} in the list of pieces — whole with all it holds (ТК10; {where})");
        }

        /// <summary>K of a snapshot that is no place (П8: a module attached to a vessel, packed by its piece), t; NaN — not counted
        /// (no list of pieces, a snapshot that does not read — KSP.log says why): the caller lifts it whole.</summary>
        public static double PieceOf(ConfigNode part, string what)
        {
            var table = PieceList.Table;
            if (table == null || part == null) return double.NaN;
            try
            {
                var k = PieceRules.OfPlace(FromNode(part, 1), table);
                SayMissing(k, what);
                return k.T;
            }
            catch (Exception e)
            {
                if (said.Add($"piece {what} {part.GetValue("name")} {e.Message}"))
                    Debug.LogError($"[Homestead] pieces: the piece of {part.GetValue("name")} ({what}) not counted — it lifts whole: {e}");
                return double.NaN;
            }
        }

        /// <summary>A snapshot (a PART node as ModuleInventoryPart's STOREDPART keeps it) and the items of its inventories.</summary>
        public static PieceItem FromNode(ConfigNode part, int quantity)
        {
            string name = part.GetValue("name");
            var info = string.IsNullOrEmpty(name) ? null : PartLoader.getPartInfoByName(name);
            var item = new PieceItem { Name = name, Quantity = Math.Max(1, quantity) };
            item.RecipeKey = Recipe(part, info, out var option);
            double held = 0;
            foreach (var m in part.GetNodes("MODULE"))
            {
                var stored = m.GetValue("name") == "ModuleInventoryPart" ? m.GetNode("STOREDPARTS") : null;
                if (stored == null) continue;
                foreach (var sp in stored.GetNodes("STOREDPART"))
                {
                    var pn = sp.GetNode("PART");
                    if (pn == null) continue;
                    int q = 1;
                    sp.TryGetValue("quantity", ref q);
                    q = Math.Max(1, q);
                    item.Items.Add(FromNode(pn, q));
                    held += (Num(pn, "mass", 0) + ResourceMass(pn)) * q;
                }
            }
            // А2: a module of a colony weighs its recipe; any other part — its snapshot's mass, which holds what its inventory stores
            // (ModuleInventoryPart.GetModuleMass: each item's mass and resources × its stack)
            if (Halves.IsHalf(part)) item.Share = 0.5;
            item.DryT = option != null && option.ModuleMass > 0 ? option.ModuleMass * item.Share
                : Math.Max(0, Num(part, "mass", info?.partPrefab?.mass ?? 0) - held);
            foreach (var r in part.GetNodes("RESOURCE"))
            {
                string res = r.GetValue("name");
                double amount = Num(r, "amount", 0);
                if (string.IsNullOrEmpty(res) || !(amount > 1e-6)) continue;
                var def = PartResourceLibrary.Instance?.GetDefinition(res);
                if (def == null)
                {
                    // П4: a resource the library has not counts as not transferable; its mass is unknown
                    item.Locked = true;
                    if (said.Add("resource " + res))
                        Debug.LogWarning($"[Homestead] pieces: resource {res} of {name} is not in the game's library — the part counts whole, its mass unknown");
                    continue;
                }
                double mass = amount * def.density;
                item.ResourcesT += mass;
                // ПК4 counts the ones with mass: KSPIE's Megajoules and WasteHeat (NONE, no density) are not cargo
                if (def.resourceTransferMode == ResourceTransferMode.NONE && def.density > 0)
                {
                    item.LockedT += mass;
                    item.Locked = true;
                }
            }
            return item;
        }

        /// <summary>The recipe of a module of a colony as its snapshot saved it (П4: by its key, the index only when no key was
        /// saved); a module without a recipe changer — its converter's one recipe; null — not a module.</summary>
        static string Recipe(ConfigNode part, AvailablePart info, out Homestead_RecipeOption option)
        {
            option = null;
            var prefab = info?.partPrefab;
            var module = prefab?.FindModuleImplementing<Homestead_AbstractPartModule>();
            if (module == null) return null;
            string key = module.RecipeKey;
            var changer = part.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == nameof(Homestead_RecipeOptionController));
            if (prefab.Modules.GetModule<Homestead_RecipeOptionController>() != null)
            {
                var options = prefab.FindModulesImplementing<Homestead_RecipeOption>();
                int i = 0;
                changer?.TryGetValue(Homestead_RecipeOptionController.SelectedRecipeField, ref i);
                i = Homestead_RecipeOptionController.ResolveRecipe(options, i, changer?.GetValue(Homestead_RecipeOptionController.SelectedRecipeKeyField));
                if (i >= 0 && i < options.Count)
                {
                    option = options[i];
                    key = option.RecipeKey;
                }
            }
            return string.IsNullOrEmpty(key) ? null : key;
        }

        static double ResourceMass(ConfigNode part)
        {
            double t = 0;
            foreach (var r in part.GetNodes("RESOURCE"))
            {
                var def = PartResourceLibrary.Instance?.GetDefinition(r.GetValue("name"));
                if (def != null) t += Num(r, "amount", 0) * def.density;
            }
            return t;
        }

        static double Num(ConfigNode n, string key, double fallback)
        {
            string v = n?.GetValue(key);
            return v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;
        }

        // ---------------------------------------------------------------- the warehouse's window (ПК18 б)

        static List<KeyValuePair<double, string>> _containers;

        /// <summary>The containers of routes (Homestead_CargoModule, Payload in kg) a player can build: their payload, t, and title —
        /// the smallest first, a box before a round one of the same payload (by the part's name). Read once a session.</summary>
        static List<KeyValuePair<double, string>> Containers()
        {
            if (_containers != null) return _containers;
            var list = new List<KeyValuePair<double, string>>();
            try
            {
                foreach (var ap in (PartLoader.LoadedPartsList ?? new List<AvailablePart>()).OrderBy(a => a.name, StringComparer.Ordinal))
                {
                    if (ap?.partPrefab == null || ap.TechHidden) continue;
                    var cargo = ap.partPrefab.FindModuleImplementing<Homestead_CargoModule>();
                    if (cargo != null && cargo.Payload > 0) list.Add(new KeyValuePair<double, string>(cargo.Payload / 1000.0, ap.title));
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] pieces: the containers of routes not read — the warehouse names none: {e}");
            }
            return _containers = list.OrderBy(c => c.Key).ToList();
        }

        /// <summary>The row of container sizes (ПК9, ТК6): the payloads of the route containers, t, the smallest first (a box and a
        /// round one of a size — once).</summary>
        internal static List<double> ContainerRow() => Containers().Select(c => c.Key).Distinct().ToList();

        /// <summary>The lines of a place in the warehouse's window: K and whose it is, then (on a line of its own) the smallest
        /// container that takes it (ПК18 б); not counted — why, one line.</summary>
        public static string Line(Place place)
        {
            if (place == null) return null;
            try
            {
                return Lines(place);
            }
            catch (Exception e)
            {
                // only an information line: the place's row and its buttons stay
                if (said.Add($"line {place.Id} {place.Body}:{place.Biome} {place.PartName} {e.Message}"))
                    Debug.LogError($"[Homestead] pieces: the line of the piece of place {place.Id} ({place.PartName}) on {place.Body}:{place.Biome} " +
                                   $"not made — the window says «not counted»: {e}");
                return Localizer.Format("#LOC_Homestead_Store_PieceFailed");
            }
        }

        static string Lines(Place place)
        {
            if (double.IsNaN(place.PieceT))
                return Localizer.Format(PieceList.Table == null ? "#LOC_Homestead_Store_PieceNoList" : "#LOC_Homestead_Store_PieceFailed");
            string whose = Whose(place.PieceOf, place.PieceRecipe);
            if (place.PieceNoRecord) whose = Localizer.Format("#LOC_Homestead_Store_PieceNoRecord", whose);
            var boxes = Containers();
            double box = PieceRules.SmallestContainer(place.PieceT, boxes.Select(c => c.Key));
            string where = double.IsNaN(box)
                ? boxes.Count == 0 ? Localizer.Format("#LOC_Homestead_Store_PieceNoBoxes")
                    : Localizer.Format("#LOC_Homestead_Store_PieceNoBox", Tonnes(boxes[boxes.Count - 1].Key))
                : Localizer.Format("#LOC_Homestead_Store_PieceBox", boxes.First(c => c.Key == box).Value, Tonnes(box));
            return Localizer.Format("#LOC_Homestead_Store_Piece", Tonnes(place.PieceT), whose) + "\n" + where;
        }

        /// <summary>«Энергомодуль (Солнечная)»: a part's title, a module's with its recipe's name (from the prefab's recipe options:
        /// the window asks twice a second, nothing heavier than a lookup).</summary>
        static string Whose(string part, string recipe)
        {
            if (string.IsNullOrEmpty(part)) return "?";
            var info = PartLoader.getPartInfoByName(part);
            if (info == null) return part;
            if (recipe != null && info.partPrefab != null)
            {
                var option = info.partPrefab.FindModulesImplementing<Homestead_RecipeOption>().FirstOrDefault(o => o.RecipeKey == recipe);
                if (!string.IsNullOrEmpty(option?.DisplayName)) return $"{info.title} ({option.DisplayName})";
            }
            return info.title;
        }

        /// <summary>Tonnes to 0,01 t, a piece lighter than that to the kilogram (a light is not «0 т»).</summary>
        static string Tonnes(double t) => t > 0 && t < 0.01 ? Colonies.Units.Tonnes(Math.Round(t * 1000)) : FrameCargo.Tonnes(t);

        /// <summary>Test (MCP): the piece «Упаковать» would lift for a part of a loaded vessel (its persistentId), from its snapshot
        /// as the pack takes it (П8).</summary>
        public static string McpPartPiece(uint persistentId)
        {
            foreach (var v in FlightGlobals.VesselsLoaded ?? new List<Vessel>())
                foreach (var p in v?.parts ?? new List<Part>())
                    if (p.persistentId == persistentId)
                    {
                        double k = PieceOf(WholeParts.SnapshotOf(p), "MCP");
                        double mass = p.mass + p.GetResourceMass();
                        return $"{p.partInfo?.name} on «{v.vesselName}»: piece {k.ToString("R", CultureInfo.InvariantCulture)} t, mass {mass:0.###} t";
                    }
            return "no loaded part " + persistentId;
        }

        /// <summary>Test (MCP): the K of a place as kept and as counted now.</summary>
        public static string McpPiece(int placeId)
        {
            var place = ConstructionScenario.Find(placeId);
            if (place == null) return "no place " + placeId;
            string kept = $"kept: piece_t={place.PieceT.ToString("R", CultureInfo.InvariantCulture)} of={place.PieceOf} recipe={place.PieceRecipe} noRecord={place.PieceNoRecord}";
            var copy = new Place { Id = place.Id, Body = place.Body, Biome = place.Biome, Part = place.Part };
            Count(copy);
            return $"place {placeId} {place.PartName}: {kept}; now: {copy.PieceT.ToString("R", CultureInfo.InvariantCulture)} of={copy.PieceOf} " +
                   $"recipe={copy.PieceRecipe} noRecord={copy.PieceNoRecord}; line: {Line(place)}";
        }
    }
}
