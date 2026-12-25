using MongoDB.Bson;
using MongoDB.Driver;

namespace TheGateKeeper.Server.Entries
{
    internal enum EntryChange
    {
        Done,

        /// <summary>
        /// Unknown, malformed or not visible to the caller. The caller must not learn which.
        /// </summary>
        NotFound,
        NotAllowed,
        Outdated,
    }

    /// <summary>
    /// The access rules for recipes and places. Every query and every write uses <see cref="MaySee"/>, as part of the
    /// database filter, so that nothing can change between the check and the write.
    /// <list type="bullet">
    /// <item>A personal entry belongs to its creator alone. The admin gets 404 like everyone else.</item>
    /// <item>A group entry can be read and changed by the members, and deleted or moved by its creator or the admin.</item>
    /// <item>A creator who left the group has no access any more: the entry stays in the group.</item>
    /// <item>An admin outside the group can delete its entries, but neither read nor change them.</item>
    /// <item>Only the creator can make an entry personal, because it would leave everyone else's sight.</item>
    /// </list>
    /// </summary>
    internal static class EntryAccess
    {
        public const int MaxPerCreator = 1000;

        public static bool IsId(string? id) => ObjectId.TryParse(id, out _);

        /// <summary>
        /// The entries the caller may read and change.
        /// </summary>
        public static FilterDefinition<T> MaySee<T>(EntryCaller caller) where T : EntryDaoV1
        {
            var filter = Builders<T>.Filter;
            return filter.Or(
                filter.And(filter.Eq(e => e.CreatorId, caller.UserId), filter.Eq(e => e.GroupId, null)),
                filter.In(e => e.GroupId, caller.Groups.Select(g => g.Id)));
        }

        public static bool MayDeleteAndMove(EntryCaller caller, EntryDaoV1 visibleEntry) =>
            caller.IsAdmin || visibleEntry.CreatorId == caller.UserId;

        private static FilterDefinition<T> MayDelete<T>(EntryCaller caller) where T : EntryDaoV1
        {
            var filter = Builders<T>.Filter;
            var own = filter.And(MaySee<T>(caller), filter.Eq(e => e.CreatorId, caller.UserId));
            return caller.IsAdmin ? filter.Or(own, filter.Ne(e => e.GroupId, null)) : own;
        }

        private static FilterDefinition<T> MayMoveTo<T>(EntryCaller caller, string? groupId) where T : EntryDaoV1
        {
            var filter = Builders<T>.Filter;
            return caller.IsAdmin && groupId is not null
                ? filter.Empty
                : filter.Or(filter.Eq(e => e.GroupId, groupId), filter.Eq(e => e.CreatorId, caller.UserId));
        }

        public static async Task<T?> FindVisibleAsync<T>(this IMongoCollection<T> entries, EntryCaller caller, string id, CancellationToken cancellationToken) where T : EntryDaoV1
        {
            return IsId(id)
                ? await entries.Find(Builders<T>.Filter.And(Builders<T>.Filter.Eq(e => e.Id, id), MaySee<T>(caller)))
                    .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false)
                : null;
        }

        /// <summary>
        /// Stores a new entry of the caller.
        /// </summary>
        /// <returns>
        /// The entry as stored. It is personal when the group was deleted during the save. Null when the caller has
        /// reached <see cref="MaxPerCreator"/>.
        /// </returns>
        public static async Task<T?> InsertAsync<T>(
            this IMongoCollection<T> entries, EntryCaller caller, T entry, EntryTarget target, GroupDeletion groupDeletion, DateTime now, CancellationToken cancellationToken)
            where T : EntryDaoV1
        {
            // Creates at the same moment can exceed the limit by a few, which does no harm.
            var count = await entries.CountDocumentsAsync(Builders<T>.Filter.Eq(e => e.CreatorId, caller.UserId), cancellationToken: cancellationToken).ConfigureAwait(false);
            if (count >= MaxPerCreator)
            {
                return null;
            }

            entry.Id = ObjectId.GenerateNewId().ToString();
            entry.CreatorId = caller.UserId;
            entry.GroupId = target.GroupId;
            entry.CreatedAt = entry.UpdatedAt = now;
            await entries.InsertOneAsync(entry, cancellationToken: cancellationToken).ConfigureAwait(false);
            return await IsReleasedAsync(target, groupDeletion).ConfigureAwait(false)
                ? await entries.FindVisibleAsync(caller, entry.Id, CancellationToken.None).ConfigureAwait(false) ?? entry
                : entry;
        }

        /// <summary>
        /// Changes an entry only when it still has the version the change is based on, and moves it to the target.
        /// </summary>
        /// <returns>The entry as stored after the change, or the current one when the change is outdated.</returns>
        public static async Task<(EntryChange Change, T? Entry)> ChangeAsync<T>(
            this IMongoCollection<T> entries, EntryCaller caller, string id, long version, EntryTarget target, UpdateDefinition<T> update, GroupDeletion groupDeletion, DateTime now, CancellationToken cancellationToken)
            where T : EntryDaoV1
        {
            if (!IsId(id))
            {
                return (EntryChange.NotFound, null);
            }

            var filter = Builders<T>.Filter;
            var changed = await entries.FindOneAndUpdateAsync(
                filter.And(filter.Eq(e => e.Id, id), filter.Eq(e => e.Version, version), MaySee<T>(caller), MayMoveTo<T>(caller, target.GroupId)),
                Builders<T>.Update.Combine(update, Builders<T>.Update.Set(e => e.GroupId, target.GroupId).Set(e => e.UpdatedAt, now).Inc(e => e.Version, 1)),
                new FindOneAndUpdateOptions<T> { ReturnDocument = ReturnDocument.After },
                cancellationToken).ConfigureAwait(false);
            if (changed is not null)
            {
                if (await IsReleasedAsync(target, groupDeletion).ConfigureAwait(false))
                {
                    changed = await entries.FindVisibleAsync(caller, id, CancellationToken.None).ConfigureAwait(false);
                }
                return changed is null ? (EntryChange.NotFound, null) : (EntryChange.Done, changed);
            }

            return await entries.FindVisibleAsync(caller, id, cancellationToken).ConfigureAwait(false) switch
            {
                null => (EntryChange.NotFound, null),
                var current when current.Version != version => (EntryChange.Outdated, current),
                _ => (EntryChange.NotAllowed, null),
            };
        }

        /// <summary>
        /// Sets something that counts for the whole group, so every member can do it. It keeps the version, so that a
        /// change somebody is typing can still be saved.
        /// </summary>
        /// <param name="condition">What the entry must match in addition.</param>
        /// <returns>False when the caller cannot see the entry, or when it does not match.</returns>
        public static async Task<bool> SetAsync<T>(
            this IMongoCollection<T> entries, EntryCaller caller, string id, UpdateDefinition<T> update, CancellationToken cancellationToken, FilterDefinition<T>? condition = null)
            where T : EntryDaoV1
        {
            if (!IsId(id))
            {
                return false;
            }

            var filter = Builders<T>.Filter;
            var result = await entries.UpdateOneAsync(
                filter.And(filter.Eq(e => e.Id, id), MaySee<T>(caller), condition ?? filter.Empty), update, cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.MatchedCount == 1;
        }

        /// <summary>
        /// The group can be deleted between the check of the target and the write.
        /// </summary>
        private static async Task<bool> IsReleasedAsync(EntryTarget target, GroupDeletion groupDeletion) =>
            target.GroupId is not null && await groupDeletion.ReleaseIfGroupIsGoneAsync(target.GroupId).ConfigureAwait(false);

        public static async Task<EntryChange> DeleteAsync<T>(this IMongoCollection<T> entries, EntryCaller caller, string id, CancellationToken cancellationToken) where T : EntryDaoV1
        {
            if (!IsId(id))
            {
                return EntryChange.NotFound;
            }

            var filter = Builders<T>.Filter;
            var result = await entries.DeleteOneAsync(filter.And(filter.Eq(e => e.Id, id), MayDelete<T>(caller)), cancellationToken).ConfigureAwait(false);
            if (result.DeletedCount == 1)
            {
                return EntryChange.Done;
            }

            return await entries.FindVisibleAsync(caller, id, cancellationToken).ConfigureAwait(false) is null
                ? EntryChange.NotFound
                : EntryChange.NotAllowed;
        }
    }
}
