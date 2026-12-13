using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// «Упаковать» (ECONOMY_draft.txt 24.3, Р25; 24.10 Н9; stage 7, portion 7-1г-2): a module of a colony attached as a part to a
    /// loaded vessel at the node (any vessel there, the brigade's too) goes by the brigades' work into a frame of modules — a free
    /// slot of a frame on a vessel at the node, or a frame of the node's warehouse (the player's choice, <see cref="JobRecord.Into"/>).
    /// The checks are the stock EVA construction's (EVAConstructionModeEditor.CanPartBeEdited) without EVA: not the vessel's root,
    /// nothing attached to it, its modules let it go, no kerbal in it; it goes into an inventory (ModuleCargoPart); onto the
    /// warehouse — also the warehouse's own check (Р30, Р31, Р37: the pad's lock for an advanced module). Its weight —
    /// within the lift of the node's brigades, else it waits for a crane (Р52 б, the common check of the queue). The work: its
    /// tonnes in CP·days (Р40), in the same queue; it holds nothing of the depot. At its end the part, still at the node and
    /// loaded, leaves its vessel the way «Выгрузить целиком» takes a part (Poof.RemovePart), its snapshot in the frame first
    /// (with the «flown» mark of its vessel, Н11); a vessel not loaded or away — the work waits; the part gone — the work goes.
    /// </summary>
    internal static partial class Jobs
    {
        internal static string IntoText(string into) =>
            Localizer.Format(into == JobRecord.IntoStore ? "#LOC_Homestead_Job_IntoStore" : "#LOC_Homestead_Job_IntoVessel");

        static JoiningModule ModuleOf(Part p)
        {
            var c = p?.FindModuleImplementing<Homestead_ConverterModule>();
            return c == null ? null : JoiningModule.Of(c);
        }

        /// <summary>The vessel stands at node body:biome. An orbit's band that could not be checked now (Colonies.Core.OrbitBand.Unknown)
        /// counts as there, as Brigades does not disconnect for it: not «away».</summary>
        static bool AtNode(Vessel v, string body, string biome)
        {
            if (v == null || v.mainBody == null || v.mainBody.name != body) return false;
            string at = Homestead_AbstractPartModule.GetVesselBiome(v);
            return at == biome || at != null && biome.StartsWith("Orbit") && at.EndsWith(Colonies.Core.OrbitBand.Unknown);
        }

        /// <summary>The vessel stands at node body:biome (as the queue's checks see it).</summary>
        internal static bool AtNodeOf(Vessel v, string body, string biome) => AtNode(v, body, biome);

        static IEnumerable<Vessel> LoadedAt(string body, string biome) =>
            (FlightGlobals.VesselsLoaded ?? new List<Vessel>()).Where(v => v != null && !v.isEVA && AtNode(v, body, biome));

        /// <summary>The modules of a colony on the loaded vessels at body:biome (the tab's rows; Р32: the buttons work with loaded
        /// vessels), the active vessel's first.</summary>
        internal static List<Part> PackCandidates(string body, string biome)
        {
            var list = new List<Part>();
            foreach (var v in LoadedAt(body, biome).OrderBy(v => v == FlightGlobals.ActiveVessel ? 0 : 1))
                foreach (var p in v.parts)
                    if (ModuleOf(p)?.IsColonyModule == true) list.Add(p);
            return list;
        }

        /// <summary>Н9: the stock EVA construction's checks of a part to take off, without its weight (the queue's crane check
        /// has it); null — it may go.</summary>
        static string DetachRefusal(Part p, string title)
        {
            if (p == p.vessel?.rootPart) return Localizer.Format("#LOC_Homestead_Job_PackRoot", title);
            var cargo = p.Modules.GetModule<ModuleCargoPart>();
            if (cargo == null || cargo.packedVolume < 0) return Localizer.Format("#LOC_Homestead_Job_PackNotCargo", title);
            if (p.children.Count > 0 || cargo.HasLinkedCompoundParts()) return Localizer.Format("#LOC_Homestead_Job_PackAttached", title);
            if (!p.PartCanBeDetached()) return Localizer.Format("#LOC_Homestead_Job_PackHeld", title);
            if (p.protoModuleCrew.Count > 0) return Localizer.Format("#LOC_Homestead_Job_PackCrew", title);
            return null;
        }

        /// <summary>
        /// Why the module of <paramref name="p"/> may not be queued to pack <paramref name="into"/> — not at a node, not a module of
        /// a colony, queued already, Н9's checks, no frame with room for it there now; null — it may. <paramref name="module"/> —
        /// its module (null — not one).
        /// </summary>
        internal static string PackRefusal(Part p, string into, out JoiningModule module)
        {
            module = null;
            var v = p?.vessel;
            if (v == null || !v.loaded) return Localizer.Format("#LOC_Homestead_Store_NotHere");
            var where = Brigades.Where(v, out string body, out string biome);
            if (where != null) return where;
            string title = p.partInfo?.title ?? p.name;
            module = ModuleOf(p);
            if (module == null || !module.IsColonyModule) return Localizer.Format("#LOC_Homestead_Job_PackNotModule", title);
            title = module.LongTitle;
            uint id = p.persistentId;
            if (ConstructionScenario.AllJobs.Any(j => j.IsPack && j.PartId == id)) return Localizer.Format("#LOC_Homestead_Job_PackQueuedAlready", title);
            var detach = DetachRefusal(p, title);
            if (detach != null) return detach;
            var snapshot = WholeParts.SnapshotOf(p);
            string why;
            if (into == JobRecord.IntoStore)
            {
                why = StoreRefusal(snapshot, v, body, biome);
                if (why != null) return why;
                return StoreFrame(snapshot, body, biome, title, out _, out why) == null ? why : null;
            }
            return VesselFrame(p, snapshot, body, biome, title, out why) == null ? why : null;
        }

        /// <summary>A frame of modules on a loaded vessel at the node with room for the module (a free slot; the stock volume and
        /// mass, an item by its prefab, as the game stores it; the frame's own limit, FrameRules.Takes) — on the module's own
        /// vessel first. Null with <paramref name="why"/>.</summary>
        static LoadTarget VesselFrame(Part module, ConfigNode snapshot, string body, string biome, string title, out string why)
        {
            why = null;
            var prefab = module.partInfo?.partPrefab;
            double volume = Math.Max(0, module.Modules.GetModule<ModuleCargoPart>()?.packedVolume ?? 0);
            double mass = prefab != null ? prefab.mass + prefab.GetResourceMass() : module.mass;
            var item = FrameCargo.FromNode(snapshot, 1, false);
            foreach (var v in LoadedAt(body, biome).OrderBy(v => v == module.vessel ? 0 : 1))
                foreach (var p in v.parts)
                {
                    if (p == module || p.Modules.GetModule<Homestead_ModuleFrame>() == null) continue;
                    // a frame that does not read is passed over (said once): the others may take the module
                    try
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
                            if (why == null)
                                why = Localizer.Format("#LOC_Homestead_Store_LoadFrame", held.Name, FrameCargo.Tonnes(FrameRules.LoadT(held)),
                                    FrameCargo.Tonnes(held.LimitT), FrameCargo.Tonnes(FrameRules.WeightT(item)));
                            continue;
                        }
                        return new LoadTarget { Inventory = inv, Slot = slot };
                    }
                    catch (Exception e)
                    {
                        SayOnce("vframe " + p.flightID, $"[Homestead] jobs: whether frame {p.partInfo?.name} on «{v.vesselName}» takes a module not read — " +
                                                        $"passed over (logged once): {e}");
                        why = why ?? Localizer.Format("#LOC_Homestead_Store_PlaceUnread", p.partInfo?.title ?? p.name);
                    }
                }
            why = why ?? Localizer.Format("#LOC_Homestead_Job_PackNoFrame", title);
            return null;
        }

        /// <summary>Р30, Р31, Р37: the warehouse's own check of the module going onto it in a frame — as «Выгрузить» and «Вложить
        /// вещь» check an item (crew, science, a decaying resource, the pad's lock for an advanced module), its weight aside (the
        /// queue's crane check has it, Р52 б); null — it may. <paramref name="v"/> — the module's vessel.</summary>
        static string StoreRefusal(ConfigNode snapshot, Vessel v, string body, string biome)
        {
            int kerbals = v.GetCrewCount();
            var site = Unloading.Site(v.mainBody, biome, kerbals, false);
            var facts = PlaceReader.Read(snapshot, 1);
            var verdict = WarehouseRules.Check(facts, site);
            return verdict == PlaceVerdict.Ok || verdict == PlaceVerdict.Weight ? null : Unloading.Reason(facts, verdict, v.mainBody, body, kerbals, site);
        }

        /// <summary>A frame of modules on the node's warehouse with room for the module (ContainerPlaces.Room: a free slot, volume,
        /// mass, the frame's limit); a place that does not read is passed over (said once). Null with <paramref name="why"/>.</summary>
        static Place StoreFrame(ConfigNode snapshot, string body, string biome, string title, out int slot, out string why)
        {
            slot = -1;
            why = null;
            foreach (var place in ConstructionScenario.PlacesOf(body, biome))
            {
                if (PartLoader.getPartInfoByName(place.PartName ?? "")?.partPrefab?.Modules.GetModule<Homestead_ModuleFrame>() == null) continue;
                try
                {
                    var stack = ContainerPlaces.StackRefusal(place);
                    if (stack != null)
                    {
                        why = why ?? stack;
                        continue;
                    }
                    var room = ContainerPlaces.Room(place, snapshot, 1, out slot);
                    if (room == null && slot >= 0) return place;
                    why = why ?? room;
                }
                catch (Exception e)
                {
                    SayOnce("frame " + place.Id, $"[Homestead] jobs: whether frame place {place.Id} at {body}:{biome} takes a module not read — passed over (logged once): {e}");
                    why = why ?? Localizer.Format("#LOC_Homestead_Store_PlaceUnread", place.PartName);
                }
            }
            slot = -1;
            why = why ?? Localizer.Format("#LOC_Homestead_Job_PackNoStoreFrame", Node(body, biome), title);
            return null;
        }

        /// <summary>
        /// «Упаковать» / «На склад»: the module of <paramref name="p"/> into a frame (<paramref name="into"/>) by the brigades — a
        /// work at the end of its node's queue. Returns the messages for the player.
        /// </summary>
        public static List<string> Pack(Part p, string into)
        {
            if (!ConstructionScenario.IsLoaded) return new List<string> { Localizer.Format("#LOC_Homestead_Store_TabNotLoaded") };
            if (into != JobRecord.IntoStore) into = JobRecord.IntoVessel;
            var refusal = PackRefusal(p, into, out var m);
            if (refusal != null) return new List<string> { Localizer.Format("#LOC_Homestead_Job_PackNo", refusal) };
            Brigades.Where(p.vessel, out string body, out string biome);
            double work = JobRules.WorkOf(m.MassT);
            if (!(work > 0))
            {
                Debug.LogError($"[Homestead] jobs: {p.partInfo?.name} has no mass ({m.MassT}) — not queued to pack");
                return new List<string> { Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain") };
            }
            // П8 (ПК15): the brigade lifts the module by its piece (its recipe's) — counted now from its snapshot; not counted — whole
            double piece;
            try
            {
                piece = PlacePieces.PieceOf(WholeParts.SnapshotOf(p), $"a pack at {body}:{biome}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] jobs: the snapshot of {p.partInfo?.name} for its piece not taken — it lifts whole: {e}");
                piece = double.NaN;
            }
            var job = new JobRecord
            {
                Kind = JobRecord.Pack, Body = body, Biome = biome, Work = work, QueuedUT = Planetarium.GetUniversalTime(),
                PartId = p.persistentId, PartName = p.partInfo?.name ?? p.name, Vessel = p.vessel.vesselName ?? "", Title = m.LongTitle,
                PackT = m.MassT, PackPieceT = piece, Into = into,
            };
            if (!ConstructionScenario.AddJob(job)) return new List<string> { Localizer.Format("#LOC_Homestead_Store_TabNotLoaded") };
            Describe(job);
            Debug.Log($"[Homestead] jobs: work {job.Id} queued at {job.Node}: pack {job.Title} (part {job.PartId} {job.PartName} on «{job.Vessel}», " +
                      $"{job.PackT:0.###} t, lifts {job.HeaviestT:0.###} t, {job.Work:0.###} CP·days) into {into}");
            _next = 0;
            var messages = new List<string>();
            double cp = Brigades.WorkingCp(body, biome);
            double brigadeCp = cp > 0 ? cp : Brigades.CpHere(body, biome);
            messages.Add(Localizer.Format("#LOC_Homestead_Job_PackQueued", job.Node, job.Title, Tonnes(job.Work), IntoText(into))
                         + (brigadeCp > 0 ? " " + Localizer.Format("#LOC_Homestead_Job_PackQueuedDays", Num(brigadeCp), Days(JobRules.DaysLeft(job.Work, brigadeCp))) : ""));
            if (brigadeCp <= 0) messages.Add(Localizer.Format("#LOC_Homestead_Job_QueuedNoBrigade"));
            string heavy = HeavyNote(body, biome, job.HeaviestT, job.Title, true, job.HeaviestIsPiece);
            if (heavy != null) messages.Add(heavy);
            return messages;
        }

        /// <summary>Packs whose piece was counted again — by the module part, one try a part a load of the save (Jobs.Loaded clears
        /// it).</summary>
        static readonly HashSet<uint> _pieceTried = new HashSet<uint>();

        /// <summary>Whether a pack's module is still at its node (TickNode, before the work may take CP): gone from the game — the
        /// work goes, said; its vessel away — the work waits (state says). The vessels not there yet after a scene load — waits.
        /// A pack without its piece (П8: a save before 0.8.127) gets it here once its part is loaded.</summary>
        static bool PackModuleHere(JobRecord j)
        {
            if (!Brigades.Ready())
            {
                j.State = j.State ?? Localizer.Format("#LOC_Homestead_Job_StateQueued");
                return false;
            }
            var found = Brigades.Locate(new[] { j.PartId });
            if (!found.TryGetValue(j.PartId, out var at))
            {
                // not seen for a moment (its vessel loading, Brigades.Gone): it waits as it was
                if (Brigades.Gone(j.PartId)) PackGone(j);
                return false;
            }
            var vessel = at.Part != null ? at.Part.vessel : at.Snap?.pVesselRef?.vesselRef;
            // П8: a pack of a save before 0.8.127 (or whose piece did not read) — its piece counted once its part is loaded
            if (at.Part != null && double.IsNaN(j.PackPieceT) && _pieceTried.Add(j.PartId))
            {
                try
                {
                    j.PackPieceT = PlacePieces.PieceOf(WholeParts.SnapshotOf(at.Part), $"work {j.Id} at {j.Node}");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] jobs: work {j.Id}: the snapshot of its module for its piece not taken — it lifts whole: {e}");
                }
                if (!double.IsNaN(j.PackPieceT))
                {
                    j.Titles = null;   // described again with its piece
                    Describe(j);
                    Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node}: the piece of its module counted — {j.PackPieceT:0.###} t, it lifts {j.HeaviestT:0.###} t");
                }
            }
            if (!AtNode(vessel, j.Body, j.Biome))
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StatePackAway", vessel?.vesselName ?? j.Vessel);
                return false;
            }
            return true;
        }

        /// <summary>The module of a pack is no more (recovered, destroyed, joined a depot with its vessel): the work goes, said.</summary>
        static void PackGone(JobRecord j)
        {
            j.Goes = false;
            ConstructionScenario.RemoveJob(j);
            Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} goes: the module of the pack (part {j.PartId} {j.PartName}) is gone, " +
                      $"after {j.Done:0.###} of {j.Work:0.###} CP·days");
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Job_PackGone", j.Title, j.Node));
        }

        /// <summary>
        /// Р25: a pack's CP·days are done — the part (loaded, at the node, Н9's checks again) goes into a frame with room: its
        /// snapshot into the frame first, then the part leaves its vessel; it stays on the vessel — the frame gives it back. Not
        /// now — the work waits, saying why (the next second tries again).
        /// </summary>
        static void FinishPack(JobRecord j)
        {
            j.Goes = false;
            if (!Brigades.Ready()) return;
            var found = Brigades.Locate(new[] { j.PartId });
            if (!found.TryGetValue(j.PartId, out var at))
            {
                if (Brigades.Gone(j.PartId)) PackGone(j);
                return;
            }
            if (at.Part == null)
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StatePackUnloaded", at.Snap?.pVesselRef?.vesselName ?? j.Vessel);
                return;
            }
            var part = at.Part;
            var v = part.vessel;
            if (!AtNode(v, j.Body, j.Biome))
            {
                j.State = Localizer.Format("#LOC_Homestead_Job_StatePackAway", v?.vesselName ?? j.Vessel);
                return;
            }
            string waits = DetachRefusal(part, j.Title);
            if (waits != null)
            {
                Wait(j, waits);
                return;
            }
            var snapshot = WholeParts.SnapshotOf(part);
            bool flown = v.parts.Any(x => x.Modules.GetModule<Ships.Homestead_PartRecord>()?.flown == true);
            string name = part.partInfo?.name ?? part.name;
            string done;
            if (j.Into == JobRecord.IntoStore)
            {
                string refused = StoreRefusal(snapshot, v, j.Body, j.Biome);
                if (refused != null)
                {
                    Wait(j, refused);
                    return;
                }
                var place = StoreFrame(snapshot, j.Body, j.Biome, j.Title, out int slot, out string why);
                if (place == null)
                {
                    Wait(j, why);
                    return;
                }
                var node = snapshot.CreateCopy();
                if (flown) WarehouseActions.MarkFlown(node);
                var cargo = part.Modules.GetModule<ModuleCargoPart>();
                if (!ContainerPlaces.Add(place, slot, node, 1, Math.Max(1, cargo?.stackableQuantity ?? 1), part.variants?.SelectedVariant?.Name ?? ""))
                {
                    Wait(j, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                    return;
                }
                if (!TakeOff(j, part, v))
                {
                    // the part stays on its vessel: out of the frame again (else it would be in both)
                    if (!ContainerPlaces.Remove(place, slot, 1))
                    {
                        Copied(j, $"{name} stays on «{v.vesselName}» and frame place {place.Id} could not give it back");
                        return;
                    }
                    Wait(j, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                    return;
                }
                done = Localizer.Format("#LOC_Homestead_Job_PackedStore", j.Title, PartLoader.getPartInfoByName(place.PartName)?.title ?? place.PartName, j.Node);
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: {name} (part {j.PartId}) from «{v.vesselName}» into slot {slot} of " +
                          $"frame place {place.Id} flown={flown}");
            }
            else
            {
                var t = VesselFrame(part, snapshot, j.Body, j.Biome, j.Title, out string why);
                if (t == null)
                {
                    Wait(j, why);
                    return;
                }
                var frameVessel = t.Inventory.part.vessel;
                int stored = WarehouseActions.Store(frameVessel, t, snapshot, 1, flown, $"work {j.Id} ({name})");
                if (stored == 0)
                {
                    Wait(j, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                    return;
                }
                if (!TakeOff(j, part, v))
                {
                    try
                    {
                        t.Inventory.ClearPartAtSlot(t.Slot);
                    }
                    catch (Exception e)
                    {
                        SayOnce("clear " + j.Id, $"[Homestead] jobs: work {j.Id}: clearing slot {t.Slot} of {t.Inventory.part?.partInfo?.name} failed: {e}");
                    }
                    if (!t.Inventory.IsSlotEmpty(t.Slot))
                    {
                        Copied(j, $"{name} stays on «{v.vesselName}» and in slot {t.Slot} of {t.Inventory.part?.partInfo?.name} on «{frameVessel.vesselName}»");
                        return;
                    }
                    Wait(j, Localizer.Format("#LOC_Homestead_UI_ActionFailedPlain"));
                    return;
                }
                done = Localizer.Format("#LOC_Homestead_Job_Packed", j.Title, t.Inventory.part?.partInfo?.title ?? t.Inventory.part?.name, frameVessel.vesselName);
                Debug.Log($"[Homestead] jobs: work {j.Id} at {j.Node} done: {name} (part {j.PartId}) from «{v.vesselName}» into slot {t.Slot} of " +
                          $"{t.Inventory.part?.partInfo?.name} on «{frameVessel.vesselName}» flown={flown}");
            }
            ConstructionScenario.RemoveJob(j);
            Messenger.DisplayMessage(done);
        }

        /// <summary>A pack done that cannot go into a frame now: its state says why, KSP.log once a work.</summary>
        static void Wait(JobRecord j, string why)
        {
            j.State = Localizer.Format("#LOC_Homestead_Job_StatePackWait", why);
            SayOnce("pack " + j.Id, $"[Homestead] jobs: work {j.Id} at {j.Node}: the pack of {j.PartName} is done but does not go into a frame: " +
                                    $"{why} — it waits (logged once a work; the window says the reason now)");
        }

        /// <summary>The part leaves its vessel as «Выгрузить целиком» takes one (Poof.RemovePart); false — it is still there.</summary>
        static bool TakeOff(JobRecord j, Part part, Vessel v)
        {
            string name = part.partInfo?.name;
            try
            {
                Poof.RemovePart(part);
            }
            catch (Exception e)
            {
                SayOnce("takeoff " + j.Id, $"[Homestead] jobs: work {j.Id}: taking {name} off «{v.vesselName}» failed (logged once a work): {e}");
            }
            return part == null || part.State == PartStates.DEAD || !v.parts.Contains(part);
        }

        /// <summary>The module stayed on its vessel and its frame could not give it back: it is in both now. The work goes (else
        /// the next second would put one more copy into a frame), the player is told, KSP.log says where.</summary>
        static void Copied(JobRecord j, string where)
        {
            j.Goes = false;
            ConstructionScenario.RemoveJob(j);
            Debug.LogError($"[Homestead] jobs: work {j.Id} at {j.Node}: {where} — the module is in both now (a copy); the work goes");
            Messenger.DisplayMessage(Localizer.Format("#LOC_Homestead_Store_Duplicated", j.Title));
        }

        /// <summary>The game gave a part a new persistentId (its id met another part's — Brigades.StillThere): the pack of it, or the
        /// deployment or folding of its crane, follows — unless the part keeping the old id is the work's own.</summary>
        internal static void PartIdChanged(uint oldId, uint newId)
        {
            if (oldId == newId) return;
            foreach (var j in ConstructionScenario.AllJobs.Where(x => (x.IsPack || x.IsCrane) && x.PartId == oldId))
            {
                // the part already there keeps its id: an arriving copy got the new one (Brigades.StillThere)
                if (Brigades.StillThere(oldId, j.PartName)) continue;
                j.PartId = newId;
                Debug.Log($"[Homestead] jobs: work {j.Id}: its module's part {oldId} is now {newId}");
            }
        }

        // ------------------------------------------------------------------ tests (MCP)

        /// <summary>Test (MCP): the modules «Упаковать» may take at the active vessel's node — the active vessel's part index (or
        /// the vessel's name), the module, why not into a vessel's frame and why not into the warehouse's.</summary>
        public static string McpPackList()
        {
            var v = FlightGlobals.ActiveVessel;
            if (v == null) return "no active vessel";
            if (Brigades.Where(v, out string body, out string biome) is string why) return "not at a node: " + why;
            var lines = new List<string> { $"{body}:{biome}" };
            foreach (var p in PackCandidates(body, biome))
            {
                string index = p.vessel == v ? v.parts.IndexOf(p).ToString() : $"«{p.vessel.vesselName}»";
                lines.Add($"{index} {p.partInfo?.name} pid={p.persistentId} | vessel: {PackRefusal(p, JobRecord.IntoVessel, out _) ?? "ok"} | " +
                          $"store: {PackRefusal(p, JobRecord.IntoStore, out _) ?? "ok"}");
            }
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>Test (MCP, god mode, mcp_* saves): «Упаковать» the active vessel's part <paramref name="partIndex"/> into
        /// «vessel» or «store».</summary>
        public static string McpPack(int partIndex, string into)
        {
            var v = FlightGlobals.ActiveVessel;
            if (v == null || partIndex < 0 || partIndex >= v.parts.Count) return "no such part";
            return string.Join("\n", Pack(v.parts[partIndex], into).ToArray());
        }
    }
}
