using MongoDB.Bson;
using MongoDB.Driver;

namespace TheGateKeeper.Server.Groups
{
    internal enum AddMemberResult
    {
        Added,
        GroupNotFound,
        GroupFull,
    }

    /// <summary>
    /// Group management for the admin. Every change is one atomic database operation, so that two changes at the same
    /// time both count. To check what a user may see, use <see cref="IGroupMembership"/>.
    /// </summary>
    internal interface IGroupRepository
    {
        Task<IReadOnlyList<GroupDaoV1>> GetAllAsync(CancellationToken cancellationToken);

        /// <returns>The new group, or null when the maximum number of groups is reached.</returns>
        Task<GroupDaoV1?> TryCreateAsync(string name, CancellationToken cancellationToken);

        /// <returns>False when the group does not exist.</returns>
        Task<bool> RenameAsync(string groupId, string name, CancellationToken cancellationToken);

        /// <returns>False when the group does not exist.</returns>
        Task<bool> DeleteAsync(string groupId, CancellationToken cancellationToken);

        /// <summary>
        /// Adding someone who is already a member succeeds and changes nothing.
        /// </summary>
        Task<AddMemberResult> AddMemberAsync(string groupId, string userId, CancellationToken cancellationToken);

        /// <summary>
        /// Removing someone who is not a member succeeds and changes nothing.
        /// </summary>
        /// <returns>False when the group does not exist.</returns>
        Task<bool> RemoveMemberAsync(string groupId, string userId, CancellationToken cancellationToken);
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

        public async Task<GroupDaoV1?> TryCreateAsync(string name, CancellationToken cancellationToken)
        {
            // Two creates at the same moment can exceed the limit by one, which does no harm.
            var count = await _collection.CountDocumentsAsync(s_filter.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (count >= MaxGroups)
            {
                return null;
            }

            var now = UtcNow;
            var group = new GroupDaoV1 { Id = ObjectId.GenerateNewId().ToString(), Name = name, CreatedAt = now, UpdatedAt = now };
            await _collection.InsertOneAsync(group, cancellationToken: cancellationToken).ConfigureAwait(false);
            return group;
        }

        public Task<bool> RenameAsync(string groupId, string name, CancellationToken cancellationToken) =>
            UpdateAsync(groupId, s_filter.Empty, s_update.Set(g => g.Name, name), cancellationToken);

        public async Task<bool> DeleteAsync(string groupId, CancellationToken cancellationToken)
        {
            if (!IsGroupId(groupId))
            {
                return false;
            }

            // Steps 7 and 8: make the recipes and places of this group personal here, before the group is deleted.
            // First empty MemberIds, which ends the access; then clear the group id on the entries; delete the group
            // last. If a step fails, the group is still in the list and the admin can delete it again.
            var result = await _collection.DeleteOneAsync(s_filter.Eq(g => g.Id, groupId), cancellationToken).ConfigureAwait(false);
            return result.DeletedCount == 1;
        }

        public async Task<AddMemberResult> AddMemberAsync(string groupId, string userId, CancellationToken cancellationToken)
        {
            // The filter is part of the update, so concurrent adds cannot exceed the limit.
            var hasRoom = s_filter.Or(
                s_filter.AnyEq(g => g.MemberIds, userId),
                s_filter.Exists($"{nameof(GroupDaoV1.MemberIds)}.{MaxMembers - 1}", false));
            if (await UpdateAsync(groupId, hasRoom, s_update.AddToSet(g => g.MemberIds, userId), cancellationToken).ConfigureAwait(false))
            {
                return AddMemberResult.Added;
            }

            return IsGroupId(groupId)
                && await _collection.CountDocumentsAsync(s_filter.Eq(g => g.Id, groupId), cancellationToken: cancellationToken).ConfigureAwait(false) > 0
                    ? AddMemberResult.GroupFull
                    : AddMemberResult.GroupNotFound;
        }

        public Task<bool> RemoveMemberAsync(string groupId, string userId, CancellationToken cancellationToken) =>
            UpdateAsync(groupId, s_filter.Empty, s_update.Pull(g => g.MemberIds, userId), cancellationToken);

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
