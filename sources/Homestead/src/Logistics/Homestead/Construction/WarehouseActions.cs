using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>Where a place would go into the vessel: an inventory and its free slot; or why it would not.</summary>
    internal sealed class LoadTarget
    {
        public ModuleInventoryPart Inventory;
        public int Slot = -1;
        /// <summary>Why the place cannot be loaded now, for the player; null — it can.</summary>
        public string Refusal;
    }

    /// <summary>
    /// What the warehouse tab does with a node's warehouse and the active vessel at that node (ECONOMY_draft.txt 24.4, Р32, Р34;
    /// stage 7, portion 7-1б-2): unload a slot of the vessel's inventories, load a place into a free slot, destroy a place. Only
    /// the active vessel, loaded, in the node's circle (on orbit — in its band): a vessel further away has its buttons grey
    /// («подлетите ближе»; changing an unloaded vessel's snapshot — later, Р32). The same functions serve the tests (Mcp*).
    /// </summary>
    internal static class WarehouseActions
    {
        /// <summary>The active vessel in flight at a node with a depot: true and the node; false — none (the tab's buttons are grey).</summary>
        public static bool VesselAt(out Vessel vessel, out string body, out string biome)
        {
            vessel = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
            body = biome = null;
            if (vessel == null || !vessel.loaded || vessel.mainBody == null) return false;
            biome = Homestead_AbstractPartModule.GetVesselBiome(vessel);
            body = vessel.mainBody.name;
            var reg = Routes.Fleets.Registry;
            return !string.IsNullOrEmpty(biome) && reg != null && reg.HasEstablishedDepot(body, biome);
        }

        /// <summary>The vessel at body:biome now, or why the warehouse there cannot work with it.</summary>
        internal static Vessel Here(string body, string biome, out string refusal)
        {
            refusal = null;
            if (!VesselAt(out var v, out var vb, out var vbiome) || vb != body || vbiome != biome)
            {
                refusal = Localizer.Format("#LOC_Homestead_Store_NotHere");
                return null;
            }
            return v;
        }

        // ---------------------------------------------------------------- unload

        /// <summary>
        /// Unloads slot <paramref name="slot"/> of the inventory of <paramref name="part"/> (the active vessel, at its node) to the
        /// node's warehouse, if the warehouse takes it (Р30–Р32, Р37 — the same check as before Poof). <paramref name="expectPart"/>
        /// and <paramref name="expectQuantity"/> — what the tab showed in that slot: another item there now (moved by the player
        /// meanwhile) is not unloaded. The place goes on the warehouse first, then the slot is cleared; the slot's real state decides
        /// (the game's calls answer true whatever they did): still holding the item — the place is taken back. Returns the message.
        /// </summary>
        public static string Unload(Part part, int slot, string expectPart = null, int expectQuantity = 0)
        {
            if (!ConstructionScenario.IsLoaded) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            if (!VesselAt(out var v, out var body, out var biome) || part == null || part.vessel != v)
                return Localizer.Format("#LOC_Homestead_Store_NotHere");
            var plan = Unloading.Plan(v.parts, v.GetCrewCount(), v.mainBody, biome, v.vesselName);
            var s = plan.Slots.FirstOrDefault(x => x.PartRef == part && x.SlotIndex == slot);
            if (s == null)
                return plan.Unread ? Localizer.Format("#LOC_Homestead_Store_TabUnread") : Localizer.Format("#LOC_Homestead_Store_SlotGone");
            if (expectPart != null && (s.Snapshot.GetValue("name") != expectPart || s.Quantity != expectQuantity))
                return Localizer.Format("#LOC_Homestead_Store_SlotGone");
            if (s.Verdict != PlaceVerdict.Ok)
                return Localizer.Format("#LOC_Homestead_Store_UnloadNo", s.Facts.Title, Unloading.Reason(s, plan));
            var inv = part.Modules.GetModule<ModuleInventoryPart>();
            if (inv == null) return Localizer.Format("#LOC_Homestead_Store_SlotGone");
            var place = ConstructionScenario.Add(body, biome, s.Snapshot, s.Quantity, plan.Flown || s.OwnFlown, v.vesselName);
            if (place == null) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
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
                // the item stays in the vessel: the place goes again (else it would be in both)
                ConstructionScenario.Remove(place.Id);
                Debug.LogError($"[Homestead] warehouse: slot {slot} of {part.partInfo?.name} on «{v.vesselName}» still holds {s.Facts.Title} — not unloaded");
                return Localizer.Format("#LOC_Homestead_Store_ActionFailed", s.Facts.Title);
            }
            Debug.Log($"[Homestead] warehouse: {body}:{biome} +place {place.Id} {place.PartName} ×{place.Quantity} from slot {slot} of " +
                      $"{part.partInfo?.name} on «{v.vesselName}» flown={place.Flown}");
            return Localizer.Format("#LOC_Homestead_Store_UnloadedOne", $"{body}:{biome}", Named(s.Facts.Title, s.Quantity));
        }

        // ---------------------------------------------------------------- load

        /// <summary>
        /// Where the place would go in the vessel (Р32): a part of the game that is cargo (a container never is); the weight of a
        /// piece within the lift; then the first inventory, part by
        /// part, with a free slot and room for its packed volume and mass counted the game's way (the inventory's own sums,
        /// volumeCapacity / massCapacity, and an item by its prefab: packedVolume, mass with full resources — as its window shows
        /// and the stock store checks) and, for a module cargo frame, its own limit (FrameRules.Takes, D-9). Null target inventory
        /// — the refusal says why.
        /// </summary>
        public static LoadTarget Target(Vessel v, Place place, WarehouseSite site)
        {
            var t = new LoadTarget();
            // what can never go into a slot first: «a crane will load it» would be untrue for it
            var prefab = PartLoader.getPartInfoByName(place.PartName)?.partPrefab;
            if (prefab == null)
            {
                t.Refusal = Localizer.Format("#LOC_Homestead_Store_LoadNoPart", place.PartName);
                return t;
            }
            var cargo = prefab.Modules.GetModule<ModuleCargoPart>();
            if (cargo == null || cargo.packedVolume < 0)
            {
                // a container: the game keeps no part with an inventory as cargo (it drops the cargo module of such a part)
                t.Refusal = Localizer.Format(prefab.Modules.GetModule<ModuleInventoryPart>() != null
                    ? "#LOC_Homestead_Store_LoadContainer" : "#LOC_Homestead_Store_LoadNotCargo");
                return t;
            }
            var facts = PlaceReader.Read(place.Part, place.Quantity);
            if (!site.NoWeightLimit && WarehouseRules.WeightKN(facts.PieceT, site.G) > site.LiftKN + WarehouseRules.Tolerance)
            {
                t.Refusal = Localizer.Format("#LOC_Homestead_Store_LoadWeight", Unloading.Kn(WarehouseRules.WeightKN(facts.PieceT, site.G)),
                    v.mainBody.displayName.LocalizeRemoveGender(), Colonies.Units.Tonnes(Math.Round(facts.PieceT * 1000)),
                    Unloading.Kn(site.LiftKN), Unloading.Lifters(v.GetCrewCount(), site),
                    Unloading.WeightHelp(site, true));
                return t;
            }
            int q = Math.Max(1, place.Quantity);
            double volume = cargo.packedVolume * q;
            double mass = (prefab.mass + prefab.GetResourceMass()) * q;
            var item = FrameCargo.FromNode(place.Part, place.Quantity, false);
            string frameRefusal = null;
            foreach (var p in v.parts)
            {
                var inv = p.Modules.GetModule<ModuleInventoryPart>();
                if (inv == null) continue;
                int slot = inv.FirstEmptySlot();
                if (slot < 0) continue;
                if (inv.HasPackedVolumeLimit && inv.volumeCapacity + volume > inv.packedVolumeLimit + 1e-3) continue;
                if (inv.HasMassLimit && inv.massCapacity + mass > inv.massLimit + 1e-4) continue;
                var held = FrameCargo.FromPart(p);
                if (!FrameRules.Takes(held, item))
                {
                    if (frameRefusal == null)
                        frameRefusal = Localizer.Format("#LOC_Homestead_Store_LoadFrame", held.Name, FrameCargo.Tonnes(FrameRules.LoadT(held)),
                            FrameCargo.Tonnes(held.LimitT), FrameCargo.Tonnes(FrameRules.WeightT(item) * q));
                    continue;
                }
                t.Inventory = inv;
                t.Slot = slot;
                return t;
            }
            bool ru = Localizer.CurrentLanguage != null && Localizer.CurrentLanguage.StartsWith("ru");
            t.Refusal = frameRefusal ?? Localizer.Format("#LOC_Homestead_Store_LoadNoRoom", UI.Core.NumberFormat.Number(volume, 0, ru),
                Colonies.Units.Tonnes(Math.Round(mass * 1000)));
            return t;
        }

        /// <summary>
        /// Loads place <paramref name="placeId"/> into the active vessel at its node (<see cref="Target"/>): the snapshot — with the
        /// place's «flown» mark in its Homestead_PartRecord (Н11: the recovery counts it so) — goes into the free slot, the stack
        /// set. The slot's real state decides, not the game's answers or an exception: what is in the slot leaves the warehouse
        /// (what the game did not take of a stack stays a place); an empty slot — nothing moved. Returns the message for the player.
        /// </summary>
        public static string Load(int placeId)
        {
            var place = ConstructionScenario.Find(placeId);
            if (place == null) return Localizer.Format("#LOC_Homestead_Store_SlotGone");
            var v = Here(place.Body, place.Biome, out var why);
            if (v == null) return why;
            var site = Unloading.Site(v.mainBody, place.Biome, v.GetCrewCount(), false);
            var t = Target(v, place, site);
            var title = PlaceReader.Read(place.Part, place.Quantity).Title;
            if (t.Inventory == null)
                return Localizer.Format("#LOC_Homestead_Store_LoadNo", title, t.Refusal);
            int stored = Store(v, t, place.Part, place.Quantity, place.Flown, $"place {place.Id} ({place.PartName})");
            if (stored == 0)
            {
                Debug.LogError($"[Homestead] warehouse: place {place.Id} ({place.PartName}) not loaded — it stays on the warehouse");
                return Localizer.Format("#LOC_Homestead_Store_ActionFailed", title);
            }
            string holder = t.Inventory.part?.partInfo?.title ?? t.Inventory.part?.name;
            if (stored >= place.Quantity)
            {
                ConstructionScenario.Remove(place.Id);
                Debug.Log($"[Homestead] warehouse: place {place.Id} {place.PartName} ×{place.Quantity} loaded into slot {t.Slot} of " +
                          $"{t.Inventory.part?.partInfo?.name} on «{v.vesselName}» flown={place.Flown}");
                return Localizer.Format("#LOC_Homestead_Store_Loaded", holder, Named(title, place.Quantity));
            }
            // a stack above what the slot holds: the rest stays a place
            int all = place.Quantity;
            place.Quantity = all - stored;
            Debug.LogWarning($"[Homestead] warehouse: place {place.Id} {place.PartName}: {stored} of {all} loaded into slot {t.Slot}, {place.Quantity} stay");
            return Localizer.Format("#LOC_Homestead_Store_LoadedPart", holder, title, stored, all);
        }

        /// <summary>
        /// Puts a copy of <paramref name="part"/> (a snapshot; <paramref name="flown"/> — its «flown» mark into its
        /// Homestead_PartRecord first, Н11) into the target's free slot, the stack of <paramref name="quantity"/> set. Returns the
        /// pieces the slot holds then: 0 — nothing went in (the slot's real state decides, not the game's answers or an exception;
        /// <paramref name="what"/> names it in KSP.log); fewer than <paramref name="quantity"/> — the slot's stack capacity.
        /// </summary>
        internal static int Store(Vessel v, LoadTarget t, ConfigNode part, int quantity, bool flown, string what)
        {
            var node = part.CreateCopy();
            if (flown) MarkFlown(node);
            try
            {
                var snap = new ProtoPartSnapshot(node, null, HighLogic.CurrentGame);
                t.Inventory.StoreCargoPartAtSlot(snap, t.Slot);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] warehouse: storing {what} in slot {t.Slot} of {t.Inventory.part?.partInfo?.name} on " +
                               $"«{v.vesselName}» failed: {e}");
            }
            if (t.Inventory.IsSlotEmpty(t.Slot)) return 0;
            if (quantity > 1)
            {
                try
                {
                    t.Inventory.UpdateStackAmountAtSlot(t.Slot, quantity, t.Inventory.storedParts[t.Slot].variantName);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] warehouse: the stack of {what} not set in slot {t.Slot}: {e}");
                }
            }
            return Math.Max(1, t.Inventory.GetStackAmountAtSlot(t.Slot));
        }

        /// <summary>Н11: the place's «flown» mark into the snapshot's Homestead_PartRecord (the recovery of the vessel counts the
        /// part by it).</summary>
        internal static void MarkFlown(ConfigNode part)
        {
            var m = part.GetNodes("MODULE").FirstOrDefault(x => x.GetValue("name") == nameof(Ships.Homestead_PartRecord));
            if (m == null)
            {
                Debug.LogWarning($"[Homestead] warehouse: {part.GetValue("name")} has no {nameof(Ships.Homestead_PartRecord)} in its snapshot — its «flown» mark is not kept");
                return;
            }
            m.SetValue("flown", true.ToString(), true);
        }

        // ---------------------------------------------------------------- destroy

        /// <summary>Destroys a place (Р34: nothing comes back). The tab asks first.</summary>
        public static string Destroy(int placeId)
        {
            var place = ConstructionScenario.Find(placeId);
            if (place == null) return Localizer.Format("#LOC_Homestead_Store_SlotGone");
            // a place whose snapshot does not read is listed as a broken row with its «Уничтожить»: it goes by its part's name
            string title;
            try
            {
                title = PlaceReader.Read(place.Part, place.Quantity).Title;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homestead] warehouse: place {place.Id} ({place.PartName}) does not read, destroyed by its part's name: {e.Message}");
                title = place.PartName;
            }
            if (!ConstructionScenario.Remove(placeId)) return Localizer.Format("#LOC_Homestead_Store_SlotGone");
            Debug.Log($"[Homestead] warehouse: {place.Body}:{place.Biome} place {place.Id} {place.PartName} ×{place.Quantity} destroyed");
            return Localizer.Format("#LOC_Homestead_Store_Destroyed", $"{place.Body}:{place.Biome}", Named(title, place.Quantity));
        }

        public static string Named(string title, int quantity) => quantity > 1 ? $"{title} ×{quantity}" : title;

        // ---------------------------------------------------------------- MCP (tests on mcp_* saves)

        /// <summary>Test (MCP): unloads slot <paramref name="slot"/> of the active vessel's part number <paramref name="partIndex"/>
        /// (vessel.parts) — as the tab's «Выгрузить».</summary>
        public static string McpUnload(int partIndex, int slot)
        {
            var v = FlightGlobals.ActiveVessel;
            if (v == null || partIndex < 0 || partIndex >= v.parts.Count) return "no such part";
            return Unload(v.parts[partIndex], slot);   // no expectation: the test names the slot itself
        }

        /// <summary>Test (MCP): loads a place into the active vessel — as the tab's «Погрузить».</summary>
        public static string McpLoad(int placeId) => Load(placeId);

        /// <summary>Test (MCP): destroys a place without the question — as the tab's «Уничтожить» after «Уничтожить» in it.</summary>
        public static string McpDestroy(int placeId) => Destroy(placeId);
    }
}
