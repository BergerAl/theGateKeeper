using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using TheGatekeeper.Contracts;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.Entries;
using TheGateKeeper.Server.Groups;
using TheGateKeeper.Server.Logging;

namespace TheGateKeeper.Server.Recipes
{
    /// <summary>
    /// The personal recipes of the caller and those of their groups. <see cref="EntryAccess"/> holds the access rules.
    /// </summary>
    public static class RecipeEndpoints
    {
        /// <summary>
        /// Far above the largest valid recipe, also when every character takes several bytes.
        /// </summary>
        private const int MaxBodyBytes = 1024 * 1024;

        public static IEndpointRouteBuilder MapRecipeEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapGroup("api/recipes")
                .WithTags("Recipes")
                .RequireAuthorization()
                .RequireRateLimiting(UserRateLimit.PolicyName)
                .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes))
                .AddEndpointFilter(HideErrorsAsync);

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
            if (search?.Length > RecipeInput.MaxSearchLength || tag?.Length > RecipeInput.MaxSearchLength)
            {
                return BadRequest($"The search can have at most {RecipeInput.MaxSearchLength} characters.");
            }
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            var query = new RecipeQuery(search, personal == true, groupId, tag, favourite == true, before);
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
            GroupDeletion groupDeletion, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (RecipeInput.TryRead(body, out var content) is { } problem)
            {
                return BadRequest(problem);
            }
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            var group = await membership.FindGroupAsync(user, body.GroupId, cancellationToken).ConfigureAwait(false);
            if (body.GroupId is not null && group is null)
            {
                return NotInGroup();
            }

            var recipe = await repository.CreateAsync(caller, content, group?.Id, cancellationToken).ConfigureAwait(false);
            if (recipe is null)
            {
                return Results.Conflict(new { message = $"You can add at most {RecipeRepository.MaxPerCreator} recipes." });
            }
            if (group is not null && await groupDeletion.ReleaseIfGroupIsGoneAsync(group.Id).ConfigureAwait(false))
            {
                recipe = await repository.FindAsync(caller, recipe.Id, cancellationToken).ConfigureAwait(false);
            }
            return recipe is null ? RecipeNotFound() : Results.Created($"/api/recipes/{recipe.Id}", ToDto(caller, recipe));
        }

        /// <summary>
        /// Replaces the content of a recipe and can move it to another group.
        /// </summary>
        internal static async Task<IResult> ChangeAsync(
            string recipeId, [FromBody] RecipeInputDtoV1 body, ClaimsPrincipal user, IGroupMembership membership, IRecipeRepository repository,
            GroupDeletion groupDeletion, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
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

            var group = await membership.FindGroupAsync(user, body.GroupId, cancellationToken).ConfigureAwait(false);
            if (body.GroupId is not null && group is null)
            {
                return NotInGroup();
            }

            var (change, recipe) = await repository.ChangeAsync(caller, recipeId, version, content, group?.Id, cancellationToken).ConfigureAwait(false);
            if (change == EntryChange.Done && group is not null && await groupDeletion.ReleaseIfGroupIsGoneAsync(group.Id).ConfigureAwait(false))
            {
                recipe = await repository.FindAsync(caller, recipeId, cancellationToken).ConfigureAwait(false);
            }
            return change switch
            {
                EntryChange.Done when recipe is not null => Results.Ok(ToDto(caller, recipe)),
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

        private static string? GroupNameOf(EntryCaller caller, RecipeDaoV1 recipe) =>
            recipe.GroupId is null ? null : caller.Groups.FirstOrDefault(g => g.Id == recipe.GroupId)?.Name;

        private static IResult BadRequest(string message) => Results.BadRequest(new { message });

        private static IResult Forbidden(string message) => Results.Json(new { message }, statusCode: StatusCodes.Status403Forbidden);

        /// <summary>
        /// The same for an unknown group and one the caller is not in.
        /// </summary>
        private static IResult NotInGroup() => Forbidden("You are not a member of this group.");

        private static IResult RecipeNotFound() => Results.NotFound(new { message = "This recipe does not exist." });

        private static IResult Outdated(EntryCaller caller, RecipeDaoV1 current) =>
            Results.Conflict(new RecipeConflictDtoV1 { Message = "There is a newer version of this recipe.", Current = ToDto(caller, current) });

        private static IResult TokenWithoutUserId(ILoggerFactory loggerFactory)
        {
            CreateLogger(loggerFactory).TokenWithoutUserId();
            return Results.Unauthorized();
        }

        /// <summary>
        /// Logs an unexpected error and answers with a general message.
        /// </summary>
        private static async ValueTask<object?> HideErrorsAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            var http = context.HttpContext;
            try
            {
                return await next(context).ConfigureAwait(false);
            }
            catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
            {
                // Anything else in the address could be a text a user typed.
                var recipeId = http.Request.RouteValues["recipeId"] as string is { } id && EntryAccess.IsId(id) ? id : "";
                CreateLogger(http.RequestServices.GetRequiredService<ILoggerFactory>())
                    .RecipeRequestFailed(KeycloakClaims.GetSubject(http.User) ?? "", recipeId, ex);
                return Results.Problem("The request failed. Please try again later.");
            }
        }

        private static ILogger CreateLogger(ILoggerFactory loggerFactory) =>
            loggerFactory.CreateLogger(typeof(RecipeEndpoints).FullName!);
    }
}
