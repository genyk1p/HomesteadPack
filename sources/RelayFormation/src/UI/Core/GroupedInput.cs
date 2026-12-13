// Copied from Homestead 0.8.16 (KSPMods/Homestead/src/Logistics/Homestead/UI, same author, GPL v3): the window kit of the
// Homestead windows, so this mod looks like them and does not need Homestead. A fix to the kit belongs in both copies.
using System;
using System.Text;

// The thousands of a whole number kept split while the player types (todo/number-grouping-tz.md: «300 000 000», not
// «300000000»). No KSP or Unity types: compiled into Homestead.Tests too. The field (HsField) lets TextMeshPro make the edit,
// then Regroup puts the separators back and says where the caret goes.
namespace RelayFormation.UI.Core
{
    public static class GroupedInput
    {
        public static bool IsDigit(char c) => c >= '0' && c <= '9';

        /// <summary>The digits of <paramref name="s"/>, everything else dropped: «1 500 000», «1500000» and «1 500 000» (U+00A0)
        /// read the same.</summary>
        public static string Digits(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var b = new StringBuilder(s.Length);
            foreach (char c in s)
                if (IsDigit(c)) b.Append(c);
            return b.ToString();
        }

        /// <summary>«3000000» → «3 000 000» with U+00A0 (<see cref="NumberFormat.Nbsp"/>), as the other numbers of the windows.
        /// Leading zeros stay: the field shows what was typed.</summary>
        public static string Group(string digits)
        {
            if (string.IsNullOrEmpty(digits)) return "";
            var b = new StringBuilder(digits.Length + digits.Length / 3);
            for (int i = 0; i < digits.Length; i++)
            {
                if (i > 0 && (digits.Length - i) % 3 == 0) b.Append(NumberFormat.Nbsp);
                b.Append(digits[i]);
            }
            return b.ToString();
        }

        /// <summary>The string position right after the <paramref name="n"/>-th digit of <paramref name="text"/> (0: the start).</summary>
        public static int PositionAfterDigits(string text, int n)
        {
            if (n <= 0 || string.IsNullOrEmpty(text)) return 0;
            int seen = 0;
            for (int i = 0; i < text.Length; i++)
                if (IsDigit(text[i]) && ++seen == n)
                    return i + 1;
            return text.Length;
        }

        static int DigitsBefore(string text, int pos)
        {
            int n = 0;
            for (int i = 0; i < pos && i < text.Length; i++)
                if (IsDigit(text[i])) n++;
            return n;
        }

        /// <summary>
        /// The field's text and caret after an edit. <paramref name="before"/>, <paramref name="caretBefore"/>,
        /// <paramref name="hadSelection"/>: the field as it was before the edit; <paramref name="after"/>, <paramref name="caretAfter"/>:
        /// as TextMeshPro left it (string positions). The caret stays after the same digit it stood after. An edit that erased only
        /// a separator (Backspace or Delete right next to it, nothing selected) erases the digit beyond it instead: otherwise the key
        /// would only move the caret, and the separator would come back. An edit that leaves more than <paramref name="maxDigits"/>
        /// digits is undone: the field as it was before.
        /// </summary>
        public static string Regroup(string before, int caretBefore, bool hadSelection, string after, int caretAfter, out int caret,
                                     int maxDigits = int.MaxValue)
        {
            before = before ?? "";
            after = after ?? "";
            if (Digits(after).Length > maxDigits && Digits(after).Length > Digits(before).Length)
            {
                caret = Math.Max(0, Math.Min(before.Length, caretBefore));
                return before;
            }
            caretAfter = Math.Max(0, Math.Min(after.Length, caretAfter));
            string digits = Digits(after);
            int d = DigitsBefore(after, caretAfter);
            if (!hadSelection && after.Length == before.Length - 1 && digits == Digits(before))
            {
                if (caretBefore == caretAfter + 1 && d > 0)          // Backspace after a separator
                {
                    digits = digits.Remove(d - 1, 1);
                    d--;
                }
                else if (caretBefore == caretAfter && d < digits.Length)   // Delete before a separator
                    digits = digits.Remove(d, 1);
            }
            string text = Group(digits);
            caret = PositionAfterDigits(text, d);
            return text;
        }
    }
}
