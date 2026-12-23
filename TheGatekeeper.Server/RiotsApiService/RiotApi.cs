using MongoDB.Driver;
using TheGateKeeper.Server.Logging;
using TheGatekeeper.Contracts;

namespace TheGateKeeper.Server.RiotsApiService
{
    internal sealed class RiotApi : IRiotApi
    {
        private readonly ILogger _logger;
        private readonly IMongoCollection<PlayerDaoV1> _collection;
        private readonly IMongoCollection<RankTimeLineEntryDaoV1> _rankTimeLineCollection;
        private readonly DtoMapper _mapper;

        public RiotApi(IMongoClient mongoClient, ILogger<RiotApi> logger, DtoMapper mapper) {
            var database = mongoClient.GetDatabase("gateKeeper");
            _collection = database.GetCollection<PlayerDaoV1>("players");
            _rankTimeLineCollection = database.GetCollection<RankTimeLineEntryDaoV1>("ranktimeline");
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
                _logger.RanksReadFailed(e);
                return [new FrontEndInfoDtoV1()];
            }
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
                _logger.NoHistoryFound(userName);
                return new RankTimeLineEntryDaoV1();

            }
        }
    }
}
