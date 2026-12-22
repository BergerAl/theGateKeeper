using MongoDB.Driver;
using TheGatekeeper.Contracts;

namespace TheGateKeeper.Server.RiotsApiService
{
    public class RiotApi : IRiotApi
    {
        private readonly ILogger _logger;
        private readonly IMongoCollection<PlayerDaoV1> _collection;
        private readonly IMongoCollection<RankTimeLineEntryDaoV1> _rankTimeLineCollection;
        private readonly string _apiKey;
        private readonly DtoMapper _mapper;

        public RiotApi(IMongoClient mongoClient, ILogger<RiotApi> logger, IConfiguration configuration, DtoMapper mapper) {
            var database = mongoClient.GetDatabase("gateKeeper");
            _collection = database.GetCollection<PlayerDaoV1>("players");
            _rankTimeLineCollection = database.GetCollection<RankTimeLineEntryDaoV1>("ranktimeline");
            // The key is read once at startup. To rotate it, replace the api_key secret and restart the container.
            _apiKey = SecretsHelper.GetSecret(configuration, "api_key").Trim();
            _logger = logger;
            _mapper = mapper;
        }

        public async Task<IEnumerable<FrontEndInfoDtoV1>> GetAllRanks()
        {
            try
            {
                var players = await _collection.Find(_ => true).ToListAsync();
                return players.PlayerToFrontEndInfo(_mapper, _logger).SortUsers();
            }
            catch (Exception e)
            {
                _logger.LogError($"Error during fetching of users. Exception {e}");
                return [new FrontEndInfoDtoV1()];
            }
        }

        public string GetCurrentApiKey()
        {
            return _apiKey;
        }

        public async Task<RankTimeLineEntryDaoV1> GetHistory(string userName)
        {
            try
            {
                var filter = Builders<RankTimeLineEntryDaoV1>.Filter.Eq(x => x.UserName, userName);
                var asyncCursor = await _rankTimeLineCollection.FindAsync(filter);
                return await asyncCursor.FirstAsync();
            }
            catch (Exception)
            {
                _logger.LogWarning($"No history found for user {userName}");
                return new RankTimeLineEntryDaoV1();

            }
        }
    }
}
