// Port Weld — GPL v3. The weld itself follows Konstruction's ModuleWeldablePort.PerformWeld and NodeUtilities ("Compress
// Parts": DetachPart, SwapLinks, SpawnStructures, MovePart, a new joint, the ports removed) — Konstruction, (c) 2016 Robert
// Palmer, GPL v3, github.com/UmbraSpaceIndustries/Konstruction. Changed here: the gap is closed by the attach points (Konstruction measured two attach nodes of each port and failed on a port
// with one); the surface attach node is relinked too; the joint is made by the game's own Part.CreateAttachJoint and
// Part.ResetJoints (as Part.Couple does after docking); the ports are removed by Part.Die without an explosion.
using System.Collections.Generic;
using UnityEngine;

namespace PortWeld
{
    internal static class Welder
    {
        /// <summary>
        /// What the weld needs, read before anything changes: if this throws, the vessel is untouched. <see cref="Weld"/> uses it.
        /// </summary>
        public sealed class Prepared
        {
            public Vector3 Offset;
            public AttachNode NodeA;
            public AttachNode NodeB;
        }

        public static Prepared Prepare(WeldPlan w)
        {
            // Where each linked part touches its port: LinkB comes onto LinkA's point.
            return new Prepared
            {
                Offset = Contact(w.LinkA, w.PortA) - Contact(w.LinkB, w.PortB),
                NodeA = w.LinkA.FindAttachNodeByPart(w.PortA),
                NodeB = w.LinkB.FindAttachNodeByPart(w.PortB),
            };
        }

        /// <summary>
        /// Weld by a checked plan (<see cref="WeldPlan.Make"/> in the same frame) and its <see cref="Prepare"/>. The vessel loses
        /// the two ports. A throw here leaves the vessel half done (the caller tells the player to load the quicksave); the ports'
        /// removal and the game's notices are done in any case, so the vessel at least is not left with a loose part in it.
        /// </summary>
        public static void Weld(WeldPlan w, Prepared prep)
        {
            Vessel v = w.PortA.vessel;
            try
            {
                Detach(w.PortA);
                Detach(w.PortB);
                SwapLinks(w.LinkA, w.PortA, w.LinkB);
                SwapLinks(w.LinkB, w.PortB, w.LinkA);

                SpawnStructures(w.LinkA, prep.NodeA);
                SpawnStructures(w.LinkB, prep.NodeB);

                Move(w.LinkB, prep.Offset);
                for (int i = 0; i < v.parts.Count; i++)
                    v.parts[i].UpdateOrgPosAndRot(v.rootPart);
                w.LinkB.CreateAttachJoint(w.LinkB.attachMode);
                // CreateAttachJoint returns without a joint when the part has no parent or is not attached
                if (w.LinkB.attachJoint == null)
                    throw new System.InvalidOperationException($"no joint between \"{w.LinkB.name}\" and \"{w.LinkA.name}\" after the weld");
                // as Part.Couple after docking: the joint is made unbreakable, ResetJoints gives it the real break limits, the
                // part's rigid attachment and the unbreakable-joints cheat (on load the unpack does it)
                w.LinkB.ResetJoints();
            }
            finally
            {
                Remove(w.PortA);
                Remove(w.PortB);
                try
                {
                    for (int i = 0; i < v.parts.Count; i++)
                        v.parts[i].SetCollisionIgnores();
                    v.CycleAllAutoStrut();
                    GameEvents.onVesselWasModified.Fire(v);
                }
                catch (System.Exception e)
                {
                    Log.Error($"after the weld on \"{v.vesselName}\": collision ignores, autostruts or the vessel-modified notice failed: {e}");
                }
            }
            Log.Info($"welded on \"{v.vesselName}\": \"{w.LinkA.name}\" ({w.LinkA.flightID}) and \"{w.LinkB.name}\" ({w.LinkB.flightID}), "
                + $"moved {prep.Offset.magnitude:0.000} m");
        }

        /// <summary>
        /// The point where <paramref name="link"/> and <paramref name="port"/> are attached, in world space: the link's own node
        /// first — the two links' nodes are what must meet (a port moved by the offset tool has its node off the link's); the
        /// port's node when the link has none to it (the port surface-attached on the link).
        /// </summary>
        private static Vector3 Contact(Part link, Part port)
        {
            // FindAttachNodeByPart sees the surface attach node as well
            AttachNode n = link.FindAttachNodeByPart(port);
            if (n != null)
                return link.transform.TransformPoint(n.position);
            n = port.FindAttachNodeByPart(link);
            if (n != null)
                return port.transform.TransformPoint(n.position);
            // WeldPlan.Make refuses such a pair; here before any change, so the weld stops with the vessel untouched
            throw new System.InvalidOperationException($"no attach node between \"{link.name}\" and \"{port.name}\"");
        }

        /// <summary>Konstruction's DetachPart: the port keeps no links (its joint to the parent is destroyed).</summary>
        private static void Detach(Part port)
        {
            if (port.attachJoint != null)
                port.attachJoint.DestroyJoint();
            port.parent = null;
            port.children.Clear();
            for (int i = 0; i < port.attachNodes.Count; i++)
                port.attachNodes[i].attachedPart = null;
            if (port.srfAttachNode != null)
                port.srfAttachNode.attachedPart = null;
        }

        /// <summary>Konstruction's SwapLinks: every link of <paramref name="keep"/> to the old port now leads to the other part.</summary>
        private static void SwapLinks(Part keep, Part oldPort, Part other)
        {
            if (keep.parent == oldPort)
                keep.parent = other;
            if (keep.attachJoint != null && (keep.attachJoint.Child == oldPort || keep.attachJoint.Parent == oldPort))
                keep.attachJoint.DestroyJoint();
            for (int i = 0; i < keep.attachNodes.Count; i++)
                if (keep.attachNodes[i].attachedPart == oldPort)
                    keep.attachNodes[i].attachedPart = other;
            if (keep.srfAttachNode != null && keep.srfAttachNode.attachedPart == oldPort)
                keep.srfAttachNode.attachedPart = other;
            int k = keep.children.IndexOf(oldPort);
            if (k >= 0)
                keep.children[k] = other;
        }

        /// <summary>Konstruction's SpawnStructures: a structural shroud on the node that is now attached again.</summary>
        private static void SpawnStructures(Part p, AttachNode node)
        {
            if (node == null)
                return;
            List<ModuleStructuralNode> list = p.FindModulesImplementing<ModuleStructuralNode>();
            for (int i = 0; i < list.Count; i++)
                if (list[i].attachNodeNames != null && list[i].attachNodeNames.Contains(node.id))
                    list[i].SpawnStructure();
        }

        /// <summary>
        /// Konstruction's MovePart: the part and its subtree by <paramref name="offset"/>. Only parts with a rigidbody are moved:
        /// a physicsless part rides on its parent's transform. LinkB itself has a rigidbody (<see cref="WeldPlan.Make"/>).
        /// </summary>
        private static void Move(Part p, Vector3 offset)
        {
            if (p.physicalSignificance == Part.PhysicalSignificance.FULL && p.Rigidbody != null)
            {
                p.transform.position += offset;
                p.Rigidbody.position = p.transform.position;
            }
            for (int i = 0; i < p.children.Count; i++)
                Move(p.children[i], offset);
        }

        /// <summary>
        /// The port goes as a part destroyed without a blast: it has no links left, so nothing falls off with it. Part.Die runs
        /// other mods' code; a throw there is logged and does not stop the other port's removal.
        /// </summary>
        private static void Remove(Part port)
        {
            try
            {
                if (port != null && port.State != PartStates.DEAD)
                    port.Die();
            }
            catch (System.Exception e)
            {
                Log.Error($"the welded port \"{(port != null ? port.name : "?")}\" was not removed cleanly: {e}");
            }
        }
    }
}
