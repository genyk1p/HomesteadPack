using System.Text.RegularExpressions;

namespace Homestead.PartInfo.Core
{
    /// <summary>
    /// Gender marks of the game's dictionary that leak into the text (todo/ru-sickbay-gender-tz.md, the player's word 2026-11-29).
    /// A Russian name carries its gender for the grammar of the phrases it goes into: «Окислитель^N», «Деталь^F». The game strips
    /// the mark when the name is an argument of a phrase (Localizer.Format("…<<1>>…", name)); two places show it raw:
    /// - the engine's tooltip: ModuleEngines.GetInfo passes the propellant's name through KSPUtil.PrintModuleName, which puts a
    ///   space before every capital letter — «Окислитель^ N», a mark the game no longer knows;
    /// - the part menu's group «Деталь^F» of KSP Community Fixes (PAWStockGroups: Localizer.Format of the bare key).
    /// The dictionary is not changed: the stock contract «Recover asset» declines «Деталь^F» by its gender. Pure: compiled into
    /// Homestead.Tests too.
    /// </summary>
    public static class GenderTags
    {
        /// <summary>A mark split by PrintModuleName: «^ N», «^ F», «^ M», «^ P» (and lower case) right after a word, before a tag,
        /// a colon, a space or the end. The whole mark goes; a «^» in other text (10^3, x^2) stays.</summary>
        static readonly Regex Split = new Regex(@"(?<=\w)\^ [MFNPmfnp](?![\w])", RegexOptions.CultureInvariant);

        /// <summary>A whole mark at the end of a name: «Деталь^F», «Ресурсы^P».</summary>
        static readonly Regex Whole = new Regex(@"(?<=\w)\^[MFNPmfnp]{1,2}(?![\w])", RegexOptions.CultureInvariant);

        /// <summary>The text without the split marks (the tooltips); unchanged when it has none.</summary>
        public static string StripSplit(string s) => string.IsNullOrEmpty(s) || s.IndexOf('^') < 0 ? s : Split.Replace(s, "");

        /// <summary>A name without its mark, split or whole (a title shown as it is).</summary>
        public static string StripAll(string s) =>
            string.IsNullOrEmpty(s) || s.IndexOf('^') < 0 ? s : Whole.Replace(Split.Replace(s, ""), "");
    }
}
