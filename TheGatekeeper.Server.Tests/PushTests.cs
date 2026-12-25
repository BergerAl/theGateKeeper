using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using NSubstitute;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using TheGateKeeper.Server;
using TheGateKeeper.Server.Configuration;
using TheGateKeeper.Server.Feedback;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Keycloak;

namespace TheGatekeeper.Server.Tests;

/// <summary>
/// The real push code against a push service on this computer.
/// </summary>
[TestClass]
public sealed class PushTests
{
    private sealed class PushService : IAsyncDisposable
    {
        private readonly WebApplication _app;

        public ConcurrentQueue<string> Received { get; } = new();

        public InMemoryCollection<PushSubscriptionDaoV1> Subscriptions { get; }

        public CapturedLog Log { get; } = new();

        public IWebPushNotificationService Push { get; }

        /// <param name="status">What the push service answers for the device of a user.</param>
        public PushService(Func<string, int> status, params string[] subscribers)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
            _app = builder.Build();
            _app.MapPost("/{userId}", (string userId, HttpRequest request) =>
            {
                Received.Enqueue(userId);
                return Results.StatusCode(status(userId));
            });
            _app.StartAsync().GetAwaiter().GetResult();

            var client = Substitute.For<IMongoClient>();
            var database = Substitute.For<IMongoDatabase>();
            client.GetDatabase("gateKeeper").Returns(database);
            Subscriptions = new InMemoryCollection<PushSubscriptionDaoV1>(database, "pushSubscriptions");
            foreach (var userId in subscribers)
            {
                Subscriptions.Add(new PushSubscriptionDaoV1 { UserId = userId, Endpoint = $"{_app.Urls.First()}/{userId}", P256DH = CapturedLog.Vapid.PublicKey, Auth = "ZHVtbXlQdXNoQXV0aA" });
            }
            Push = new WebPushNotificationService(client, Log.Logger<WebPushNotificationService>(), Log.Services.GetRequiredService<IOptions<VapidConfig>>(), Substitute.For<IKeycloakAdminClient>());
        }

        public async ValueTask DisposeAsync()
        {
            await _app.DisposeAsync();
            Log.Dispose();
        }
    }

    [TestMethod]
    public async Task SendToOneUser_ReachesOnlyTheirDevice()
    {
        await using var service = new PushService(_ => 201, "id-alice", "id-bob");

        await service.Push.SendNotificationToUserAsync("id-alice", "Title", "Body", url: "/feedback/");
        await service.Push.SendNotificationToUserAsync("id-nobody", "Title", "Body");

        CollectionAssert.AreEqual(new[] { "id-alice" }, service.Received.ToArray());
        CollectionAssert.AreEquivalent(new[] { "id-alice", "id-bob" }, (await service.Push.GetSubscribedUserIdsAsync(default)).ToArray());
        Assert.AreEqual("", service.Log.Text);
    }

    [TestMethod]
    [DataRow(410, 1)]
    [DataRow(404, 1)]
    [DataRow(500, 2)]
    [DataRow(429, 2)]
    public async Task RefusedMessage_DoesNotThrowAndRemovesOnlyAnExpiredDevice(int status, int left)
    {
        await using var service = new PushService(_ => status, "id-alice", "id-bob");

        await service.Push.SendNotificationToUserAsync("id-alice", "Secret title", "Body");

        Assert.AreEqual(left, service.Subscriptions.All().Count);
        Assert.IsTrue(service.Subscriptions.All().Any(s => s.UserId == "id-bob"));
        StringAssert.Contains(service.Log.Text, "id-alice");
        Assert.IsFalse(service.Log.Text.Contains("Secret", StringComparison.Ordinal), service.Log.Text);
    }

    [TestMethod]
    public async Task Browser_BelongsToWhoeverLoggedInLast()
    {
        await using var service = new PushService(_ => 201);
        const string pc = "https://push.test/pc";
        const string phone = "https://push.test/phone";
        string Stored() => string.Join(", ", service.Subscriptions.All().Select(s => $"{s.UserId} {s.Endpoint[18..]}").Order(StringComparer.Ordinal));

        await service.Push.SaveSubscriptionAsync("id-alice", pc, "p", "a");
        await service.Push.ClaimSubscriptionAsync("id-bob", pc, "p", "a");
        Assert.AreEqual("id-bob pc", Stored(), "bob logs in on the PC of alice");

        await service.Push.ClaimSubscriptionAsync("id-alice", pc, "p", "a");
        Assert.AreEqual("id-alice pc", Stored(), "alice comes back");

        await service.Push.SaveSubscriptionAsync("id-bob", phone, "p", "a");
        await service.Push.ClaimSubscriptionAsync("id-bob", pc, "p", "a");
        Assert.AreEqual("id-bob phone", Stored(), "bob keeps his phone, and alice gets nothing where bob is logged in");

        await service.Push.SaveSubscriptionAsync("id-alice", phone, "p", "a");
        Assert.AreEqual("id-alice phone", Stored(), "the same when subscribing by hand");
    }

    [TestMethod]
    public async Task Claim_TakesTheUserFromTheToken()
    {
        using var factory = new GateKeeperApiFactory();
        var body = new { userId = "id-bob", endpoint = "https://push.test/1", p256dh = "p", auth = "a" };
        foreach (var (token, sent, expected) in new[]
        {
            (null, body, 401), (TestTokens.ForgedAdmin(), body, 401), (TestTokens.User("alice"), body with { endpoint = "http://push.test/1" }, 400), (TestTokens.User("alice"), body, 204),
        })
        {
            using var client = factory.CreateClient(token);
            using var response = await client.PostAsJsonAsync("/api/notifications/claim", sent);
            Assert.AreEqual(expected, (int)response.StatusCode);
        }

        await factory.Push.ReceivedWithAnyArgs(1).ClaimSubscriptionAsync("", "", "", "");
        await factory.Push.Received(1).ClaimSubscriptionAsync("id-alice", "https://push.test/1", "p", "a");
    }

    /// <summary>
    /// Installed apps update late, so the messages of the GateKeeper must stay as they are.
    /// </summary>
    [TestMethod]
    public void Payload_HasTheAddressOnlyWhenThereIsOne()
    {
        Assert.AreEqual("""{"title":"T","body":"B","icon":"/images/clown.png"}""", WebPushNotificationService.CreatePayload("T", "B", null, null));
        Assert.AreEqual("""{"title":"T","body":"B","icon":"/images/clown.png","url":"/feedback/"}""", WebPushNotificationService.CreatePayload("T", "B", null, "/feedback/"));
    }

    /// <summary>
    /// Keycloak as far as the search for admins needs it: root has the role Admin, keeper realm-management/realm-admin.
    /// </summary>
    private static CapturedLog KeycloakWithRoles(ConcurrentQueue<string> asked, HttpStatusCode roles = HttpStatusCode.OK, string? brokenUser = null) => new(respond: request =>
    {
        var path = request.RequestUri!.AbsolutePath;
        asked.Enqueue(path);
        if (brokenUser is not null && path.Contains(brokenUser, StringComparison.Ordinal))
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
        string? json = path.EndsWith("/token", StringComparison.Ordinal) ? $$"""{"access_token":"{{CapturedLog.AccessToken}}","expires_in":300}"""
            : path.EndsWith("/users", StringComparison.Ordinal) ? """
                [{"id":"id-root","username":"root","enabled":true},{"id":"id-keeper","username":"keeper","enabled":true},{"id":"id-former","username":"former","enabled":false},
                 {"id":"id-alice","username":"alice","enabled":true},{"id":"id-gone","username":"gone","enabled":true}]
                """
            : roles != HttpStatusCode.OK || path.Contains("id-gone", StringComparison.Ordinal) ? null
            : path.EndsWith("/users/id-root/role-mappings/realm/composite", StringComparison.Ordinal) ? """[{"id":"1","name":"default-roles"},{"id":"2","name":"Admin"}]"""
            : path.EndsWith("/realm/composite", StringComparison.Ordinal) ? """[{"id":"1","name":"admin"},{"id":"3","name":"offline_access"}]"""
            : path.EndsWith("/users/id-keeper/role-mappings", StringComparison.Ordinal) ? """{"clientMappings":{"realm-management":{"client":"realm-management","mappings":[{"name":"realm-admin"}]}}}"""
            : """{"realmMappings":[{"name":"x"}],"clientMappings":{"account":{"mappings":[{"name":"realm-admin"}]}}}""";
        return Task.FromResult(json is null
            ? new HttpResponseMessage(roles == HttpStatusCode.OK ? HttpStatusCode.NotFound : roles)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    });

    [TestMethod]
    public async Task FindAdmins_FollowsTheRolesInKeycloak()
    {
        var asked = new ConcurrentQueue<string>();
        using var log = KeycloakWithRoles(asked);
        var keycloak = ActivatorUtilities.CreateInstance<KeycloakAdminClient>(log.Services);

        var admins = await keycloak.FindAdminsAsync(["id-root", "id-keeper", "id-former", "id-alice", "id-gone", "id-deleted"], default);

        CollectionAssert.AreEqual(new[] { "id-root", "id-keeper" }, admins.ToArray());
        Assert.IsFalse(asked.Any(path => path.Contains("id-former", StringComparison.Ordinal) || path.Contains("id-deleted", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task FindAdmins_OneFailedQueryDoesNotSilenceTheOthers()
    {
        using var log = KeycloakWithRoles(new(), brokenUser: "id-alice");
        var keycloak = ActivatorUtilities.CreateInstance<KeycloakAdminClient>(log.Services);

        var admins = await keycloak.FindAdminsAsync(["id-alice", "id-root", "id-keeper"], default);

        CollectionAssert.AreEqual(new[] { "id-root", "id-keeper" }, admins.ToArray());
        StringAssert.Contains(log.Text, "Could not read the roles of user id-alice");
    }

    [TestMethod]
    [DataRow(HttpStatusCode.Forbidden)]
    [DataRow(HttpStatusCode.ServiceUnavailable)]
    public async Task UnknownAdmins_NobodyGetsTheMessageAndItIsLogged(HttpStatusCode status)
    {
        using var log = KeycloakWithRoles(new(), status);
        var keycloak = ActivatorUtilities.CreateInstance<KeycloakAdminClient>(log.Services);
        await using var service = new PushService(_ => 201, "id-root", "id-alice");

        new FeedbackNotifier(service.Push, keycloak, log.Logger<FeedbackNotifier>()).ReportSent("id-bob");

        await log.WaitForAsync("Could not read the roles of user id-alice");
        Assert.AreEqual(0, service.Received.Count);
        log.AssertNoSecrets();
    }

    [TestMethod]
    public async Task NewReport_ReachesTheDevicesOfTheAdminsOnly()
    {
        using var log = KeycloakWithRoles(new());
        var keycloak = ActivatorUtilities.CreateInstance<KeycloakAdminClient>(log.Services);
        await using var service = new PushService(userId => userId == "id-root" ? 500 : 201, "id-root", "id-keeper", "id-alice");

        new FeedbackNotifier(service.Push, keycloak, log.Logger<FeedbackNotifier>()).ReportSent("id-bob");

        for (var i = 0; service.Received.Count < 2 && i < 100; i++)
        {
            await Task.Delay(50);
        }
        await Task.Delay(200);
        CollectionAssert.AreEquivalent(new[] { "id-root", "id-keeper" }, service.Received.ToArray());
    }
}
