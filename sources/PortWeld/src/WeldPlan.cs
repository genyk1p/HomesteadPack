// Port Weld — GPL v3. The pair and the parts behind it are found as in Konstruction's ModuleWeldablePort.LoadWeldingData
// (Konstruction, (c) 2016 Robert Palmer, GPL v3, github.com/UmbraSpaceIndustries/Konstruction); the checks are new.
using System.Collections.Generic;
using KSP.Localization;

namespace PortWeld
{
    /// <summary>
    /// What one weld does, checked before anything changes:
    ///
    ///   LinkA == PortA == PortB == LinkB     becomes     LinkA == LinkB
    ///
    /// PortA is the parent of PortB in the part tree (the pair is "connected directly": parent and child, docked in flight or
    /// joined in the VAB). LinkA and LinkB are the only other parts on each port. LinkB with its subtree ("the moved side") is
    /// moved onto LinkA; nothing else moves. PortB is never the root (it has a parent); PortA as the root is refused (as in
    /// Konstruction): the game keeps the Vessel component on the root part's own game object (ProtoPartSnapshot.Load adds the
    /// root Part to the vessel's object, a launch puts the vessel on the root's object), so the root cannot go without the
    /// vessel; moving it would mean a new vessel with a new id — Kerbalism, Homestead, contracts track the vessel by it.
    /// </summary>
    internal sealed class WeldPlan
    {
        public Part PortA;
        public Part PortB;
        public Part LinkA;
        public Part LinkB;

        /// <summary>The other docking port this port is welded to: its parent first (as Konstruction), then a child.</summary>
        public static Part Partner(Part port)
        {
            if (port == null)
                return null;
            if (Weldable(port.parent))
                return port.parent;
            for (int i = 0; i < port.children.Count; i++)
                if (Weldable(port.children[i]))
                    return port.children[i];
            return null;
        }

        /// <summary>A part with a docking node and the weld module (parts with crew seats have no weld module: the patch).</summary>
        public static bool Weldable(Part p)
        {
            return p != null && p.State != PartStates.DEAD && p.FindModuleImplementing<ModuleDockingNode>() != null
                && p.FindModuleImplementing<ModulePortWeld>() != null;
        }

        /// <summary>The plan for welding the pair of <paramref name="clicked"/>, or null and why not (a line for the screen).</summary>
        public static WeldPlan Make(Part clicked, out string why)
        {
            why = null;
            Vessel v = clicked != null ? clicked.vessel : null;
            if (v == null || !v.loaded)
            {
                why = Localizer.Format("#LOC_PortWeld_NotLoaded");
                return null;
            }
            if (v.packed || TimeWarp.CurrentRate > 1f)
            {
                why = Localizer.Format("#LOC_PortWeld_Warp");
                return null;
            }
            Part other = Partner(clicked);
            if (other == null)
            {
                why = Localizer.Format("#LOC_PortWeld_NoPartner");
                return null;
            }

            var w = new WeldPlan();
            w.PortA = other == clicked.parent ? other : clicked;
            w.PortB = w.PortA == clicked ? other : clicked;

            if (w.PortA == v.rootPart)
            {
                why = Localizer.Format("#LOC_PortWeld_Root", Quote(Title(w.PortA)));
                return null;
            }
            // PortA is not the root: its part is its parent, its other children are extra. PortB's parent is PortA: its part is
            // its one child.
            w.LinkA = w.PortA.parent;
            var extra = new List<Part>();
            for (int i = 0; i < w.PortA.children.Count; i++)
                if (w.PortA.children[i] != w.PortB)
                    extra.Add(w.PortA.children[i]);
            if (extra.Count > 0)
            {
                why = Localizer.Format("#LOC_PortWeld_ExtraParts", Quote(Title(w.PortA)), Titles(extra));
                return null;
            }
            if (w.PortB.children.Count == 0)
            {
                why = Localizer.Format("#LOC_PortWeld_NothingBehind", Quote(Title(w.PortB)));
                return null;
            }
            if (w.PortB.children.Count > 1)
            {
                why = Localizer.Format("#LOC_PortWeld_SeveralBehind", Quote(Title(w.PortB)), Titles(w.PortB.children));
                return null;
            }
            w.LinkB = w.PortB.children[0];

            // After the weld LinkA and LinkB are tied by the nodes they had to their ports. Both ports surface-attached on the sides
            // of their parts (radial ports): neither part has a node to its port, so nothing would tie them — no joint anchor, no
            // link in the save.
            if (w.LinkA.FindAttachNodeByPart(w.PortA) == null && w.LinkB.FindAttachNodeByPart(w.PortB) == null)
            {
                why = Localizer.Format("#LOC_PortWeld_BothRadial");
                return null;
            }
            // Where each part touches its port must be known (Welder.Contact): a node on one side or the other.
            if (!Touch(w.LinkA, w.PortA) || !Touch(w.LinkB, w.PortB))
            {
                Part loose = Touch(w.LinkA, w.PortA) ? w.LinkB : w.LinkA;
                Log.Warning($"no attach node between \"{loose.name}\" and its port, the weld is refused");
                why = Localizer.Format("#LOC_PortWeld_NoNode", Quote(Title(loose)));
                return null;
            }

            if (!Physical(w.LinkA) || !Physical(w.LinkB))
            {
                why = Localizer.Format("#LOC_PortWeld_Physicsless", Quote(Title(Physical(w.LinkA) ? w.LinkB : w.LinkA)));
                return null;
            }

            Part cross = CrossLink(w);
            if (cross != null)
            {
                why = Localizer.Format("#LOC_PortWeld_CrossLink", Quote(Title(cross)));
                return null;
            }
            return w;
        }

        /// <summary>An attach node (the surface one too) ties the two parts, on either of them.</summary>
        private static bool Touch(Part a, Part b)
        {
            return a.FindAttachNodeByPart(b) != null || b.FindAttachNodeByPart(a) != null;
        }

        /// <summary>A part with its own rigidbody: a physicsless part rides on its parent's transform and has no joint of its own.</summary>
        private static bool Physical(Part p)
        {
            return p.physicalSignificance == Part.PhysicalSignificance.FULL && p.Rigidbody != null;
        }

        /// <summary>
        /// A strut, fuel line or second docking joint (docked within the same vessel) that ties the moved side to the rest of the
        /// vessel or to one of the ports. Moving the side onto LinkA would tear it; null if there is none.
        /// </summary>
        private static Part CrossLink(WeldPlan w)
        {
            var moved = new HashSet<Part>();
            Collect(w.LinkB, moved);
            Vessel v = w.PortA.vessel;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p is CompoundPart cp && cp.target != null && Crosses(w, moved, cp, cp.target))
                    return cp;
                List<ModuleDockingNode> nodes = p.FindModulesImplementing<ModuleDockingNode>();
                for (int j = 0; j < nodes.Count; j++)
                {
                    ModuleDockingNode dn = nodes[j];
                    if (dn.sameVesselDockJoint != null && dn.otherNode != null && Crosses(w, moved, p, dn.otherNode.part))
                        return p;
                }
            }
            return null;
        }

        private static bool Crosses(WeldPlan w, HashSet<Part> moved, Part a, Part b)
        {
            if (a == w.PortA || a == w.PortB || b == w.PortA || b == w.PortB)
                return true;
            return moved.Contains(a) != moved.Contains(b);
        }

        public static void Collect(Part p, HashSet<Part> into)
        {
            into.Add(p);
            for (int i = 0; i < p.children.Count; i++)
                Collect(p.children[i], into);
        }

        public static string Title(Part p)
        {
            return p != null && p.partInfo != null ? p.partInfo.title : p != null ? p.name : "?";
        }

        /// <summary>A part title in quotes of the language, without doubling the quotes a title often has itself (Clamp-O-Tron «…»).</summary>
        public static string Quote(string title)
        {
            bool ru = (Localizer.CurrentLanguage ?? "").StartsWith("ru", System.StringComparison.OrdinalIgnoreCase);
            if (ru)
                return title.IndexOf('«') >= 0 || title.IndexOf('»') >= 0 ? title : "«" + title + "»";
            return title.IndexOf('"') >= 0 ? title : "\"" + title + "\"";
        }

        private static string Titles(List<Part> parts)
        {
            var names = new List<string>();
            for (int i = 0; i < parts.Count; i++)
                names.Add(Title(parts[i]));
            return string.Join(", ", names);
        }
    }
}
