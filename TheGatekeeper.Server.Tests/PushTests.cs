using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using NSubstitute;
using Serilog.Events;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using TheGateKeeper.Server;
using TheGateKeeper.Server.Authorization;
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
        public const string Auth = "ZHVtbXlQdXNoQXV0aA";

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
                Subscriptions.Add(new PushSubscriptionDaoV1 { UserId = userId, Endpoint = Endpoint(userId), P256DH = CapturedLog.Vapid.PublicKey, Auth = Auth });
            }
            var keycloak = Substitute.For<IKeycloakAdminClient>();
            keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns([new("id-alice", "alice", true), new("id-bob", "bob", true)]);
            Push = new WebPushNotificationService(client, Log.Logger<WebPushNotificationService>(), Log.Services.GetRequiredService<IOptions<VapidConfig>>(), keycloak);
        }

        /// <summary>
        /// The address of a device at this push service.
        /// </summary>
        public string Endpoint(string device) => $"{_app.Urls.First()}/{device}";

        public Task<bool> SaveAsync(string userId, string device, string p256dh, string auth = Auth) => Push.SaveSubscriptionAsync(userId, Endpoint(device), p256dh, auth);

        public Task<bool> SaveAsync(string userId, string device) => SaveAsync(userId, device, CapturedLog.Vapid.PublicKey);

        public Task<PushClaim> ClaimAsync(string userId, string device, string p256dh, string auth = Auth) => Push.ClaimSubscriptionAsync(userId, Endpoint(device), p256dh, auth);

        public Task<PushClaim> ClaimAsync(string userId, string device) => ClaimAsync(userId, device, CapturedLog.Vapid.PublicKey);

        public string Stored() => string.Join(", ", Subscriptions.All().Select(s => $"{s.UserId} {s.Endpoint.Split('/')[^1]}").Order(StringComparer.Ordinal));

        /// <returns>The devices that got an announcement to everybody.</returns>
        public async Task<string> AnnounceAsync()
        {
            Received.Clear();
            await Push.SendNotificationToAllAsync("Title", "Body");
            return string.Join(", ", Received.Order(StringComparer.Ordinal));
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
        // An error would send an e-mail for every broken device.
        Assert.IsTrue(service.Log.Events.All(e => e.Level < LogEventLevel.Error), service.Log.Text);
    }

    [TestMethod]
    public async Task ExpiredDevice_ANewOneSubscribedInTheMeantimeStays()
    {
        PushService service = null!;
        service = new PushService(_ =>
        {
            service.SaveAsync("id-alice", "new-phone").GetAwaiter().GetResult();
            return 410;
        }, "id-alice");
        await using var _ = service;

        await service.Push.SendNotificationToUserAsync("id-alice", "Title", "Body");

        CollectionAssert.AreEqual(new[] { "id-alice" }, service.Received.ToArray());
        Assert.AreEqual("id-alice new-phone", service.Stored());
    }

    [TestMethod]
    public async Task Browser_BelongsToWhoeverLoggedInLast()
    {
        await using var service = new PushService(_ => 201);

        await service.SaveAsync("id-alice", "pc");
        Assert.AreEqual(PushClaim.Active, await service.ClaimAsync("id-bob", "pc"));
        Assert.AreEqual("id-bob pc", service.Stored(), "bob logs in on the PC of alice");

        Assert.AreEqual(PushClaim.Active, await service.ClaimAsync("id-alice", "pc"));
        Assert.AreEqual("id-alice pc", service.Stored(), "alice comes back");
        Assert.AreEqual(PushClaim.Active, await service.ClaimAsync("id-alice", "pc"));
        Assert.AreEqual("id-alice pc", service.Stored(), "and opens the app again");

        await service.SaveAsync("id-bob", "phone");
        Assert.AreEqual(PushClaim.Inactive, await service.ClaimAsync("id-bob", "pc"));
        Assert.AreEqual("id-bob phone", service.Stored(), "bob keeps his phone, and alice gets nothing where bob is logged in");

        Assert.IsTrue(await service.SaveAsync("id-alice", "phone"));
        Assert.AreEqual("id-alice phone", service.Stored(), "the same when subscribing by hand");
    }

    [TestMethod]
    public async Task Announcement_ReachesTheActiveDeviceAfterAClaim()
    {
        await using var service = new PushService(_ => 201);
        await service.SaveAsync("id-alice", "pc");
        await service.SaveAsync("id-bob", "phone");
        Assert.AreEqual("pc, phone", await service.AnnounceAsync());

        Assert.AreEqual(PushClaim.Inactive, await service.ClaimAsync("id-bob", "pc"));
        Assert.AreEqual("phone", await service.AnnounceAsync(), "bob logged in on the PC of alice");

        await service.Push.RemoveSubscriptionAsync("id-bob", service.Endpoint("pc"));
        Assert.AreEqual("phone", await service.AnnounceAsync(), "turning the PC off does not turn off the phone");

        await service.SaveAsync("id-bob", "pc");
        Assert.AreEqual("pc", await service.AnnounceAsync(), "bob turned the PC on");
        Assert.AreEqual(PushClaim.Inactive, await service.ClaimAsync("id-bob", "phone"));

        await service.Push.RemoveSubscriptionAsync("id-alice", service.Endpoint("pc"));
        Assert.AreEqual("pc", await service.AnnounceAsync(), "it is not the device of alice any more");
        await service.Push.RemoveSubscriptionAsync("id-bob", service.Endpoint("pc"));
        Assert.AreEqual("", await service.AnnounceAsync());
    }

    [TestMethod]
    [DataRow("made-up", PushService.Auth)]
    [DataRow(null, "made-up")]
    public async Task Browser_IsOnlyTakenOverWithItsKeys(string? p256dh, string auth)
    {
        await using var service = new PushService(_ => 201);
        await service.SaveAsync("id-alice", "pc");
        p256dh ??= CapturedLog.Vapid.PublicKey;

        foreach (var before in new[] { "id-alice pc", "id-alice pc, id-bob phone" })
        {
            Assert.AreEqual(PushClaim.Refused, await service.ClaimAsync("id-bob", "pc", p256dh, auth));
            Assert.IsFalse(await service.SaveAsync("id-bob", "pc", p256dh, auth));
            Assert.AreEqual(before, service.Stored());
            await service.SaveAsync("id-bob", "phone");
        }
        Assert.AreEqual("pc, phone", await service.AnnounceAsync());

        Assert.AreEqual(PushClaim.Active, await service.ClaimAsync("id-alice", "pc", p256dh, auth));
        var own = service.Subscriptions.All().Single(s => s.UserId == "id-alice");
        Assert.IsTrue(own.P256DH == p256dh && own.Auth == auth, "the own device takes new keys");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Browser_TakenByTwoUsersAtOnce_BelongsToOne(bool claim)
    {
        await using var service = new PushService(_ => 201);
        for (var i = 0; i < 100; i++)
        {
            var device = $"pc-{i}";
            await Task.WhenAll(new[] { "id-alice", "id-bob" }.Select(async userId =>
            {
                if (claim)
                {
                    await service.ClaimAsync(userId, device);
                }
                else
                {
                    await service.SaveAsync(userId, device);
                }
            }));

            var stored = service.Subscriptions.All();
            Assert.AreEqual(1, stored.Count(s => s.Endpoint == service.Endpoint(device)), $"round {i}: {service.Stored()}");
            foreach (var subscription in stored)
            {
                await service.Push.RemoveSubscriptionAsync(subscription.UserId, subscription.Endpoint);
            }
        }
    }

    [TestMethod]
    public async Task Claim_TakesTheUserFromTheToken()
    {
        using var factory = new GateKeeperApiFactory();
        factory.Push.ClaimSubscriptionAsync("", "", "", "").ReturnsForAnyArgs(PushClaim.Active);
        var body = new { userId = "id-bob", endpoint = "https://push.test/1", p256dh = "p", auth = "a" };
        foreach (var (token, sent, expected) in new[]
        {
            (null, body, 401), (TestTokens.ForgedAdmin(), body, 401), (TestTokens.User("alice"), body with { endpoint = "http://push.test/1" }, 400), (TestTokens.User("alice"), body, 200),
        })
        {
            using var client = factory.CreateClient(token);
            using var response = await client.PostAsJsonAsync("/api/notifications/claim", sent);
            Assert.AreEqual(expected, (int)response.StatusCode);
        }

        await factory.Push.ReceivedWithAnyArgs(1).ClaimSubscriptionAsync("", "", "", "");
        await factory.Push.Received(1).ClaimSubscriptionAsync("id-alice", "https://push.test/1", "p", "a");
    }

    [TestMethod]
    [DataRow(PushClaim.Active, 200, """{"isActive":true}""")]
    [DataRow(PushClaim.Inactive, 200, """{"isActive":false}""")]
    [DataRow(PushClaim.Refused, 403, "\"This browser could not be subscribed.\"")]
    public async Task Claim_AnswersWhetherTheBrowserIsActive(PushClaim claim, int status, string text)
    {
        using var factory = new GateKeeperApiFactory();
        factory.Push.ClaimSubscriptionAsync("", "", "", "").ReturnsForAnyArgs(claim);
        using var client = factory.CreateClient(TestTokens.User("alice"));

        using var response = await client.PostAsJsonAsync("/api/notifications/claim", new { endpoint = "https://push.test/1", p256dh = "p", auth = "a" });

        Assert.AreEqual(status, (int)response.StatusCode);
        Assert.AreEqual(text, await response.Content.ReadAsStringAsync());
    }

    [TestMethod]
    [DataRow(true, 201)]
    [DataRow(false, 403)]
    public async Task Subscribe_AnswersWhetherTheBrowserWasStored(bool isStored, int status)
    {
        using var factory = new GateKeeperApiFactory();
        factory.Push.SaveSubscriptionAsync("", "", "", "").ReturnsForAnyArgs(isStored);
        using var client = factory.CreateClient(TestTokens.User("alice"));

        using var response = await client.PostAsJsonAsync("/api/notifications/subscribe", new { endpoint = "https://push.test/1", p256dh = "p", auth = "a" });

        Assert.AreEqual(status, (int)response.StatusCode);
    }

    [TestMethod]
    [DataRow(2048, 200, 100, true)]
    [DataRow(2049, 200, 100, false)]
    [DataRow(2048, 201, 100, false)]
    [DataRow(2048, 200, 101, false)]
    public async Task Subscription_HasALimitedLength(int endpoint, int p256dh, int auth, bool isAccepted)
    {
        using var factory = new GateKeeperApiFactory();
        factory.Push.SaveSubscriptionAsync("", "", "", "").ReturnsForAnyArgs(true);
        using var client = factory.CreateClient(TestTokens.User("alice"));
        var body = new { endpoint = "https://push.test/".PadRight(endpoint, 'x'), p256dh = new string('p', p256dh), auth = new string('a', auth) };

        foreach (var path in new[] { "subscribe", "claim" })
        {
            using var response = await client.PostAsJsonAsync($"/api/notifications/{path}", body);
            Assert.AreEqual(isAccepted, response.IsSuccessStatusCode, path);
            Assert.IsTrue(isAccepted || response.StatusCode == HttpStatusCode.BadRequest, path);
        }

        Assert.AreEqual(isAccepted ? 2 : 0, factory.Push.ReceivedCalls().Count());
    }

    [TestMethod]
    [DataRow("""{"endpoint":"https://push.test/1"}""", 200)]
    [DataRow("""{"endpoint":""}""", 400)]
    [DataRow("{}", 400)]
    [DataRow("null", 400)]
    [DataRow(null, 400)]
    public async Task Unsubscribe_NeedsTheEndpoint(string? json, int status)
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(TestTokens.User("alice"));
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/notifications/unsubscribe") { Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json") };

        using var response = await client.SendAsync(request);

        Assert.AreEqual(status, (int)response.StatusCode);
        Assert.AreEqual(status == 200 ? 1 : 0, factory.Push.ReceivedCalls().Count());
        await factory.Push.Received(status == 200 ? 1 : 0).RemoveSubscriptionAsync("id-alice", "https://push.test/1");
    }

    [TestMethod]
    public async Task Unsubscribe_RefusesALongEndpoint()
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(TestTokens.User("alice"));
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/notifications/unsubscribe") { Content = JsonContent.Create(new { endpoint = "https://push.test/".PadRight(2049, 'x') }) };

        using var response = await client.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual(0, factory.Push.ReceivedCalls().Count());
    }

    /// <summary>
    /// Kestrel enforces the size. The test server knows no limit, so this checks that every endpoint declares it.
    /// </summary>
    [TestMethod]
    public async Task Subscriptions_HaveALimitForBodiesAndRequests()
    {
        using var factory = new GateKeeperApiFactory();
        var limits = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.Split('/')[^1] is "subscribe" or "claim" or "unsubscribe")
            .Select(e => e.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize).ToList();
        CollectionAssert.AreEqual(new long?[] { 16 * 1024, 16 * 1024, 16 * 1024 }, limits);

        using var alice = factory.CreateClient(TestTokens.User("alice"));
        using var bob = factory.CreateClient(TestTokens.User("bob"));
        for (var i = 0; i < UserRateLimit.RequestsPerMinute; i++)
        {
            Assert.AreEqual(HttpStatusCode.BadRequest, (await alice.DeleteAsync("/api/notifications/unsubscribe")).StatusCode);
        }
        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await alice.DeleteAsync("/api/notifications/unsubscribe")).StatusCode);
        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await alice.PostAsJsonAsync("/api/notifications/subscribe", new { })).StatusCode);
        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await alice.PostAsJsonAsync("/api/notifications/claim", new { })).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await bob.DeleteAsync("/api/notifications/unsubscribe")).StatusCode);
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
