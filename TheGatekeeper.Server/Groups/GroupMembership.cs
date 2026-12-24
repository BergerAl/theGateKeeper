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

        /// <returns>False also for an unknown or malformed group id.</returns>
        Task<bool> IsMemberAsync(ClaimsPrincipal caller, string? groupId, CancellationToken cancellationToken);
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

        public async Task<bool> IsMemberAsync(ClaimsPrincipal caller, string? groupId, CancellationToken cancellationToken)
        {
            if (!GroupRepository.IsGroupId(groupId) || MembershipFilter(caller) is not { } filter)
            {
                return false;
            }

            var inGroup = Builders<GroupDaoV1>.Filter.And(Builders<GroupDaoV1>.Filter.Eq(g => g.Id, groupId), filter);
            return await _collection.CountDocumentsAsync(inGroup, cancellationToken: cancellationToken).ConfigureAwait(false) > 0;
        }

        /// <returns>Null when the caller has no verified identity, and so no groups.</returns>
        private static FilterDefinition<GroupDaoV1>? MembershipFilter(ClaimsPrincipal caller)
        {
            var userId = caller.Identity?.IsAuthenticated == true ? KeycloakClaims.GetSubject(caller) : null;
            return string.IsNullOrWhiteSpace(userId) ? null : Builders<GroupDaoV1>.Filter.AnyEq(g => g.MemberIds, userId);
        }
    }
}
