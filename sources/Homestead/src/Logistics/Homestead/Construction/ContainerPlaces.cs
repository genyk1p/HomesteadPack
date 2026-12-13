using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>An item a container place holds: a STOREDPART of its snapshot's inventory (the first level).</summary>
    internal sealed class InnerItem
    {
        public int SlotIndex;
        public int Quantity = 1;
        public string PartName;
        /// <summary>The STOREDPART's PART — the node inside the place's snapshot (copy it before it goes anywhere).</summary>
        public ConfigNode Part;
        public PlaceFacts Facts;
    }

    /// <summary>
    /// The items of a container on a warehouse (ECONOMY_draft.txt 24.4, Р34; 24.10 Н10; stage 7, portion 7-1б-3): «вынуть вещь» —
    /// into a free slot of the vessel at the node (the weight of the item, Р32) or as a place of its own on the warehouse;
    /// «вложить вещь» — an item of the vessel's inventory into the container (the warehouse's own check of the item, Р30–Р32, Р37,
    /// and the container's room counted the stock way). No brigade. The container's snapshot is changed as the game would have
    /// it: its STOREDPARTS, and its mass and module cost (ModuleInventoryPart's GetModuleMass / GetModuleCost — each item's
    /// snapshot mass and resources, its cost, × its stack), as a stored part's snapshot keeps them.
    /// A container reaches a warehouse only whole, from a vessel (WholeParts, Р29 б): KSP 1.12 keeps no part with an inventory as
    /// cargo (ModuleCargoPart and ModuleInventoryPart are mutually exclusive — the game drops the cargo module as it loads), so
    /// no inventory slot ever holds one, and «Погрузить» refuses a container place (r3 asked where the stock game forbids a
    /// container with items in an inventory, Н10: it is that, for every container; the slot's own refusal is only a held part
    /// with parts attached, UIPartActionInventorySlot.ProcessClickWithHeldPart; InventoryIsEmpty serves KerbalEVA.OnStart). A
    /// stack of containers in one place (×2 and more — only a hand-edited save) is left as it is: an item of one is in every one.
    /// </summary>
    internal static class ContainerPlaces
    {
        const string Inventory = "ModuleInventoryPart";

        static ConfigNode InventoryNode(ConfigNode part) =>
            part?.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == Inventory);

        /// <summary>Whether the place is a container: its part has an inventory.</summary>
        public static bool IsContainer(Place place) =>
            place?.Part != null && (InventoryNode(place.Part) != null
                                    || PartLoader.getPartInfoByName(place.PartName)?.partPrefab?.Modules.GetModule<ModuleInventoryPart>() != null);

        /// <summary>The items of a container place (none for any other), in the order of their slots.</summary>
        public static List<InnerItem> Items(Place place)
        {
            var list = new List<InnerItem>();
            var stored = InventoryNode(place?.Part)?.GetNode("STOREDPARTS");
            if (stored == null) return list;
            foreach (var sp in stored.GetNodes("STOREDPART"))
            {
                var pn = sp.GetNode("PART");
                if (pn == null) continue;
                int slot = -1, q = 1;
                sp.TryGetValue("slotIndex", ref slot);
                sp.TryGetValue("quantity", ref q);
                q = Math.Max(1, q);
                list.Add(new InnerItem { SlotIndex = slot, Quantity = q, PartName = pn.GetValue("name"), Part = pn, Facts = PlaceReader.Read(pn, q) });
            }
            return list.OrderBy(i => i.SlotIndex).ToList();
        }

        static ConfigNode StoredPartAt(ConfigNode container, int slot)
        {
            var stored = InventoryNode(container)?.GetNode("STOREDPARTS");
            return stored?.GetNodes("STOREDPART").FirstOrDefault(sp =>
            {
                int i = -1;
                sp.TryGetValue("slotIndex", ref i);
                return i == slot && sp.HasNode("PART");
            });
        }

        /// <summary>Why the items of the place cannot be touched now (a stack of containers), or null.</summary>
        public static string StackRefusal(Place place) =>
            place.Quantity > 1 ? Localizer.Format("#LOC_Homestead_Store_StackContainer", place.Quantity) : null;

        /// <summary>The place and its item at <paramref name="slot"/> as the tab showed them (<paramref name="expectName"/>,
        /// <paramref name="expectQuantity"/>; null — not asked); null and why when they are gone or changed.</summary>
        static InnerItem Item(int placeId, int slot, string expectName, int expectQuantity, out Place place, out string refusal)
        {
            refusal = null;
            place = ConstructionScenario.Find(placeId);
            if (place == null)
            {
                refusal = Localizer.Format("#LOC_Homestead_Store_SlotGone");
                return null;
            }
            refusal = StackRefusal(place);
            if (refusal != null) return null;
            var item = Items(place).FirstOrDefault(i => i.SlotIndex == slot);
            if (item == null || expectName != null && (item.PartName != expectName || item.Quantity != expectQuantity))
            {
                refusal = Localizer.Format("#LOC_Homestead_Store_SlotGone");
                return null;
            }
            return item;
        }

        static bool OwnFlown(ConfigNode part)
        {
            var m = part.GetNodes("MODULE").FirstOrDefault(x => x.GetValue("name") == nameof(Ships.Homestead_PartRecord));
            bool flown = false;
            m?.TryGetValue("flown", ref flown);
            return flown;
        }

        // ---------------------------------------------------------------- вынуть вещь

        /// <summary>Н10: the item of the container place at <paramref name="slot"/> becomes a place of its own on the same warehouse
        /// (no weight: it does not leave the warehouse). Its «flown» mark — the container's or its own (Н11).</summary>
        public static string TakeOut(int placeId, int slot, string expectName = null, int expectQuantity = 0)
        {
            var item = Item(placeId, slot, expectName, expectQuantity, out var place, out var why);
            if (item == null) return why;
            var copy = item.Part.CreateCopy();
            var added = ConstructionScenario.Add(place.Body, place.Biome, copy, item.Quantity, place.Flown || OwnFlown(copy), place.From);
            if (added == null) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            if (!Remove(place, slot, item.Quantity))
            {
                ConstructionScenario.Remove(added.Id);
                return Localizer.Format("#LOC_Homestead_Store_ActionFailed", item.Facts.Title);
            }
            Debug.Log($"[Homestead] warehouse: {place.Body}:{place.Biome} place {place.Id} ({place.PartName}): slot {slot} {item.PartName} " +
                      $"×{item.Quantity} taken out as place {added.Id} flown={added.Flown}");
            return Localizer.Format("#LOC_Homestead_Store_TakenOut", Title(place), $"{place.Body}:{place.Biome}",
                WarehouseActions.Named(item.Facts.Title, item.Quantity));
        }

        /// <summary>Where the item would go in the vessel at the node: as a place of its own would (WarehouseActions.Target — the
        /// weight of a piece, Р32; a free slot with room; a frame's limit).</summary>
        public static LoadTarget Target(Vessel v, Place place, InnerItem item, WarehouseSite site) =>
            WarehouseActions.Target(v, new Place { Body = place.Body, Biome = place.Biome, Part = item.Part, Quantity = item.Quantity }, site);

        /// <summary>Н10: the item of the container place at <paramref name="slot"/> into a free slot of the active vessel at the
        /// node (Р32: the weight of a piece). What the vessel's slot took leaves the container; a stack over the slot's capacity
        /// leaves the rest in it.</summary>
        public static string Load(int placeId, int slot, string expectName = null, int expectQuantity = 0)
        {
            var item = Item(placeId, slot, expectName, expectQuantity, out var place, out var why);
            if (item == null) return why;
            var v = WarehouseActions.Here(place.Body, place.Biome, out why);
            if (v == null) return why;
            var site = Unloading.Site(v.mainBody, place.Biome, v.GetCrewCount(), false);
            var t = Target(v, place, item, site);
            if (t.Inventory == null)
                return Localizer.Format("#LOC_Homestead_Store_LoadNo", item.Facts.Title, t.Refusal);
            string what = $"{item.PartName} of place {place.Id}";
            int stored = WarehouseActions.Store(v, t, item.Part, item.Quantity, place.Flown || OwnFlown(item.Part), what);
            if (stored == 0)
            {
                Debug.LogError($"[Homestead] warehouse: {what} not loaded — it stays in the container");
                return Localizer.Format("#LOC_Homestead_Store_ActionFailed", item.Facts.Title);
            }
            int moved = Math.Min(stored, item.Quantity);
            if (!Remove(place, slot, moved))
            {
                // the item is in the vessel and still in the container: taken back out of the vessel, else it would be in both
                try
                {
                    t.Inventory.ClearPartAtSlot(t.Slot);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] warehouse: clearing slot {t.Slot} back failed: {e}");
                }
                if (!t.Inventory.IsSlotEmpty(t.Slot))
                {
                    Debug.LogError($"[Homestead] warehouse: {what} could not leave the container, nor the vessel's slot {t.Slot} of " +
                                   $"{t.Inventory.part?.partInfo?.name} — it is in both now (a copy)");
                    return Localizer.Format("#LOC_Homestead_Store_Duplicated", item.Facts.Title);
                }
                Debug.LogError($"[Homestead] warehouse: {what} could not leave the container — taken back from slot {t.Slot}");
                return Localizer.Format("#LOC_Homestead_Store_ActionFailed", item.Facts.Title);
            }
            string holder = t.Inventory.part?.partInfo?.title ?? t.Inventory.part?.name;
            Debug.Log($"[Homestead] warehouse: {what} ×{moved} of {item.Quantity} loaded into slot {t.Slot} of " +
                      $"{t.Inventory.part?.partInfo?.name} on «{v.vesselName}»");
            return moved >= item.Quantity
                ? Localizer.Format("#LOC_Homestead_Store_LoadedFrom", Title(place), holder, WarehouseActions.Named(item.Facts.Title, item.Quantity))
                : Localizer.Format("#LOC_Homestead_Store_LoadedFromPart", Title(place), holder, item.Facts.Title, moved, item.Quantity);
        }

        // ---------------------------------------------------------------- вложить вещь

        /// <summary>Why the container place would not take the item <paramref name="item"/> (a snapshot, its stack
        /// <paramref name="quantity"/>) — no free slot, no volume or mass left (the stock way: the items by their prefabs), a
        /// frame's limit (D-9); null — it takes it, into <paramref name="slot"/>.</summary>
        public static string Room(Place container, ConfigNode item, int quantity, out int slot)
        {
            slot = -1;
            var prefab = PartLoader.getPartInfoByName(container.PartName)?.partPrefab;
            var inv = prefab?.Modules.GetModule<ModuleInventoryPart>();
            if (inv == null) return Localizer.Format("#LOC_Homestead_Store_LoadNoPart", container.PartName);
            var items = Items(container);
            slot = ContainerRules.FreeSlot(inv.InventorySlots, items.Select(i => i.SlotIndex));
            double usedL = 0, usedT = 0;
            foreach (var i in items)
            {
                var ip = PartLoader.getPartInfoByName(i.PartName)?.partPrefab;
                // an item of a removed mod: its volume and mass unknown — the container takes nothing more
                if (ip == null) return Localizer.Format("#LOC_Homestead_Store_LoadNoPart", i.PartName);
                usedL += Math.Max(0, ip.Modules.GetModule<ModuleCargoPart>()?.packedVolume ?? 0) * i.Quantity;
                usedT += (ip.mass + ip.GetResourceMass()) * i.Quantity;
            }
            var itemPrefab = PartLoader.getPartInfoByName(item.GetValue("name"))?.partPrefab;
            if (itemPrefab == null) return Localizer.Format("#LOC_Homestead_Store_LoadNoPart", item.GetValue("name"));
            int q = Math.Max(1, quantity);
            double itemL = Math.Max(0, itemPrefab.Modules.GetModule<ModuleCargoPart>()?.packedVolume ?? 0) * q;
            double itemT = (itemPrefab.mass + itemPrefab.GetResourceMass()) * q;
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            switch (ContainerRules.Room(slot, inv.HasPackedVolumeLimit ? inv.packedVolumeLimit : 0, usedL, itemL,
                                        inv.HasMassLimit ? inv.massLimit : 0, usedT, itemT))
            {
                case RoomVerdict.NoSlot:
                    return Localizer.Format("#LOC_Homestead_Store_RoomSlot", inv.InventorySlots);
                case RoomVerdict.Volume:
                    return Localizer.Format("#LOC_Homestead_Store_RoomVolume", UI.Core.NumberFormat.Number(usedL, 0, ru),
                        UI.Core.NumberFormat.Number(inv.packedVolumeLimit, 0, ru), UI.Core.NumberFormat.Number(itemL, 0, ru));
                case RoomVerdict.Mass:
                    return Localizer.Format("#LOC_Homestead_Store_RoomMass", FrameCargo.Tonnes(usedT), FrameCargo.Tonnes(inv.massLimit),
                        FrameCargo.Tonnes(itemT));
            }
            // a frame — its own limit by the snapshots (the stock limits above are its prefab's, the top step's)
            var held = FrameCargo.FromNode(container.Part, 1, false);
            var add = FrameCargo.FromNode(item, q, false);
            if (held.IsFrame && !FrameRules.Takes(held, add))
                return Localizer.Format("#LOC_Homestead_Store_LoadFrame", held.Name, FrameCargo.Tonnes(FrameRules.LoadT(held)),
                    FrameCargo.Tonnes(held.LimitT), FrameCargo.Tonnes(FrameRules.WeightT(add) * q));
            return null;
        }

        /// <summary>
        /// Н10: the item in slot <paramref name="slot"/> of the inventory of <paramref name="part"/> (the active vessel at the
        /// node) into the container place <paramref name="placeId"/>: the warehouse's own check of the item (as «Выгрузить»,
        /// Р30–Р32, Р37) and the container's room. The container takes it first, then the vessel's slot is cleared; the slot's
        /// real state decides — still holding it, the container gives it back. <paramref name="expectPart"/>,
        /// <paramref name="expectQuantity"/> — what the tab showed in the slot.
        /// </summary>
        public static string PutIn(int placeId, Part part, int slot, string expectPart = null, int expectQuantity = 0)
        {
            var place = ConstructionScenario.Find(placeId);
            if (place == null) return Localizer.Format("#LOC_Homestead_Store_SlotGone");
            var stack = StackRefusal(place);
            if (stack != null) return stack;
            var v = WarehouseActions.Here(place.Body, place.Biome, out var why);
            if (v == null || part == null || part.vessel != v) return why ?? Localizer.Format("#LOC_Homestead_Store_NotHere");
            var plan = Unloading.Plan(v.parts, v.GetCrewCount(), v.mainBody, place.Biome, v.vesselName);
            var s = plan.Slots.FirstOrDefault(x => x.PartRef == part && x.SlotIndex == slot);
            if (s == null)
                return plan.Unread ? Localizer.Format("#LOC_Homestead_Store_TabUnread") : Localizer.Format("#LOC_Homestead_Store_SlotGone");
            if (expectPart != null && (s.Snapshot.GetValue("name") != expectPart || s.Quantity != expectQuantity))
                return Localizer.Format("#LOC_Homestead_Store_SlotGone");
            string why2 = PutRefusal(place, s, plan);
            if (why2 != null) return Localizer.Format("#LOC_Homestead_Store_PutNo", Title(place), s.Facts.Title, why2);
            var inv = part.Modules.GetModule<ModuleInventoryPart>();
            var live = inv?.storedParts != null && inv.storedParts.ContainsKey(slot) ? inv.storedParts[slot] : null;
            if (live == null) return Localizer.Format("#LOC_Homestead_Store_SlotGone");
            string room = Room(place, s.Snapshot, s.Quantity, out int into);
            if (room != null || into < 0)
                return Localizer.Format("#LOC_Homestead_Store_PutNo", Title(place), s.Facts.Title, room ?? "");
            var node = s.Snapshot.CreateCopy();
            if (plan.Flown || s.OwnFlown) WarehouseActions.MarkFlown(node);
            if (!Add(place, into, node, s.Quantity, live.stackCapacity, live.variantName))
                return Localizer.Format("#LOC_Homestead_Store_ActionFailed", s.Facts.Title);
            try
            {
                inv.ClearPartAtSlot(slot);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] warehouse: clearing slot {slot} of {part.partInfo?.name} on «{v.vesselName}» failed: {e}");
            }
            if (!inv.IsSlotEmpty(slot))
            {
                // the item stays in the vessel: out of the container again (else it would be in both)
                if (!Remove(place, into, s.Quantity))
                {
                    Debug.LogError($"[Homestead] warehouse: slot {slot} of {part.partInfo?.name} on «{v.vesselName}» still holds " +
                                   $"{s.Facts.Title}, and place {place.Id} could not give it back — it is in both now (a copy)");
                    return Localizer.Format("#LOC_Homestead_Store_Duplicated", s.Facts.Title);
                }
                Debug.LogError($"[Homestead] warehouse: slot {slot} of {part.partInfo?.name} on «{v.vesselName}» still holds {s.Facts.Title} — not put in");
                return Localizer.Format("#LOC_Homestead_Store_ActionFailed", s.Facts.Title);
            }
            Debug.Log($"[Homestead] warehouse: {place.Body}:{place.Biome} place {place.Id} ({place.PartName}): +slot {into} " +
                      $"{s.Snapshot.GetValue("name")} ×{s.Quantity} from slot {slot} of {part.partInfo?.name} on «{v.vesselName}»");
            return Localizer.Format("#LOC_Homestead_Store_PutDone", Title(place), $"{place.Body}:{place.Biome}",
                WarehouseActions.Named(s.Facts.Title, s.Quantity));
        }

        /// <summary>Why the vessel's slot <paramref name="s"/> may not go into the container place: the warehouse's own verdict of
        /// the item (it moves from the vessel to the warehouse), then the container's room; null — it may.</summary>
        public static string PutRefusal(Place container, UnloadSlot s, UnloadPlan plan)
        {
            if (s.Verdict != PlaceVerdict.Ok) return Unloading.Reason(s, plan);
            return Room(container, s.Snapshot, s.Quantity, out _);
        }

        // ---------------------------------------------------------------- the container's snapshot

        /// <summary>A STOREDPART into the container at <paramref name="slot"/>, as ModuleInventoryPart saves one, and the
        /// container's mass and module cost up by it. False — not added (logged).</summary>
        internal static bool Add(Place container, int slot, ConfigNode part, int quantity, int stackCapacity, string variant)
        {
            ConfigNode stored = null, sp = null;
            try
            {
                var inv = InventoryNode(container.Part);
                if (inv == null)
                {
                    // a container whose snapshot saved no inventory module: the prefab has one, its save starts it
                    inv = container.Part.AddNode("MODULE");
                    inv.AddValue("name", Inventory);
                    inv.AddValue("isEnabled", true.ToString());
                }
                stored = inv.GetNode("STOREDPARTS") ?? inv.AddNode("STOREDPARTS");
                sp = new ConfigNode("STOREDPART");
                sp.AddValue("slotIndex", slot);
                sp.AddValue("partName", part.GetValue("name"));
                sp.AddValue("quantity", Math.Max(1, quantity));
                sp.AddValue("stackCapacity", Math.Max(1, stackCapacity));
                sp.AddValue("variantName", variant ?? "");
                sp.AddNode(part);
                // the mass and cost first (they may fail on a strange snapshot), the item last
                Shift(container.Part, part, Math.Max(1, quantity));
                stored.AddNode(sp);
                PlacePieces.Count(container);   // П4: K anew on every change of the place
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] warehouse: {part.GetValue("name")} could not go into place {container.Id} ({container.PartName}): {e}");
                return false;
            }
        }

        /// <summary><paramref name="quantity"/> pieces of the item at <paramref name="slot"/> out of the container (all of them —
        /// its STOREDPART goes), the container's mass and module cost down by them. False — nothing changed (logged).</summary>
        internal static bool Remove(Place container, int slot, int quantity)
        {
            try
            {
                var sp = StoredPartAt(container.Part, slot);
                if (sp == null)
                {
                    Debug.LogError($"[Homestead] warehouse: place {container.Id} ({container.PartName}) has no item at slot {slot}");
                    return false;
                }
                int q = 1;
                sp.TryGetValue("quantity", ref q);
                q = Math.Max(1, q);
                int moved = Math.Min(Math.Max(1, quantity), q);
                Shift(container.Part, sp.GetNode("PART"), -moved);
                if (moved >= q)
                    InventoryNode(container.Part).GetNode("STOREDPARTS").RemoveNode(sp);
                else
                    sp.SetValue("quantity", q - moved);
                PlacePieces.Count(container);   // П4: K anew on every change of the place
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] warehouse: the item at slot {slot} could not leave place {container.Id} ({container.PartName}): {e}");
                return false;
            }
        }

        /// <summary>The container's saved mass and module cost by <paramref name="pieces"/> of the item (negative — out), as the
        /// game counts a stored item (ModuleInventoryPart.GetModuleMass / GetModuleCost).</summary>
        static void Shift(ConfigNode container, ConfigNode item, int pieces)
        {
            double mass = Num(item, "mass", 0);
            foreach (var r in item.GetNodes("RESOURCE"))
            {
                var def = PartResourceLibrary.Instance?.GetDefinition(r.GetValue("name"));
                if (def != null) mass += Num(r, "amount", 0) * def.density;
            }
            double cost = Cost(item);
            double newMass = Math.Max(0, Num(container, "mass", 0) + mass * pieces);
            double newCost = Num(container, "modCost", 0) + cost * pieces;
            Set(container, "mass", newMass);
            // a module cost may be below 0 (a frame on a lower step: B9's addedCost), so it is not clamped
            if (container.HasValue("modCost") || cost != 0)
                Set(container, "modCost", newCost);
        }

        /// <summary>A stored item's cost as the game counts it (ShipConstruction.GetPartCosts: the part's, its modules', its
        /// resources'); 0 when it does not read (logged — only the container's price is off by it).</summary>
        static double Cost(ConfigNode item)
        {
            try
            {
                var snap = new ProtoPartSnapshot(item.CreateCopy(), null, HighLogic.CurrentGame);
                if (snap.partInfo == null) return 0;
                ShipConstruction.GetPartCosts(snap, snap.partInfo, out float dry, out float fuel);
                return dry + fuel;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] warehouse: the cost of {item.GetValue("name")} not read — its container's saved cost is off by it: {e.Message}");
                return 0;
            }
        }

        static double Num(ConfigNode n, string key, double fallback)
        {
            string v = n?.GetValue(key);
            return v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : fallback;
        }

        static void Set(ConfigNode n, string key, double value) =>
            n.SetValue(key, ((float)value).ToString("R", CultureInfo.InvariantCulture), true);

        static string Title(Place place) => PartLoader.getPartInfoByName(place.PartName)?.title ?? place.PartName;

        // ---------------------------------------------------------------- MCP (tests on mcp_* saves)

        /// <summary>Test (MCP): the items of a place, one line each.</summary>
        public static string McpItems(int placeId)
        {
            var place = ConstructionScenario.Find(placeId);
            if (place == null) return $"no place {placeId}";
            var lines = new List<string>
            {
                $"place {place.Id} {place.PartName} ×{place.Quantity} container={IsContainer(place)} mass={place.Part.GetValue("mass")} " +
                $"modCost={place.Part.GetValue("modCost")} piece={PlaceReader.Read(place.Part, place.Quantity).PieceT:0.####} t",
            };
            foreach (var i in Items(place))
                lines.Add($"  slot {i.SlotIndex}: {i.PartName} ×{i.Quantity} piece={i.Facts.PieceT:0.####} t");
            return string.Join("\n", lines);
        }

        /// <summary>Test (MCP): «Вынуть» (toVessel false) or «Погрузить» (true) of an item of a container place.</summary>
        public static string McpTakeOut(int placeId, int slot, bool toVessel) => toVessel ? Load(placeId, slot) : TakeOut(placeId, slot);

        /// <summary>Test (MCP): «Вложить» — slot <paramref name="slot"/> of the active vessel's part number <paramref name="partIndex"/>
        /// into the container place.</summary>
        public static string McpPutIn(int placeId, int partIndex, int slot)
        {
            var v = FlightGlobals.ActiveVessel;
            if (v == null || partIndex < 0 || partIndex >= v.parts.Count) return "no such part";
            return PutIn(placeId, v.parts[partIndex], slot);
        }
    }
}
