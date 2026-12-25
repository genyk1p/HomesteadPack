using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// The help in the game (todo/homestead-help-tz.md): the light markup of its pages read into blocks. No KSP or Unity types: compiled
// into Homestead.Tests too.
namespace Homestead.Help.Core
{
    public enum HelpKind
    {
        /// <summary>«## …» — a subheading.</summary>
        Head,
        /// <summary>«- …» — an item of a list.</summary>
        Item,
        /// <summary>A plain line — a paragraph.</summary>
        Text,
        /// <summary>An empty line between two others.</summary>
        Gap,
        /// <summary>«![[name]]» — a picture on a line of its own.</summary>
        Picture,
    }

    public sealed class HelpBlock
    {
        public HelpKind Kind;
        /// <summary>The line without its mark; its numbers and links still as written (<see cref="HelpText.Fill"/>). A picture — its name.</summary>
        public string Text = "";
    }

    /// <summary>A step of the guide «С чего начать»: «@step id», then its heading and text, then «@page id» — the pages that tell more.</summary>
    public sealed class HelpStep
    {
        public string Id = "", Title = "";
        public readonly List<HelpBlock> Blocks = new List<HelpBlock>();
        public readonly List<string> Pages = new List<string>();
    }

    public sealed class HelpPage
    {
        /// <summary>«# …»: the page's heading and its name in the list.</summary>
        public string Title = "";
        public readonly List<HelpBlock> Blocks = new List<HelpBlock>();
        public readonly List<HelpStep> Steps = new List<HelpStep>();
        /// <summary>What does not read (a mark in a wrong place): the page is shown without it.</summary>
        public readonly List<string> Problems = new List<string>();
    }

    public static class HelpText
    {
        static readonly Regex PictureLine = new Regex(@"^!\[\[([\w-]+)\]\]$");
        static readonly Regex Link = new Regex(@"\[\[([^\]\|\[]+)\|([^\]]+)\]\]");
        static readonly Regex Number = new Regex(@"\{(\w+)\}( ?)");

        public static HelpPage Parse(string text)
        {
            var page = new HelpPage();
            HelpStep step = null;
            foreach (string raw in (text ?? "").TrimStart('\uFEFF').Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                var blocks = step?.Blocks ?? page.Blocks;
                if (line.Length == 0)
                {
                    if (blocks.Count > 0 && blocks[blocks.Count - 1].Kind != HelpKind.Gap) blocks.Add(new HelpBlock { Kind = HelpKind.Gap });
                }
                else if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    string head = line.Substring(3).Trim();
                    if (step != null && step.Title.Length == 0) step.Title = head;
                    else blocks.Add(new HelpBlock { Kind = HelpKind.Head, Text = head });
                }
                else if (line.StartsWith("# ", StringComparison.Ordinal))
                {
                    if (page.Title.Length == 0) page.Title = line.Substring(2).Trim();
                    else page.Problems.Add("a second title «" + line + "»");
                }
                else if (line.StartsWith("@step ", StringComparison.Ordinal))
                    page.Steps.Add(step = new HelpStep { Id = line.Substring(6).Trim() });
                else if (line.StartsWith("@page ", StringComparison.Ordinal))
                {
                    if (step != null) step.Pages.Add(line.Substring(6).Trim());
                    else page.Problems.Add("«" + line + "» outside a step");
                }
                else if (line[0] == '@')
                    page.Problems.Add("unknown mark «" + line + "»");
                else if (PictureLine.Match(line) is Match m && m.Success)
                    blocks.Add(new HelpBlock { Kind = HelpKind.Picture, Text = m.Groups[1].Value });
                else if (line.StartsWith("- ", StringComparison.Ordinal))
                    blocks.Add(new HelpBlock { Kind = HelpKind.Item, Text = line.Substring(2).Trim() });
                else
                    blocks.Add(new HelpBlock { Kind = HelpKind.Text, Text = line });
            }
            TrimEnd(page.Blocks);
            foreach (var s in page.Steps)
            {
                TrimEnd(s.Blocks);
                if (s.Title.Length == 0) page.Problems.Add("step «" + s.Id + "» without a heading");
            }
            if (page.Title.Length == 0) page.Problems.Add("no title");
            return page;
        }

        static void TrimEnd(List<HelpBlock> blocks)
        {
            while (blocks.Count > 0 && blocks[blocks.Count - 1].Kind == HelpKind.Gap) blocks.RemoveAt(blocks.Count - 1);
        }

        /// <summary>
        /// A line ready to be shown: «[[id|text]]» made by <paramref name="link"/> (the page's id, the text), «{name}» — by <paramref name="number"/>.
        /// Null of <paramref name="link"/> — there is no such page: the plain text; null of <paramref name="number"/> — «?». A page never fails to show for them.
        /// A number stays on one line with the word after it («50 000 Кр.»).
        /// </summary>
        public static string Fill(string text, Func<string, string> number, Func<string, string, string> link) =>
            Number.Replace(Link.Replace(text ?? "", m => link(m.Groups[1].Value.Trim(), m.Groups[2].Value) ?? m.Groups[2].Value),
                m => (number(m.Groups[1].Value) ?? "?") + (m.Groups[2].Length > 0 ? "\u00A0" : ""));

        /// <summary>The blocks without the pictures there are no files of (<paramref name="there"/>), and without a second empty line in their place.</summary>
        public static List<HelpBlock> Shown(IEnumerable<HelpBlock> blocks, Func<string, bool> there)
        {
            var shown = new List<HelpBlock>();
            foreach (var b in blocks.Where(b => b.Kind != HelpKind.Picture || there(b.Text)))
                if (b.Kind != HelpKind.Gap || shown.Count > 0 && shown[shown.Count - 1].Kind != HelpKind.Gap) shown.Add(b);
            return shown;
        }

        /// <summary>The ids of the pages a line links to.</summary>
        public static IEnumerable<string> Links(string text) => Link.Matches(text ?? "").Cast<Match>().Select(m => m.Groups[1].Value.Trim());

        /// <summary>The names of the numbers in a line.</summary>
        public static IEnumerable<string> Numbers(string text) => Number.Matches(text ?? "").Cast<Match>().Select(m => m.Groups[1].Value);
    }
}
