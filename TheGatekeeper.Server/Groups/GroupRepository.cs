using MongoDB.Bson;
using MongoDB.Driver;

namespace TheGateKeeper.Server.Groups
{
    internal enum GroupChange
    {
        Done,
        GroupNotFound,
        NameTaken,
        LimitReached,
    }

    /// <summary>
    /// Group management for the admin. Every change is one atomic database operation, so that two changes at the same
    /// time both count. To check what a user may see, use <see cref="IGroupMembership"/>.
    /// </summary>
    internal interface IGroupRepository
    {
        Task<IReadOnlyList<GroupDaoV1>> GetAllAsync(CancellationToken cancellationToken);

        /// <returns>The new group only when the change is done.</returns>
        Task<(GroupChange Change, GroupDaoV1? Group)> CreateAsync(string name, CancellationToken cancellationToken);

        Task<GroupChange> RenameAsync(string groupId, string name, CancellationToken cancellationToken);

        /// <summary>
        /// Deletes only the group. Use <see cref="Entries.GroupDeletion"/>, which also takes care of its entries.
        /// </summary>
        /// <returns>False when the group does not exist.</returns>
        Task<bool> DeleteAsync(string groupId, CancellationToken cancellationToken);

        /// <summary>
        /// Adding someone who is already a member succeeds and changes nothing.
        /// </summary>
        Task<GroupChange> AddMemberAsync(string groupId, string userId, CancellationToken cancellationToken);

        /// <summary>
        /// Removing someone who is not a member succeeds and changes nothing.
        /// </summary>
        /// <returns>False when the group does not exist.</returns>
        Task<bool> RemoveMemberAsync(string groupId, string userId, CancellationToken cancellationToken);

        /// <summary>
        /// Ends the access of all members for good. Nobody can be added any more.
        /// </summary>
        /// <returns>False when the group does not exist.</returns>
        Task<bool> StartDeletionAsync(string groupId, CancellationToken cancellationToken);

        /// <returns>True when the group is deleted or being deleted.</returns>
        Task<bool> IsGoneAsync(string groupId, CancellationToken cancellationToken);
    }

    internal sealed class GroupRepository(IMongoClient mongoClient, TimeProvider timeProvider) : IGroupRepository
    {
        public const int MaxGroups = 50;
        public const int MaxMembers = 50;

        private static readonly FilterDefinitionBuilder<GroupDaoV1> s_filter = Builders<GroupDaoV1>.Filter;
        private static readonly UpdateDefinitionBuilder<GroupDaoV1> s_update = Builders<GroupDaoV1>.Update;

        private readonly IMongoCollection<GroupDaoV1> _collection = mongoClient
            .GetDatabase("gateKeeper")
            .GetCollection<GroupDaoV1>(GroupDaoV1.CollectionName);

        private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

        public async Task<IReadOnlyList<GroupDaoV1>> GetAllAsync(CancellationToken cancellationToken)
        {
            return await _collection.Find(s_filter.Empty).ToListAsync(cancellationToken).ConfigureAwait(false);
        }

        public async Task<(GroupChange Change, GroupDaoV1? Group)> CreateAsync(string name, CancellationToken cancellationToken)
        {
            // Creates at the same moment can exceed the limit by a few, which does no harm.
            var count = await _collection.CountDocumentsAsync(s_filter.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (count >= MaxGroups)
            {
                return (GroupChange.LimitReached, null);
            }

            var now = UtcNow;
            var group = new GroupDaoV1 { Id = ObjectId.GenerateNewId().ToString(), Name = name, CreatedAt = now, UpdatedAt = now };
            try
            {
                await _collection.InsertOneAsync(group, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (MongoWriteException ex) when (IsNameTaken(ex))
            {
                return (GroupChange.NameTaken, null);
            }
            return (GroupChange.Done, group);
        }

        public async Task<GroupChange> RenameAsync(string groupId, string name, CancellationToken cancellationToken)
        {
            try
            {
                return await UpdateAsync(groupId, s_filter.Empty, s_update.Set(g => g.Name, name), cancellationToken).ConfigureAwait(false)
                    ? GroupChange.Done
                    : GroupChange.GroupNotFound;
            }
            catch (MongoWriteException ex) when (IsNameTaken(ex))
            {
                return GroupChange.NameTaken;
            }
        }

        /// <summary>
        /// The unique index on the name, created at startup, rejects the second of two equal names.
        /// </summary>
        private static bool IsNameTaken(MongoWriteException ex) => ex.WriteError?.Category == ServerErrorCategory.DuplicateKey;

        public async Task<bool> DeleteAsync(string groupId, CancellationToken cancellationToken)
        {
            if (!IsGroupId(groupId))
            {
                return false;
            }

            var result = await _collection.DeleteOneAsync(s_filter.Eq(g => g.Id, groupId), cancellationToken).ConfigureAwait(false);
            return result.DeletedCount == 1;
        }

        public async Task<GroupChange> AddMemberAsync(string groupId, string userId, CancellationToken cancellationToken)
        {
            // The filter is part of the update, so concurrent adds cannot exceed the limit.
            var hasRoom = s_filter.And(
                s_filter.Ne(g => g.IsBeingDeleted, true),
                s_filter.Or(
                    s_filter.AnyEq(g => g.MemberIds, userId),
                    s_filter.Exists($"{nameof(GroupDaoV1.MemberIds)}.{MaxMembers - 1}", false)));
            if (await UpdateAsync(groupId, hasRoom, s_update.AddToSet(g => g.MemberIds, userId), cancellationToken).ConfigureAwait(false))
            {
                return GroupChange.Done;
            }

            return await IsGoneAsync(groupId, cancellationToken).ConfigureAwait(false)
                ? GroupChange.GroupNotFound
                : GroupChange.LimitReached;
        }

        public Task<bool> RemoveMemberAsync(string groupId, string userId, CancellationToken cancellationToken) =>
            UpdateAsync(groupId, s_filter.Empty, s_update.Pull(g => g.MemberIds, userId), cancellationToken);

        public Task<bool> StartDeletionAsync(string groupId, CancellationToken cancellationToken) =>
            UpdateAsync(groupId, s_filter.Empty, s_update.Set(g => g.MemberIds, []).Set(g => g.IsBeingDeleted, true), cancellationToken);

        public async Task<bool> IsGoneAsync(string groupId, CancellationToken cancellationToken) =>
            !IsGroupId(groupId)
            || await _collection.CountDocumentsAsync(Existing(groupId), cancellationToken: cancellationToken).ConfigureAwait(false) == 0;

        // Not equal to true also matches groups that were stored without the field.
        private static FilterDefinition<GroupDaoV1> Existing(string groupId) =>
            s_filter.And(s_filter.Eq(g => g.Id, groupId), s_filter.Ne(g => g.IsBeingDeleted, true));

        /// <summary>
        /// A malformed id is treated like an unknown one. The driver would throw on it.
        /// </summary>
        internal static bool IsGroupId(string? groupId) => ObjectId.TryParse(groupId, out _);

        private async Task<bool> UpdateAsync(string groupId, FilterDefinition<GroupDaoV1> condition, UpdateDefinition<GroupDaoV1> update, CancellationToken cancellationToken)
        {
            if (!IsGroupId(groupId))
            {
                return false;
            }

            var result = await _collection.UpdateOneAsync(
                s_filter.And(s_filter.Eq(g => g.Id, groupId), condition),
                s_update.Combine(update, s_update.Set(g => g.UpdatedAt, UtcNow)),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.MatchedCount == 1;
        }
    }
}
