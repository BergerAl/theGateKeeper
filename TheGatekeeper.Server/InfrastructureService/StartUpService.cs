using MongoDB.Driver;
using TheGatekeeper.Contracts;
using TheGateKeeper.Server.UserVotes;

namespace TheGateKeeper.Server.InfrastructureService
{
    /// <summary>
    /// Creates the collections, indexes and seed documents the app expects. Every step is idempotent.
    /// </summary>
    public class StartUpService : IHostedService
    {
        private const int NamespaceExistsErrorCode = 48;
        private readonly ILogger<StartUpService> _logger;
        private readonly IMongoDatabase _database;

        public StartUpService(IMongoClient mongoClient, ILogger<StartUpService> logger)
        {
            _database = mongoClient.GetDatabase("gateKeeper");
            _logger = logger;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("Starting startup task...");
            try
            {
                await CreateCollectionsAsync(cancellationToken).ConfigureAwait(false);
                await CreateIndexesAsync(cancellationToken).ConfigureAwait(false);
                await SeedDocumentsAsync(cancellationToken).ConfigureAwait(false);
                _logger.LogInformation("Startup task completed successfully");
            }
            catch (Exception ex)
            {
                // Keep the app running so the health endpoint can report the database problem.
                _logger.LogError(ex, "Startup task failed");
            }
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        private async Task CreateCollectionsAsync(CancellationToken cancellationToken)
        {
            foreach (var name in new[] { "players", "standings", "ranktimeline" })
            {
                try
                {
                    await _database.CreateCollectionAsync(name, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                catch (MongoCommandException ex) when (ex.Code == NamespaceExistsErrorCode)
                {
                    // The collection already exists.
                }
            }
        }

        private async Task CreateIndexesAsync(CancellationToken cancellationToken)
        {
            var votes = _database.GetCollection<KeycloakUserVoteDaoV1>(UserVoteRepository.CollectionName);
            var model = new CreateIndexModel<KeycloakUserVoteDaoV1>(
                Builders<KeycloakUserVoteDaoV1>.IndexKeys.Ascending(v => v.Username),
                new CreateIndexOptions { Unique = true, Name = "username_unique" });
            try
            {
                await votes.Indexes.CreateOneAsync(model, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (MongoCommandException ex)
            {
                // Fails when duplicate usernames already exist; voting still works, but remove the duplicates.
                _logger.LogError(ex, "Could not create the unique index on {Collection}.Username. Remove duplicate usernames.", UserVoteRepository.CollectionName);
            }
        }

        private async Task SeedDocumentsAsync(CancellationToken cancellationToken)
        {
            var collection = _database.GetCollection<StoredStandingsDaoV1>("standings");
            var filter = Builders<StoredStandingsDaoV1>.Filter.Eq("_id", "standingstable");
            if (!await collection.Find(filter).AnyAsync(cancellationToken).ConfigureAwait(false))
            {
                await collection.InsertOneAsync(new StoredStandingsDaoV1() { Id = "standingstable", Standings = [] }, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            var appConfigCollection = _database.GetCollection<AppConfigurationDaoV1>("appConfiguration");
            if (!await appConfigCollection.Find(_ => true).AnyAsync(cancellationToken).ConfigureAwait(false))
            {
                await appConfigCollection.InsertOneAsync(new AppConfigurationDaoV1() { DisplayedView = DisplayedView.DefaultPage, VotingDisabled = false }, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            var gateKeeperCollection = _database.GetCollection<GateKeeperInformationDaoV1>("gateKeeperInfo");
            if (!await gateKeeperCollection.Find(_ => true).AnyAsync(cancellationToken).ConfigureAwait(false))
            {
                await gateKeeperCollection.InsertOneAsync(new GateKeeperInformationDaoV1() { Name = "", GameId = 0 }, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
