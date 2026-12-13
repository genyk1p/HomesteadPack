using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens;
using UnityEngine;

namespace PartTitleSearch
{
    /// <summary>
    /// The stock VAB/SPH search (BasePartCategorizer.PartMatchesSearch) matches the query against the part's
    /// tags. Its "auto tags" hold the words of the title in the game language only, and a title word of up to
    /// 3 letters must be typed whole, a longer one from its start; config tags, manufacturer and category match
    /// too. So a part is found by words that are not in its name, often not found by a piece of its name, and
    /// never by its name in another language.
    ///
    /// A prefix on PartMatchesSearch replaces the match: every term of the query must be a piece of one title
    /// of the part, case-insensitive, ё = е. The titles are the part's English and Russian names from the parts
    /// registry (titles.tsv next to this folder, written by tools/parts_registry/registry.py from parts.jsonl)
    /// plus the title the game shows now. Descriptions, tags and manufacturer do not count. The table holds the
    /// parts the registry counts visible in the VAB, category none included; a part missing from it is searched by
    /// its shown title, and with category none stays out, as in stock (kerbals, flag).
    ///
    /// The query terms come already split by the stock code (SearchTagSplit: lower case, split on space | ; , -).
    /// The registry repeats this match in Python (registry.py: search_terms, search_match; search_table writes only
    /// visible parts; `show` uses
    /// it) and its check 6 reads the "patched ... N parts" line below from KSP.log: change them together.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class Loader : MonoBehaviour
    {
        private const string HarmonyId = "PartTitleSearch";
        private const string TableFile = "titles.tsv";

        /// <summary>Dotted part name (as AvailablePart.name) -> its titles from the registry, normalized.</summary>
        private static Dictionary<string, string[]> table = new Dictionary<string, string[]>();

        /// <summary>A failing match is logged once, not for every part on every keystroke.</summary>
        private static bool matchErrorLogged;

        private void Start()
        {
            try
            {
                table = ReadTable();
                var harmony = new Harmony(HarmonyId);
                harmony.Patch(AccessTools.Method(typeof(BasePartCategorizer), "PartMatchesSearch"),
                    prefix: new HarmonyMethod(typeof(Loader), nameof(Prefix)));
                Log.Info($"patched BasePartCategorizer.PartMatchesSearch: search by part titles, {table.Count} parts in {TableFile}");
            }
            catch (Exception e)
            {
                Log.Error($"patching failed, the stock search is left as it is: {e}");
            }
        }

        /// <summary>
        /// titles.tsv: one part per line, `name TAB english TAB russian` (empty field = no title in that language);
        /// lines starting with # are comments. A missing or broken file leaves only the title the game shows.
        /// </summary>
        private static Dictionary<string, string[]> ReadTable()
        {
            var result = new Dictionary<string, string[]>();
            string dir = Path.GetDirectoryName(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location));
            string path = Path.Combine(dir ?? "", TableFile);
            if (!File.Exists(path))
            {
                Log.Warning($"no {path}: parts are searched by the title in the game language only");
                return result;
            }
            try
            {
                int bad = 0;
                foreach (string line in File.ReadAllLines(path, System.Text.Encoding.UTF8))
                {
                    if (line.Length == 0 || line[0] == '#')
                        continue;
                    string[] cols = line.Split('\t');
                    if (cols.Length < 2 || cols[0].Length == 0)
                    {
                        bad++;
                        continue;
                    }
                    var titles = new List<string>();
                    for (int i = 1; i < cols.Length; i++)
                        if (cols[i].Length > 0)
                            titles.Add(Normalize(cols[i]));
                    result[cols[0]] = titles.ToArray();
                }
                if (bad > 0)
                    Log.Warning($"{path}: {bad} lines skipped (not `name TAB title...`)");
            }
            catch (Exception e)
            {
                Log.Error($"reading {path} failed, parts are searched by the title in the game language only: {e}");
                result.Clear();
            }
            return result;
        }

        /// <summary>Lower case and ё as е, the same for titles and query terms.</summary>
        private static string Normalize(string s) => s.ToLowerInvariant().Replace('ё', 'е');

        private static bool Prefix(AvailablePart part, string[] terms, ref bool __result)
        {
            try
            {
                __result = Matches(part, terms);
            }
            catch (Exception e)
            {
                // Never break the editor list: a part we cannot judge is simply not found.
                if (!matchErrorLogged)
                {
                    matchErrorLogged = true;
                    Log.Error($"match failed for {part?.name} (further failures are not logged): {e}");
                }
                __result = false;
            }
            return false;
        }

        private static bool Matches(AvailablePart part, string[] terms)
        {
            if (part == null)
                return false;
            // The table lists the parts the registry counts visible, category none included (USI mods put WOLF and
            // Konstruction parts in their own tabs with category none). A part it does not know (new since the last
            // registry update) gets the stock gate: category none stays out (kerbals, flag, parts hidden that way).
            bool known = table.TryGetValue(part.name, out string[] titles);
            if (!known && part.category == PartCategories.none)
                return false;
            if (terms == null || terms.Length == 0)
                return true;
            // The stock array is shared by all parts of one search: normalize a copy.
            var q = new string[terms.Length];
            for (int i = 0; i < terms.Length; i++)
                q[i] = Normalize(terms[i]);
            if (known)
                foreach (string t in titles)
                    if (AllIn(q, t))
                        return true;
            return !string.IsNullOrEmpty(part.title) && AllIn(q, Normalize(part.title));
        }

        private static bool AllIn(string[] terms, string title)
        {
            foreach (string term in terms)
                if (title.IndexOf(term, StringComparison.Ordinal) < 0)
                    return false;
            return true;
        }
    }
}
