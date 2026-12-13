using System;
using System.Collections.Generic;

namespace Homestead.Ships.Core
{
    /// <summary>
    /// Pure rules of the science instrument failures (todo/science-instrument-failures.md, СФ-Т2; rules НП5, НП15, НП16 of
    /// tools/wolf_economy/economy/rules_scifail.txt). The failure nodes themselves are Kerbalism's Reliability, put by the
    /// local modification GameData/zzz_ScienceFailures (tools/scifail/gen_scifail_patch.py); a node of ours is one whose
    /// redundancy label starts with «Sci», and its key <c>sciLinked</c> names the modules that stop with it. The KSP side —
    /// <see cref="Homestead.Ships.ScienceFailures"/>.
    /// </summary>
    public static class ScienceFailureRules
    {
        public const string KindPrefix = "SciKind_", PartPrefix = "SciPart_", InstrPrefix = "SciInstr_";
        /// <summary>Localization keys of zzz_ScienceFailures/Localization.cfg.</summary>
        public const string LocPrefix = "#LOC_SciFail_", IdenticalKey = "#LOC_SciFail_IdenticalParts", ScannersKey = "#LOC_SciFail_Scanners";

        /// <summary>A redundancy label of our nodes (NП15): kind, part or instrument of a part.</summary>
        public static bool IsOurs(string redundancy) => redundancy != null && redundancy.StartsWith("Sci", StringComparison.Ordinal);

        /// <summary>The module names of a node's <c>sciLinked</c> value (space separated; null or empty — none).</summary>
        public static List<string> Linked(string value)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(value)) return list;
            foreach (string s in value.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (!list.Contains(s)) list.Add(s);
            return list;
        }

        /// <summary>
        /// The redundancy bonus of an unloaded vessel (НП15, Kerbalism's Incentive_redundancy, decompile 3.44): when a node
        /// with label <paramref name="failed"/> fails, does another node's term double? Kerbalism compares the label written
        /// in the save, which is always empty there (the field is not persistent) — so our labels are taken from the part's
        /// prefab (<paramref name="prefabLabel"/>), the rest as Kerbalism does (<paramref name="savedLabel"/>, a bug kept
        /// until the maintenance circle fixes it for every node, Д-sf-5).
        /// </summary>
        public static bool Extends(string prefabLabel, string savedLabel, string failed)
        {
            string label = IsOurs(prefabLabel) ? prefabLabel : savedLabel ?? "";
            return label == (failed ?? "");
        }

        /// <summary>
        /// What Kerbalism shows for a redundancy label of ours (НП15; its own labels — null, left as they are).
        /// <list type="bullet">
        /// <item><c>SciKind_x</c> — the kind's word from the localization (<c>#LOC_SciFail_SciKind_x</c>); no such key — the
        /// kind's name;</item>
        /// <item><c>SciPart_x</c> — the part's title; not found (the game is still loading) — «identical parts»;</item>
        /// <item><c>SciInstr_x</c> — the part's title and «scanners» (the iHAL probe's scanners beside its core sensors).</item>
        /// </list>
        /// <paramref name="loc"/> gives a localization key's text or null when there is none; <paramref name="partTitle"/>
        /// a part's title by its config name or null.
        /// </summary>
        public static string Label(string group, Func<string, string> loc, Func<string, string> partTitle)
        {
            if (!IsOurs(group)) return null;
            if (group.StartsWith(KindPrefix, StringComparison.Ordinal))
                return loc(LocPrefix + group) ?? group.Substring(KindPrefix.Length);
            bool instr = group.StartsWith(InstrPrefix, StringComparison.Ordinal);
            string prefix = instr ? InstrPrefix : group.StartsWith(PartPrefix, StringComparison.Ordinal) ? PartPrefix : null;
            if (prefix == null) return group;
            string title = partTitle(group.Substring(prefix.Length)) ?? loc(IdenticalKey) ?? "identical parts";
            return instr ? title + ": " + (loc(ScannersKey) ?? "scanners") : title;
        }

        /// <summary>The place of the module at <paramref name="index"/> among the modules of the same name before it
        /// (0 — the first of its name): a saved module's prefab is the prefab's module of that name and place, as Kerbalism's
        /// Lib.ModulePrefab takes it.</summary>
        public static int Ordinal(IList<string> names, int index)
        {
            int n = 0;
            for (int i = 0; i < index; i++)
                if (names[i] == names[index]) n++;
            return n;
        }

        /// <summary>A saved Reliability row of an unloaded vessel's part: the label written in the save (empty there, the
        /// field is not persistent) and the node's calendar.</summary>
        public struct SavedNode
        {
            public string SavedLabel;
            public double Last, Next;
        }

        /// <summary>
        /// The redundancy bonus of an unloaded vessel's part (НП15): which saved Reliability rows get the bonus when a node
        /// with label <paramref name="failed"/> fails, and their new term — <c>next + (next − last)</c>, as Kerbalism's
        /// Incentive_redundancy. The rows are paired with the prefab's Reliability modules by order (<paramref name="prefabLabels"/>,
        /// the prefab's labels in their order; Kerbalism's Lib.ModulePrefab, not a search by type — spec C9); a row without a
        /// prefab module is left as it is. Returns (row index, new next).
        /// </summary>
        public static List<KeyValuePair<int, double>> Bonus(IList<string> prefabLabels, IList<SavedNode> rows, string failed)
        {
            var list = new List<KeyValuePair<int, double>>();
            for (int i = 0; i < rows.Count && i < prefabLabels.Count; i++)
                if (Extends(prefabLabels[i], rows[i].SavedLabel, failed))
                    list.Add(new KeyValuePair<int, double>(i, rows[i].Next + (rows[i].Next - rows[i].Last)));
            return list;
        }

        /// <summary>A failure node of ours on a part: its type (Reliability.type), label and linked modules.</summary>
        public sealed class Node
        {
            public string Type, Label;
            public List<string> Linked = new List<string>();
            /// <summary>The node switches this module off: one of its type or a linked one.</summary>
            public bool Has(string moduleName) => moduleName == Type || Linked.Contains(moduleName);
        }

        /// <summary>Is a module held off by one of the given broken nodes (a scan of it refused; not registered again;
        /// not switched on by the repair of another node of the part).</summary>
        public static bool HeldOff(string moduleName, IEnumerable<Node> brokenNodes)
        {
            foreach (var n in brokenNodes)
                if (n != null && n.Has(moduleName)) return true;
            return false;
        }

        /// <summary>One module entry of a Kerbalism Configure SETUP: the module's name and how Configure picks it among the
        /// modules of that name — the id field and its value, or without a field the place among them (id_index).</summary>
        public struct SetupModule
        {
            public string Type, IdField, IdValue;
            public int IdIndex;
        }

        /// <summary>Is a module switched by Configure, as Configure.Find_module finds its modules (Kerbalism 3.44): an entry
        /// of the module's name with an id field — by the field's value; without one — the module at that place among the
        /// modules of its name (<paramref name="ordinal"/>, 0 — the first). (Configure takes the first module whose value
        /// matches; two modules of one name with the same value on one part are not told apart here.)</summary>
        public static bool ByConfigure(string moduleName, int ordinal, Func<string, string> field, IEnumerable<SetupModule> setup)
        {
            foreach (var s in setup)
            {
                if (s.Type != moduleName) continue;
                if (string.IsNullOrEmpty(s.IdField) ? s.IdIndex == ordinal : field(s.IdField) == s.IdValue) return true;
            }
            return false;
        }
    }
}
