using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Homestead.Messages.Core
{
    /// <summary>
    /// Texts of the screen messages log (todo/message-log-filter.md): the plain text of a message (rich text tags taken
    /// out), the bold parts Kerbalism puts names in, and the skeleton of a message — its words without names and numbers,
    /// so that «battery low on A» posted again with another number is the same kind. No KSP here (unit tests).
    /// </summary>
    public static class MessageText
    {
        /// <summary>Tags of TextMeshPro and IMGUI rich text (a literal «&lt;» elsewhere stays).</summary>
        static readonly Regex Tag = new Regex(
            @"</?(b|i|u|s|color|size|mark|mspace|pos|sup|sub|font|align|link|nobr|noparse|style|voffset|width|cspace|indent|" +
            @"line-height|line-indent|lowercase|uppercase|smallcaps|margin|rotate|sprite|alpha|material|gradient)(=[^>]*)?>|</?#[0-9a-fA-F]{3,8}>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex Bold = new Regex(@"<b>(.*?)</b>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        /// <summary>A number: a sign, digits, groups after «.», «,», «:» or a no-break space (ru «N0» writes 1 234 with
        /// U+00A0; U+202F too) — so «-5» and «5», «1 234,5» and «12,5» are one number.</summary>
        static readonly Regex Digits = new Regex(@"[-+]?\d+([.,:  ]\d+)*", RegexOptions.Compiled);
        static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);

        /// <summary>Longest skeleton and sample text kept (the settings file holds them on one line).</summary>
        public const int MaxKey = 160, MaxSample = 200;

        /// <summary>The text without tags: lines trimmed, empty lines dropped, joined by a line break.</summary>
        public static string Plain(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var t = Tag.Replace(s, "").Replace("\r\n", "\n").Replace('\r', '\n');
            var sb = new StringBuilder(t.Length);
            foreach (var line in t.Split('\n'))
            {
                var l = line.Trim();
                if (l.Length == 0) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(l);
            }
            return sb.ToString();
        }

        /// <summary>The bold parts of a text, plain (Kerbalism writes vessel, kerbal, part and subject names in bold).</summary>
        public static List<string> BoldParts(string s)
        {
            var parts = new List<string>();
            if (string.IsNullOrEmpty(s)) return parts;
            foreach (Match m in Bold.Matches(s))
            {
                var p = Plain(m.Groups[1].Value).Replace('\n', ' ').Trim();
                if (p.Length > 0) parts.Add(p);
            }
            return parts;
        }

        /// <summary>
        /// The words of a message without its variable parts: bold parts and the given names (whole, at least 2
        /// characters, the longest first) become «~», numbers «#», spaces collapsed; safe for the settings file, at most
        /// <see cref="MaxKey"/> characters. A text with no letter outside its bold parts (a title like «Scanner halted»)
        /// keeps its bold words: without them nothing would tell one such message from another.
        /// </summary>
        public static string Skeleton(string s, IEnumerable<string> names = null)
        {
            var t = s ?? "";
            var noBold = Bold.Replace(t, "~");
            if (HasLetter(Plain(noBold))) t = noBold;
            t = ReplaceNames(Plain(t), names);
            t = Digits.Replace(t, "#");
            t = Spaces.Replace(t, " ").Trim();
            return ConfigSafe(t, MaxKey);
        }

        /// <summary>Every whole occurrence (<see cref="ContainsName"/>) of the names, the longest first, made «~».</summary>
        public static string ReplaceNames(string text, IEnumerable<string> names)
        {
            if (string.IsNullOrEmpty(text) || names == null) return text ?? "";
            foreach (var n in names.Where(n => n != null).Select(n => n.Trim()).Where(n => n.Length >= 2).Distinct()
                         .OrderByDescending(n => n.Length))
            {
                var sb = new StringBuilder(text.Length);
                int from = 0;
                for (int at = text.IndexOf(n, StringComparison.Ordinal); at >= 0; at = text.IndexOf(n, at + 1, StringComparison.Ordinal))
                {
                    if (at < from || !WholeAt(text, at, n.Length)) continue;
                    sb.Append(text, from, at - from).Append('~');
                    from = at + n.Length;
                }
                if (from == 0) continue;
                sb.Append(text, from, text.Length - from);
                text = sb.ToString();
            }
            return text;
        }

        /// <summary>The name stands in the text as a whole: the characters around it are not letters or digits.</summary>
        public static bool ContainsName(string text, string name)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(name)) return false;
            for (int at = text.IndexOf(name, StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
                if (WholeAt(text, at, name.Length)) return true;
            return false;
        }

        static bool WholeAt(string text, int at, int length)
        {
            int end = at + length;
            return (at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]));
        }

        /// <summary>
        /// One line a KSP settings file keeps as it is (ConfigNode drops line breaks, makes tabs spaces, cuts at «//» and
        /// at «{», «}», trims): no line breaks or tabs, no braces, no «//», trimmed, at most <paramref name="max"/>
        /// characters. Applied to its own result it changes nothing.
        /// </summary>
        public static string ConfigSafe(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var t = s.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Replace('{', '(').Replace('}', ')');
            while (t.Contains("//")) t = t.Replace("//", "/ /");
            t = Spaces.Replace(t, " ").Trim();
            if (t.Length > max) t = t.Substring(0, max).TrimEnd();
            return t;
        }

        static bool HasLetter(string s)
        {
            foreach (var c in s)
                if (char.IsLetter(c)) return true;
            return false;
        }
    }

    /// <summary>
    /// The kind of a message: what the player hides with one click (MessageHub decides the parts that need the game).
    /// - Kerbalism: «k:» + the place in the code that called Post (Type.Method@offset) + the severity; plus the words of
    ///   text and explanation (<see cref="Words"/>) when the text comes from data: Kerbalism's rules and supplies (one
    ///   place posts the messages of every rule) and other mods (one helper may post all their messages).
    /// - The game: «s:» + the skeleton of the text with the names of vessels taken out.
    /// A loose kind (<see cref="KerbalismLoose"/>) has no offset: a hidden kind is found again by it when Kerbalism or a
    /// Harmony patch on the calling method moved the code.
    /// </summary>
    public static class MessageKinds
    {
        public const int MaxKind = 400;

        /// <summary>Kerbalism's Lib.ExpandMsg writes $ON_VESSEL as «On &lt;b&gt;name&lt;/b&gt;, » (English in every
        /// language) on a vessel that is not the active one, and nothing on the active one: taken out, so a rule message
        /// of a vessel is one kind whether that vessel is active or not.</summary>
        static readonly Regex OnVessel = new Regex(@"On <b>[^<]*</b>, ", RegexOptions.Compiled);

        /// <summary>Skeletons of text and explanation, without Kerbalism's «On name, » and the given names.</summary>
        public static string Words(string text, string sub, IEnumerable<string> names)
        {
            var n = names?.ToList();
            return MessageText.Skeleton(OnVessel.Replace(text ?? "", ""), n) + "|" + MessageText.Skeleton(OnVessel.Replace(sub ?? "", ""), n);
        }

        /// <param name="site">Type.Method@offset of the caller, or null when unknown (then the words alone).</param>
        /// <param name="fromData">The words count too (see the class).</param>
        public static string Kerbalism(string site, bool fromData, MessageSeverity severity, string text, string sub,
                                       IEnumerable<string> names)
        {
            var sev = ((int)severity).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (site != null && !fromData) return MessageText.ConfigSafe($"k:{site}|{sev}", MaxKind);
            var words = Words(text, sub, names);
            return MessageText.ConfigSafe(site == null ? $"k:{sev}|{words}" : $"k:{site}|{sev}|{words}", MaxKind);
        }

        /// <summary>The kind without the offset of the call, always with the words; null when the site is unknown.</summary>
        public static string KerbalismLoose(string site, MessageSeverity severity, string text, string sub, IEnumerable<string> names)
        {
            if (site == null) return null;
            var at = site.LastIndexOf('@');
            var method = at > 0 ? site.Substring(0, at) : site;
            var sev = ((int)severity).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return MessageText.ConfigSafe($"k~:{method}|{sev}|{Words(text, sub, names)}", MaxKind);
        }

        /// <param name="vesselNames">Names of vessels standing whole in the text (the game names vessels in its messages:
        /// «Фокус: Probe A»): taken out, so the kind is the same for every vessel.</param>
        public static string Game(string text, IEnumerable<string> vesselNames) =>
            MessageText.ConfigSafe("s:" + MessageText.Skeleton(text, vesselNames), MaxKind);
    }
}
