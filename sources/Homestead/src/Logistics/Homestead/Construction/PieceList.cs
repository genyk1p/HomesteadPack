using System;
using Homestead.Construction.Core;
using Homestead.Trials;
using UnityEngine;

namespace Homestead.Construction
{
    /// <summary>
    /// The list of pieces in the game (todo/pieces-tz.md, П1): node HOMESTEAD_PIECES of GameData/Homestead/Pieces/pieces.cfg
    /// (tools/gen_economy.py), read from GameDatabase once. Read by the VAB's tooltip (PartInfo/PieceInfo, П3), the recipe
    /// changer's menu in the editor, the K of a place on the warehouse (PlacePieces, П4) and the lift of unpacking and packing (П8);
    /// the parcel (П6) will read it too.
    /// </summary>
    public static class PieceList
    {
        static PieceTable table;
        static bool tried;

        /// <summary>The list; null — and one error in KSP.log — when the file is missing or bad: then the tooltip says «no record»
        /// for every part; a parcel must refuse with the reason (П1: «Отправить» off, nothing counted indivisible), not take
        /// everything as whole.</summary>
        public static PieceTable Table
        {
            get
            {
                if (tried) return table;
                tried = true;
                try
                {
                    var nodes = GameDatabase.Instance.GetConfigNodes(PieceTable.NodeName);
                    if (nodes == null || nodes.Length != 1)
                    {
                        Debug.LogError($"[Homestead] pieces: {nodes?.Length ?? 0} {PieceTable.NodeName} nodes in GameData " +
                                       "(need one, GameData/Homestead/Pieces/pieces.cfg) — the tooltip says «no record», a parcel must refuse");
                        return null;
                    }
                    table = PieceTable.Parse(TrialsScenario.ToRaw(nodes[0]));
                    Debug.Log($"[Homestead] pieces: {table.PartCount} parts and {table.RecipeCount} recipes of modules read, " +
                              $"panels up to {table.PanelT} t");
                }
                catch (FormatException e)
                {
                    Debug.LogError($"[Homestead] pieces: {e.Message} — the tooltip says «no record», a parcel must refuse " +
                                   "(run KSPMods/Homestead/tools/gen_economy.py)");
                    table = null;
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Homestead] pieces: reading the list failed (a bug) — the tooltip says «no record», a parcel must refuse: {e}");
                    table = null;
                }
                return table;
            }
        }
    }
}
