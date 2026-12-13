using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.Autopause.Core;
using KSP.Localization;
using UnityEngine;

namespace Homestead.Autopause
{
    /// <summary>
    /// Autopause 5: the tech nodes the player may open next — not researched, parents researched as the node asks (any or
    /// all), cost above zero, and not a node the tree hides as empty (hideEmpty with no part in it: zzz_HideEmptyTech hides
    /// the nodes of mods the modpack does not have). Read from the game's tree (AssetBase.RnDTechTree, the same in every
    /// scene) and the save's research state; kept for two seconds (a node is researched only in the R&D building).
    /// </summary>
    public static class TechTargets
    {
        const float KeepSeconds = 2f;
        static List<TechTarget> cache;
        static float cachedAt = -100;
        static bool failed;
        static Game game;
        static Dictionary<string, KeyValuePair<string, bool>> treeInfo;   // id -> (title, hideEmpty)
        static HashSet<string> withParts;

        public static List<TechTarget> Available()
        {
            if (game != HighLogic.CurrentGame)
            {
                // Another game: read the tree again, and give a failure of the last game another chance.
                game = HighLogic.CurrentGame;
                cache = null;
                treeInfo = null;
                failed = false;
            }
            if (cache != null && Time.realtimeSinceStartup - cachedAt < KeepSeconds) return cache;
            cachedAt = Time.realtimeSinceStartup;
            cache = new List<TechTarget>();
            if (failed || ResearchAndDevelopment.Instance == null || AssetBase.RnDTechTree == null) return cache;
            try
            {
                if (treeInfo == null) ReadTree();
                foreach (var n in AssetBase.RnDTechTree.GetTreeNodes())
                {
                    var tech = n?.tech;
                    if (tech == null || string.IsNullOrEmpty(tech.techID) || tech.scienceCost <= 0) continue;
                    if (Researched(tech.techID)) continue;
                    if (n.parents != null && n.parents.Count > 0)
                    {
                        bool ok = n.AnyParentToUnlock
                            ? n.parents.Any(p => p?.tech != null && Researched(p.tech.techID))
                            : n.parents.All(p => p?.tech != null && Researched(p.tech.techID));
                        if (!ok) continue;
                    }
                    treeInfo.TryGetValue(tech.techID, out var info);
                    if (info.Value && !withParts.Contains(tech.techID)) continue;   // hidden empty node
                    cache.Add(new TechTarget { Id = tech.techID, Title = info.Key ?? tech.techID, Cost = tech.scienceCost });
                }
            }
            catch (Exception e)
            {
                failed = true;
                cache = new List<TechTarget>();
                Debug.LogError($"[Homestead] autopause: the tech tree is not read, no stop for «science enough for a node» in this game: {e}");
            }
            return cache;
        }

        // RDTech.State.Available is the game's word for «researched» (Unavailable: not yet), not «can be researched».
        static bool Researched(string id) => ResearchAndDevelopment.GetTechnologyState(id) == RDTech.State.Available;

        static void ReadTree()
        {
            treeInfo = new Dictionary<string, KeyValuePair<string, bool>>();
            var tree = AssetBase.RnDTechTree.GetTreeConfigNode();
            if (tree != null && !tree.HasNode("RDNode") && tree.HasNode("TechTree")) tree = tree.GetNode("TechTree");
            if (tree != null)
                foreach (var rn in tree.GetNodes("RDNode"))
                {
                    string id = rn.GetValue("id");
                    if (string.IsNullOrEmpty(id)) continue;
                    bool hide = false;
                    rn.TryGetValue("hideEmpty", ref hide);
                    string title = rn.GetValue("title");
                    treeInfo[id] = new KeyValuePair<string, bool>(string.IsNullOrEmpty(title) ? id : Localizer.Format(title), hide);
                }
            if (treeInfo.Count == 0)
            {
                treeInfo = null;
                throw new InvalidOperationException($"the tech tree «{HighLogic.CurrentGame?.Parameters?.Career?.TechTreeUrl}» has no RDNode");
            }
            withParts = new HashSet<string>(PartLoader.LoadedPartsList.Where(p => !string.IsNullOrEmpty(p.TechRequired)).Select(p => p.TechRequired));
            Debug.Log($"[Homestead] autopause: tech tree read, {treeInfo.Count} nodes, {treeInfo.Count(kv => kv.Value.Value)} hidden when empty");
        }
    }
}
