using NSubstitute;
using System.Net;
using System.Net.Http.Json;
using TheGateKeeper.Server.Keycloak;
using TheGatekeeper.Contracts;

namespace TheGatekeeper.Server.Tests;

[TestClass]
public sealed class VotingAndWheelEndpointTests
{
    private static readonly KeycloakUser[] Users =
    [
        new("id-alice", "alice", "Alice", null, Enabled: true),
        new("id-bob", "bob", "Bob", null, Enabled: true),
        new("id-carol", "carol", null, null, Enabled: false),
    ];

    private static GateKeeperApiFactory CreateFactory()
    {
        var factory = new GateKeeperApiFactory();
        factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns(Users);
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
    public async Task Spin_ByUserWithoutPendingSpin_Returns403()
    {
        using var factory = CreateFactory();
        factory.Wheel.GetOptionsAsync().Returns(["Stream", "Coach"]);
        factory.Wheel.TryClaimPendingSpin("alice").Returns((string?)null);
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsJsonAsync("/api/wheel/spin", new { selectedUser = "bob", result = "Stream" });

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
        await factory.Wheel.DidNotReceive().NotifySpinResultAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [TestMethod]
    public async Task Spin_WithResultThatIsNoOption_Returns400()
    {
        using var factory = CreateFactory();
        factory.Wheel.GetOptionsAsync().Returns(["Stream", "Coach"]);
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsJsonAsync("/api/wheel/spin", new { result = "Free pizza" });

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        factory.Wheel.DidNotReceive().TryClaimPendingSpin(Arg.Any<string>());
    }

    [TestMethod]
    public async Task Spin_ByPendingUser_NotifiesWithCallerNotRequestBody()
    {
        using var factory = CreateFactory();
        factory.Wheel.GetOptionsAsync().Returns(["Stream", "Coach"]);
        factory.Wheel.TryClaimPendingSpin("alice").Returns("alice");
        using var client = factory.CreateClient(TestTokens.User("alice"));

        var response = await client.PostAsJsonAsync("/api/wheel/spin", new { selectedUser = "bob", result = "Coach" });

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        await factory.Wheel.Received(1).NotifySpinResultAsync("alice", "Coach");
    }
}
