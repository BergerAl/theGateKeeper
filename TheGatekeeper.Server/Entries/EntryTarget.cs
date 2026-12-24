using System.Security.Claims;
using TheGateKeeper.Server.Groups;

namespace TheGateKeeper.Server.Entries
{
    /// <summary>
    /// Where an entry is saved: personal, or in a group the caller is a member of. The id from a request can only get
    /// into the database through this check.
    /// </summary>
    internal sealed class EntryTarget
    {
        public string? GroupId { get; }

        private EntryTarget(string? groupId)
        {
            GroupId = groupId;
        }

        /// <returns>Null when the caller is not a member of the group, or when it does not exist.</returns>
        public static async Task<EntryTarget?> ReadAsync(ClaimsPrincipal user, IGroupMembership membership, string? groupId, CancellationToken cancellationToken)
        {
            if (groupId is null)
            {
                return new EntryTarget(null);
            }
            return await membership.FindGroupAsync(user, groupId, cancellationToken).ConfigureAwait(false) is { } group
                ? new EntryTarget(group.Id)
                : null;
        }
    }
}
