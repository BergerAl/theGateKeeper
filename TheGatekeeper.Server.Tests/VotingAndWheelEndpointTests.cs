using NSubstitute;
using System.Net;
using System.Net.Http.Json;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.WheelService;
using TheGatekeeper.Contracts;

namespace TheGatekeeper.Server.Tests;

[TestClass]
public sealed class VotingAndWheelEndpointTests
{
    private static readonly KeycloakUser[] Users =
    [
        new("id-alice", "alice", Enabled: true),
        new("id-bob", "bob", Enabled: true),
        new("id-carol", "carol", Enabled: false),
    ];

    private static GateKeeperApiFactory CreateFactory()
    {
        var factory = new GateKeeperApiFactory();
        factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns(Users);
        factory.Keycloak.FindUserAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Users.FirstOrDefault(u => string.Equals(u.Username, call.ArgAt<string>(0), StringComparison.OrdinalIgnoreCase)));
        factory.UserVotes.TryVoteAsync(Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(true);
        return factory;
    }

    [TestMethod]
    public async Task Vote_ForOtherUser_CountsVoteAndVoteCast()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsync("/api/keycloak/users/bob/vote", content: null);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        await factory.UserVotes.Received(1).TryVoteAsync("bob", TimeSpan.FromSeconds(1), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await factory.UserVotes.Received(1).IncrementVotesCastAsync("alice", Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task Vote_ForYourself_Returns400()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsync("/api/keycloak/users/Alice/vote", content: null);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        await factory.UserVotes.DidNotReceive().TryVoteAsync(Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task Vote_WhileVotingDisabled_Returns400()
    {
        using var factory = CreateFactory();
        factory.AppControl.GetConfigurationAsync().Returns(new AppConfigurationDtoV1 { VotingDisabled = true });
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsync("/api/keycloak/users/bob/vote", content: null);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        await factory.UserVotes.DidNotReceive().TryVoteAsync(Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    [DataRow("nobody")]
    [DataRow("carol")]
    public async Task Vote_ForUnknownOrDisabledUser_Returns404(string target)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsync($"/api/keycloak/users/{target}/vote", content: null);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [TestMethod]
    public async Task Vote_WhileTargetBlocked_Returns400AndCountsNoVoteCast()
    {
        using var factory = CreateFactory();
        factory.UserVotes.TryVoteAsync(Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>()).Returns(false);
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsync("/api/keycloak/users/bob/vote", content: null);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        await factory.UserVotes.DidNotReceive().IncrementVotesCastAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    [DataRow(typeof(HttpRequestException))]
    [DataRow(typeof(InvalidOperationException))]
    [DataRow(typeof(System.Text.Json.JsonException))]
    [DataRow(typeof(TaskCanceledException))]
    [DataRow(typeof(FileNotFoundException))]
    public async Task Vote_WhenKeycloakFails_Returns502(Type exceptionType)
    {
        using var factory = CreateFactory();
        factory.Keycloak.FindUserAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<KeycloakUser?>(_ => throw (Exception)Activator.CreateInstance(exceptionType)!);
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsync("/api/keycloak/users/bob/vote", content: null);

        Assert.AreEqual(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [TestMethod]
    public async Task GetUsers_ReturnsOnlyUsernamesOfEnabledUsers()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.GetAsync("/api/keycloak/users");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var users = body.RootElement.EnumerateArray().ToList();
        CollectionAssert.AreEqual(
            new[] { "alice", "bob" },
            users.Select(u => u.GetProperty("username").GetString()).ToArray());
        Assert.IsTrue(
            users.All(u => u.EnumerateObject().Select(p => p.Name).SequenceEqual(new[] { "username" })),
            "Each user must carry the username and nothing else.");
    }

    [TestMethod]
    [DataRow(typeof(InvalidOperationException))]
    [DataRow(typeof(System.Text.Json.JsonException))]
    [DataRow(typeof(TaskCanceledException))]
    public async Task GetUsers_WhenKeycloakFails_Returns502(Type exceptionType)
    {
        using var factory = CreateFactory();
        factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<KeycloakUser>>(_ => throw (Exception)Activator.CreateInstance(exceptionType)!);
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.GetAsync("/api/keycloak/users");

        Assert.AreEqual(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [TestMethod]
    public async Task Spin_ByUserWithoutPendingSpin_Returns403()
    {
        using var factory = CreateFactory();
        factory.Wheel.GetPendingSpin().Returns(new PendingSpin("bob", ["Stream", "Coach"]));
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsJsonAsync("/api/wheel/spin", new { selectedUser = "alice", result = "Stream" });

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
        factory.Wheel.DidNotReceive().TryClaimPendingSpin(Arg.Any<PendingSpin>());
        await factory.Wheel.DidNotReceive().NotifySpinResultAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [TestMethod]
    public async Task Spin_WithResultThatIsNoOption_Returns400AndKeepsSpin()
    {
        using var factory = CreateFactory();
        factory.Wheel.GetPendingSpin().Returns(new PendingSpin("alice", ["Stream", "Coach"]));
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsJsonAsync("/api/wheel/spin", new { result = "Free pizza" });

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        factory.Wheel.DidNotReceive().TryClaimPendingSpin(Arg.Any<PendingSpin>());
    }

    [TestMethod]
    public async Task Spin_AfterOptionsChanged_AcceptsResultFromOpenedWheel()
    {
        using var factory = CreateFactory();
        var pending = new PendingSpin("alice", ["Stream", "Coach"]);
        factory.Wheel.GetPendingSpin().Returns(pending);
        factory.Wheel.TryClaimPendingSpin(pending).Returns(true);
        factory.Wheel.GetOptionsAsync().Returns(["Something new"]);
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsJsonAsync("/api/wheel/spin", new { selectedUser = "bob", result = "Coach" });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        await factory.Wheel.Received(1).NotifySpinResultAsync("alice", "Coach");
    }

    [TestMethod]
    public async Task Open_StoresCurrentOptionsWithPendingSpin()
    {
        using var factory = CreateFactory();
        factory.Wheel.GetOptionsAsync().Returns(["Stream", "Coach"]);
        using var client = factory.CreateClient(TestTokens.Admin());

        var response = await client.PostAsJsonAsync("/api/wheel/open", new { selectedUser = "bob" });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        factory.Wheel.Received(1).SetPendingSpin("bob", Arg.Is<IReadOnlyList<string>>(o => o.SequenceEqual(new[] { "Stream", "Coach" })));
    }
}
