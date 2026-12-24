using System.Security.Claims;
using TheGateKeeper.Server;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.BackgroundWorker;
using TheGateKeeper.Server.Configuration;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.RiotsApiService;
using TheGateKeeper.Server.WheelService;
using TheGatekeeper.Contracts;
using NSubstitute;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Driver;

namespace TheGatekeeper.Server.Tests;

[TestClass]
public sealed class KeycloakClaimsTests
{
    private static ClaimsPrincipal Principal(params Claim[] claims) => new(new ClaimsIdentity(claims, "test"));

    [TestMethod]
    public void IsAdmin_WithRealmRoleAdmin_ReturnsTrue()
    {
        var user = Principal(new Claim("realm_access", """{"roles":["offline_access","Admin"]}""", "JSON"));

        Assert.IsTrue(KeycloakClaims.IsAdmin(user));
    }

    [TestMethod]
    public void IsAdmin_WithRealmManagementRealmAdmin_ReturnsTrue()
    {
        var user = Principal(new Claim("resource_access", """{"realm-management":{"roles":["realm-admin"]}}""", "JSON"));

        Assert.IsTrue(KeycloakClaims.IsAdmin(user));
    }

    [TestMethod]
    public void IsAdmin_WithRealmAdminOnOtherClient_ReturnsFalse()
    {
        var user = Principal(new Claim("resource_access", """{"account":{"roles":["realm-admin"]}}""", "JSON"));

        Assert.IsFalse(KeycloakClaims.IsAdmin(user));
    }

    [TestMethod]
    [DataRow("""{"roles":["admin"]}""")]
    [DataRow("""{"roles":"Admin"}""")]
    [DataRow("not json")]
    [DataRow("")]
    public void IsAdmin_WithoutValidAdminRole_ReturnsFalse(string realmAccess)
    {
        var user = Principal(new Claim("realm_access", realmAccess));

        Assert.IsFalse(KeycloakClaims.IsAdmin(user));
    }
}

[TestClass]
public sealed class ConnectionManagerTests
{
    [TestMethod]
    public void AddAndRemove_FromManyThreads_KeepsCountConsistent()
    {
        var manager = new TheGateKeeper.Server.ConnectionManager.ConnectionManager();
        var ids = Enumerable.Range(0, 5_000).Select(i => $"connection-{i}").ToArray();

        Parallel.ForEach(ids, manager.AddConnection);
        Assert.AreEqual(ids.Length, manager.GetConnectionCount());

        Parallel.ForEach(ids.Skip(1000), manager.RemoveConnection);
        Assert.AreEqual(1000, manager.GetConnectionCount());
    }
}

[TestClass]
public sealed class CommonMethodsTests
{
    [TestMethod]
    public void SortUsers_OrdersByTierThenDivisionThenLeaguePoints()
    {
        var users = new[]
        {
            new FrontEndInfoDtoV1 { name = "gold2", tier = "GOLD", rank = "II", leaguePoints = 90 },
            new FrontEndInfoDtoV1 { name = "unranked", tier = "UNRANKED", rank = "", leaguePoints = 0 },
            new FrontEndInfoDtoV1 { name = "gold1low", tier = "GOLD", rank = "I", leaguePoints = 10 },
            new FrontEndInfoDtoV1 { name = "gold1high", tier = "GOLD", rank = "I", leaguePoints = 70 },
            new FrontEndInfoDtoV1 { name = "diamond4", tier = "DIAMOND", rank = "IV", leaguePoints = 0 },
        };

        var names = users.SortUsers().Select(u => u.name).ToArray();

        CollectionAssert.AreEqual(new[] { "diamond4", "gold1high", "gold1low", "gold2", "unranked" }, names);
    }

    [TestMethod]
    public void PlayerToFrontEndInfoUnblocked_PlayerWithoutSoloQueue_ReportsUnranked()
    {
        var players = new List<PlayerDaoV1>
        {
            new()
            {
                UserName = "flexOnly",
                LeagueEntries = [new LeagueEntryDtoV1 { queueType = "RANKED_FLEX_SR", tier = "GOLD", rank = "I" }],
                Voting = new VotingDaoV1 { isBlocked = true, voteBlockedUntil = DateTime.UtcNow },
            },
        };

        var result = players.PlayerToFrontEndInfoUnblocked().Single();

        Assert.AreEqual("UNRANKED", result.tier);
        Assert.IsFalse(result.voting.isBlocked);
    }
}

[TestClass]
public sealed class WheelServiceTests
{
    private static WheelService CreateService() => new(
        Substitute.For<IMongoClient>(),
        Substitute.For<IWebPushNotificationService>(),
        NullLogger<WheelService>.Instance);

    [TestMethod]
    public void SetPendingSpin_LaterChangesToTheList_DoNotChangeTheSnapshot()
    {
        var service = CreateService();
        var options = new List<string> { "Stream", "Coach" };

        service.SetPendingSpin("bob", options);
        options.Add("Something new");

        CollectionAssert.AreEqual(new[] { "Stream", "Coach" }, service.GetPendingSpin()!.Options.ToArray());
    }

    [TestMethod]
    public void TryClaimPendingSpin_AfterWheelWasReopened_Fails()
    {
        var service = CreateService();
        service.SetPendingSpin("bob", ["Stream"]);
        var first = service.GetPendingSpin()!;
        service.SetPendingSpin("bob", ["Coach"]);

        Assert.IsFalse(service.TryClaimPendingSpin(first));
        Assert.IsNotNull(service.GetPendingSpin());
    }

    [TestMethod]
    public void TryClaimPendingSpin_ConcurrentClaims_OnlyOneSucceeds()
    {
        var service = CreateService();
        service.SetPendingSpin("bob", ["Stream"]);
        var pending = service.GetPendingSpin()!;

        var winners = Enumerable.Range(0, 64)
            .AsParallel()
            .Select(_ => service.TryClaimPendingSpin(pending))
            .Count(claimed => claimed);

        Assert.AreEqual(1, winners);
        Assert.IsNull(service.GetPendingSpin());
    }
}

[TestClass]
public sealed class UserVoteRepositoryTests
{
    [TestMethod]
    public void VotableFilter_MatchesRecordsWithoutIsBlocked()
    {
        var filter = TheGateKeeper.Server.UserVotes.UserVoteRepository.VotableFilter("bob", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var registry = MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry;

        var rendered = filter.Render(new RenderArgs<KeycloakUserVoteDaoV1>(registry.GetSerializer<KeycloakUserVoteDaoV1>(), registry)).ToString();

        // { IsBlocked: false } would skip records written without the field; { $ne: true } matches them.
        StringAssert.Contains(rendered, "\"IsBlocked\" : { \"$ne\" : true }");
        StringAssert.Contains(rendered, "\"Username\" : \"bob\"");
    }
}

[TestClass]
public sealed class ConfigValidationTests
{
    private static List<System.ComponentModel.DataAnnotations.ValidationResult> Validate(object config)
    {
        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            config, new System.ComponentModel.DataAnnotations.ValidationContext(config), results, validateAllProperties: true);
        return results;
    }

    [TestMethod]
    [DataRow("", "", "")]
    [DataRow("public", "private", "mailto:dev@example.com")]
    public void VapidConfig_AllOrNothing_IsValid(string publicKey, string privateKey, string subject)
    {
        var config = new TheGateKeeper.Server.Configuration.VapidConfig { PublicKey = publicKey, PrivateKey = privateKey, Subject = subject };

        Assert.AreEqual(0, Validate(config).Count);
    }

    [TestMethod]
    [DataRow("public", "", "")]
    [DataRow("public", "private", "")]
    [DataRow("", "", "mailto:dev@example.com")]
    public void VapidConfig_PartlySet_IsInvalid(string publicKey, string privateKey, string subject)
    {
        var config = new TheGateKeeper.Server.Configuration.VapidConfig { PublicKey = publicKey, PrivateKey = privateKey, Subject = subject };

        Assert.AreEqual(1, Validate(config).Count);
    }

    [TestMethod]
    public void MongoDbConfig_WithoutPassword_IsInvalid()
    {
        var config = new TheGateKeeper.Server.Configuration.MongoDbConfig { ConnectionString = "cluster.example.net", User = "user", Password = "" };

        Assert.AreEqual(1, Validate(config).Count);
    }
}

[TestClass]
public sealed class MatchWatcherServiceTests
{
    [TestMethod]
    public async Task ExecuteAsync_DatabaseUnreachableAtStart_LogsAndKeepsRunning()
    {
        var items = Substitute.For<IMongoCollection<ItemDaoV1>>();
        items.FindAsync<ItemDaoV1>(default(FilterDefinition<ItemDaoV1>)!, default, default)
            .ReturnsForAnyArgs(Task.FromException<IAsyncCursor<ItemDaoV1>>(new TimeoutException("No server available")));
        var client = Substitute.For<IMongoClient>();
        client.GetDatabase("gateKeeper").GetCollection<ItemDaoV1>("items").Returns(items);
        var logger = new ErrorSignalLogger();
        using var service = new MatchWatcherService(
            logger,
            client,
            Substitute.For<IHttpClientFactory>(),
            Substitute.For<IHubContext<EventHub>>(),
            new DtoMapper(),
            Substitute.For<IRiotApi>(),
            Options.Create(new DiscordConfig()));

        await service.StartAsync(CancellationToken.None);
        await Task.WhenAny(service.ExecuteTask!, logger.FirstError).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsFalse(service.ExecuteTask!.IsCompleted, "The watcher stopped after the first failure.");
        Assert.IsInstanceOfType<TimeoutException>(await logger.FirstError);
        await service.StopAsync(CancellationToken.None);
    }

    private sealed class ErrorSignalLogger : ILogger<MatchWatcherService>
    {
        private readonly TaskCompletionSource<Exception?> _firstError = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Exception?> FirstError => _firstError.Task;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
            {
                _firstError.TrySetResult(exception);
            }
        }
    }
}
