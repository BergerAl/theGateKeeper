using MongoDB.Bson;
using MongoDB.Driver;
using System.Collections.Concurrent;
using TheGateKeeper.Server.Entries;

namespace TheGateKeeper.Server.Feedback
{
    internal enum FeedbackChange
    {
        Done,
        NotFound,
        Outdated,
    }

    internal interface IFeedbackRepository
    {
        /// <summary>
        /// Stores a new report of this user.
        /// </summary>
        /// <returns>The report, or how long the user has to wait after <see cref="FeedbackRepository.MaxPerHour"/> reports.</returns>
        Task<(FeedbackDaoV1? Report, TimeSpan Wait)> CreateAsync(string creatorId, FeedbackDaoV1 content, CancellationToken cancellationToken);

        /// <param name="before">The id of the last report of the previous page.</param>
        /// <returns>One page of the reports of this user, the newest first.</returns>
        Task<(IReadOnlyList<FeedbackDaoV1> Reports, bool HasMore)> GetOwnAsync(string creatorId, string? before, CancellationToken cancellationToken);

        /// <summary>
        /// For the admin only. Null for type or status means all.
        /// </summary>
        Task<(IReadOnlyList<FeedbackDaoV1> Reports, bool HasMore)> GetAllAsync(string? type, string? status, string? before, CancellationToken cancellationToken);

        /// <summary>
        /// For the admin only. Changes a report only when it still has the version the change is based on.
        /// </summary>
        /// <returns>The report as stored, also when the change is outdated, and whether the sender still has to be told about
        /// the answer. This is true only once per answer, also when the same change is sent again after a failure.</returns>
        Task<(FeedbackChange Change, FeedbackDaoV1? Report, bool MustAnnounce)> DecideAsync(string id, long version, string status, string answer, CancellationToken cancellationToken);

        /// <summary>
        /// For the admin only.
        /// </summary>
        /// <returns>False when the report does not exist.</returns>
        Task<bool> DeleteAsync(string id, CancellationToken cancellationToken);
    }

    internal sealed class FeedbackRepository(IMongoClient mongoClient, TimeProvider timeProvider) : IFeedbackRepository
    {
        public const int MaxPerHour = 10;

        private static readonly FilterDefinitionBuilder<FeedbackDaoV1> s_filter = Builders<FeedbackDaoV1>.Filter;

        private readonly IMongoCollection<FeedbackDaoV1> _collection = mongoClient
            .GetDatabase("gateKeeper")
            .GetCollection<FeedbackDaoV1>(FeedbackDaoV1.CollectionName);

        /// <summary>
        /// One per user who sent something, so there are at most as many as accounts.
        /// </summary>
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _senders = new(StringComparer.Ordinal);

        private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

        public async Task<(FeedbackDaoV1? Report, TimeSpan Wait)> CreateAsync(string creatorId, FeedbackDaoV1 content, CancellationToken cancellationToken)
        {
            // The stored reports are counted, so a restart changes nothing. Reports of one user are stored one after the
            // other, so parallel requests cannot pass the limit. This needs a single backend, which the app has.
            var sender = _senders.GetOrAdd(creatorId, _ => new SemaphoreSlim(1));
            await sender.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var now = UtcNow;
                var recent = await _collection
                    .Find(s_filter.And(s_filter.Eq(r => r.CreatorId, creatorId), s_filter.Gt(r => r.CreatedAt, now.AddHours(-1))))
                    .SortByDescending(r => r.CreatedAt)
                    .Limit(MaxPerHour)
                    .Project<FeedbackDaoV1>(Builders<FeedbackDaoV1>.Projection.Include(r => r.CreatedAt))
                    .ToListAsync(cancellationToken).ConfigureAwait(false);
                if (recent.Count >= MaxPerHour)
                {
                    return (null, recent[^1].CreatedAt.AddHours(1) - now);
                }

                content.Id = ObjectId.GenerateNewId().ToString();
                content.CreatorId = creatorId;
                content.CreatedAt = content.UpdatedAt = now;
                // Not cancelled when the sender leaves: it could be stored all the same, without a message to the admin.
                await _collection.InsertOneAsync(content, cancellationToken: CancellationToken.None).ConfigureAwait(false);
                return (content, default);
            }
            finally
            {
                sender.Release();
            }
        }

        public Task<(IReadOnlyList<FeedbackDaoV1> Reports, bool HasMore)> GetOwnAsync(string creatorId, string? before, CancellationToken cancellationToken) =>
            GetPageAsync(s_filter.Eq(r => r.CreatorId, creatorId), before, cancellationToken);

        public Task<(IReadOnlyList<FeedbackDaoV1> Reports, bool HasMore)> GetAllAsync(string? type, string? status, string? before, CancellationToken cancellationToken) =>
            GetPageAsync(
                s_filter.And(
                    type is null ? s_filter.Empty : s_filter.Eq(r => r.Type, type),
                    status is null ? s_filter.Empty : s_filter.Eq(r => r.Status, status)),
                before,
                cancellationToken);

        private async Task<(IReadOnlyList<FeedbackDaoV1> Reports, bool HasMore)> GetPageAsync(FilterDefinition<FeedbackDaoV1> filter, string? before, CancellationToken cancellationToken)
        {
            if (before is not null)
            {
                // The driver would throw on a malformed id.
                if (!EntryAccess.IsId(before))
                {
                    return ([], false);
                }
                filter = s_filter.And(filter, s_filter.Lt(r => r.Id, before));
            }

            var found = await _collection.Find(filter)
                .SortByDescending(r => r.Id)
                .Limit(EntrySearch.PageSize + 1)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return (found.Take(EntrySearch.PageSize).ToList(), found.Count > EntrySearch.PageSize);
        }

        public async Task<(FeedbackChange Change, FeedbackDaoV1? Report, bool MustAnnounce)> DecideAsync(string id, long version, string status, string answer, CancellationToken cancellationToken)
        {
            if (!EntryAccess.IsId(id))
            {
                return (FeedbackChange.NotFound, null, false);
            }

            var before = await FindAsync(id, cancellationToken).ConfigureAwait(false);
            if (before?.Version == version)
            {
                var update = Builders<FeedbackDaoV1>.Update.Set(r => r.Status, status).Set(r => r.Answer, answer).Set(r => r.UpdatedAt, UtcNow).Inc(r => r.Version, 1);
                if (answer != before.Answer)
                {
                    update = update.Set(r => r.IsAnswerUnannounced, answer.Length > 0);
                }
                // Not cancelled when the admin leaves, for the same reason as a new report.
                var changed = await _collection.FindOneAndUpdateAsync(
                    s_filter.And(s_filter.Eq(r => r.Id, id), s_filter.Eq(r => r.Version, version)),
                    update,
                    new FindOneAndUpdateOptions<FeedbackDaoV1> { ReturnDocument = ReturnDocument.After },
                    CancellationToken.None).ConfigureAwait(false);
                if (changed is not null)
                {
                    return (FeedbackChange.Done, changed, await TakeAnnouncementAsync(changed).ConfigureAwait(false));
                }
                before = await FindAsync(id, cancellationToken).ConfigureAwait(false);
            }

            return before switch
            {
                null => (FeedbackChange.NotFound, null, false),
                // Sent again after a lost answer.
                _ when before.Status == status && before.Answer == answer => (FeedbackChange.Done, before, await TakeAnnouncementAsync(before).ConfigureAwait(false)),
                _ => (FeedbackChange.Outdated, before, false),
            };
        }

        /// <returns>True for exactly one caller per answer.</returns>
        private async Task<bool> TakeAnnouncementAsync(FeedbackDaoV1 report)
        {
            if (!report.IsAnswerUnannounced)
            {
                return false;
            }

            var result = await _collection.UpdateOneAsync(
                s_filter.And(s_filter.Eq(r => r.Id, report.Id), s_filter.Eq(r => r.IsAnswerUnannounced, true)),
                Builders<FeedbackDaoV1>.Update.Set(r => r.IsAnswerUnannounced, false),
                cancellationToken: CancellationToken.None).ConfigureAwait(false);
            return result.MatchedCount == 1;
        }

        private async Task<FeedbackDaoV1?> FindAsync(string id, CancellationToken cancellationToken) =>
            await _collection.Find(s_filter.Eq(r => r.Id, id)).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken)
        {
            if (!EntryAccess.IsId(id))
            {
                return false;
            }

            var result = await _collection.DeleteOneAsync(s_filter.Eq(r => r.Id, id), cancellationToken).ConfigureAwait(false);
            return result.DeletedCount == 1;
        }
    }
}
