using MongoDB.Driver;

namespace TheGateKeeper.Server.Entries
{
    /// <summary>
    /// The entries of one collection, as far as the deletion of a group is concerned.
    /// </summary>
    internal interface IGroupEntries
    {
        /// <summary>
        /// Makes the entries of a group personal entries of their creators and gives them a new version, so that a
        /// change based on the group entry is refused.
        /// </summary>
        Task ReleaseAsync(string groupId, CancellationToken cancellationToken);

        Task<IReadOnlyCollection<string>> GetUsedGroupIdsAsync(CancellationToken cancellationToken);
    }

    internal sealed class GroupEntries<T>(IMongoClient mongoClient, string collectionName) : IGroupEntries where T : EntryDaoV1
    {
        private static readonly FilterDefinitionBuilder<T> s_filter = Builders<T>.Filter;

        private readonly IMongoCollection<T> _collection = mongoClient.GetDatabase("gateKeeper").GetCollection<T>(collectionName);

        public Task ReleaseAsync(string groupId, CancellationToken cancellationToken) => _collection.UpdateManyAsync(
            s_filter.Eq(e => e.GroupId, groupId),
            Builders<T>.Update.Set(e => e.GroupId, null).Inc(e => e.Version, 1),
            cancellationToken: cancellationToken);

        public async Task<IReadOnlyCollection<string>> GetUsedGroupIdsAsync(CancellationToken cancellationToken)
        {
            var shared = await _collection.Find(s_filter.Ne(e => e.GroupId, null))
                .Project<T>(Builders<T>.Projection.Include(e => e.GroupId))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return shared.Select(e => e.GroupId!).ToHashSet(StringComparer.Ordinal);
        }
    }
}
