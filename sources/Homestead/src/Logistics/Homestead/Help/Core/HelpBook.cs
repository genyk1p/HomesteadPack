using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Homestead.Help.Core
{
    /// <summary>A folder of pages: Homestead's own (<see cref="HelpBook.Own"/>) or one another folder of GameData brings (its name).</summary>
    public sealed class HelpPart
    {
        public string Name, Folder;
    }

    public sealed class HelpSection
    {
        public string Title = "";
        /// <summary>Full names of its pages, «part/page», in order.</summary>
        public readonly List<string> Pages = new List<string>();
    }

    /// <summary>
    /// The pages of the help in one language: every part has the folders «ru» and «en-us» with «_contents.txt» («## Section», under it the pages in
    /// order) and «page.txt». The parts come one after another. A page is named «part/page» («homestead/radiation»): two parts may have pages of
    /// one name. A page (or the contents) missing in the language is taken in English.
    /// </summary>
    public sealed class HelpBook
    {
        public const string Own = "homestead", English = "en-us", Contents = "_contents";

        public readonly List<HelpSection> Sections = new List<HelpSection>();
        readonly Dictionary<string, HelpPage> pages = new Dictionary<string, HelpPage>(StringComparer.Ordinal);
        readonly List<string> parts = new List<string>();

        public IEnumerable<string> Names => pages.Keys;

        public HelpPage Page(string name) => name != null && pages.TryGetValue(name, out var p) ? p : null;

        /// <summary>The part of a page's full name.</summary>
        public static string PartOf(string name) => (name ?? "").Split('/')[0];

        /// <summary>The page <paramref name="id"/> as a page of <paramref name="part"/> means it: of its own part first, then of the others; a full name — itself. Null — there is none.</summary>
        public string Find(string part, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id.IndexOf('/') >= 0) return pages.ContainsKey(id) ? id : null;
            return new[] { part }.Concat(parts).Select(p => p + "/" + id).FirstOrDefault(pages.ContainsKey);
        }

        /// <summary>The first of the pages there is (HelpPlaces: the pack's page, without the pack — Homestead's own); null — none.</summary>
        public string First(IEnumerable<string> names) => names?.FirstOrDefault(n => n != null && pages.ContainsKey(n));

        /// <summary>Read the parts in <paramref name="lang"/> («ru», any other — English). <paramref name="warn"/> — what does not read: it is left out, the rest is shown.</summary>
        public static HelpBook Read(IEnumerable<HelpPart> parts, string lang, Action<string> warn)
        {
            var book = new HelpBook();
            foreach (var part in parts)
            {
                try
                {
                    book.Add(part, lang == "ru" ? "ru" : English, warn);
                }
                catch (Exception e)
                {
                    warn($"{part.Folder} does not read: {e}");
                }
            }
            return book;
        }

        void Add(HelpPart part, string lang, Action<string> warn)
        {
            string File(string name) => new[] { lang, English }.Select(l => Path.Combine(part.Folder, l, name + ".txt")).FirstOrDefault(System.IO.File.Exists);
            string contents = File(Contents);
            if (contents == null)
            {
                warn($"{part.Folder}: no {lang}/{Contents}.txt");
                return;
            }
            parts.Add(part.Name);
            HelpSection section = null;
            foreach (string line in System.IO.File.ReadAllLines(contents).Select(l => l.Trim()).Where(l => l.Length > 0))
            {
                if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    Sections.Add(section = new HelpSection { Title = line.Substring(3).Trim() });
                    continue;
                }
                string name = part.Name + "/" + line, file = File(line), text;
                if (file == null || pages.ContainsKey(name))
                {
                    warn($"{contents}: page «{line}» " + (file == null ? "has no file" : "is there twice"));
                    continue;
                }
                try
                {
                    text = System.IO.File.ReadAllText(file);
                }
                catch (Exception e)
                {
                    warn($"{file} does not read — the other pages are shown without it: {e.Message}");
                    continue;
                }
                var page = HelpText.Parse(text);
                foreach (string p in page.Problems) warn($"{file}: {p}");
                if (page.Title.Length == 0) page.Title = line;
                if (section == null) Sections.Add(section = new HelpSection());
                section.Pages.Add(name);
                pages[name] = page;
            }
        }
    }
}
