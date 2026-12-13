using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using LauncherRating.Core;
using UnityEngine;

namespace LauncherRating
{
    /// <summary>Before a launcher is saved its root goes to the top of its stack (todo/craft-reroot-broken-tz.md): the stock
    /// «Merge» holds a craft by its root, so a launcher rooted at a tank in its middle cannot be put under a payload.
    /// The move is the stock tool's own (EditorReRootUtil.MakeRoot turns the tree, the editor's root field follows), and the
    /// root goes first in the editor's part list: the stock tool leaves the old root there, so a craft saved after it lists
    /// the old root first and a reader of the file takes the wrong part for the root (the game itself takes the tree's top).
    /// Whatever happens in the move, the editor is checked after it (<see cref="Settle"/>): one tree, its top the root field.
    /// VAB only: «up» is the hangar's +Y there.</summary>
    static class RootTop
    {
        static readonly FieldInfo RootField = typeof(EditorLogic).GetField("rootPart", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        public enum Problem
        {
            None,
            /// <summary>A part is in the player's hand (the editor's selected part): the move would leave it holding a child.</summary>
            Held,
            /// <summary>The game does not take the top part as a root (not a root candidate) — the stock tool would not either.</summary>
            Refused,
            /// <summary>Not moved for an error (KSP.log): a missing stock member, an exception in the move.</summary>
            Error,
            /// <summary>The vessel in the editor is not one tree after the move: saving it would write a broken craft.</summary>
            Broken,
        }

        public sealed class Result
        {
            /// <summary>The part made the root; null — nothing moved (the root is the top already, or not the VAB).</summary>
            public Part Moved;
            /// <summary>The top part the root should have gone to, when it did not (<see cref="Why"/>).</summary>
            public Part Top;
            public Problem Why;
        }

        public static Result Ensure(EditorLogic editor)
        {
            var r = new Result();
            if (editor?.ship == null || EditorDriver.editorFacility != EditorFacility.VAB) return r;
            Part root = EditorLogic.RootPart;
            if (root == null) return r;
            var ship = editor.ship;
            Part top = StackTop.Find(root, p => Above(p, ship));
            if (top == null) return r;
            if (top == root)
            {
                // the root is the top already, maybe after the stock Root tool, which leaves the old root first in the
                // list: put it first, so the saved file lists the root first too
                if (ship.parts.Count > 0 && ship.parts[0] != root && RootField != null && RootField.FieldType == typeof(Part)
                    && Settle(editor) == null)
                {
                    Log.Error("the vessel in the editor is not one tree: not saved");
                    r.Why = Problem.Broken;
                }
                return r;
            }
            r.Top = top;
            if (EditorLogic.SelectedPart != null)
            {
                r.Why = Problem.Held;
                return r;
            }
            if (RootField == null || RootField.FieldType != typeof(Part))
            {
                Log.Warning("EditorLogic.rootPart not found: the launcher's root not moved to the top");
                r.Why = Problem.Error;
                return r;
            }
            try
            {
                if (!EditorReRootUtil.MakeRoot(top, root))   // the game says why in KSP.log ([Editor Root Utils])
                {
                    Log.Warning($"the game refused {top.name} as the root (it stays {root.name})");
                    r.Why = Problem.Refused;
                    return r;
                }
            }
            catch (Exception e)
            {
                // the tree may be half turned: Settle below finds its top or says it is broken
                Log.Error($"moving the launcher's root to {top.name} failed: {e}");
                r.Why = Problem.Error;
            }
            Part now = Settle(editor);
            if (now == null)
            {
                Log.Error("the vessel in the editor is not one tree after the root move: not saved");
                r.Why = Problem.Broken;
                return r;
            }
            if (now != root) r.Moved = now;
            if (now == top) r.Why = Problem.None;
            else if (r.Why == Problem.None) r.Why = Problem.Error;   // turned, but not to the top (should not happen)
            try
            {
                editor.SetBackup();   // an undo point, the craft the editor keeps, onEditorShipModified
            }
            catch (Exception e)
            {
                Log.Error($"no undo point after the root move (the root did move): {e}");
            }
            try
            {
                if (r.Moved != null) GameEvents.onEditorPartEvent.Fire(ConstructionEventType.PartRootSelected, r.Moved);
            }
            catch (Exception e)
            {
                Log.Warning($"a mod failed on the root-selected event: {e.Message}");
            }
            if (r.Moved != null) Log.Info($"launcher root moved from {root.name} to {r.Moved.name} (the top of its stack: {top.name})");
            return r;
        }

        /// <summary>Makes the editor's root field and the first part of its list the top of the vessel's tree; returns that
        /// top, or null when the vessel is not one tree (more or fewer than one part without a parent, or a part whose
        /// parents do not lead to it).</summary>
        static Part Settle(EditorLogic editor)
        {
            var parts = editor.ship.parts;
            var tops = parts.Where(p => p != null && p.parent == null).ToList();
            if (tops.Count != 1) return null;
            Part top = tops[0];
            foreach (var p in parts)
            {
                if (p == null) return null;
                int steps = 0;
                Part at = p;
                while (at.parent != null && steps++ <= parts.Count) at = at.parent;
                if (at != top) return null;
            }
            if (EditorLogic.RootPart != top) RootField.SetValue(editor, top);
            // the root first in the list, as a freshly built craft has it (the saved file's first PART)
            if (parts.Count > 0 && parts[0] != top && parts.Remove(top)) parts.Insert(0, top);
            return top;
        }

        /// <summary>The parts on the ship attached to <paramref name="p"/> across its stack nodes, with how much each node
        /// points up in the hangar.</summary>
        static IEnumerable<KeyValuePair<Part, double>> Above(Part p, ShipConstruct ship)
        {
            if (p?.attachNodes == null) yield break;
            foreach (var n in p.attachNodes)
            {
                if (n == null || n.nodeType != AttachNode.NodeType.Stack || n.attachedPart == null || !ship.Contains(n.attachedPart)) continue;
                Vector3 dir = p.transform.TransformDirection(n.orientation);
                if (dir.sqrMagnitude < 1e-6f) continue;
                yield return new KeyValuePair<Part, double>(n.attachedPart, Vector3.Dot(dir.normalized, Vector3.up));
            }
        }
    }
}
