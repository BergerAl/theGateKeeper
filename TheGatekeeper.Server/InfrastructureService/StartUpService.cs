using MongoDB.Driver;
using TheGatekeeper.Contracts;
using TheGateKeeper.Server.Entries;
using TheGateKeeper.Server.Feedback;
using TheGateKeeper.Server.Groups;
using TheGateKeeper.Server.Logging;
using TheGateKeeper.Server.Places;
using TheGateKeeper.Server.Recipes;
using TheGateKeeper.Server.UserVotes;

namespace TheGateKeeper.Server.InfrastructureService
{
    /// <summary>
    /// Creates the collections, indexes and seed documents the app expects. Every step is idempotent.
    /// </summary>
    internal sealed class StartUpService : IHostedService
    {
        private const int NamespaceExistsErrorCode = 48;
        private readonly ILogger<StartUpService> _logger;
        private readonly IMongoDatabase _database;
        private readonly GroupDeletion _groupDeletion;

        public StartUpService(IMongoClient mongoClient, GroupDeletion groupDeletion, ILogger<StartUpService> logger)
        {
            _database = mongoClient.GetDatabase("gateKeeper");
            _groupDeletion = groupDeletion;
            _logger = logger;
        }

        /// <summary>
        /// The parts run side by side: a failure in one does not stop the others, and an unreachable database delays the
        /// start only once.
        /// </summary>
        public Task StartAsync(CancellationToken cancellationToken) => Task.WhenAll(
            PrepareGateKeeperAsync(cancellationToken),
            CreateIndexAsync(GroupDaoV1.CollectionName, Builders<GroupDaoV1>.IndexKeys.Ascending(g => g.MemberIds), new CreateIndexOptions { Name = "memberIds" }, cancellationToken),
            CreateIndexAsync(GroupDaoV1.CollectionName, Builders<GroupDaoV1>.IndexKeys.Ascending(g => g.Name), new CreateIndexOptions
            {
                Name = "name_unique",
                Unique = true,
                // Ignores upper and lower case.
                Collation = new Collation("en", strength: CollationStrength.Secondary),
            }, cancellationToken),
            CreateIndexAsync(RecipeDaoV1.CollectionName, Builders<RecipeDaoV1>.IndexKeys.Ascending(r => r.CreatorId).Ascending(r => r.GroupId).Descending(r => r.Id),
                new CreateIndexOptions { Name = "creatorId_groupId" }, cancellationToken),
            CreateIndexAsync(RecipeDaoV1.CollectionName, Builders<RecipeDaoV1>.IndexKeys.Ascending(r => r.GroupId).Descending(r => r.Id),
                new CreateIndexOptions { Name = "groupId" }, cancellationToken),
            CreateIndexAsync(PlaceDaoV1.CollectionName, Builders<PlaceDaoV1>.IndexKeys.Ascending(p => p.CreatorId).Ascending(p => p.GroupId).Descending(p => p.Id),
                new CreateIndexOptions { Name = "creatorId_groupId" }, cancellationToken),
            CreateIndexAsync(PlaceDaoV1.CollectionName, Builders<PlaceDaoV1>.IndexKeys.Ascending(p => p.GroupId).Descending(p => p.Id),
                new CreateIndexOptions { Name = "groupId" }, cancellationToken),
            CreateIndexAsync(FeedbackDaoV1.CollectionName, Builders<FeedbackDaoV1>.IndexKeys.Ascending(r => r.CreatorId).Descending(r => r.Id),
                new CreateIndexOptions { Name = "creatorId" }, cancellationToken),
            FinishGroupDeletionsAsync(cancellationToken));

        private async Task PrepareGateKeeperAsync(CancellationToken cancellationToken)
        {
            _logger.StartupStarted();
            try
            {
                await CreateCollectionsAsync(cancellationToken).ConfigureAwait(false);
                await CreateIndexesAsync(cancellationToken).ConfigureAwait(false);
                await SeedDocumentsAsync(cancellationToken).ConfigureAwait(false);
                _logger.StartupCompleted();
            }
            catch (Exception ex)
            {
                // Keep the app running so the health endpoint can report the database problem.
                _logger.StartupFailed(ex);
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
                _logger.UniqueIndexFailed(UserVoteRepository.CollectionName, ex);
            }
        }

        private async Task CreateIndexAsync<T>(string collection, IndexKeysDefinition<T> keys, CreateIndexOptions options, CancellationToken cancellationToken)
        {
            try
            {
                var model = new CreateIndexModel<T>(keys, options);
                await _database.GetCollection<T>(collection)
                    .Indexes.CreateOneAsync(model, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Everything still works, but slower, and two groups can get the same name without name_unique.
                _logger.IndexFailed(options.Name, collection, ex);
            }
        }

        private async Task FinishGroupDeletionsAsync(CancellationToken cancellationToken)
        {
            try
            {
                await _groupDeletion.FinishDeletionsAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.FinishingGroupDeletionsFailed(ex);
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
