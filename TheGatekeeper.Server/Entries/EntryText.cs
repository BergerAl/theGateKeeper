using System.Text;
using System.Text.RegularExpressions;

namespace TheGateKeeper.Server.Entries
{
    /// <summary>
    /// Checks and cleans the texts and links of all entries. The forms in the frontend use the same limits.
    /// </summary>
    internal static partial class EntryText
    {
        public const int MaxNotesLength = 5000;
        public const int MaxTags = 10;
        public const int MaxTagLength = 30;
        public const int MaxLinkLength = 2000;
        public const int MaxSearchLength = 100;

        /// <summary>
        /// Returns the address as it was understood here, so that the browser cannot understand it differently. Browsers
        /// read a name with a number at the end as an IP address, and refuse one such as 192.168.1.300.
        /// </summary>
        public static bool TryReadLink(string input, out string link)
        {
            link = "";
            var text = input.Trim();
            if (text.Length > MaxLinkLength
                || text.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || IsDirectionMark(c) || c == '\\')
                || !text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || !Uri.TryCreate(text, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || uri.Host.Length == 0
                || (uri.HostNameType == UriHostNameType.Dns && uri.Host.TrimEnd('.').Split('.')[^1] is [>= '0' and <= '9', ..])
                || text["https://".Length..].Split('/', '?', '#')[0].Contains('@'))
            {
                return false;
            }

            link = uri.AbsoluteUri;
            return link.Length <= MaxLinkLength;
        }

        /// <returns>What is wrong, or null.</returns>
        public static string? TryReadTags(IEnumerable<string>? input, out List<string> tags)
        {
            tags = (input ?? []).Select(ToTag).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            return tags.Any(t => t.Length > MaxTagLength) ? $"Each tag can have at most {MaxTagLength} characters." : null;
        }

        /// <summary>
        /// Tags are lower case, so that "Vegan" and "vegan" are the same one.
        /// </summary>
        public static string ToTag(string? text) => ToSearchForm(text);

        /// <summary>
        /// Lower case on one line, without marks that only allow a line break. The frontend sends letters with accents as
        /// one character (NFC). This cannot be done here: the Docker image has no ICU, where Normalize does nothing.
        /// Text from another client in another form is stored safely, but only found when searched in the same form.
        /// </summary>
        public static string ToSearchForm(string? text) =>
            OneLine(string.Concat((text ?? "").Where(c => c is not ('\u00AD' or '\u200B' or '\u2060' or '\uFEFF')))).ToLowerInvariant();

        public static string OneLine(string? text) => Spaces().Replace(Clean(text), " ").Trim();

        public static string ManyLines(string? text) => Clean(text).Trim();

        /// <summary>
        /// Text pasted from a web page often holds invisible characters, so they are removed instead of refused.
        /// </summary>
        private static string Clean(string? text) => string.IsNullOrEmpty(text)
            ? ""
            : string.Concat(text.ReplaceLineEndings("\n").Replace('\t', ' ').Where(c => c == '\n' || !(char.IsControl(c) || IsDirectionMark(c))));

        /// <summary>
        /// Characters that make text around them read in the other direction.
        /// </summary>
        private static bool IsDirectionMark(char c) => c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');

        /// <summary>
        /// Short enough, and not only characters nobody can see.
        /// </summary>
        public static bool IsName(string text, int maxLength) => text.Length <= maxLength && text.EnumerateRunes().Any(IsVisible);

        private static bool IsVisible(Rune rune) =>
            Rune.IsLetterOrDigit(rune) || Rune.IsNumber(rune) || Rune.IsPunctuation(rune) || Rune.IsSymbol(rune);

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spaces();
    }
}
