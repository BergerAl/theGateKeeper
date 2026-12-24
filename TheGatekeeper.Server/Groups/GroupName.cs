using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TheGateKeeper.Server.Groups
{
    internal static partial class GroupName
    {
        public const int MaxLength = 50;

        /// <summary>
        /// Trims the name and turns each run of spaces into one. Refuses names that show nothing or that could look like
        /// another name: control characters, line separators and characters that change the text direction.
        /// </summary>
        public static bool TryRead(string? input, out string name)
        {
            name = "";
            if (input is null || input.Any(IsForbidden))
            {
                return false;
            }

            name = Spaces().Replace(input, " ").Trim();
            return name.Length <= MaxLength && name.EnumerateRunes().Any(IsVisible);
        }

        private static bool IsForbidden(char c) =>
            char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            || c is '\u061C' or '\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');

        private static bool IsVisible(Rune rune) =>
            (Rune.IsLetterOrDigit(rune) || Rune.IsNumber(rune) || Rune.IsPunctuation(rune) || Rune.IsSymbol(rune))
            // Letters and symbols that are drawn as nothing: Hangul fillers and the empty Braille pattern.
            && rune.Value is not (0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800);

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spaces();
    }
}
