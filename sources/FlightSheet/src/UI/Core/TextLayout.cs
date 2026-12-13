// Copied from Homestead 0.8.41 (KSPMods/Homestead/src/Logistics/Homestead/UI, same author, GPL v3): the window kit of the
// Homestead windows, so this mod looks like them and does not need Homestead. A fix to the kit belongs in all copies
// (Homestead, NearbyTransfer, FlightSheet).
using System;

// Multiline texts of the game (skill homestead-ui, «Многострочный текст»; todo/dev-next-2026-11-15.md, п. 10г): an item on its own
// line, indented under its group, a long line wrapped under the start of its own text, not from the edge. No KSP or Unity types
// (Homestead tests the original: Homestead.Tests).
namespace FlightSheet.UI.Core
{
    public static class TextLayout
    {
        /// <summary>One step of indent, in em of TextMeshPro: the game's TMP makes «1em» about a third of a letter, so 3em (picked by
        /// screenshots for «Расход и выход режимов», Homestead 0.8.40 — PartInfo/Core/ProcessRates).</summary>
        public const int StepEm = 3;

        /// <summary>
        /// The light markup of the localisation texts made into TextMeshPro: a line starting with two spaces is one step in, four —
        /// two steps (an odd space more counts as none), and its wrapped part stays under the start of its text
        /// (<c>&lt;indent=3em&gt;…&lt;/indent&gt;</c>; spaces alone would move the first line only). Lines without leading spaces,
        /// blank lines and lines of spaces only stay as they are. For texts shown by TextMeshPro (the windows of Homestead,
        /// the part info, the game's dialogs); IMGUI windows show the same text as it is, the spaces as the indent of its first line.
        /// </summary>
        public static string Indented(string text)
        {
            if (string.IsNullOrEmpty(text) || (text[0] != ' ' && text.IndexOf("\n ", StringComparison.Ordinal) < 0))
                return text;
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                // StringBuilder.AppendLine of Mono on Windows ends a line with "\r\n": the «\r» stays after the closing tag
                string cr = line.EndsWith("\r", StringComparison.Ordinal) ? "\r" : "";
                if (cr.Length > 0) line = line.Substring(0, line.Length - 1);
                int spaces = 0;
                while (spaces < line.Length && line[spaces] == ' ') spaces++;
                int steps = spaces / 2;
                if (steps == 0 || spaces == line.Length) continue;
                lines[i] = "<indent=" + steps * StepEm + "em>" + line.Substring(spaces) + "</indent>" + cr;
            }
            return string.Join("\n", lines);
        }
    }
}
