using System;
using System.Collections.Generic;
using System.Linq;
using Homestead.UI.Core;

namespace Homestead.PartInfo.Core
{
    /// <summary>
    /// The rates of Kerbalism's processes in a part's tooltip (todo/dev-next-2026-11-15.md, 10в): a part with modes (Kerbalism's
    /// Configure: a fuel cell, an ISRU, a greenhouse) shows in the editor only the names of its modes; its process controllers
    /// write nothing there while Configure drives them. A block per mode — what it takes and gives a second, as the
    /// controller's own Specs() counts (process rate × capacity). Pure: compiled into Homestead.Tests too.
    /// 10г (player's screenshot of a fuel cell, 2026-11-15: one line a mode ran together into mush in the narrow column): the
    /// title in bold on its line, «расход:» and «выход:» under it, a resource a line under them; TextMeshPro's &lt;indent&gt;
    /// keeps a wrapped line under the start of its own text, not at the edge.
    /// </summary>
    public static class ProcessRates
    {
        /// <summary>Below this a second, the rate is written per hour (a fuel cell's water, 0,0008 a second, is 2,88 an hour).</summary>
        public const double HourBelow = 0.01;

        /// <summary>
        /// A rate as the tooltip writes it: per second with up to 3 significant digits and no trailing zeros, or per hour when
        /// below <see cref="HourBelow"/> a second. <paramref name="perSecondText"/> and <paramref name="perHourText"/> put the
        /// number into the language's text («1,2/с»). The sign is dropped: the side of the line says in or out. Null for NaN or
        /// infinity.
        /// </summary>
        public static string Rate(double perSecond, bool comma, Func<string, string> perSecondText, Func<string, string> perHourText)
        {
            if (double.IsNaN(perSecond) || double.IsInfinity(perSecond)) return null;
            double v = Math.Abs(perSecond);
            bool hour = v > 0 && v < HourBelow;
            if (hour) v *= 3600;
            string n = Short(v, comma);
            return hour ? perHourText(n) : perSecondText(n);
        }

        /// <summary>Up to 3 significant digits (at least whole numbers), trailing zeros cut: 5,29; 0,51; 1; 120; 0,000333.</summary>
        public static string Short(double v, bool comma)
        {
            double a = Math.Abs(v);
            int decimals = a == 0 || a >= 100 ? 0 : Math.Min(6, 2 - (int)Math.Floor(Math.Log10(a)));
            string s = NumberFormat.Number(v, decimals, comma);
            if (s == null || decimals == 0) return s;
            char mark = comma ? ',' : '.';
            if (s.IndexOf(mark) < 0) return s;
            s = s.TrimEnd('0');
            return s[s.Length - 1] == mark ? s.Substring(0, s.Length - 1) : s;
        }

        /// <summary>Indents of a mode's block: its groups («расход:», «выход:») and their resources. The TextMeshPro of KSP
        /// makes an «em» of an indent about a third of a letter (1em gave 2-3 pixels in the game, 2026-11-18): 3em and 6em are about
        /// one and two letters.</summary>
        public const string GroupIndent = "3em", ItemIndent = "6em";

        /// <summary>
        /// One mode as a block of lines: the title in bold; then «<paramref name="inLabel"/>» with a resource a line under it and
        /// «<paramref name="outLabel"/>» the same way, each line indented (<see cref="Indent"/>). A side without resources is
        /// left out; null when the mode moves no resource (nothing to add for it). Blocks are joined by an empty line.
        /// </summary>
        public static string Block(string title, IEnumerable<string> inputs, IEnumerable<string> outputs, string inLabel, string outLabel)
        {
            var ins = (inputs ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrEmpty(x)).ToList();
            var outs = (outputs ?? Enumerable.Empty<string>()).Where(x => !string.IsNullOrEmpty(x)).ToList();
            if (ins.Count == 0 && outs.Count == 0) return null;
            var lines = new List<string> { "<b>" + title + "</b>" };
            Group(lines, inLabel, ins);
            Group(lines, outLabel, outs);
            return string.Join("\n", lines);
        }

        static void Group(List<string> lines, string label, List<string> items)
        {
            if (items.Count == 0) return;
            lines.Add(Indent(GroupIndent, label));
            lines.AddRange(items.Select(x => Indent(ItemIndent, x)));
        }

        /// <summary>A line indented by <paramref name="by"/>; TextMeshPro keeps its wrapped lines at the same indent.</summary>
        public static string Indent(string by, string text) => "<indent=" + by + ">" + text + "</indent>";
    }
}
