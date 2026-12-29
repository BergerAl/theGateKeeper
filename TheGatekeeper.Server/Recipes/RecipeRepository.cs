using MongoDB.Driver;
using TheGateKeeper.Server.Entries;

namespace TheGateKeeper.Server.Recipes
{
    /// <param name="Common">The text is searched in the title, the tags and the ingredients.</param>
    internal sealed record RecipeQuery(EntryQuery Common, bool FavouritesOnly);

    /// <summary>
    /// Every method takes the caller and only touches what <see cref="EntryAccess"/> lets them.
    /// </summary>
    internal interface IRecipeRepository
    {
        /// <returns>The newest recipes first, without steps, notes and ingredients.</returns>
        Task<(IReadOnlyList<RecipeDaoV1> Recipes, bool HasMore)> SearchAsync(EntryCaller caller, RecipeQuery query, CancellationToken cancellationToken);

        Task<RecipeDaoV1?> FindAsync(EntryCaller caller, string id, CancellationToken cancellationToken);

        /// <returns>Null when the caller has reached <see cref="EntryAccess.MaxPerCreator"/>.</returns>
        Task<RecipeDaoV1?> CreateAsync(EntryCaller caller, RecipeDaoV1 content, EntryTarget target, CancellationToken cancellationToken);

        Task<(EntryChange Change, RecipeDaoV1? Recipe)> ChangeAsync(EntryCaller caller, string id, long version, RecipeDaoV1 content, EntryTarget target, CancellationToken cancellationToken);

        /// <returns>False when the caller cannot see the recipe.</returns>
        Task<bool> SetFavouriteAsync(EntryCaller caller, string id, bool favourite, CancellationToken cancellationToken);

        Task<EntryChange> DeleteAsync(EntryCaller caller, string id, CancellationToken cancellationToken);
    }

    internal sealed class RecipeRepository(IMongoClient mongoClient, GroupDeletion groupDeletion, TimeProvider timeProvider) : IRecipeRepository
    {
        private static readonly FilterDefinitionBuilder<RecipeDaoV1> s_filter = Builders<RecipeDaoV1>.Filter;
        private static readonly UpdateDefinitionBuilder<RecipeDaoV1> s_update = Builders<RecipeDaoV1>.Update;

        private readonly IMongoCollection<RecipeDaoV1> _collection = mongoClient
            .GetDatabase("gateKeeper")
            .GetCollection<RecipeDaoV1>(RecipeDaoV1.CollectionName);

        private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

        public Task<(IReadOnlyList<RecipeDaoV1> Recipes, bool HasMore)> SearchAsync(EntryCaller caller, RecipeQuery query, CancellationToken cancellationToken) =>
            _collection.SearchAsync(
                caller,
                query.Common,
                query.FavouritesOnly ? s_filter.Eq(r => r.Favourite, true) : s_filter.Empty,
                Builders<RecipeDaoV1>.Projection.Exclude(r => r.Steps).Exclude(r => r.Ingredients),
                cancellationToken);

        public Task<RecipeDaoV1?> FindAsync(EntryCaller caller, string id, CancellationToken cancellationToken) =>
            _collection.FindVisibleAsync(caller, id, cancellationToken);

        public Task<RecipeDaoV1?> CreateAsync(EntryCaller caller, RecipeDaoV1 content, EntryTarget target, CancellationToken cancellationToken) =>
            _collection.InsertAsync(caller, content, target, groupDeletion, UtcNow, cancellationToken);

        public Task<(EntryChange Change, RecipeDaoV1? Recipe)> ChangeAsync(EntryCaller caller, string id, long version, RecipeDaoV1 content, EntryTarget target, CancellationToken cancellationToken) =>
            _collection.ChangeAsync(caller, id, version, target, s_update
                .Set(r => r.Title, content.Title)
                .Set(r => r.Servings, content.Servings)
                .Set(r => r.PreparationMinutes, content.PreparationMinutes)
                .Set(r => r.CookingMinutes, content.CookingMinutes)
                .Set(r => r.Ingredients, content.Ingredients)
                .Set(r => r.Steps, content.Steps)
                .Set(r => r.Notes, content.Notes)
                .Set(r => r.Tags, content.Tags)
                .Set(r => r.SourceLink, content.SourceLink)
                .Set(r => r.SearchText, content.SearchText), groupDeletion, UtcNow, cancellationToken);

        public Task<bool> SetFavouriteAsync(EntryCaller caller, string id, bool favourite, CancellationToken cancellationToken) =>
            _collection.SetAsync(caller, id, s_update.Set(r => r.Favourite, favourite), cancellationToken);

        public Task<EntryChange> DeleteAsync(EntryCaller caller, string id, CancellationToken cancellationToken) =>
            _collection.DeleteAsync(caller, id, cancellationToken);
    }
}
