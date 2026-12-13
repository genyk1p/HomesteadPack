using System;
using System.Collections.Generic;
using System.Linq;

namespace Homestead.PartInfo.Core
{
    /// <summary>
    /// The engine's variants in the part's tooltip (todo/engine-variants-tooltip-tz.md, the player's word 2026-11-28): the VAB
    /// panel «Двигатель» shows only one variant's numbers, the others are seen only in the part menu on a craft. A block of its
    /// own, a group per variant: the default (the one a placed part gets) first, marked so, the others in a muted colour; the
    /// head says whose numbers the panel shows (<see cref="Panel"/>); the variants still locked — one line, how many.
    /// Lines under a title are indented (ProcessRates.Indent; the rule «многострочный текст» of the homestead-ui skill). Pure:
    /// compiled into Homestead.Tests too.
    /// </summary>
    public static class EngineVariantsText
    {
        /// <summary>A variant of the engine, as its numbers come from the part's config (the base engine with the variant's
        /// DATA over it).</summary>
        public struct Row
        {
            /// <summary>As the part menu titles it.</summary>
            public string Title;
            /// <summary>Isp at sea level and in vacuum, s (the engine's atmosphereCurve at 1 and 0 atm).</summary>
            public double IspSl, IspVac;
            /// <summary>Thrust in vacuum, kN (maxThrust).</summary>
            public double ThrustVac;
            /// <summary>The propellants when they differ from the default's (null — the same).</summary>
            public string Fuel;
            /// <summary>The variant a placed part gets (B9PartSwitch's default).</summary>
            public bool Default;
            /// <summary>Mass of a new part of this variant, t: without fuel and with it (todo/srb-mass-tooltip-tz.md; B9PartSwitch's
            /// own numbers). Shown only when <see cref="HasMass"/>.</summary>
            public double DryMass, WetMass;
            public bool HasMass;
            /// <summary>The variant's own switch carries fuel with it (a tank of the variant: SRMU); fuel written in the part's
            /// config or in another switch is in <see cref="WetMass"/> but is not the variant's.</summary>
            public bool OwnFuel;
        }

        /// <summary>Whether the block shows the variants' masses: a variant carries its own fuel, or the variants' masses
        /// differ (to the hundredth of a tonne); not when the variants change only thrust and Isp (also when the part's
        /// config has fuel of its own — the same with every variant: the game's line «Масса» already counts it).</summary>
        public static bool ShowMasses(IList<Row> rows)
        {
            var known = (rows ?? new List<Row>()).Where(r => r.HasMass).ToList();
            if (known.Count == 0) return false;
            if (known.Any(r => r.OwnFuel)) return true;
            return known.Any(r => Math.Abs(r.DryMass - known[0].DryMass) >= 0.005 || Math.Abs(r.WetMass - known[0].WetMass) >= 0.005);
        }

        /// <summary>A mass in tonnes as the tooltip shows it: three decimals under a tonne, two under a hundred, one above;
        /// trailing zeros dropped («71,3», «13,34», «0,009»).</summary>
        public static string Mass(double t, bool comma)
        {
            int decimals = t < 1 ? 3 : t < 100 ? 2 : 1;
            string s = UI.Core.NumberFormat.Number(t, decimals, comma) ?? "?";
            char mark = comma ? ',' : '.';
            if (s.IndexOf(mark) >= 0) s = s.TrimEnd('0').TrimEnd(mark);
            return s;
        }

        /// <summary>
        /// The variant whose numbers the panel «Двигатель» shows. The panel is built from the part's engine as its config has
        /// it, while B9PartSwitch switches a placed part to its default variant: when the default changes the engine (RS-68 —
        /// SSR-68A, 889.7 kN placed, the panel's 842.5 kN are SSR-68's), the panel is another variant's or none's.
        /// </summary>
        public enum Panel { Default, Other, None }

        /// <summary>
        /// The variant a new part gets — B9PartSwitch's FindBestSubtype for a switch without tanks (an engine switch): the open
        /// variant of the highest defaultSubtypePriority, the first of them on a tie (its MaxBy keeps the first). −1 — none open.
        /// </summary>
        public static int DefaultOf(IList<float> priority, IList<bool> open)
        {
            int best = -1;
            for (int i = 0; i < Math.Min(priority?.Count ?? 0, open?.Count ?? 0); i++)
                if (open[i] && (best < 0 || priority[i] > priority[best]))
                    best = i;
            return best;
        }

        /// <summary>
        /// Whose numbers the panel «Двигатель» shows: <paramref name="isBase"/> — the variant's numbers are the engine's as the
        /// config has it; the default's — <see cref="Panel.Default"/>, else the first such variant's (<paramref name="other"/>, its
        /// index), else none's.
        /// </summary>
        public static Panel PanelOf(int defaultIndex, IList<bool> isBase, out int other)
        {
            other = -1;
            if (isBase == null) return Panel.None;
            if (defaultIndex >= 0 && defaultIndex < isBase.Count && isBase[defaultIndex]) return Panel.Default;
            for (int i = 0; i < isBase.Count; i++)
                if (isBase[i])
                {
                    other = i;
                    return Panel.Other;
                }
            return Panel.None;
        }

        /// <summary>
        /// The block's text; null — nothing to show (fewer than two variants in all, open and locked). <paramref name="open"/> —
        /// the variants the player can choose now, in the part's order; <paramref name="locked"/> — how many more open in the
        /// tech tree. <paramref name="panel"/> — whose numbers the panel «Двигатель» shows (<paramref name="panelTitle"/> — that
        /// variant's title, for <see cref="Panel.Other"/>). <paramref name="text"/> gives the line of a key with its arguments
        /// (Localizer.Format in the game); <paramref name="otherColor"/> — the colour of the variants that are not the default
        /// («#9FB0A6»); <paramref name="comma"/> — the decimal mark is a comma (Russian).
        /// </summary>
        public static string Build(IList<Row> open, int locked, Func<string, object[], string> text, string otherColor, bool comma,
                                   Panel panel = Panel.Default, string panelTitle = null, bool massNote = false)
        {
            if (text == null) return null;
            var rows = (open ?? new List<Row>()).Where(r => !string.IsNullOrEmpty(r.Title)).ToList();
            locked = Math.Max(0, locked);
            if (rows.Count + locked < 2) return null;
            string T(string key, params object[] args) => text(key, args);
            string Sub(string key, params object[] args) => ProcessRates.Indent(ProcessRates.GroupIndent, T(key, args));
            string Num(double v, int decimals) => UI.Core.NumberFormat.Number(v, decimals, comma) ?? "?";
            bool masses = ShowMasses(rows);

            string head = panel == Panel.Other && !string.IsNullOrEmpty(panelTitle) ? T("HeadOther", panelTitle)
                        : panel == Panel.Default ? T("Head") : T("HeadNone");
            // the line «Масса» above shows the part without its fuel when the game's line could not be set right
            if (masses && massNote) head = T("MassNote") + "\n" + head;
            var groups = new List<string> { head };
            // the default first, the others in the part's order
            foreach (var r in rows.Where(x => x.Default).Concat(rows.Where(x => !x.Default)))
            {
                var lines = new List<string>
                {
                    r.Default ? T("TitleDefault", r.Title) : T("Title", r.Title),
                    Sub("Isp", Num(r.IspSl, 0), Num(r.IspVac, 0)),
                    // «10,5 кН», «11 кН»: a tenth only when there is one, as the panel «Двигатель» writes thrust
                    Sub("Thrust", Num(r.ThrustVac, r.ThrustVac < 100 && Math.Abs(r.ThrustVac - Math.Round(r.ThrustVac)) >= 0.05 ? 1 : 0)),
                };
                if (!string.IsNullOrEmpty(r.Fuel))
                    lines.Add(Sub("Fuel", r.Fuel));
                if (masses && r.HasMass)
                    lines.Add(r.WetMass - r.DryMass >= 0.005 ? Sub("MassWet", Mass(r.DryMass, comma), Mass(r.WetMass, comma))
                                                              : Sub("MassDry", Mass(r.DryMass, comma)));
                string group = string.Join("\n", lines);
                if (!r.Default && !string.IsNullOrEmpty(otherColor))
                    group = "<color=" + otherColor + ">" + group + "</color>";
                groups.Add(group);
            }
            if (locked > 0)
                groups.Add(T("Locked", locked));
            return string.Join("\n\n", groups);
        }
    }
}
