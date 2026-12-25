using KSP.UI;
using TMPro;
using UnityEngine;

namespace Homestead.UI
{
    /// <summary>
    /// The one style file of the new Homestead windows (todo/homestead-ui-design.md, «Дизайн»; skill homestead-ui): every
    /// colour, font size and gap and the sizes of the common parts. The column widths of a table are named constants at the
    /// top of its tab file (they depend on the words of that table). A remark of the player about the look is a change here
    /// or there, and a line in the design file.
    /// </summary>
    public static class HsStyle
    {
        // Palette: pine forest around the settlement, birch bark, lichen, ripe wheat, embers.
        /// <summary>Window background.</summary>
        public static readonly Color Pine = Hex(0x22302A, 0.96f);
        /// <summary>Text and numbers.</summary>
        public static readonly Color Birch = Hex(0xEAE5D6);
        /// <summary>Labels, column headers, units, explanations.</summary>
        public static readonly Color Lichen = Hex(0x9FB0A6);
        /// <summary>«Where I am and what matters»: the selected tab, the main figure, focus, the main button.</summary>
        public static readonly Color Wheat = Hex(0xE3B04B);
        /// <summary>Minus, shortage, warning: only what the player has to fix; only on Pine, Stripe or Spruce.</summary>
        public static readonly Color Ember = Hex(0xF0806E);
        /// <summary>Every second table row.</summary>
        public static readonly Color Stripe = Hex(0x27362F);
        /// <summary>Title bar, fields, buttons, tooltip.</summary>
        public static readonly Color Spruce = Hex(0x2A3A33);
        /// <summary>Unavailable buttons, total lines.</summary>
        public static readonly Color Mist = Hex(0x7E8C84);
        /// <summary>A button under the pointer: Spruce a step lighter (text on it stays readable, Ember is not used on it).</summary>
        public static readonly Color SpruceHover = Hex(0x34473E);

        // Font sizes: main figure, headers, table, labels, notes.
        public const float SizeMain = 22, SizeHeader = 15, SizeTable = 13, SizeLabel = 12, SizeNote = 11;
        /// <summary>Line spacing of wrapped text, in % of the default (TextMeshPro lineSpacing is added to the font's own).</summary>
        public const float LineSpacing = 8;

        // Grid: step 4.
        public const int Pad = 12, ColGap = 12, GroupGap = 16, SectionGap = 24, Step = 4;
        public const float RowHeight = 20, TitleHeight = 28, TabHeight = 24, ButtonHeight = 22, FieldHeight = 22;
        public const float IconSize = 16, TabUnderline = 2, TotalLine = 1, WarningBar = 3, ScrollbarWidth = 6;
        /// <summary>The close button of a title bar (a square as tall as a button) and the cross drawn in it (even: centred
        /// in the even square, it lands on whole pixels).</summary>
        public const float CloseSize = 22, CloseCross = 12;
        /// <summary>The caret Homestead draws itself in an empty number field (HsField): as tall as TextMeshPro's caret beside a
        /// digit of the table size, as wide as its default.</summary>
        public const float FieldCaretHeight = 16, FieldCaretWidth = 1;
        /// <summary>Switch: the square with its frame, the field inside, the mark when on; frame and inner padding.</summary>
        public const float ToggleBox = 14, ToggleField = 12, ToggleMark = 6;
        public const int ToggleFrame = 1, ToggleMarkPad = 3;
        /// <summary>Wheel scroll of a window body, canvas units per notch.</summary>
        public const float ScrollSpeed = 20;
        /// <summary>A window's first position (top left of the screen, before the player moves it) and the least height of
        /// its body; how much of a moved window stays on the screen.</summary>
        public const float WindowStartX = 120, WindowStartY = -120, MinBodyHeight = 120, KeepOnScreen = 80;
        /// <summary>Width of the finance window (the department table needs 520 inside).</summary>
        public const float FinanceWidth = 560;
        /// <summary>Width of the field trials window (Т9): a group's name, «выпуск, %», its state; the details wrap under it.</summary>
        public const float TrialsWidth = 520;
        /// <summary>Width of the screen messages window: a message wraps in about 70 characters beside its button.</summary>
        public const float MessagesWidth = 560;
        /// <summary>The help (Help/HelpWindow): the text of a page — about 75 characters a line, as wide as its pictures; the list of pages beside it with its padding; the window.</summary>
        public const float HelpText = 520, HelpList = 232, HelpWidth = HelpList + 1 + Pad * 2 + ScrollbarWidth + HelpText;
        /// <summary>A window is not taller than this share of the screen; past it the body scrolls.</summary>
        public const float MaxHeightShare = 0.7f;
        public const float TooltipWidth = 300;
        /// <summary>Drop-down list (HsDropdown): a row as tall as a button; the list not taller than this (past it, it
        /// scrolls); not narrower than this; the right column of a row (profession and level of a kerbal).</summary>
        public const float DropdownRow = 22, DropdownMaxHeight = 330, DropdownMinWidth = 400, DropdownNoteWidth = 180;
        // Columns of numbers need no tag of one width: the digits of Noto Sans are tabular (checked in the game 2026-11-12,
        // «111 111» and «888 888» right-aligned end in one line); TextMeshPro mspace only widened the spaces and the minus.

        /// <summary>Refresh of open windows, seconds (texts are written only when changed).</summary>
        public const float RefreshSeconds = 0.5f;

        // The plan of a base (7-2б, Р87, Р90, Р94): a cell's ground by its slab's concrete, flat to steep (between them — a blend);
        // a cell not counted yet; what stands there. The squares of the batch being placed are Wheat (the chosen one PlanChosen).
        public static readonly Color PlanFlat = Hex(0x3C5E46);
        public static readonly Color PlanSteep = Hex(0x9A6A3A);
        public static readonly Color PlanUnknown = Hex(0x2E3F37);
        public static readonly Color PlanModule = Hex(0xEAE5D6);
        public static readonly Color PlanField = Hex(0xA89F7E);
        public static readonly Color PlanSlab = Hex(0x9FB0A6);
        public static readonly Color PlanWork = Hex(0xB98A3A);
        public static readonly Color PlanVessel = Hex(0x5B8DB8);
        public static readonly Color PlanDepot = Hex(0x7E8C84);
        /// <summary>A mark of a landing place: over the ground's own colour, by half.</summary>
        public static readonly Color PlanMark = Hex(0x8FD3FF);
        /// <summary>A reactor's zone (8.5): laid over the ground's colour, the cell keeps its own sign.</summary>
        public static readonly Color PlanZone = Hex(0x8A4E8F);
        public const float PlanZoneShare = 0.55f;
        /// <summary>The batch's square chosen to move (the others Wheat): brighter, not Birch — the modules are that.</summary>
        public static readonly Color PlanChosen = Hex(0xFFE59A);
        /// <summary>The plan's map, px a side (a square; the window with the batch's list stays within 70 % of the screen at a scale of
        /// 1,5); a key's box in its legend.</summary>
        public const float PlanMap = 360, PlanKey = 12;
        /// <summary>Width of the plan's window: the map and the padding.</summary>
        public const float PlanWidth = 400;

        // The map of the roads (ДО-6): the ground low, middle, high; the sea; not surveyed. The ways: a road, a ropeway, both by how full their busier side is — free, full; one being built or
        // left half-way; the plan; the ships' routes and the power lines under them.
        public static readonly Color MapLow = Hex(0x1E2C26), MapMiddle = Hex(0x3C5240), MapHigh = Hex(0x8C8A6C), MapSea = Hex(0x24405A), MapUnknown = Hex(0x555B58);
        public static readonly Color MapFree = Hex(0xF2D9A0), MapFull = Hex(0xF0806E), MapBuilding = Hex(0xB98A3A), MapPlan = Hex(0x8FD3FF), MapRoute = Hex(0x7FA7C9), MapPower = Hex(0xC9B458);
        public static readonly Color MapBase = Hex(0xEAE5D6), MapYard = Hex(0xE3B04B), MapEdge = Hex(0x101814);

        // The map of the relay network (СВЗ-5): the share of the time with a link — enough for the second level, for the first, less, none; how much of the colour lies over the ground.
        public static readonly Color[] CommSteps = { Hex(0x74B79B), Hex(0xE3C46B), Hex(0xD07A45), Hex(0x6E3038) };
        public const float CommShare = 0.6f;

        /// <summary>The game's interface font, Noto Sans (no «–», «−», «→», «≈», «★», «✓», thin spaces in it).</summary>
        public static TMP_FontAsset Font => UISkinManager.TMPFont;

        static Color Hex(int rgb, float a = 1) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);
    }
}
