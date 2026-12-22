using System.Security.Claims;
using TheGateKeeper.Server;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.WheelService;
using TheGatekeeper.Contracts;
using NSubstitute;
using Microsoft.Extensions.Logging.Abstractions;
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
    public void TryClaimPendingSpin_ByOtherUser_ReturnsNullAndKeepsPending()
    {
        var service = CreateService();
        service.SetPendingSpinUser("bob");

        Assert.IsNull(service.TryClaimPendingSpin("alice"));
        Assert.AreEqual("bob", service.GetPendingSpinUser());
    }

    [TestMethod]
    public void TryClaimPendingSpin_ConcurrentClaims_OnlyOneSucceeds()
    {
        var service = CreateService();
        service.SetPendingSpinUser("bob");

        var winners = Enumerable.Range(0, 64)
            .AsParallel()
            .Select(_ => service.TryClaimPendingSpin("BOB"))
            .Count(result => result is not null);

        Assert.AreEqual(1, winners);
        Assert.IsNull(service.GetPendingSpinUser());
    }
}
