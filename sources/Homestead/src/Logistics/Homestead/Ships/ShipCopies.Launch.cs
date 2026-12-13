using System.Collections.Generic;
using System.Linq;
using Homestead.Ships.Core;
using UnityEngine;

namespace Homestead.Ships
{
    /// <summary>
    /// For the career log only (item 14 of todo/dev-next-2026-11-15.md): the marks Homestead_PartRecord.shipId and liftoff —
    /// which ship of the list a vessel was rolled out as, and whether it left the ground since. Money and rules never read
    /// them; a failure here costs the log its fields, nothing else (the callers guard it).
    /// </summary>
    internal static partial class ShipCopies
    {
        /// <summary>A rollout: every part of the ship (not the items in its containers: nothing reads theirs) gets the id of its
        /// ship of the list (<paramref name="listId"/>; null or empty — a rollout past the list) and «not left the ground» — or
        /// «not known» when <paramref name="watched"/> is false: with the finance module off the takeoff is not watched
        /// (LaunchFeeModule does nothing), and «0» would claim the ship never flew. Returns the parts marked.</summary>
        public static int StampLaunch(ShipConstruct ship, string listId, bool watched)
        {
            int n = 0;
            if (ship?.parts == null) return 0;
            foreach (Part p in ship.parts)
            {
                var rec = p != null ? p.Modules.GetModule<Homestead_PartRecord>() : null;
                if (rec == null) continue;
                rec.shipId = listId ?? "";
                rec.liftoff = watched ? LaunchMarks.Stamped : "";
                n++;
            }
            StampEditorRotations(ship);
            return n;
        }

        static bool warnedEditorRot;

        /// <summary>A rollout: every part gets its rotation in the editor (Homestead_PartRecord.editorRot) from the craft of
        /// this launch — ShipConstruction.ShipConfig. By the decompiled game: FlightDriver.setStartupNewVessel loads the ship
        /// from its file, sets its shipFacility to the launch site's editor and saves it at once (ShipConstruction.CreateBackup:
        /// ShipConfig = SaveShip), before PutShipToGround; the rollout event comes later, in PostInit. So the craft holds the
        /// parts' rotations in the editor, the persistentIds the game may have given anew, and as «type» the launch site's
        /// editor — the same as the craft's own in the game (a list's craft, saved from a vessel, has none of its own). A part
        /// is found by its persistentId, else by its place (the ship is loaded from the craft's PART nodes in their order:
        /// the i-th part is the i-th node when the counts match and the names agree). A part not found gets an empty value (an
        /// old one, from an older rollout saved in the craft, must not stay). Never throws: the store turns the ship by the
        /// ground without it.</summary>
        static void StampEditorRotations(ShipConstruct ship)
        {
            try
            {
                var craft = ShipConstruction.ShipConfig;
                var nodes = craft?.GetNodes("PART");
                string facility = craft?.GetValue("type") == "SPH" ? "SPH" : "VAB";
                var byId = new Dictionary<uint, string>();
                if (nodes != null)
                    foreach (var pn in nodes)
                        if (uint.TryParse(pn.GetValue("persistentId"), out uint id) && pn.HasValue("rot"))
                            byId[id] = pn.GetValue("rot");
                bool sameOrder = nodes != null && nodes.Length == ship.parts.Count;
                int found = 0, missed = 0;
                for (int i = 0; i < ship.parts.Count; i++)
                {
                    Part p = ship.parts[i];
                    var rec = p != null ? p.Modules.GetModule<Homestead_PartRecord>() : null;
                    if (rec == null) continue;
                    string rot = null;
                    if (byId.TryGetValue(p.persistentId, out string r)) rot = r;
                    else if (sameOrder && NodeIsPart(nodes[i], p)) rot = nodes[i].GetValue("rot");
                    // The launch's id (Part.launchID, given in AssembleForLaunch, before this event): the store takes a value
                    // only of the root's launch and only from a part of that launch — a part carried in from another life (an
                    // inventory item put on in flight keeps its module's fields) or docked from another launch does not lead.
                    rec.editorRot = rot != null
                        ? rot.Replace(" ", "") + "," + facility + "," + p.launchID.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : "";
                    if (rot != null) found++;
                    else missed++;
                }
                if (missed > 0)
                    Debug.Log($"[Homestead] ships: «{ship.shipName}» rolled out: the editor's rotation kept for {found} parts, {missed} not " +
                              $"found in the craft ({(craft == null ? "no ShipConfig" : "by persistentId or place")}) — those are turned by the ground when stored");
            }
            catch (System.Exception e)
            {
                // No half-new, half-old values: an old one (from an older rollout, saved in the craft) would lead the store.
                foreach (Part p in ship.parts)
                {
                    var rec = p != null ? p.Modules.GetModule<Homestead_PartRecord>() : null;
                    if (rec != null) rec.editorRot = "";
                }
                if (warnedEditorRot) return;
                warnedEditorRot = true;
                Debug.LogWarning($"[Homestead] ships: the editor's rotation of the parts of «{ship?.shipName}» not kept at the rollout " +
                                 $"(logged once; a ship stored from such a launch is turned by the ground): {e}");
            }
        }

        /// <summary>The craft's PART node is of this part: its «part» value is «name_id» (the name dotted, as in the craft).</summary>
        static bool NodeIsPart(ConfigNode pn, Part p)
        {
            string v = pn?.GetValue("part");
            string name = p?.partInfo?.name;
            return v != null && name != null && v.StartsWith(name.Replace('_', '.') + "_", System.StringComparison.Ordinal);
        }

        /// <summary>The vessel's mark: «1» — it left the ground since its rollout, «0» — not, "" — not known.</summary>
        public static string LiftoffOf(Vessel v)
        {
            if (v == null) return "";
            if (!v.loaded) return LiftoffOf(v.protoVessel);
            return LaunchMarks.Liftoff(v.parts.Where(p => p != null).Select(p => p.Modules.GetModule<Homestead_PartRecord>()?.liftoff));
        }

        /// <summary>A takeoff (LaunchFeeModule.MarkFlown): every part of the vessel has left the ground.</summary>
        public static void MarkLiftoff(Vessel v)
        {
            if (v == null) return;
            if (v.loaded)
            {
                foreach (Part p in v.parts)
                {
                    var rec = p != null ? p.Modules.GetModule<Homestead_PartRecord>() : null;
                    if (rec != null) rec.liftoff = LaunchMarks.Lifted;
                }
                return;
            }
            foreach (var r in Records(v.protoVessel))
                r.SetValue("liftoff", LaunchMarks.Lifted, true);
        }

        /// <summary>The id of the ship of the list the vessel was rolled out as (its root part's, else any part's), or null.</summary>
        public static string ShipIdOf(Vessel v)
        {
            if (v == null) return null;
            if (!v.loaded) return ShipIdOf(v.protoVessel);
            var parts = v.parts.Where(p => p != null).ToList();
            var root = v.rootPart;
            if (root != null && parts.Remove(root)) parts.Insert(0, root);
            return LaunchMarks.ShipId(parts.Select(p => p.Modules.GetModule<Homestead_PartRecord>()?.shipId));
        }

        public static string ShipIdOf(ProtoVessel pv) => LaunchMarks.ShipId(Records(pv).Select(r => r.GetValue("shipId")));

        /// <summary>Of a craft (its first PART node is the root).</summary>
        public static string ShipIdOf(ConfigNode craft) => LaunchMarks.ShipId(Records(craft).Select(r => r.GetValue("shipId")));

        /// <summary>«1» — the craft's ship left the ground since its last rollout, «0» — it did not, "" — not known.</summary>
        public static string LiftoffOf(ConfigNode craft) => LaunchMarks.Liftoff(Records(craft).Select(r => r.GetValue("liftoff")));

        public static string LiftoffOf(ProtoVessel pv) => LaunchMarks.Liftoff(Records(pv).Select(r => r.GetValue("liftoff")));

        /// <summary>The record values of a craft's parts (no stored items), the root's first.</summary>
        static IEnumerable<ConfigNode> Records(ConfigNode craft)
        {
            foreach (var pn in craft?.GetNodes("PART") ?? new ConfigNode[0])
            {
                var rec = pn.GetNodes("MODULE").FirstOrDefault(m => m.GetValue("name") == ModuleName);
                if (rec != null) yield return rec;
            }
        }

        /// <summary>The record values of a snapshot's parts, the root's first.</summary>
        static IEnumerable<ConfigNode> Records(ProtoVessel pv)
        {
            var parts = pv?.protoPartSnapshots;
            if (parts == null) yield break;
            int root = pv.rootIndex >= 0 && pv.rootIndex < parts.Count ? pv.rootIndex : 0;
            for (int i = -1; i < parts.Count; i++)
            {
                int k = i < 0 ? root : i;
                if (i >= 0 && i == root) continue;
                if (k >= parts.Count) continue;
                var rec = parts[k]?.modules?.FirstOrDefault(m => m.moduleName == ModuleName)?.moduleValues;
                if (rec != null) yield return rec;
            }
        }
    }
}
