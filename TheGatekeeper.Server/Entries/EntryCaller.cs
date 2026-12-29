using System.Security.Claims;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.Groups;

namespace TheGateKeeper.Server.Entries
{
    /// <summary>
    /// Who is asking, with the groups they are in right now. It can only be read from a verified token, so an id from a
    /// request can never become the caller. Read it again for every request.
    /// </summary>
    internal sealed class EntryCaller
    {
        public string UserId { get; }
        public bool IsAdmin { get; }
        public IReadOnlyList<GroupDaoV1> Groups { get; }

        private EntryCaller(string userId, bool isAdmin, IReadOnlyList<GroupDaoV1> groups)
        {
            UserId = userId;
            IsAdmin = isAdmin;
            Groups = groups;
        }

        /// <returns>Null for a token without a user id.</returns>
        public static async Task<EntryCaller?> ReadAsync(ClaimsPrincipal user, IGroupMembership membership, CancellationToken cancellationToken)
        {
            var userId = user.Identity?.IsAuthenticated == true ? KeycloakClaims.GetSubject(user) : null;
            return string.IsNullOrWhiteSpace(userId)
                ? null
                : new EntryCaller(userId, KeycloakClaims.IsAdmin(user), await membership.GetGroupsAsync(user, cancellationToken).ConfigureAwait(false));
        }
    }
}
