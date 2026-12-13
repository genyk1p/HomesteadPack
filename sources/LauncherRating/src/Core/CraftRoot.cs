using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LauncherRating.Core
{
    /// <summary>One PART of a craft file: its values in file order (sub-nodes — MODULE, RESOURCE… — stay with the caller and
    /// are not touched). <see cref="Tag"/> — the caller's own object (its ConfigNode).</summary>
    public sealed class CraftPart
    {
        public object Tag;
        public readonly List<KeyValuePair<string, string>> Values;

        public CraftPart(IEnumerable<KeyValuePair<string, string>> values, object tag = null)
        {
            Values = new List<KeyValuePair<string, string>>(values ?? Enumerable.Empty<KeyValuePair<string, string>>());
            Tag = tag;
        }

        public string Get(string name)
        {
            foreach (var kv in Values)
                if (kv.Key == name) return kv.Value;
            return null;
        }

        /// <summary>«name_craftID» of the «part» value: the way other parts of the file refer to it.</summary>
        public string Ref => Get("part")?.Trim();

        public uint PersistentId => uint.TryParse(Get("persistentId")?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint id) ? id : 0;

        public override string ToString() => Ref;
    }

    /// <summary>The root of a launcher's craft written from a flying rocket (todo/serial-tz.md, LR-5): the parts cut off it
    /// (containers and what is on them) are gone from the list, the references to them stay in the others; the root goes to the
    /// top part of the launcher's stack, the way the stock Root tool turns a craft (EditorReRootUtil.MakeRoot): the «link» values
    /// on the path from the old root to the new one are turned, the new root is the first PART. Stricter than the stock tool: a
    /// path through a surface attachment is refused (its srfN would have to be turned into an attN).
    /// The file's own format (Assembly-CSharp, ShipConstruct.SaveShip): «part = name_craftID», «link = name_craftID» per child,
    /// «sym = name_craftID», «attN = node,name_craftID_pos_dir_pos_dir» (an empty node: «Null_0_…»), «srfN = srfAttach,name_craftID,
    /// …» — the part this one is surface-attached to (its parent), «attm» — 0 stack, 1 surface. Part names have no «_» (the game
    /// turns them into «.»), so a reference ends at its second «_».</summary>
    public static class CraftRoot
    {
        public enum Why
        {
            None,
            /// <summary>No parts left.</summary>
            Empty,
            /// <summary>The part asked for as the root is not among the parts.</summary>
            NoTop,
            /// <summary>The parts are not one tree: more or fewer than one part without a parent, a loop, or a part whose parent
            /// is not in the list.</summary>
            NotOneTree,
            /// <summary>The path from the old root to the new one goes through a surface attachment.</summary>
            SurfacePath,
        }

        /// <summary>The parts with the root at the part of <paramref name="topPersistentId"/>, that part first; null — refused,
        /// <paramref name="why"/> says why. References to parts not in <paramref name="parts"/> are dropped first («link», «sym»,
        /// «srfN» values go; an «attN» becomes an empty node). The values of the parts are changed in place; the order of the
        /// others is kept.</summary>
        public static List<CraftPart> Reroot(List<CraftPart> parts, uint topPersistentId, out Why why)
        {
            why = Why.None;
            if (parts == null || parts.Count == 0)
            {
                why = Why.Empty;
                return null;
            }
            var byRef = new Dictionary<string, CraftPart>();
            foreach (var p in parts)
            {
                string r = p.Ref;
                if (string.IsNullOrEmpty(r) || byRef.ContainsKey(r))
                {
                    why = Why.NotOneTree;   // a part without a reference, or two with one: the file is not a craft we can read
                    return null;
                }
                byRef[r] = p;
            }
            foreach (var p in parts) DropMissing(p, byRef);

            // parent of each part: the one that lists it in «link»
            var parent = new Dictionary<CraftPart, CraftPart>();
            foreach (var p in parts)
                foreach (var child in Links(p))
                {
                    var c = byRef[child];
                    if (parent.ContainsKey(c) || c == p)
                    {
                        why = Why.NotOneTree;
                        return null;
                    }
                    parent[c] = p;
                }
            var roots = parts.Where(p => !parent.ContainsKey(p)).ToList();
            if (roots.Count != 1)
            {
                why = Why.NotOneTree;
                return null;
            }
            var root = roots[0];
            // every part leads up to the root (no loop hanging aside)
            foreach (var p in parts)
            {
                var at = p;
                int steps = 0;
                while (parent.TryGetValue(at, out var up))
                {
                    at = up;
                    if (++steps > parts.Count) break;
                }
                if (at != root)
                {
                    why = Why.NotOneTree;
                    return null;
                }
            }

            var top = parts.FirstOrDefault(p => p.PersistentId == topPersistentId && topPersistentId != 0);
            if (top == null)
            {
                why = Why.NoTop;
                return null;
            }
            // the path from the top up to the old root: top, its parent, … root
            var path = new List<CraftPart> { top };
            while (path[path.Count - 1] != root) path.Add(parent[path[path.Count - 1]]);
            // a surface attachment on the path: the child's srfN names its parent
            for (int i = 0; i + 1 < path.Count; i++)
                if (AttachedBySurfaceTo(path[i], path[i + 1]))
                {
                    why = Why.SurfacePath;
                    return null;
                }
            // turn the links: path[i+1] was the parent of path[i]; now path[i] is the parent of path[i+1]
            for (int i = 0; i + 1 < path.Count; i++)
            {
                CraftPart child = path[i], up = path[i + 1];
                RemoveValue(up, "link", child.Ref);
                child.Values.Add(new KeyValuePair<string, string>("link", up.Ref));
                SetValue(up, "attm", "0");   // hangs on its new parent by a stack node
            }
            var result = new List<CraftPart>(parts.Count) { top };
            result.AddRange(parts.Where(p => p != top));
            return result;
        }

        /// <summary>The children this part lists, by reference.</summary>
        static IEnumerable<string> Links(CraftPart p) =>
            p.Values.Where(kv => kv.Key == "link").Select(kv => kv.Value.Trim()).ToList();

        /// <summary>The reference inside an «attN» value («node,name_id_…»), or null when it is not one.</summary>
        public static string AttRef(string att, out string node, out string rest)
        {
            node = rest = null;
            if (att == null) return null;
            int comma = att.IndexOf(',');
            if (comma < 0) return null;
            node = att.Substring(0, comma);
            string tail = att.Substring(comma + 1).Trim();
            int first = tail.IndexOf('_');
            if (first < 0) return null;
            int second = tail.IndexOf('_', first + 1);
            string reference = second < 0 ? tail : tail.Substring(0, second);
            rest = second < 0 ? "" : tail.Substring(second + 1);
            return reference;
        }

        /// <summary>The reference inside an «srfN» value («srfAttach,name_id,mesh,…»).</summary>
        public static string SrfRef(string srf)
        {
            if (srf == null) return null;
            var bits = srf.Split(',');
            return bits.Length >= 2 ? bits[1].Trim() : null;
        }

        static bool Present(string reference, Dictionary<string, CraftPart> byRef) => reference != null && byRef.ContainsKey(reference);

        static bool IsEmptyAtt(string reference) => reference == null || reference.StartsWith("Null_", StringComparison.Ordinal);

        static void DropMissing(CraftPart p, Dictionary<string, CraftPart> byRef)
        {
            for (int i = p.Values.Count - 1; i >= 0; i--)
            {
                var kv = p.Values[i];
                switch (kv.Key)
                {
                    case "link":
                    case "sym":
                        if (!Present(kv.Value.Trim(), byRef)) p.Values.RemoveAt(i);
                        break;
                    case "srfN":
                        string s = SrfRef(kv.Value);
                        if (s != null && s != "-1" && !Present(s, byRef)) p.Values.RemoveAt(i);
                        break;
                    case "attN":
                        string a = AttRef(kv.Value, out string node, out string rest);
                        if (!IsEmptyAtt(a) && !Present(a, byRef))
                            p.Values[i] = new KeyValuePair<string, string>("attN", node + ",Null_0_" + rest);
                        break;
                }
            }
        }

        static bool AttachedBySurfaceTo(CraftPart child, CraftPart up)
        {
            foreach (var kv in child.Values)
                if (kv.Key == "srfN" && SrfRef(kv.Value) == up.Ref) return true;
            return false;
        }

        static void RemoveValue(CraftPart p, string name, string value)
        {
            int i = p.Values.FindIndex(kv => kv.Key == name && kv.Value.Trim() == value);
            if (i >= 0) p.Values.RemoveAt(i);
        }

        static void SetValue(CraftPart p, string name, string value)
        {
            int i = p.Values.FindIndex(kv => kv.Key == name);
            if (i >= 0) p.Values[i] = new KeyValuePair<string, string>(name, value);
        }
    }
}
