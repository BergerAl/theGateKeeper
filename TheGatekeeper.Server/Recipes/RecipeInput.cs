using System.Text;
using System.Text.RegularExpressions;
using TheGatekeeper.Contracts;

namespace TheGateKeeper.Server.Recipes
{
    /// <summary>
    /// Checks and cleans what a user typed. The form in the frontend uses the same limits.
    /// </summary>
    internal static partial class RecipeInput
    {
        public const int MaxTitleLength = 120;
        public const int MaxServings = 100;
        public const int MaxMinutes = 7 * 24 * 60;
        public const int MaxIngredients = 100;
        public const int MaxAmountLength = 20;
        public const int MaxUnitLength = 20;
        public const int MaxIngredientLength = 100;
        public const int MaxSteps = 50;
        public const int MaxStepLength = 1000;
        public const int MaxNotesLength = 5000;
        public const int MaxTags = 10;
        public const int MaxTagLength = 30;
        public const int MaxLinkLength = 2000;
        public const int MaxSearchLength = 100;

        /// <summary>
        /// Copies the content into a new recipe. Rows of the form that were left empty are dropped.
        /// </summary>
        /// <returns>What is wrong, or null.</returns>
        public static string? TryRead(RecipeInputDtoV1 input, out RecipeDaoV1 recipe)
        {
            recipe = new RecipeDaoV1
            {
                Title = OneLine(input.Title),
                Servings = input.Servings,
                PreparationMinutes = input.PreparationMinutes,
                CookingMinutes = input.CookingMinutes,
                Notes = ManyLines(input.Notes),
            };
            if (recipe.Title.Length > MaxTitleLength || !recipe.Title.EnumerateRunes().Any(IsVisible))
            {
                return $"The title must have 1 to {MaxTitleLength} characters.";
            }
            if (input.Servings is < 1 or > MaxServings)
            {
                return $"The servings must be between 1 and {MaxServings}.";
            }
            if (input.PreparationMinutes is < 0 or > MaxMinutes || input.CookingMinutes is < 0 or > MaxMinutes)
            {
                return $"Each time must be between 0 and {MaxMinutes} minutes.";
            }
            if (recipe.Notes.Length > MaxNotesLength)
            {
                return $"The notes can have at most {MaxNotesLength} characters.";
            }

            // Counted before the empty rows are dropped, so that nobody can send millions of them.
            if (input.Ingredients?.Count > MaxIngredients || input.Steps?.Count > MaxSteps || input.Tags?.Count > MaxTags)
            {
                return $"A recipe can have at most {MaxIngredients} ingredients, {MaxSteps} steps and {MaxTags} tags.";
            }

            recipe.Ingredients = (input.Ingredients ?? [])
                .Select(i => new IngredientDaoV1 { Amount = OneLine(i?.Amount), Unit = OneLine(i?.Unit), Name = OneLine(i?.Name) })
                .Where(i => i.Amount.Length + i.Unit.Length + i.Name.Length > 0)
                .ToList();
            if (recipe.Ingredients.Any(i => i.Name.Length is 0 or > MaxIngredientLength || i.Amount.Length > MaxAmountLength || i.Unit.Length > MaxUnitLength))
            {
                return $"Each ingredient needs a name with at most {MaxIngredientLength} characters. Amount and unit can have {MaxAmountLength} each.";
            }

            recipe.Steps = (input.Steps ?? []).Select(ManyLines).Where(s => s.Length > 0).ToList();
            if (recipe.Steps.Any(s => s.Length > MaxStepLength))
            {
                return $"Each step can have at most {MaxStepLength} characters.";
            }

            recipe.Tags = (input.Tags ?? []).Select(ToTag).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (recipe.Tags.Any(t => t.Length > MaxTagLength))
            {
                return $"Each tag can have at most {MaxTagLength} characters.";
            }

            if (!string.IsNullOrWhiteSpace(input.SourceLink))
            {
                if (!TryReadLink(input.SourceLink, out var link))
                {
                    return "The source must be a complete address that starts with https://.";
                }
                recipe.SourceLink = link;
            }

            recipe.SearchText = ToSearchForm(string.Join(' ', [recipe.Title, .. recipe.Tags, .. recipe.Ingredients.Select(i => i.Name)]));
            return null;
        }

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

        private static string OneLine(string? text) => Spaces().Replace(Clean(text), " ").Trim();

        private static string ManyLines(string? text) => Clean(text).Trim();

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

        private static bool IsVisible(Rune rune) =>
            Rune.IsLetterOrDigit(rune) || Rune.IsNumber(rune) || Rune.IsPunctuation(rune) || Rune.IsSymbol(rune);

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spaces();
    }
}
