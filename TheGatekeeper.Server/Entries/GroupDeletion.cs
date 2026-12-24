using TheGateKeeper.Server.Groups;
using TheGateKeeper.Server.Logging;

namespace TheGateKeeper.Server.Entries
{
    /// <summary>
    /// A collection whose entries can belong to a group.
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

    /// <summary>
    /// Deletes groups without losing their entries. An entry that still names a deleted group would be invisible to
    /// everyone, so the three methods work together: the deletion releases the entries, a save that overlaps with it
    /// checks its group again afterwards, and the start of the app repairs what a crash left behind.
    /// </summary>
    internal sealed class GroupDeletion(IGroupRepository groups, IEnumerable<IGroupEntries> collections, ILogger<GroupDeletion> logger)
    {
        /// <returns>False when the group does not exist.</returns>
        public async Task<bool> DeleteAsync(string groupId)
        {
            // Not cancelled when the admin closes the page. Up to the deletion a failure leaves the group, without
            // members, in the list, and the admin can delete it again.
            if (!await groups.StartDeletionAsync(groupId, CancellationToken.None).ConfigureAwait(false))
            {
                return false;
            }
            await ReleaseAsync(groupId).ConfigureAwait(false);
            await groups.DeleteAsync(groupId, CancellationToken.None).ConfigureAwait(false);

            try
            {
                // For a save that had passed its membership check before the members were removed.
                await ReleaseAsync(groupId).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.ReleasingEntriesFailed(groupId, ex);
            }
            return true;
        }

        /// <summary>
        /// Call it after an entry was saved in a group.
        /// </summary>
        /// <returns>True when the group is gone and its entries are personal now.</returns>
        public async Task<bool> ReleaseIfGroupIsGoneAsync(string groupId)
        {
            if (!await groups.IsGoneAsync(groupId, CancellationToken.None).ConfigureAwait(false))
            {
                return false;
            }
            await ReleaseAsync(groupId).ConfigureAwait(false);
            return true;
        }

        public async Task ReleaseEntriesOfDeletedGroupsAsync(CancellationToken cancellationToken)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var collection in collections)
            {
                used.UnionWith(await collection.GetUsedGroupIdsAsync(cancellationToken).ConfigureAwait(false));
            }

            // Read after the entries: a group created in the meantime is not mistaken for a deleted one.
            var existing = await groups.GetAllAsync(cancellationToken).ConfigureAwait(false);
            foreach (var groupId in used.Except(existing.Select(g => g.Id), StringComparer.Ordinal))
            {
                await ReleaseAsync(groupId).ConfigureAwait(false);
                logger.EntriesOfDeletedGroupReleased(groupId);
            }
        }

        private async Task ReleaseAsync(string groupId)
        {
            foreach (var collection in collections)
            {
                await collection.ReleaseAsync(groupId, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}
