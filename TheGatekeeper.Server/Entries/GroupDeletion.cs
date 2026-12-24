using TheGateKeeper.Server.Groups;
using TheGateKeeper.Server.Logging;

namespace TheGateKeeper.Server.Entries
{
    /// <summary>
    /// Deletes groups without losing their entries. An entry that still names a deleted group would be invisible to
    /// everyone, so the three methods work together: the deletion marks the group and then releases its entries, a save
    /// that overlaps with it sees the mark or the missing group when it checks again afterwards, and the start of the app
    /// finishes what an error or a crash left behind.
    /// </summary>
    internal sealed class GroupDeletion(IGroupRepository groups, IEnumerable<IGroupEntries> collections, ILogger<GroupDeletion> logger)
    {
        /// <returns>False when the group does not exist.</returns>
        public async Task<bool> DeleteAsync(string groupId)
        {
            // Not cancelled when the admin closes the page. After a failure the group stays in the list, marked and
            // without members, until the admin deletes it again or the app starts again.
            if (!await groups.StartDeletionAsync(groupId, CancellationToken.None).ConfigureAwait(false))
            {
                return false;
            }
            await ReleaseAsync(groupId).ConfigureAwait(false);
            await groups.DeleteAsync(groupId, CancellationToken.None).ConfigureAwait(false);
            return true;
        }

        /// <summary>
        /// Runs after an entry was saved in a group (see <see cref="EntryAccess"/>).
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

        /// <summary>
        /// Finishes deletions that broke off and releases entries that name a group that no longer exists.
        /// </summary>
        public async Task FinishDeletionsAsync(CancellationToken cancellationToken)
        {
            foreach (var group in await groups.GetAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (group.IsBeingDeleted)
                {
                    await DeleteAsync(group.Id).ConfigureAwait(false);
                    logger.GroupDeletionFinished(group.Id);
                }
            }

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
