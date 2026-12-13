// Copied from Homestead 0.8.16 (KSPMods/Homestead/src/Logistics/Homestead/UI, same author, GPL v3): the window kit of the
// Homestead windows, so this mod looks like them and does not need Homestead. A fix to the kit belongs in both copies.
using KSP.UI;
using TMPro;
using UnityEngine;

namespace NearbyTransfer.UI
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
        /// <summary>Width of the transfer window: a resource's name, both sides' «amount / capacity», the buttons under them.</summary>
        public const float TransferWidth = 560;
        /// <summary>A window is not taller than this share of the screen; past it the body scrolls.</summary>
        public const float MaxHeightShare = 0.7f;
        public const float TooltipWidth = 300;
        // Columns of numbers need no tag of one width: the digits of Noto Sans are tabular (checked in the game 2026-11-12,
        // «111 111» and «888 888» right-aligned end in one line); TextMeshPro mspace only widened the spaces and the minus.

        /// <summary>Refresh of open windows, seconds (texts are written only when changed).</summary>
        public const float RefreshSeconds = 0.5f;

        /// <summary>The game's interface font, Noto Sans (no «–», «−», «→», «≈», «★», «✓», thin spaces in it).</summary>
        public static TMP_FontAsset Font => UISkinManager.TMPFont;

        static Color Hex(int rgb, float a = 1) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);
    }
}
