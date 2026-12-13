using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Homestead.Construction.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>A part of the vessel the warehouse could take whole, and whether it would.</summary>
    internal sealed class WholeRow
    {
        public Part Part;
        /// <summary>The part's snapshot (a PART node as an inventory slot would keep it), taken now.</summary>
        public ConfigNode Snapshot;
        public PlaceFacts Facts;
        public PlaceVerdict Verdict;
        public bool OwnFlown;
        /// <summary>Why the warehouse would not take it, for the player; null — it would.</summary>
        public string Refusal;
    }

    /// <summary>
    /// A container part of the vessel taken whole to the warehouse (ECONOMY_draft.txt 24.4, Р29 б; stage 7, portion 7-1б-3): a
    /// storage part with an inventory (a «Cargo» part, a frame of modules — since 0.8.87), with nothing attached to it and not
    /// the vessel's root — with everything its inventory holds
    /// (no part with an inventory is cargo in KSP 1.12: see <see cref="IsCandidate"/>; such a place stays on the warehouse —
    /// «Погрузить» refuses it, its items are taken out and put in, ContainerPlaces). The warehouse's own check (Р30–Р32, Р37) on its snapshot, and: kerbals aboard it (Р31 а); science on
    /// its Kerbalism drive (Р30: Kerbalism keeps a part's files by its flightId out of the part — it would erase them with the
    /// part; found by name at run time, a missing piece of its API refuses, a missing Kerbalism has no drives). The part leaves
    /// the vessel as Poof takes parts (Die, Poof.RemovePart).
    /// </summary>
    internal static class WholeParts
    {
        /// <summary>The parts of the vessel the warehouse could take whole: a storage with an inventory, not the root, no part attached.</summary>
        public static List<Part> Candidates(Vessel v)
        {
            var list = new List<Part>();
            if (v == null || v.isEVA) return list;
            foreach (var p in v.parts)
                if (IsCandidate(p, v)) list.Add(p);
            return list;
        }

        /// <summary>
        /// A storage part with an inventory, nothing attached to it, not the root. Р29 б says «a container that is cargo itself» —
        /// in KSP 1.12 no such part exists: ModuleCargoPart and ModuleInventoryPart are mutually exclusive, the game removes the
        /// cargo module from every part with an inventory as it loads (KSP.log «Cannot have ModuleCargoPart and
        /// ModuleInventoryPart on same Part … Removed ModuleCargoPart»: frames, cabins, BDB service modules; the stock SEQ
        /// containers carry packedVolume -1). The player's answer (ТЗ, question п. 13, ВЭ7 Б, 2026-11-27): storages only — parts of
        /// the «Cargo» category with an inventory (the stock containers and the like) and the frames of modules; cabins, capsules
        /// and other parts with an inventory are not taken whole (Homestead 0.8.87; before it any part with an inventory was). A
        /// crewed one is refused (Р31 а).
        /// </summary>
        static bool IsCandidate(Part p, Vessel v) =>
            p != null && p.vessel == v && p != v.rootPart && p.children.Count == 0
            && p.Modules.GetModule<ModuleInventoryPart>() != null
            && (p.partInfo?.category == PartCategories.Cargo || p.Modules.GetModule<Homestead_ModuleFrame>() != null);

        /// <summary>The part as the warehouse at <paramref name="site"/> would take it, for a vessel with <paramref name="kerbals"/>
        /// aboard.</summary>
        public static WholeRow Row(Part p, WarehouseSite site, int kerbals)
        {
            var row = new WholeRow { Part = p };
            int crew = p.protoModuleCrew?.Count ?? 0;
            if (crew > 0)
            {
                // refused anyway (Р31 а, the first reason): no snapshot of a crewed part is taken
                row.Facts = new PlaceFacts { Title = p.partInfo?.title ?? p.name, PieceT = p.mass + p.GetResourceMass(), Crew = crew };
                row.Verdict = PlaceVerdict.Crew;
                row.Refusal = Unloading.Reason(row.Facts, row.Verdict, p.vessel?.mainBody, p.vessel?.mainBody?.name, kerbals, site);
                return row;
            }
            try
            {
                var node = SnapshotOf(p);
                row.Snapshot = node;
                row.Facts = PlaceReader.Read(node, 1);
            }
            catch (Exception e)
            {
                // this part only: the tab lists the others, «Выгрузить целиком» refuses it (said once a part in KSP.log)
                if (Unread.Add(p.flightID))
                    Debug.LogError($"[Homestead] warehouse: {p.partInfo?.name} on «{p.vessel?.vesselName}» could not be read whole: {e}");
                row.Snapshot = null;
                row.Facts = new PlaceFacts { Title = p.partInfo?.title ?? p.name, PieceT = p.mass + p.GetResourceMass() };
                row.Refusal = Localizer.Format("#LOC_Homestead_Store_WholeUnread");
                return row;
            }
            var m = p.Modules.GetModule<Ships.Homestead_PartRecord>();
            row.OwnFlown = m != null && m.flown;
            bool? drive = DriveHasData(p);
            if (drive == true) row.Facts.Science = true;
            row.Verdict = WarehouseRules.Check(row.Facts, site);
            if (row.Verdict != PlaceVerdict.Ok)
                row.Refusal = Unloading.Reason(row.Facts, row.Verdict, p.vessel?.mainBody, p.vessel?.mainBody?.name, kerbals, site);
            else if (drive == null)
                row.Refusal = Localizer.Format("#LOC_Homestead_Store_WholeNoDrive");
            return row;
        }

        /// <summary>A live part's snapshot as an inventory slot keeps it (a PART node). The snapshot's constructor makes itself the
        /// part's protoPartSnapshot and its module snapshots each module's snapshot: the vessel's own are given back (a mod may
        /// read them before the next save; the tab asks twice a second). Throws when the part does not save.</summary>
        internal static ConfigNode SnapshotOf(Part p)
        {
            var node = new ConfigNode("PART");
            var own = p.protoPartSnapshot;
            var ownModules = new List<ProtoPartModuleSnapshot>();
            foreach (PartModule pm in p.Modules) ownModules.Add(pm != null ? pm.snapshot : null);
            try
            {
                new ProtoPartSnapshot(p, null).Save(node);
                return node;
            }
            finally
            {
                p.protoPartSnapshot = own;
                for (int i = 0; i < ownModules.Count && i < p.Modules.Count; i++)
                    if (p.Modules[i] != null) p.Modules[i].snapshot = ownModules[i];
            }
        }

        /// <summary>
        /// «Выгрузить целиком»: the part (of the active vessel at its node) to the node's warehouse with what its inventory
        /// holds. The place goes on the warehouse first, then the part leaves the vessel; still on it — the place is taken back.
        /// Its «flown» mark — the vessel's or its own (Н11). Returns the message for the player.
        /// </summary>
        public static string Unload(Part part)
        {
            if (!ConstructionScenario.IsLoaded) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            if (!WarehouseActions.VesselAt(out var v, out var body, out var biome) || part == null || part.vessel != v)
                return Localizer.Format("#LOC_Homestead_Store_NotHere");
            if (!IsCandidate(part, v)) return Localizer.Format("#LOC_Homestead_Store_WholeAttached", part.partInfo?.title ?? part.name);
            int kerbals = v.GetCrewCount();
            var site = Unloading.Site(v.mainBody, biome, kerbals, false);
            var row = Row(part, site, kerbals);
            if (row.Refusal != null) return Localizer.Format("#LOC_Homestead_Store_UnloadNo", row.Facts.Title, row.Refusal);
            bool flown = row.OwnFlown || v.parts.Any(p => p.Modules.GetModule<Ships.Homestead_PartRecord>()?.flown == true);
            var place = ConstructionScenario.Add(body, biome, row.Snapshot, 1, flown, v.vesselName);
            if (place == null) return Localizer.Format("#LOC_Homestead_Store_TabNotLoaded");
            string name = part.partInfo?.name;
            try
            {
                Poof.RemovePart(part);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] warehouse: taking {name} off «{v.vesselName}» failed: {e}");
            }
            if (part != null && part.State != PartStates.DEAD && v.parts.Contains(part))
            {
                // the part stays on the vessel: the place goes again (else it would be in both)
                ConstructionScenario.Remove(place.Id);
                Debug.LogError($"[Homestead] warehouse: {name} is still on «{v.vesselName}» — not unloaded whole");
                return Localizer.Format("#LOC_Homestead_Store_ActionFailed", row.Facts.Title);
            }
            Debug.Log($"[Homestead] warehouse: {body}:{biome} +place {place.Id} {name} whole ({row.Facts.PieceT:0.###} t) from " +
                      $"«{v.vesselName}» flown={place.Flown}");
            return Localizer.Format("#LOC_Homestead_Store_WholeDone", $"{body}:{biome}", row.Facts.Title);
        }

        /// <summary>Parts (flightId) whose snapshot failed, said once in KSP.log: the tab asks twice a second.</summary>
        static readonly HashSet<uint> Unread = new HashSet<uint>();

        // ---------------------------------------------------------------- Kerbalism's drive of a part

        static bool _tried, _kerbalism, _failedSaid;
        static MethodInfo _vesselData, _partData, _empty;
        static PropertyInfo _drive;

        static void FindKerbalism()
        {
            _tried = true;
            // Kerbalism there is decided by its assembly (GameData/Kerbalism/Kerbalism.dll), not by finding its types: a renamed
            // type must refuse, not read as «no Kerbalism» and let a part with files go
            _kerbalism = AssemblyLoader.loadedAssemblies.Any(a => a?.name == "Kerbalism");
            if (!_kerbalism)
            {
                Debug.Log("[Homestead] warehouse: no Kerbalism — parts taken whole have no drives to check");
                return;
            }
            try
            {
                var db = AccessTools.TypeByName("KERBALISM.DB");
                _vesselData = db == null ? null : AccessTools.Method(db, "KerbalismData", new[] { typeof(Vessel) });
                var vd = AccessTools.TypeByName("KERBALISM.VesselData");
                _partData = vd == null ? null : AccessTools.Method(vd, "GetPartData", new[] { typeof(uint) });
                var pd = AccessTools.TypeByName("KERBALISM.PartData");
                _drive = pd == null ? null : AccessTools.Property(pd, "Drive");
                var drive = AccessTools.TypeByName("KERBALISM.Drive");
                _empty = drive == null ? null : AccessTools.Method(drive, "Empty", Type.EmptyTypes);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Homestead] warehouse: Kerbalism's drives not reachable: {e}");
                _vesselData = _partData = _empty = null;
                _drive = null;
            }
            if (_kerbalism && (_vesselData == null || _partData == null || _drive == null || _empty == null || _empty.ReturnType != typeof(bool)))
            {
                _vesselData = _partData = _empty = null;
                _drive = null;
                Debug.LogWarning("[Homestead] warehouse: Kerbalism's drives (DB.KerbalismData, VesselData.GetPartData, PartData.Drive, " +
                                 "Drive.Empty) not found — a part with an inventory is not taken whole (its science could not be checked)");
            }
        }

        /// <summary>Whether Kerbalism keeps science on the part's drive: true, false (none, or no Kerbalism); null — it could not
        /// be asked (KSP.log says why): the part is not taken, its files would be erased with it.</summary>
        static bool? DriveHasData(Part p)
        {
            if (!_tried) FindKerbalism();
            if (!_kerbalism) return false;
            if (_vesselData == null) return null;
            try
            {
                var vd = _vesselData.Invoke(null, new object[] { p.vessel });
                var pd = vd == null ? null : _partData.Invoke(vd, new object[] { p.flightID });
                // Kerbalism makes the data of any part of the vessel when asked: none — its data is not this vessel's, unknown
                if (pd == null) return null;
                var drive = _drive.GetValue(pd, null);
                if (drive == null) return false;
                return !(bool)_empty.Invoke(drive, null);
            }
            catch (Exception e)
            {
                if (!_failedSaid)
                {
                    _failedSaid = true;
                    Debug.LogError($"[Homestead] warehouse: the Kerbalism drive of {p.partInfo?.name} not read — parts are not taken whole: {e.InnerException ?? e}");
                }
                return null;
            }
        }

        // ---------------------------------------------------------------- MCP (tests on mcp_* saves)

        /// <summary>Test (MCP): the active vessel's parts the warehouse could take whole, one line each (index in vessel.parts).</summary>
        public static string McpList()
        {
            if (!WarehouseActions.VesselAt(out var v, out var body, out var biome)) return "no active vessel at a node";
            var site = Unloading.Site(v.mainBody, biome, v.GetCrewCount(), false);
            var lines = new List<string> { $"{body}:{biome} kerbals={v.GetCrewCount()} lift={site.LiftKN:0.###} kN noLimit={site.NoWeightLimit}" };
            foreach (var p in Candidates(v))
            {
                var r = Row(p, site, v.GetCrewCount());
                lines.Add($"part {v.parts.IndexOf(p)} {p.partInfo?.name}: piece={r.Facts.PieceT:0.####} t crew={r.Facts.Crew} " +
                          $"science={r.Facts.Science} drive={DriveHasData(p)} -> {r.Verdict} refusal={r.Refusal ?? "none"}");
            }
            return string.Join("\n", lines);
        }

        /// <summary>Test (MCP): «Выгрузить целиком» of the active vessel's part number <paramref name="partIndex"/>.</summary>
        public static string McpUnload(int partIndex)
        {
            var v = FlightGlobals.ActiveVessel;
            if (v == null || partIndex < 0 || partIndex >= v.parts.Count) return "no such part";
            return Unload(v.parts[partIndex]);
        }
    }
}
