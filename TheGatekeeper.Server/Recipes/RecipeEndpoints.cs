using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using TheGatekeeper.Contracts;
using TheGateKeeper.Server.Entries;
using TheGateKeeper.Server.Groups;
using TheGateKeeper.Server.Logging;
using static TheGateKeeper.Server.Entries.EntryEndpoints;

namespace TheGateKeeper.Server.Recipes
{
    /// <summary>
    /// The personal recipes of the caller and those of their groups. <see cref="EntryAccess"/> holds the access rules.
    /// </summary>
    public static class RecipeEndpoints
    {
        public static IEndpointRouteBuilder MapRecipeEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapEntryGroup("api/recipes", "Recipes", "recipeId", Log.RecipeRequestFailed);

            group.MapGet("", SearchAsync)
                .WithName("GetRecipes")
                .Produces<RecipePageDtoV1>();

            group.MapGet("{recipeId}", GetAsync)
                .WithName("GetRecipe")
                .Produces<RecipeDtoV1>();

            group.MapPost("", CreateAsync)
                .WithName("CreateRecipe")
                .Produces<RecipeDtoV1>(StatusCodes.Status201Created);

            group.MapPut("{recipeId}", ChangeAsync)
                .WithName("ChangeRecipe")
                .Produces<RecipeDtoV1>()
                .Produces<RecipeConflictDtoV1>(StatusCodes.Status409Conflict);

            group.MapPut("{recipeId}/favourite", SetFavouriteAsync)
                .WithName("SetRecipeFavourite");

            group.MapDelete("{recipeId}", DeleteAsync)
                .WithName("DeleteRecipe");

            return endpoints;
        }

        /// <summary>
        /// Lists the recipes the caller may see. A group the caller is not in gives an empty list.
        /// </summary>
        internal static async Task<IResult> SearchAsync(
            string? search, bool? personal, string? groupId, string? tag, bool? favourite, string? before,
            ClaimsPrincipal user, IGroupMembership membership, IRecipeRepository repository, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (SearchTooLong(search, tag) is { } problem)
            {
                return problem;
            }
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            var query = new RecipeQuery(new EntryQuery(search, personal == true, groupId, tag, before), favourite == true);
            var (recipes, hasMore) = await repository.SearchAsync(caller, query, cancellationToken).ConfigureAwait(false);
            return Results.Ok(new RecipePageDtoV1
            {
                HasMore = hasMore,
                Recipes = recipes.Select(r => new RecipeSummaryDtoV1
                {
                    Id = r.Id,
                    Title = r.Title,
                    Servings = r.Servings,
                    PreparationMinutes = r.PreparationMinutes,
                    CookingMinutes = r.CookingMinutes,
                    Tags = r.Tags,
                    Favourite = r.Favourite,
                    GroupId = r.GroupId,
                    GroupName = GroupNameOf(caller, r),
                }).ToList(),
            });
        }

        internal static async Task<IResult> GetAsync(
            string recipeId, ClaimsPrincipal user, IGroupMembership membership, IRecipeRepository repository, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            return await repository.FindAsync(caller, recipeId, cancellationToken).ConfigureAwait(false) is { } recipe
                ? Results.Ok(ToDto(caller, recipe))
                : RecipeNotFound();
        }

        /// <summary>
        /// Creates a recipe of the caller, personal or in one of their groups.
        /// </summary>
        internal static async Task<IResult> CreateAsync(
            [FromBody] RecipeInputDtoV1 body, ClaimsPrincipal user, IGroupMembership membership, IRecipeRepository repository,
            ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (RecipeInput.TryRead(body, out var content) is { } problem)
            {
                return BadRequest(problem);
            }
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            if (await EntryTarget.ReadAsync(user, membership, body.GroupId, cancellationToken).ConfigureAwait(false) is not { } target)
            {
                return NotInGroup();
            }

            var recipe = await repository.CreateAsync(caller, content, target, cancellationToken).ConfigureAwait(false);
            if (recipe is null)
            {
                return TooMany("recipes");
            }
            return Results.Created($"/api/recipes/{recipe.Id}", ToDto(caller, recipe));
        }

        /// <summary>
        /// Replaces the content of a recipe and can move it to another group.
        /// </summary>
        internal static async Task<IResult> ChangeAsync(
            string recipeId, [FromBody] RecipeInputDtoV1 body, ClaimsPrincipal user, IGroupMembership membership, IRecipeRepository repository,
            ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (body.Version is not { } version)
            {
                return BadRequest("The version is missing.");
            }
            if (RecipeInput.TryRead(body, out var content) is { } problem)
            {
                return BadRequest(problem);
            }
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            // The update checks both again. Checked here first, because after the group was deleted the newer version
            // explains more than "not a member".
            var current = await repository.FindAsync(caller, recipeId, cancellationToken).ConfigureAwait(false);
            if (current is null)
            {
                return RecipeNotFound();
            }
            if (current.Version != version)
            {
                return Outdated(caller, current);
            }

            if (await EntryTarget.ReadAsync(user, membership, body.GroupId, cancellationToken).ConfigureAwait(false) is not { } target)
            {
                return NotInGroup();
            }

            var (change, recipe) = await repository.ChangeAsync(caller, recipeId, version, content, target, cancellationToken).ConfigureAwait(false);
            return change switch
            {
                EntryChange.Done => Results.Ok(ToDto(caller, recipe!)),
                EntryChange.Outdated => Outdated(caller, recipe!),
                EntryChange.NotAllowed => Forbidden("Only the person who added this recipe or the admin can move it, and only the person who added it can make it personal."),
                _ => RecipeNotFound(),
            };
        }

        /// <summary>
        /// The favourite counts for the whole group, so every member can switch it.
        /// </summary>
        internal static async Task<IResult> SetFavouriteAsync(
            string recipeId, [FromBody] RecipeFavouriteDtoV1 body, ClaimsPrincipal user, IGroupMembership membership, IRecipeRepository repository,
            ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (body.Favourite is not { } favourite)
            {
                return BadRequest("The value for the favourite is missing.");
            }
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            return await repository.SetFavouriteAsync(caller, recipeId, favourite, cancellationToken).ConfigureAwait(false)
                ? Results.NoContent()
                : RecipeNotFound();
        }

        internal static async Task<IResult> DeleteAsync(
            string recipeId, ClaimsPrincipal user, IGroupMembership membership, IRecipeRepository repository, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            return await repository.DeleteAsync(caller, recipeId, cancellationToken).ConfigureAwait(false) switch
            {
                EntryChange.Done => Results.NoContent(),
                EntryChange.NotAllowed => Forbidden("Only the person who added this recipe or the admin can delete it."),
                _ => RecipeNotFound(),
            };
        }

        private static RecipeDtoV1 ToDto(EntryCaller caller, RecipeDaoV1 recipe) => new()
        {
            Id = recipe.Id,
            Version = recipe.Version,
            Title = recipe.Title,
            Servings = recipe.Servings,
            PreparationMinutes = recipe.PreparationMinutes,
            CookingMinutes = recipe.CookingMinutes,
            Ingredients = recipe.Ingredients.Select(i => new IngredientDtoV1 { Amount = i.Amount, Unit = i.Unit, Name = i.Name }).ToList(),
            Steps = recipe.Steps,
            Notes = recipe.Notes,
            Tags = recipe.Tags,
            SourceLink = recipe.SourceLink,
            Favourite = recipe.Favourite,
            GroupId = recipe.GroupId,
            GroupName = GroupNameOf(caller, recipe),
            IsMine = recipe.CreatorId == caller.UserId,
            MayDeleteAndMove = EntryAccess.MayDeleteAndMove(caller, recipe),
            CreatedAt = recipe.CreatedAt,
            UpdatedAt = recipe.UpdatedAt,
        };

        private static IResult RecipeNotFound() => Results.NotFound(new { message = "This recipe does not exist." });

        private static IResult Outdated(EntryCaller caller, RecipeDaoV1 current) =>
            Results.Conflict(new RecipeConflictDtoV1 { Message = "There is a newer version of this recipe.", Current = ToDto(caller, current) });
    }
}
