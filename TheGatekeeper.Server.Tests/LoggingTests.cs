using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;
using NSubstitute;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using TheGateKeeper.Server;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.BackgroundWorker;
using TheGateKeeper.Server.Configuration;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.Logging;
using TheGateKeeper.Server.RiotsApiService;
using TheGatekeeper.Contracts;
using WebPush;

namespace TheGatekeeper.Server.Tests;

/// <summary>
/// The logger of the app with the production settings and dummy secrets. Collects what would reach the console.
/// </summary>
internal sealed class CapturedLog : ILogEventSink, IDisposable
{
    public const string RiotKey = "RGAPI-dummy-riot-key";
    public const string MongoHost = "cluster0.dummy1.example.net";
    public const string MongoPassword = "dummy/Mongo@Passw0rd";
    public const string WebhookToken = "dummyWebhookToken";
    public const string Webhook = $"https://discord.invalid/api/webhooks/1234/{WebhookToken}";
    public const string ClientSecret = "dummyClientSecret";
    public const string AccessToken = "eyJhbGciOiJub25lIn0.eyJzdWIiOiJkdW1teSJ9.c2lnbmF0dXJl";

    public static readonly VapidDetails Vapid = VapidHelper.GenerateVapidKeys();

    private static readonly string[] s_secrets =
        [RiotKey, MongoHost, MongoPassword, Uri.EscapeDataString(MongoPassword), WebhookToken, ClientSecret, AccessToken, Vapid.PrivateKey];

    private readonly MessageTemplateTextFormatter _formatter = new("[{Level:u3}] {Message:lj} {Properties}{NewLine}{Exception}");
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public ServiceProvider Services { get; }

    /// <param name="level">Replaces the default level of the production settings.</param>
    /// <param name="respond">Answers all requests of the HTTP clients.</param>
    /// <param name="keepLibraryLevels">False applies the level to the limited libraries as well.</param>
    public CapturedLog(LogEventLevel? level = null, Func<HttpRequestMessage, Task<HttpResponseMessage>>? respond = null, TimeProvider? timeProvider = null, bool keepLibraryLevels = false)
    {
        var values = new Dictionary<string, string?>
        {
            ["Riot:ApiKey"] = RiotKey,
            ["MongoDBSettings:ConnectionString"] = $"{MongoHost}/?retryWrites=true",
            ["MongoDBSettings:User"] = "TheGateKeeper",
            ["MongoDBSettings:Password"] = MongoPassword,
            ["Discord:Webhook"] = Webhook,
            ["KeycloakAdmin:ClientSecret"] = ClientSecret,
            ["Vapid:PublicKey"] = Vapid.PublicKey,
            ["Vapid:PrivateKey"] = Vapid.PrivateKey,
            ["Vapid:Subject"] = "mailto:dummy@example.net",
        };
        if (level is not null)
        {
            string[] keys = keepLibraryLevels ? ["Default"] : ["Default", "Override:Microsoft.AspNetCore", "Override:System.Net.Http.HttpClient"];
            foreach (var key in keys)
            {
                values[$"Serilog:MinimumLevel:{key}"] = level.ToString();
            }
        }
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(Repository.ServerDirectory, "appsettings.json"))
            .AddInMemoryCollection(values)
            .Build();

        var logger = LogSetup.CreateLogger(configuration, "Production", sinks => sinks.Sink(this), timeProvider);
        // Not the line about Grafana Cloud.
        _events.Clear();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSerilog(logger);
        services.AddMemoryCache();
        services.AddOptions<RiotConfig>().BindConfiguration(RiotConfig.SectionName);
        services.AddOptions<DiscordConfig>().BindConfiguration(DiscordConfig.SectionName);
        services.AddOptions<KeycloakAdminConfig>().BindConfiguration(KeycloakAdminConfig.SectionName);
        services.AddOptions<VapidConfig>().BindConfiguration(VapidConfig.SectionName);
        services.AddTransient<RiotApiKeyHandler>();
        services.AddHttpClient(RiotApiKeyHandler.HttpClientName).AddHttpMessageHandler<RiotApiKeyHandler>();
        services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => new StubHandler(respond ?? ThrowWithEverything)));
        Services = services.BuildServiceProvider();
    }

    public IReadOnlyCollection<LogEvent> Events => _events;

    public string Text
    {
        get
        {
            using var writer = new StringWriter();
            foreach (var logEvent in _events)
            {
                _formatter.Format(logEvent, writer);
            }
            return writer.ToString();
        }
    }

    public ILogger<T> Logger<T>() => Services.GetRequiredService<ILogger<T>>();

    public IHttpClientFactory Http => Services.GetRequiredService<IHttpClientFactory>();

    public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);

    public void AssertNoSecrets()
    {
        var text = Text;
        Assert.AreNotEqual("", text, "nothing was logged");
        foreach (var secret in s_secrets)
        {
            Assert.IsFalse(text.Contains(secret, StringComparison.OrdinalIgnoreCase), $"The log contains {secret}:\n{text}");
        }
    }

    public async Task WaitForAsync(string message)
    {
        for (var i = 0; !Text.Contains(message, StringComparison.Ordinal); i++)
        {
            Assert.IsLessThan(200, i, $"'{message}' was not logged:\n{Text}");
            await Task.Delay(50);
        }
    }

    /// <summary>
    /// The worst library imaginable: its exception repeats the whole request.
    /// </summary>
    private static async Task<HttpResponseMessage> ThrowWithEverything(HttpRequestMessage request)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
        throw new HttpRequestException($"{request.RequestUri} {request.Headers} {body}", new IOException(request.ToString()));
    }

    public void Dispose() => Services.Dispose();

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
}

internal static class Repository
{
    /// <summary>
    /// The folder with the settings files the production image is built from.
    /// </summary>
    public static string ServerDirectory { get; } = Path.Combine(Root(), "TheGatekeeper.Server");

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "TheGatekeeper.sln")))
        {
            directory = directory.Parent;
        }
        return directory.FullName;
    }
}

[TestClass]
public sealed class LogLevelTests
{
    [TestMethod]
    public void ProductionSettings_StartAtInformation()
    {
        var levels = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(Repository.ServerDirectory, "appsettings.json"))
            .Build()
            .GetSection("Serilog:MinimumLevel");

        Assert.AreEqual("Information", levels["Default"]);
        foreach (var level in levels.GetSection("Override").GetChildren())
        {
            Assert.IsTrue(Enum.Parse<LogEventLevel>(level.Value!) >= LogEventLevel.Information, level.Key);
        }
    }

    [TestMethod]
    public void ProductionLogger_DropsDebugAndRequestAddresses()
    {
        using var log = new CapturedLog();

        Assert.IsTrue(log.Logger<LogLevelTests>().IsEnabled(LogLevel.Information));
        Assert.IsFalse(log.Logger<LogLevelTests>().IsEnabled(LogLevel.Debug));
        foreach (var category in new[] { "Microsoft.AspNetCore.Hosting.Diagnostics", "System.Net.Http.HttpClient.riot.LogicalHandler" })
        {
            Assert.IsFalse(log.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category).IsEnabled(LogLevel.Information), category);
        }
    }

    [TestMethod]
    public async Task QuietWorkerRounds_LogNothingFromInformationUp()
    {
        using var log = new CapturedLog(LogEventLevel.Debug, _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("[]", Encoding.UTF8, "application/json"),
        }), keepLibraryLevels: true);
        var client = Workers.CreateMongoClient(new PlayerDaoV1 { UserName = "player", Tag = "EUW", Account = new() { puuid = "id" }, LeagueEntries = [], Voting = new() });
        var items = Workers.CreateCollection(new ItemDaoV1 { ItemId = 3084 }, new ItemDaoV1 { ItemId = 6676 }, new ItemDaoV1 { ItemId = 6653 });
        client.GetDatabase("gateKeeper").GetCollection<ItemDaoV1>("items").Returns(items);

        await Workers.RunRoundAsync(Workers.CreateMatchWatcher(log, client), log, "Match watcher round finished");
        await Workers.RunRoundAsync(Workers.CreateBackgroundWorker(log, client), log, "Background worker round finished");
        await Workers.RunRoundAsync(
            new ScheduledTaskService(log.Logger<ScheduledTaskService>(), client, Substitute.For<IHubContext<EventHub>>(), new DtoMapper(), Substitute.For<IWebPushNotificationService>()),
            log, "Scheduled task round finished");

        // The shutdown message belongs to the end of the test, not to a round.
        var loud = log.Events.Where(e => e.Level >= LogEventLevel.Information && !e.RenderMessage().EndsWith("is shutting down", StringComparison.Ordinal));
        Assert.AreEqual("", string.Join('\n', loud.Select(e => e.RenderMessage() + e.Exception)));
    }
}

[TestClass]
public sealed class SecretsInLogTests
{
    [TestMethod]
    [DataRow(null)]
    [DataRow(LogEventLevel.Verbose)]
    public async Task RiotFails_LogsNoKey(LogEventLevel? level)
    {
        using var log = new CapturedLog(level);
        var client = Workers.CreateMongoClient(new PlayerDaoV1 { UserName = "player", Tag = "EUW", Account = new() { puuid = "id" }, LeagueEntries = [], Voting = new() });

        await Workers.RunRoundAsync(Workers.CreateMatchWatcher(log, client), log, "Processing the matches of player failed");
        await Workers.RunRoundAsync(Workers.CreateBackgroundWorker(log, client), log, "Updating player player failed");

        StringAssert.Contains(log.Text, "X-Riot-Token: ***");
        log.AssertNoSecrets();
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow(LogEventLevel.Verbose)]
    public async Task DiscordFails_LogsNoWebhook(LogEventLevel? level)
    {
        using var log = new CapturedLog(level);
        try
        {
            await log.Http.CreateClient().PostAsync(CapturedLog.Webhook, new StringContent("message"));
        }
        catch (HttpRequestException ex)
        {
            log.Logger<MatchWatcherService>().DiscordMessageFailed(ex);
        }

        StringAssert.Contains(log.Text, "Sending the Discord message failed");
        log.AssertNoSecrets();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task KeycloakFails_LogsNoClientSecretAndNoToken(bool loginWorks)
    {
        using var log = new CapturedLog(LogEventLevel.Verbose, async request =>
        {
            if (loginWorks && request.Method == HttpMethod.Post)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""{"access_token":"{{CapturedLog.AccessToken}}","expires_in":300}""", Encoding.UTF8, "application/json"),
                };
            }
            throw new HttpRequestException($"{request.Headers} {(request.Content is null ? "" : await request.Content.ReadAsStringAsync())}");
        });
        var keycloak = new KeycloakAdminClient(log.Http, log.Services.GetRequiredService<IMemoryCache>(),
            log.Services.GetRequiredService<IOptions<KeycloakAdminConfig>>(), log.Logger<KeycloakAdminClient>());

        var error = await Assert.ThrowsExactlyAsync<HttpRequestException>(() => keycloak.GetUsersAsync(default));
        log.Logger<KeycloakAdminClient>().KeycloakUsersUnavailable(error);

        StringAssert.Contains(error.Message, loginWorks ? CapturedLog.AccessToken : CapturedLog.ClientSecret);
        log.AssertNoSecrets();
    }

    [TestMethod]
    public async Task PushFails_LogsOnlyTheUserId()
    {
        const string endpoint = "https://127.0.0.1:9/send/dummyPushEndpoint";
        const string auth = "ZHVtbXlQdXNoQXV0aA";
        using var log = new CapturedLog();
        var client = Substitute.For<IMongoClient>();
        var subscriptions = Workers.CreateCollection(
            new PushSubscriptionDaoV1 { UserId = "id-unreachable", Endpoint = endpoint, P256DH = CapturedLog.Vapid.PublicKey, Auth = auth },
            new PushSubscriptionDaoV1 { UserId = "id-broken", Endpoint = endpoint, P256DH = "dummyBrokenKey", Auth = auth });
        client.GetDatabase("gateKeeper").GetCollection<PushSubscriptionDaoV1>("pushSubscriptions").Returns(subscriptions);
        var keycloak = Substitute.For<IKeycloakAdminClient>();
        keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns<IReadOnlyList<KeycloakUser>>(_ => throw new HttpRequestException("down"));

        await new WebPushNotificationService(client, log.Logger<WebPushNotificationService>(), log.Services.GetRequiredService<IOptions<VapidConfig>>(), keycloak)
            .SendNotificationToAllAsync("dummy title", "dummy body");

        var text = log.Text;
        StringAssert.Contains(text, "Sending a push notification to user id-unreachable failed");
        StringAssert.Contains(text, "Sending a push notification to user id-broken failed");
        foreach (var privateText in new[] { "dummyPushEndpoint", auth, CapturedLog.Vapid.PublicKey, "dummyBrokenKey", "dummy title", "dummy body" })
        {
            Assert.IsFalse(text.Contains(privateText, StringComparison.Ordinal), $"The log contains {privateText}:\n{text}");
        }
        log.AssertNoSecrets();
    }

    [TestMethod]
    public void InvalidMongoConnection_StopsWithoutTheValues()
    {
        var config = new MongoDbConfig { ConnectionString = CapturedLog.MongoHost, User = "dummyuser", Password = CapturedLog.MongoPassword };

        // Not only the log: the runtime prints an exception that ends the app to the console itself.
        var text = Assert.ThrowsExactly<InvalidOperationException>(config.CreateClientSettings).ToString();

        foreach (var value in new[] { config.ConnectionString, config.User, "dummy/Mongo", "Passw0rd" })
        {
            Assert.IsFalse(text.Contains(value, StringComparison.Ordinal), text);
        }
        StringAssert.Contains(text, "percent-encoded");
    }

    [TestMethod]
    public async Task MongoDbFails_LogsNeitherConnectionNorStoredValues()
    {
        using var log = new CapturedLog();
        var uri = $"mongodb+srv://TheGateKeeper:{Uri.EscapeDataString(CapturedLog.MongoPassword)}@{CapturedLog.MongoHost}/?retryWrites=true";
        var database = Substitute.For<IMongoDatabase>();
        var client = Substitute.For<IMongoClient>();
        client.GetDatabase("gateKeeper").Returns(database);
        database.CreateCollectionAsync(Arg.Any<string>(), Arg.Any<CreateCollectionOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new TimeoutException($"{uri} EndPoint: ac-shard-00-00.dummy1.example.net:27017", new MongoException(CapturedLog.MongoPassword))));
        database.GetCollection<TheGateKeeper.Server.Groups.GroupDaoV1>("groups").Returns(_ => throw new MongoException(
            """E11000 duplicate key error collection: gateKeeper.groups index: name_unique dup key: { Name: "Dummy group" }"""));

        await new StartUpService(client, StartUpServiceTests.NothingToRelease(), log.Logger<StartUpService>()).StartAsync(default);

        var text = log.Text;
        StringAssert.Contains(text, "ac-shard-00-00.***:27017");
        StringAssert.Contains(text, "TheGateKeeper.Server.InfrastructureService.StartUpService");
        StringAssert.Contains(text, "dup key: ***");
        Assert.IsFalse(text.Contains("Dummy group", StringComparison.Ordinal), text);
        log.AssertNoSecrets();
    }

    [TestMethod]
    public void EveryPartOfAnEvent_IsMasked()
    {
        using var log = new CapturedLog();
        var logger = log.Logger<SecretsInLogTests>();

#pragma warning disable CA1848, CA2254 // Library code logs like this.
        logger.LogWarning("a value {Value} in {List}", CapturedLog.RiotKey, new[] { CapturedLog.ClientSecret, "other" });
        logger.LogWarning($"in the template {CapturedLog.WebhookToken}");
        using (logger.BeginScope(new Dictionary<string, object> { ["Path"] = $"/backendUpdate?access_token={CapturedLog.AccessToken}" }))
        {
            logger.LogWarning("in the scope and Bearer%20{Token}", CapturedLog.AccessToken);
        }
#pragma warning restore CA1848, CA2254

        Assert.HasCount(3, log.Events);
        StringAssert.Contains(log.Text, "/backendUpdate?access_token=***");
        log.AssertNoSecrets();
    }

    [TestMethod]
    public void EmptyAndShortSecrets_LeaveTheLogReadable()
    {
        var masker = new SecretMasker(["", null, "a", "test", "https://example.net/", "       "]);

        Assert.AreEqual("a test at https://example.net:443", masker.Apply("a test at https://example.net:443"));
    }
}

[TestClass]
public sealed class SigningKeyTests
{
    [TestMethod]
    public async Task KeycloakOutage_IsLoggedOnceAndInvalidTokensNever()
    {
        using var log = new CapturedLog();
        var keys = Substitute.For<IConfigurationManager<OpenIdConnectConfiguration>>();
        var options = new JwtBearerOptions { ConfigurationManager = keys, Events = AuthenticationSetup.ReportMissingSigningKeys() };
        var http = new DefaultHttpContext { RequestServices = log.Services };
        var scheme = new AuthenticationScheme("Bearer", null, typeof(JwtBearerHandler));
        Task Refuse() => options.Events.AuthenticationFailed(new AuthenticationFailedContext(http, scheme, options) { Exception = new SecurityTokenExpiredException("dummy token text") });
        Task Accept() => options.Events.TokenValidated(new TokenValidatedContext(http, scheme, options));

        await Refuse();
        await Accept();
        Assert.HasCount(0, log.Events);

        keys.GetConfigurationAsync(Arg.Any<CancellationToken>()).Returns<OpenIdConnectConfiguration>(_ => throw new InvalidOperationException("IDX20803"));
        await Refuse();
        await Refuse();
        Assert.HasCount(1, log.Events);
        Assert.IsFalse(log.Text.Contains("dummy token text", StringComparison.Ordinal));

        await Accept();
        await Accept();
        await Refuse();
        CollectionAssert.AreEqual(new[] { LogEventLevel.Error, LogEventLevel.Information, LogEventLevel.Error }, log.Events.Select(e => e.Level).ToArray());
    }
}

[TestClass]
public sealed class RepeatedProblemTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.Ticks;
    }

    [TestMethod]
    public void WorkerProblem_IsLoggedOncePerHourUntilItChanges()
    {
        var clock = new Clock();
        using var log = new CapturedLog(timeProvider: clock);
        var logger = log.Logger<MatchWatcherService>();

        for (var minute = 0; minute < 120; minute++)
        {
            clock.Now = DateTimeOffset.UnixEpoch.AddMinutes(minute);
            logger.MatchIdsRequestRejected("one", 403);
            logger.MatchIdsRequestRejected("two", 403);
            logger.MatchWatcherRoundFailed(new TimeoutException($"timed out after {minute} ms"));
        }
        Assert.HasCount(6, log.Events);

        logger.MatchIdsRequestRejected("one", 500);
        logger.MatchWatcherRoundFailed(new MongoException("another kind"));
        Assert.HasCount(8, log.Events);
    }

    [TestMethod]
    [DataRow(429, LogEventLevel.Warning)]
    [DataRow(403, LogEventLevel.Error)]
    [DataRow(500, LogEventLevel.Error)]
    public void RejectedMatchIds_AreAWarningOnlyAtTheRateLimit(int statusCode, LogEventLevel expected)
    {
        using var log = new CapturedLog(timeProvider: new Clock());

        log.Logger<MatchWatcherService>().MatchIdsRequestRejected("one", statusCode);

        Assert.AreEqual(expected, log.Events.Single().Level);
        StringAssert.Contains(log.Text, statusCode.ToString());
    }

    [TestMethod]
    public void AnotherErrorCode_IsAnotherProblem()
    {
        using var log = new CapturedLog(timeProvider: new Clock());
        var logger = log.Logger<BackgroundWorker>();
        Exception[] errors =
        [
            new HttpRequestException("a", null, HttpStatusCode.Unauthorized),
            new HttpRequestException("a", null, HttpStatusCode.InternalServerError),
            CommandError(13),
            CommandError(8000),
            new IOException("a", new SocketException((int)SocketError.ConnectionRefused)),
            new IOException("a", new SocketException((int)SocketError.TimedOut)),
        ];

        foreach (var error in errors.Concat(errors))
        {
            logger.BackgroundRoundFailed(error);
        }

        Assert.HasCount(errors.Length, log.Events);

        static MongoCommandException CommandError(int code) => new(
            new ConnectionId(new ServerId(new ClusterId(), new DnsEndPoint("localhost", 1))), "a", [], new BsonDocument("code", code));
    }

    [TestMethod]
    public void ProblemThatIsGone_IsReportedAndLoggedWhenItReturns()
    {
        using var log = new CapturedLog(timeProvider: new Clock());
        var logger = log.Logger<MatchWatcherService>();
        void Round(params string[] failing)
        {
            foreach (var player in failing)
            {
                logger.MatchIdsRequestRejected(player, 403);
            }
            logger.EarlierProblemGone();
        }

        Round();
        Round("one", "two");
        Round("one", "two");
        Assert.HasCount(2, log.Events);

        Round("two");
        Round("two");
        log.Logger<BackgroundWorker>().EarlierProblemGone();
        Assert.HasCount(3, log.Events);
        StringAssert.Contains(log.Text, "did not occur again");

        Round("one", "two");
        Assert.HasCount(4, log.Events);
    }

    [TestMethod]
    public void HealthCheckFailure_IsRecognizedDespiteItsDuration()
    {
        using var log = new CapturedLog(timeProvider: new Clock());
        var logger = log.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.Extensions.Diagnostics.HealthChecks.DefaultHealthCheckService");

#pragma warning disable CA1848
        for (var i = 0; i < 5; i++)
        {
            logger.LogError("Health check {HealthCheckName} with status {HealthStatus} completed after {ElapsedMilliseconds}ms with message '{HealthCheckDescription}'",
                "Riot Api Health Check", "Unhealthy", 1.5 + i, "Riot API returned status code 403");
        }
#pragma warning restore CA1848

        Assert.HasCount(1, log.Events);
    }

    [TestMethod]
    public void InformationAndErrorsOfRequests_AreNeverDropped()
    {
        using var log = new CapturedLog(timeProvider: new Clock());

        for (var i = 0; i < 3; i++)
        {
            log.Logger<BackgroundWorker>().PlayerMoved("one", 1, 2);
            log.Logger<KeycloakAdminClient>().KeycloakRequestRejected("user query", 500);
        }

        Assert.HasCount(6, log.Events);
    }
}

internal static class Workers
{
    public static IMongoCollection<T> CreateCollection<T>(params T[] documents)
    {
        var collection = Substitute.For<IMongoCollection<T>>();
        collection.FindAsync(Arg.Any<FilterDefinition<T>>(), Arg.Any<FindOptions<T, T>>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var cursor = Substitute.For<IAsyncCursor<T>>();
            cursor.Current.Returns(documents);
            cursor.MoveNextAsync(Arg.Any<CancellationToken>()).Returns(true, false);
            return cursor;
        });
        // Every player of the fixed list is already stored.
        collection.CountDocumentsAsync(Arg.Any<FilterDefinition<T>>(), Arg.Any<CountOptions>(), Arg.Any<CancellationToken>()).Returns(1L);
        return collection;
    }

    /// <summary>
    /// A database in which nobody is blocked from voting and the stored standings match the player.
    /// </summary>
    public static IMongoClient CreateMongoClient(PlayerDaoV1 player)
    {
        var client = Substitute.For<IMongoClient>();
        var database = client.GetDatabase("gateKeeper");
        var players = CreateCollection(player);
        var standings = CreateCollection(new StoredStandingsDaoV1 { Id = "standingstable", Standings = [new StandingsDtoV1 { name = player.UserName }] });
        database.GetCollection<PlayerDaoV1>("players").Returns(players);
        database.GetCollection<StoredStandingsDaoV1>("standings").Returns(standings);
        return client;
    }

    public static MatchWatcherService CreateMatchWatcher(CapturedLog log, IMongoClient client) => new(
        log.Logger<MatchWatcherService>(), client, log.Http, Substitute.For<IHubContext<EventHub>>(), new DtoMapper(),
        Substitute.For<IRiotApi>(), log.Services.GetRequiredService<IOptions<DiscordConfig>>());

    public static BackgroundWorker CreateBackgroundWorker(CapturedLog log, IMongoClient client) => new(
        log.Logger<BackgroundWorker>(), client, log.Http, log.Services.GetRequiredService<IOptions<DiscordConfig>>(),
        Substitute.For<IRiotApi>(), new DtoMapper(), Substitute.For<IWebPushNotificationService>());

    public static async Task RunRoundAsync(BackgroundService service, CapturedLog log, string lastMessage)
    {
        using (service)
        {
            await service.StartAsync(default);
            await log.WaitForAsync(lastMessage);
            await service.StopAsync(default);
        }
    }
}
