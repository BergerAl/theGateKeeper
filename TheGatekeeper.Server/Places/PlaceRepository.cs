using MongoDB.Driver;
using TheGateKeeper.Server.Entries;

namespace TheGateKeeper.Server.Places
{
    /// <param name="Common">The text is searched in the name, the city and the tags.</param>
    /// <param name="Visited">Null for both kinds.</param>
    internal sealed record PlaceQuery(EntryQuery Common, string? Category, bool? Visited);

    /// <param name="VisitedOn">A calendar day (yyyy-MM-dd), or null when it is not known.</param>
    internal sealed record PlaceStatus(bool Visited, string? VisitedOn);

    /// <summary>
    /// Every method takes the caller and only touches what <see cref="EntryAccess"/> lets them.
    /// </summary>
    internal interface IPlaceRepository
    {
        /// <returns>The newest places first, without notes and links.</returns>
        Task<(IReadOnlyList<PlaceDaoV1> Places, bool HasMore)> SearchAsync(EntryCaller caller, PlaceQuery query, CancellationToken cancellationToken);

        Task<PlaceDaoV1?> FindAsync(EntryCaller caller, string id, CancellationToken cancellationToken);

        /// <returns>Null when the caller has reached <see cref="EntryAccess.MaxPerCreator"/>.</returns>
        Task<PlaceDaoV1?> CreateAsync(EntryCaller caller, PlaceDaoV1 content, EntryTarget target, CancellationToken cancellationToken);

        Task<(EntryChange Change, PlaceDaoV1? Place)> ChangeAsync(EntryCaller caller, string id, long version, PlaceDaoV1 content, EntryTarget target, CancellationToken cancellationToken);

        /// <summary>
        /// Replaces the status only while it is still the old one. The version stays.
        /// </summary>
        /// <returns>The current place when somebody else has set another status in the meantime.</returns>
        Task<(EntryChange Change, PlaceDaoV1? Place)> SetStatusAsync(EntryCaller caller, string id, PlaceStatus status, PlaceStatus old, CancellationToken cancellationToken);

        Task<EntryChange> DeleteAsync(EntryCaller caller, string id, CancellationToken cancellationToken);
    }

    internal sealed class PlaceRepository(IMongoClient mongoClient, GroupDeletion groupDeletion, TimeProvider timeProvider) : IPlaceRepository
    {
        private static readonly FilterDefinitionBuilder<PlaceDaoV1> s_filter = Builders<PlaceDaoV1>.Filter;
        private static readonly UpdateDefinitionBuilder<PlaceDaoV1> s_update = Builders<PlaceDaoV1>.Update;

        private readonly IMongoCollection<PlaceDaoV1> _collection = mongoClient
            .GetDatabase("gateKeeper")
            .GetCollection<PlaceDaoV1>(PlaceDaoV1.CollectionName);

        private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

        public Task<(IReadOnlyList<PlaceDaoV1> Places, bool HasMore)> SearchAsync(EntryCaller caller, PlaceQuery query, CancellationToken cancellationToken) =>
            _collection.SearchAsync(
                caller,
                query.Common,
                s_filter.And(
                    string.IsNullOrWhiteSpace(query.Category) ? s_filter.Empty : s_filter.Eq(p => p.Category, query.Category),
                    query.Visited is null ? s_filter.Empty : s_filter.Eq(p => p.Visited, query.Visited.Value)),
                Builders<PlaceDaoV1>.Projection.Exclude(p => p.MapsLink).Exclude(p => p.Links),
                cancellationToken);

        public Task<PlaceDaoV1?> FindAsync(EntryCaller caller, string id, CancellationToken cancellationToken) =>
            _collection.FindVisibleAsync(caller, id, cancellationToken);

        public Task<PlaceDaoV1?> CreateAsync(EntryCaller caller, PlaceDaoV1 content, EntryTarget target, CancellationToken cancellationToken) =>
            _collection.InsertAsync(caller, content, target, groupDeletion, UtcNow, cancellationToken);

        public Task<(EntryChange Change, PlaceDaoV1? Place)> ChangeAsync(EntryCaller caller, string id, long version, PlaceDaoV1 content, EntryTarget target, CancellationToken cancellationToken) =>
            _collection.ChangeAsync(caller, id, version, target, s_update
                .Set(p => p.Name, content.Name)
                .Set(p => p.City, content.City)
                .Set(p => p.Category, content.Category)
                .Set(p => p.MapsLink, content.MapsLink)
                .Set(p => p.Links, content.Links)
                .Set(p => p.Notes, content.Notes)
                .Set(p => p.Tags, content.Tags)
                .Set(p => p.SearchText, content.SearchText), groupDeletion, UtcNow, cancellationToken);

        public async Task<(EntryChange Change, PlaceDaoV1? Place)> SetStatusAsync(EntryCaller caller, string id, PlaceStatus status, PlaceStatus old, CancellationToken cancellationToken)
        {
            if (await _collection.SetAsync(
                caller,
                id,
                s_update.Set(p => p.Visited, status.Visited).Set(p => p.VisitedOn, status.VisitedOn),
                cancellationToken,
                s_filter.And(s_filter.Eq(p => p.Visited, old.Visited), s_filter.Eq(p => p.VisitedOn, old.VisitedOn))).ConfigureAwait(false))
            {
                return (EntryChange.Done, null);
            }

            return await _collection.FindVisibleAsync(caller, id, cancellationToken).ConfigureAwait(false) switch
            {
                null => (EntryChange.NotFound, null),
                // Sent again after a lost answer, or somebody else had the same idea.
                var current when new PlaceStatus(current.Visited, current.VisitedOn) == status => (EntryChange.Done, null),
                var current => (EntryChange.Outdated, current),
            };
        }

        public Task<EntryChange> DeleteAsync(EntryCaller caller, string id, CancellationToken cancellationToken) =>
            _collection.DeleteAsync(caller, id, cancellationToken);
    }
}
