using MongoDB.Driver;
using System.Security.Claims;
using TheGateKeeper.Server.Authorization;

namespace TheGateKeeper.Server.Groups
{
    /// <summary>
    /// Answers which groups the caller is in. Reads the database every time, so a removed member loses access with the
    /// next request. It takes the caller from the verified token and has no method that accepts a user id, because an
    /// id from a request body proves nothing. The admin is a member only of groups that list them.
    /// </summary>
    internal interface IGroupMembership
    {
        Task<IReadOnlyList<GroupDaoV1>> GetGroupsAsync(ClaimsPrincipal caller, CancellationToken cancellationToken);

        /// <returns>
        /// The group when the caller is a member, otherwise null, also for an unknown or malformed id. Store the id of
        /// the returned group, not the one from the request: the same id can be written in upper or lower case.
        /// </returns>
        Task<GroupDaoV1?> FindGroupAsync(ClaimsPrincipal caller, string? groupId, CancellationToken cancellationToken);
    }

    internal sealed class GroupMembership(IMongoClient mongoClient) : IGroupMembership
    {
        private readonly IMongoCollection<GroupDaoV1> _collection = mongoClient
            .GetDatabase("gateKeeper")
            .GetCollection<GroupDaoV1>(GroupDaoV1.CollectionName);

        public async Task<IReadOnlyList<GroupDaoV1>> GetGroupsAsync(ClaimsPrincipal caller, CancellationToken cancellationToken)
        {
            return MembershipFilter(caller) is { } filter
                ? await _collection.Find(filter).ToListAsync(cancellationToken).ConfigureAwait(false)
                : [];
        }

        public async Task<GroupDaoV1?> FindGroupAsync(ClaimsPrincipal caller, string? groupId, CancellationToken cancellationToken)
        {
            if (!GroupRepository.IsGroupId(groupId) || MembershipFilter(caller) is not { } filter)
            {
                return null;
            }

            var inGroup = Builders<GroupDaoV1>.Filter.And(Builders<GroupDaoV1>.Filter.Eq(g => g.Id, groupId), filter);
            return await _collection.Find(inGroup).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <returns>Null when the caller has no verified identity, and so no groups.</returns>
        private static FilterDefinition<GroupDaoV1>? MembershipFilter(ClaimsPrincipal caller)
        {
            var userId = caller.Identity?.IsAuthenticated == true ? KeycloakClaims.GetSubject(caller) : null;
            return string.IsNullOrWhiteSpace(userId) ? null : Builders<GroupDaoV1>.Filter.AnyEq(g => g.MemberIds, userId);
        }
    }
}
