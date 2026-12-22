using NSubstitute;
using System.Net;
using System.Net.Http.Json;
using TheGatekeeper.Contracts;

namespace TheGatekeeper.Server.Tests;

[TestClass]
public sealed class AuthorizationTests
{
    private static readonly AppConfigurationDtoV1 ValidConfig = new()
    {
        DisplayedView = DisplayedView.DefaultPage,
        VotingDisabled = false,
        VoteBlockCooldownSeconds = 1,
        EnabledTabs = ["LeagueStandings"],
    };

    [TestMethod]
    public async Task UpdateConfiguration_WithoutToken_Returns401()
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(token: null);

        var response = await client.PutAsJsonAsync("/api/AppConfiguration", ValidConfig);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        await factory.AppControl.DidNotReceive().UpdateConfigurationAsync(Arg.Any<AppConfigurationDtoV1>());
    }

    [TestMethod]
    public async Task UpdateConfiguration_WithForgedAdminToken_Returns401()
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(TestTokens.ForgedAdmin());

        var response = await client.PutAsJsonAsync("/api/AppConfiguration", ValidConfig);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        await factory.AppControl.DidNotReceive().UpdateConfigurationAsync(Arg.Any<AppConfigurationDtoV1>());
    }

    [TestMethod]
    public async Task UpdateConfiguration_WithExpiredAdminToken_Returns401()
    {
        using var factory = new GateKeeperApiFactory();
        var token = TestTokens.Create("admin", ["Admin"], expires: DateTime.UtcNow.AddHours(-1));
        using var client = factory.CreateClient(token);

        var response = await client.PutAsJsonAsync("/api/AppConfiguration", ValidConfig);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task UpdateConfiguration_WithAdminTokenForOtherAudience_Returns401()
    {
        using var factory = new GateKeeperApiFactory();
        var token = TestTokens.Create("admin", ["Admin"], audience: "account");
        using var client = factory.CreateClient(token);

        var response = await client.PutAsJsonAsync("/api/AppConfiguration", ValidConfig);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task UpdateConfiguration_WithAdminTokenFromOtherIssuer_Returns401()
    {
        using var factory = new GateKeeperApiFactory();
        var token = TestTokens.Create("admin", ["Admin"], issuer: "https://auth.test.local/realms/master");
        using var client = factory.CreateClient(token);

        var response = await client.PutAsJsonAsync("/api/AppConfiguration", ValidConfig);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task UpdateConfiguration_WithUserToken_Returns403()
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(TestTokens.User());

        var response = await client.PutAsJsonAsync("/api/AppConfiguration", ValidConfig);

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
        await factory.AppControl.DidNotReceive().UpdateConfigurationAsync(Arg.Any<AppConfigurationDtoV1>());
    }

    [TestMethod]
    public async Task UpdateConfiguration_WithAdminToken_UpdatesConfiguration()
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(TestTokens.Admin());

        var response = await client.PutAsJsonAsync("/api/AppConfiguration", ValidConfig);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        await factory.AppControl.Received(1).UpdateConfigurationAsync(Arg.Any<AppConfigurationDtoV1>());
    }

    [TestMethod]
    public async Task UpdateConfiguration_WithNegativeCooldown_Returns400()
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(TestTokens.Admin());
        var config = new AppConfigurationDtoV1 { VoteBlockCooldownSeconds = -1 };

        var response = await client.PutAsJsonAsync("/api/AppConfiguration", config);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    public async Task ResetVotes_WithRealmAdminClientRole_Succeeds()
    {
        using var factory = new GateKeeperApiFactory();
        var token = TestTokens.Create("keeper", realmRoles: [], realmManagementRoles: ["realm-admin"]);
        using var client = factory.CreateClient(token);

        var response = await client.PostAsync("/api/keycloak/userVotes/reset", content: null);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        await factory.UserVotes.Received(1).ResetAsync(Arg.Any<CancellationToken>());
    }

    [TestMethod]
    [DataRow("/api/keycloak/userVotes/reset")]
    [DataRow("/api/notifications/broadcast")]
    [DataRow("/api/wheel/open")]
    public async Task AdminEndpoints_WithUserToken_Return403(string path)
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(TestTokens.User());

        var response = await client.PostAsJsonAsync(path, new { title = "t", body = "b", selectedUser = "bob" });

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [TestMethod]
    public async Task UpdateWheelOptions_WithUserToken_Returns403()
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(TestTokens.User());

        var response = await client.PutAsJsonAsync("/api/wheel/options", new { options = new[] { "a", "b" } });

        Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
        await factory.Wheel.DidNotReceive().SaveOptionsAsync(Arg.Any<List<string>>());
    }

    [TestMethod]
    [DataRow("/api/keycloak/users")]
    [DataRow("/api/keycloak/userVotes")]
    public async Task MemberEndpoints_WithoutToken_Return401(string path)
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(token: null);

        var response = await client.GetAsync(path);

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task SetApiKey_EndpointWasRemoved_Returns404()
    {
        using var factory = new GateKeeperApiFactory();
        using var client = factory.CreateClient(TestTokens.Admin());

        var response = await client.PostAsJsonAsync("/api/TheGateKeeper/apiKey", "RGAPI-00000000-0000-0000-0000-000000000000");

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }
}
