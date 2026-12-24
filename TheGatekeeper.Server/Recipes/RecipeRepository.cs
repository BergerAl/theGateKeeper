using MongoDB.Bson;
using MongoDB.Driver;
using System.Text.RegularExpressions;
using TheGateKeeper.Server.Entries;

namespace TheGateKeeper.Server.Recipes
{
    /// <param name="Text">Every word must occur in the title, a tag or an ingredient.</param>
    /// <param name="PersonalOnly">Only recipes without a group.</param>
    /// <param name="Before">The id of the last recipe of the previous page.</param>
    internal sealed record RecipeQuery(string? Text, bool PersonalOnly, string? GroupId, string? Tag, bool FavouritesOnly, string? Before);

    /// <summary>
    /// Every method takes the caller and only touches what <see cref="EntryAccess"/> lets them. Pass only groups the
    /// caller is a member of.
    /// </summary>
    internal interface IRecipeRepository
    {
        /// <returns>The newest recipes first, without steps, notes and ingredients.</returns>
        Task<(IReadOnlyList<RecipeDaoV1> Recipes, bool HasMore)> SearchAsync(EntryCaller caller, RecipeQuery query, CancellationToken cancellationToken);

        Task<RecipeDaoV1?> FindAsync(EntryCaller caller, string id, CancellationToken cancellationToken);

        /// <returns>Null when the caller has reached <see cref="RecipeRepository.MaxPerCreator"/>.</returns>
        Task<RecipeDaoV1?> CreateAsync(EntryCaller caller, RecipeDaoV1 content, string? groupId, CancellationToken cancellationToken);

        Task<(EntryChange Change, RecipeDaoV1? Recipe)> ChangeAsync(EntryCaller caller, string id, long version, RecipeDaoV1 content, string? groupId, CancellationToken cancellationToken);

        /// <summary>
        /// Keeps the version, so that a change somebody is typing can still be saved.
        /// </summary>
        /// <returns>False when the caller cannot see the recipe.</returns>
        Task<bool> SetFavouriteAsync(EntryCaller caller, string id, bool favourite, CancellationToken cancellationToken);

        Task<EntryChange> DeleteAsync(EntryCaller caller, string id, CancellationToken cancellationToken);
    }

    internal sealed class RecipeRepository(IMongoClient mongoClient, TimeProvider timeProvider) : IRecipeRepository, IGroupEntries
    {
        public const int PageSize = 50;
        public const int MaxPerCreator = 1000;

        private static readonly FilterDefinitionBuilder<RecipeDaoV1> s_filter = Builders<RecipeDaoV1>.Filter;
        private static readonly UpdateDefinitionBuilder<RecipeDaoV1> s_update = Builders<RecipeDaoV1>.Update;

        private readonly IMongoCollection<RecipeDaoV1> _collection = mongoClient
            .GetDatabase("gateKeeper")
            .GetCollection<RecipeDaoV1>(RecipeDaoV1.CollectionName);

        private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

        public async Task<(IReadOnlyList<RecipeDaoV1> Recipes, bool HasMore)> SearchAsync(EntryCaller caller, RecipeQuery query, CancellationToken cancellationToken)
        {
            // The driver would throw on a malformed id.
            if ((query.GroupId is not null && !EntryAccess.IsId(query.GroupId)) || (query.Before is not null && !EntryAccess.IsId(query.Before)))
            {
                return ([], false);
            }

            var filters = new List<FilterDefinition<RecipeDaoV1>> { EntryAccess.MaySee<RecipeDaoV1>(caller) };
            foreach (var word in RecipeInput.ToSearchForm(query.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                filters.Add(s_filter.Regex(r => r.SearchText, new BsonRegularExpression(Regex.Escape(word))));
            }
            if (query.PersonalOnly)
            {
                filters.Add(s_filter.Eq(r => r.GroupId, null));
            }
            if (query.GroupId is not null)
            {
                filters.Add(s_filter.Eq(r => r.GroupId, query.GroupId));
            }
            if (!string.IsNullOrWhiteSpace(query.Tag))
            {
                filters.Add(s_filter.AnyEq(r => r.Tags, RecipeInput.ToTag(query.Tag)));
            }
            if (query.FavouritesOnly)
            {
                filters.Add(s_filter.Eq(r => r.Favourite, true));
            }
            if (query.Before is not null)
            {
                filters.Add(s_filter.Lt(r => r.Id, query.Before));
            }

            var found = await _collection.Find(s_filter.And(filters))
                .SortByDescending(r => r.Id)
                .Limit(PageSize + 1)
                .Project<RecipeDaoV1>(Builders<RecipeDaoV1>.Projection.Exclude(r => r.Steps).Exclude(r => r.Notes).Exclude(r => r.Ingredients).Exclude(r => r.SearchText))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return (found.Take(PageSize).ToList(), found.Count > PageSize);
        }

        public Task<RecipeDaoV1?> FindAsync(EntryCaller caller, string id, CancellationToken cancellationToken) =>
            _collection.FindVisibleAsync(caller, id, cancellationToken);

        public async Task<RecipeDaoV1?> CreateAsync(EntryCaller caller, RecipeDaoV1 content, string? groupId, CancellationToken cancellationToken)
        {
            // Creates at the same moment can exceed the limit by a few, which does no harm.
            var count = await _collection.CountDocumentsAsync(s_filter.Eq(r => r.CreatorId, caller.UserId), cancellationToken: cancellationToken).ConfigureAwait(false);
            if (count >= MaxPerCreator)
            {
                return null;
            }

            content.Id = ObjectId.GenerateNewId().ToString();
            content.CreatorId = caller.UserId;
            content.GroupId = groupId;
            content.CreatedAt = content.UpdatedAt = UtcNow;
            await _collection.InsertOneAsync(content, cancellationToken: cancellationToken).ConfigureAwait(false);
            return content;
        }

        public Task<(EntryChange Change, RecipeDaoV1? Recipe)> ChangeAsync(EntryCaller caller, string id, long version, RecipeDaoV1 content, string? groupId, CancellationToken cancellationToken) =>
            _collection.ChangeAsync(caller, id, version, groupId, s_update
                .Set(r => r.Title, content.Title)
                .Set(r => r.Servings, content.Servings)
                .Set(r => r.PreparationMinutes, content.PreparationMinutes)
                .Set(r => r.CookingMinutes, content.CookingMinutes)
                .Set(r => r.Ingredients, content.Ingredients)
                .Set(r => r.Steps, content.Steps)
                .Set(r => r.Notes, content.Notes)
                .Set(r => r.Tags, content.Tags)
                .Set(r => r.SourceLink, content.SourceLink)
                .Set(r => r.SearchText, content.SearchText)
                .Set(r => r.UpdatedAt, UtcNow), cancellationToken);

        public async Task<bool> SetFavouriteAsync(EntryCaller caller, string id, bool favourite, CancellationToken cancellationToken)
        {
            if (!EntryAccess.IsId(id))
            {
                return false;
            }

            var result = await _collection.UpdateOneAsync(
                s_filter.And(s_filter.Eq(r => r.Id, id), EntryAccess.MaySee<RecipeDaoV1>(caller)),
                s_update.Set(r => r.Favourite, favourite),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.MatchedCount == 1;
        }

        public Task<EntryChange> DeleteAsync(EntryCaller caller, string id, CancellationToken cancellationToken) =>
            _collection.DeleteAsync(caller, id, cancellationToken);

        public Task ReleaseAsync(string groupId, CancellationToken cancellationToken) => _collection.UpdateManyAsync(
            s_filter.Eq(r => r.GroupId, groupId),
            s_update.Set(r => r.GroupId, null).Inc(r => r.Version, 1),
            cancellationToken: cancellationToken);

        public async Task<IReadOnlyCollection<string>> GetUsedGroupIdsAsync(CancellationToken cancellationToken)
        {
            var shared = await _collection.Find(s_filter.Ne(r => r.GroupId, null))
                .Project<RecipeDaoV1>(Builders<RecipeDaoV1>.Projection.Include(r => r.GroupId))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return shared.Select(r => r.GroupId!).ToHashSet(StringComparer.Ordinal);
        }
    }
}
