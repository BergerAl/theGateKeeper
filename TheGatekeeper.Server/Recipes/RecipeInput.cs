using TheGatekeeper.Contracts;
using static TheGateKeeper.Server.Entries.EntryText;

namespace TheGateKeeper.Server.Recipes
{
    /// <summary>
    /// Checks and cleans what a user typed. The form in the frontend uses the same limits.
    /// </summary>
    internal static class RecipeInput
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
            if (!IsName(recipe.Title, MaxTitleLength))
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

            if (TryReadTags(input.Tags, out var tags) is { } problem)
            {
                return problem;
            }
            recipe.Tags = tags;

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
    }
}
