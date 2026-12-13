using KSP.Localization;

namespace Homestead.UI
{
    /// <summary>
    /// A localised multiline text for TextMeshPro (skill homestead-ui, «Многострочный текст»): the leading spaces of its items
    /// made into indents (Core.TextLayout.Indented) in the template, before the arguments go in. KSP's Localizer.Format with
    /// arguments (Lingoona) collapses a run of spaces into one — «\n  item» comes out as «\n item» and the indent is lost
    /// (found 2026-11-18 on the start window's payday line); without arguments the text comes as written.
    /// </summary>
    public static class HsText
    {
        /// <summary>The text of <paramref name="key"/> with its indents, then <paramref name="args"/> put in for &lt;&lt;1&gt;&gt;…;
        /// a missing key — what Localizer.Format gives for it (the key itself).</summary>
        public static string Format(string key, params object[] args)
        {
            if (!Localizer.TryGetStringByTag(key, out string template))
                return Localizer.Format(key, args);
            // In this build the stored value already has real line breaks (seen 2026-11-18: GetStringByTag); plain KSP keeps the
            // «\n» escape of the cfg until Format (its unescapeFormattedString) — decoded here either way, or no line would start
            // with the item's spaces. Real line breaks go through Format with arguments as they are (seen in the start window).
            template = template.Replace("\\n", "\n");
            string indented = Core.TextLayout.Indented(template);
            return args == null || args.Length == 0 ? indented : Localizer.Format(indented, args);
        }
    }
}
