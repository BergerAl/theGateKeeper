using MongoDB.Bson;
using MongoDB.Driver;
using TheGateKeeper.Server.AppControl;
using TheGateKeeper.Server.Logging;
using TheGatekeeper.Contracts;

namespace TheGateKeeper.Server.VotingService
{
    internal sealed class VotingService : IVotingService
    {
        private static readonly TimeSpan VoteCooldown = TimeSpan.FromSeconds(30);
        private readonly ILogger<VotingService> _logger;
        private readonly IMongoCollection<PlayerDaoV1> _collection;
        private readonly IAppControl _appControl;
        private readonly TimeProvider _timeProvider;

        public VotingService(IMongoClient mongoClient, ILogger<VotingService> logger, IAppControl appControl, TimeProvider timeProvider)
        {
            var database = mongoClient.GetDatabase("gateKeeper");
            _collection = database.GetCollection<PlayerDaoV1>("players");
            _appControl = appControl;
            _logger = logger;
            _timeProvider = timeProvider;
        }

        public async Task<IEnumerable<VoteStandingsDtoV1>> GetVoteStandings()
        {
            try
            {
                var pipeline = new BsonDocument[] {
                    new BsonDocument("$project", new BsonDocument
                    {
                        { "_id", 0 },
                        { "PlayerName", "$UserName" },
                        { "Votes", "$Voting.countAmount" }
                    })
                };
                var result = await _collection.Aggregate<VoteStandingsDtoV1>(pipeline).ToListAsync().ConfigureAwait(false);
                return result.OrderByDescending(x => x.Votes);
            }
            catch (Exception e)
            {
                _logger.VoteStandingsFailed(e);
                return [];
            }
        }

        public async Task<VotingCallResultDtoV1> VoteForUser(string userName)
        {
#if !DEBUG
            var config = await _appControl.GetConfigurationAsync().ConfigureAwait(false);
            if (config is null || config.VotingDisabled)
            {
                return new VotingCallResultDtoV1() { Success = false, ErrorMessage = "Voting is currently disabled!" };
            }
#endif
            var now = _timeProvider.GetUtcNow().UtcDateTime;

            // Check and count in one atomic update, so two quick votes cannot both pass the block.
            var filter = Builders<PlayerDaoV1>.Filter.And(
                Builders<PlayerDaoV1>.Filter.Eq(doc => doc.UserName, userName),
                Builders<PlayerDaoV1>.Filter.Eq(doc => doc.Voting.isBlocked, false));
            var update = Builders<PlayerDaoV1>.Update
                .Inc(doc => doc.Voting.countAmount, 1)
                .Set(doc => doc.Voting.isBlocked, true)
                .Set(doc => doc.Voting.voteBlockedUntil, now.Add(VoteCooldown));

            var result = await _collection.UpdateOneAsync(filter, update).ConfigureAwait(false);
            if (result.ModifiedCount == 1)
            {
                return new VotingCallResultDtoV1() { Success = true };
            }

            var exists = await _collection.Find(doc => doc.UserName == userName).AnyAsync().ConfigureAwait(false);
            return new VotingCallResultDtoV1()
            {
                Success = false,
                ErrorMessage = exists
                    ? $"Voting user {userName} wasn't available, because he is still blocked"
                    : $"Player {userName} does not exist"
            };
        }
    }
}
