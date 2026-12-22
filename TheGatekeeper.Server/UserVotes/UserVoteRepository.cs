using MongoDB.Driver;

namespace TheGateKeeper.Server.UserVotes
{
    internal interface IUserVoteRepository
    {
        Task<IReadOnlyList<KeycloakUserVoteDaoV1>> GetAllAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Counts one vote for the target unless voting for the target is still blocked.
        /// The check and the increment are one atomic database operation.
        /// </summary>
        /// <returns>True when the vote was counted, false when the target is still blocked.</returns>
        Task<bool> TryVoteAsync(string target, TimeSpan cooldown, DateTime utcNow, CancellationToken cancellationToken);

        Task IncrementVotesCastAsync(string voter, CancellationToken cancellationToken);

        Task ResetAsync(CancellationToken cancellationToken);
    }

    internal sealed class UserVoteRepository(IMongoClient mongoClient) : IUserVoteRepository
    {
        public const string CollectionName = "keycloakUserVotes";

        private readonly IMongoCollection<KeycloakUserVoteDaoV1> _collection = mongoClient
            .GetDatabase("gateKeeper")
            .GetCollection<KeycloakUserVoteDaoV1>(CollectionName);

        public async Task<IReadOnlyList<KeycloakUserVoteDaoV1>> GetAllAsync(CancellationToken cancellationToken)
        {
            return await _collection.Find(_ => true).ToListAsync(cancellationToken).ConfigureAwait(false);
        }

        public async Task<bool> TryVoteAsync(string target, TimeSpan cooldown, DateTime utcNow, CancellationToken cancellationToken)
        {
            await EnsureDocumentAsync(target, cancellationToken).ConfigureAwait(false);

            var filter = VotableFilter(target, utcNow);

            var update = Builders<KeycloakUserVoteDaoV1>.Update
                .Inc(d => d.VoteCount, 1)
                .Set(d => d.IsBlocked, true)
                .Set(d => d.VoteBlockedUntil, utcNow.Add(cooldown));

            var result = await _collection.UpdateOneAsync(filter, update, cancellationToken: cancellationToken).ConfigureAwait(false);
            return result.ModifiedCount == 1;
        }

        public async Task IncrementVotesCastAsync(string voter, CancellationToken cancellationToken)
        {
            var filter = Builders<KeycloakUserVoteDaoV1>.Filter.Eq(d => d.Username, voter);
            // A voter can get a record before anyone voted for them; give it every field a vote needs.
            var update = Builders<KeycloakUserVoteDaoV1>.Update
                .Inc(d => d.VotesCast, 1)
                .SetOnInsert(d => d.Username, voter)
                .SetOnInsert(d => d.IsBlocked, false)
                .SetOnInsert(d => d.VoteBlockedUntil, DateTime.MinValue);
            await _collection.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true }, cancellationToken).ConfigureAwait(false);
        }

        public async Task ResetAsync(CancellationToken cancellationToken)
        {
            var update = Builders<KeycloakUserVoteDaoV1>.Update
                .Set(d => d.VoteCount, 0)
                .Set(d => d.VotesCast, 0)
                .Set(d => d.IsBlocked, false);
            await _collection.UpdateManyAsync(_ => true, update, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Matches the target while it can receive a vote. Uses "not true" rather than "false" because a missing
        /// IsBlocked field never equals false in MongoDB, and records written by older versions may lack it.
        /// </summary>
        internal static FilterDefinition<KeycloakUserVoteDaoV1> VotableFilter(string target, DateTime utcNow) =>
            Builders<KeycloakUserVoteDaoV1>.Filter.And(
                Builders<KeycloakUserVoteDaoV1>.Filter.Eq(d => d.Username, target),
                Builders<KeycloakUserVoteDaoV1>.Filter.Or(
                    Builders<KeycloakUserVoteDaoV1>.Filter.Ne(d => d.IsBlocked, true),
                    Builders<KeycloakUserVoteDaoV1>.Filter.Lte(d => d.VoteBlockedUntil, utcNow)));

        private Task EnsureDocumentAsync(string username, CancellationToken cancellationToken)
        {
            // The unique index on Username (created at startup) keeps concurrent upserts from creating duplicates.
            var filter = Builders<KeycloakUserVoteDaoV1>.Filter.Eq(d => d.Username, username);
            var update = Builders<KeycloakUserVoteDaoV1>.Update
                .SetOnInsert(d => d.Username, username)
                .SetOnInsert(d => d.IsBlocked, false)
                .SetOnInsert(d => d.VoteBlockedUntil, DateTime.MinValue);
            return _collection.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true }, cancellationToken);
        }
    }
}
