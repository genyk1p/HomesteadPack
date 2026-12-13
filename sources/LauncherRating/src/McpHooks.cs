using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LauncherRating
{
    /// <summary>For tests through MCP (reflect_invoke root='static:LauncherRating.McpHooks'): the API of
    /// <see cref="Api"/> driven with arguments MCP can pass (strings and numbers). Not for other mods.</summary>
    public static class McpHooks
    {
        static uint[] Ids(string list) => (list ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => uint.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();

        static void Collect(Part p, HashSet<Part> into)
        {
            if (p == null || !into.Add(p)) return;
            foreach (var c in p.children) Collect(c, into);
        }

        /// <summary>The parts of the vessel in the editor, one a line: «index name persistentId parentIndex istg».</summary>
        public static string Parts()
        {
            var ship = EditorLogic.fetch?.ship;
            if (ship == null) return "no editor";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < ship.parts.Count; i++)
            {
                var p = ship.parts[i];
                sb.Append(i).Append(' ').Append(p.partInfo?.name).Append(' ').Append(p.persistentId).Append(' ')
                  .Append(p.parent != null ? ship.parts.IndexOf(p.parent) : -1).Append(' ').Append(p.inverseStage).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary><see cref="Api.RateCarried"/> of the vessel in the editor with the payload <paramref name="cut"/>: parts by
        /// index in the editor's list («#3») or persistentId, comma separated; «+» before one — with all its children:
        /// «tonnes | why | carried parts».</summary>
        public static string RateCarried(string cut)
        {
            var ship = EditorLogic.fetch?.ship;
            if (ship == null) return "no editor";
            var set = new HashSet<Part>();
            foreach (var raw in (cut ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = raw.Trim();
                bool tree = t.StartsWith("+");
                if (tree) t = t.Substring(1);
                Part p = t.StartsWith("#")
                    ? (int.TryParse(t.Substring(1), out int i) && i >= 0 && i < ship.parts.Count ? ship.parts[i] : null)
                    : ship.parts.FirstOrDefault(x => x.persistentId.ToString(CultureInfo.InvariantCulture) == t);
                if (p == null) return "no part " + raw;
                if (tree) Collect(p, set);
                else set.Add(p);
            }
            int tonnes = Api.RateCarried(ship, set.ToList());
            return tonnes + " | " + Api.LastWhy() + " | " + set.Count;
        }

        /// <summary><see cref="Api.WriteLauncher"/> from the craft file <paramref name="craftPath"/> (any scene) with the PART
        /// nodes of <paramref name="cutIds"/> (persistentIds — each part listed, children are not followed) taken out:
        /// «path | why».</summary>
        public static string WriteFromFile(string craftPath, string cutIds, uint top, int tonnes, string extra)
        {
            var node = ConfigNode.Load(craftPath);
            if (node == null) return "no file " + craftPath;
            var cut = new HashSet<uint>(Ids(cutIds));
            var keep = node.GetNodes("PART").Where(n => !uint.TryParse(n.GetValue("persistentId"), out uint id) || !cut.Contains(id)).ToList();
            node.RemoveNodes("PART");
            foreach (var n in keep) node.AddNode(n);
            string path = Api.WriteLauncher(node, top, tonnes, extra);
            return (path ?? "null") + " | " + Api.LastWhy();
        }

        /// <summary>A save check refusing with <paramref name="text"/> (owner «McpTest»); "" — the check removed.</summary>
        public static string TestCheck(string text)
        {
            Api.AddSaveCheck("McpTest", string.IsNullOrEmpty(text) ? null : (Func<ShipConstruct, string>)(s => text));
            return "ok";
        }

        static int saved;
        static string savedLast = "";
        static bool listening;

        /// <summary>Counts <see cref="Api.LauncherSaved"/> from now on: «count | last path, tonnes, parts».</summary>
        public static string SavedEvents()
        {
            if (!listening)
            {
                Api.LauncherSaved += (path, ship, tonnes) =>
                {
                    saved++;
                    savedLast = path + ", " + tonnes + " t, " + (ship?.parts?.Count ?? -1) + " parts";
                };
                listening = true;
            }
            return saved + " | " + savedLast;
        }
    }
}
