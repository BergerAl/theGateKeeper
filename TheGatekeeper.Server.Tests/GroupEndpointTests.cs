using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Driver;
using NSubstitute;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.Entries;
using TheGateKeeper.Server.Groups;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.Places;
using TheGateKeeper.Server.Recipes;
using TheGatekeeper.Contracts;

namespace TheGatekeeper.Server.Tests;

[TestClass]
public sealed class GroupEndpointTests
{
    private const string UnknownId = "0123456789abcdef01234567";

    /// <summary>
    /// alice is the member, stranger is in no group, carol is disabled.
    /// </summary>
    private static GateKeeperApiFactory CreateFactory(int extraUsers = 0)
    {
        KeycloakUser[] users =
        [
            new("id-alice", "alice", Enabled: true),
            new("id-bob", "bob", Enabled: true),
            new("id-carol", "carol", Enabled: false),
            .. Enumerable.Range(0, extraUsers).Select(i => new KeycloakUser($"id-user{i}", $"user{i}", Enabled: true)),
        ];
        var factory = new GateKeeperApiFactory();
        factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns(users);
        factory.Keycloak.FindUserAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => users.FirstOrDefault(u => string.Equals(u.Username, call.ArgAt<string>(0), StringComparison.OrdinalIgnoreCase)));
        return factory;
    }

    private static string? TokenOf(string caller) => caller switch
    {
        "nobody" => null,
        "forged" => TestTokens.ForgedAdmin(),
        "stranger" => TestTokens.User("stranger"),
        "member" => TestTokens.User("alice"),
        "admin" => TestTokens.Admin(),
        _ => throw new ArgumentOutOfRangeException(nameof(caller)),
    };

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = body is null ? null : JsonContent.Create(body) };
        return await client.SendAsync(request);
    }

    private static async Task<string[]> MyGroupIdsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<MyGroupDtoV1[]>("/api/groups/mine"))!.Select(g => g.Id).ToArray();

    [TestMethod]
    [DataRow("GET", "/api/groups", HttpStatusCode.OK)]
    [DataRow("POST", "/api/groups", HttpStatusCode.Created)]
    [DataRow("PUT", "/api/groups/{id}", HttpStatusCode.NoContent)]
    [DataRow("DELETE", "/api/groups/{id}", HttpStatusCode.NoContent)]
    [DataRow("POST", "/api/groups/{id}/members", HttpStatusCode.NoContent)]
    [DataRow("DELETE", "/api/groups/{id}/members/id-alice", HttpStatusCode.NoContent)]
    public async Task AdminEndpoint_OnlyTheAdminGetsThrough(string method, string path, HttpStatusCode adminResult)
    {
        foreach (var (caller, expected) in new[]
        {
            ("nobody", HttpStatusCode.Unauthorized),
            ("forged", HttpStatusCode.Unauthorized),
            ("stranger", HttpStatusCode.Forbidden),
            ("member", HttpStatusCode.Forbidden),
            ("admin", adminResult),
        })
        {
            using var factory = CreateFactory();
            var id = factory.Groups.Add("Family", "id-alice");
            using var client = factory.CreateClient(TokenOf(caller));

            // One body that fits every endpoint. The stranger and the member try to add themselves.
            using var response = await SendAsync(client, method, path.Replace("{id}", id), method is "POST" or "PUT"
                ? new { name = "New name", username = "bob" }
                : null);

            Assert.AreEqual(expected, response.StatusCode, caller);
            if (caller != "admin")
            {
                Assert.AreEqual(1, factory.Groups.Count, caller);
                Assert.AreEqual("Family", factory.Groups.Find(id)!.Name, caller);
                CollectionAssert.AreEqual(new[] { "id-alice" }, factory.Groups.Find(id)!.MemberIds, caller);
            }
        }
    }

    [TestMethod]
    [DataRow("nobody", HttpStatusCode.Unauthorized, "")]
    [DataRow("forged", HttpStatusCode.Unauthorized, "")]
    [DataRow("stranger", HttpStatusCode.OK, "[]")]
    [DataRow("member", HttpStatusCode.OK, """[{"id":"{id}","name":"Family"}]""")]
    [DataRow("admin", HttpStatusCode.OK, "[]")]
    public async Task Mine_ShowsOnlyIdAndNameOfOwnGroups(string caller, HttpStatusCode expected, string expectedBody)
    {
        using var factory = CreateFactory();
        var id = factory.Groups.Add("Family", "id-alice", "id-bob");
        factory.Groups.Add("Friends", "id-bob");
        using var client = factory.CreateClient(TokenOf(caller));

        using var response = await client.GetAsync("/api/groups/mine");

        Assert.AreEqual(expected, response.StatusCode);
        Assert.AreEqual(expectedBody.Replace("{id}", id), await response.Content.ReadAsStringAsync());
    }

    [TestMethod]
    public async Task RemovedMember_LosesAccessWithTheNextRequest()
    {
        using var factory = CreateFactory();
        var id = factory.Groups.Add("Family", "id-alice", "id-bob");
        using var admin = factory.CreateClient(TestTokens.Admin());
        using var alice = factory.CreateClient(TestTokens.User("alice"));
        CollectionAssert.AreEqual(new[] { id }, await MyGroupIdsAsync(alice));

        using var removed = await admin.DeleteAsync($"/api/groups/{id}/members/id-alice");

        Assert.AreEqual(HttpStatusCode.NoContent, removed.StatusCode);
        CollectionAssert.AreEqual(Array.Empty<string>(), await MyGroupIdsAsync(alice));
        CollectionAssert.AreEqual(new[] { "id-bob" }, factory.Groups.Find(id)!.MemberIds);

        using var added = await SendAsync(admin, "POST", $"/api/groups/{id}/members", new { username = "Alice" });
        Assert.AreEqual(HttpStatusCode.NoContent, added.StatusCode);
        CollectionAssert.AreEqual(new[] { id }, await MyGroupIdsAsync(alice));

        using var deleted = await admin.DeleteAsync($"/api/groups/{id}");
        Assert.AreEqual(HttpStatusCode.NoContent, deleted.StatusCode);
        CollectionAssert.AreEqual(Array.Empty<string>(), await MyGroupIdsAsync(alice));
    }

    [TestMethod]
    [DataRow(UnknownId)]
    [DataRow("not-an-id")]
    [DataRow("%7B%22$ne%22:null%7D")]
    public async Task UnknownOrMalformedGroupId_Returns404(string id)
    {
        using var factory = CreateFactory();
        factory.Groups.Add("Family", "id-alice");
        using var client = factory.CreateClient(TestTokens.Admin());

        foreach (var (method, path, body) in new (string, string, object?)[]
        {
            ("PUT", $"/api/groups/{id}", new { name = "x" }),
            ("DELETE", $"/api/groups/{id}", null),
            ("POST", $"/api/groups/{id}/members", new { username = "bob" }),
            ("DELETE", $"/api/groups/{id}/members/id-alice", null),
        })
        {
            using var response = await SendAsync(client, method, path, body);
            Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode, $"{method} {path}");
        }
        Assert.AreEqual(1, factory.Groups.Count);
    }

    [TestMethod]
    public async Task RemovingANonMember_ChangesNothing()
    {
        using var factory = CreateFactory();
        var id = factory.Groups.Add("Family", "id-alice");
        using var client = factory.CreateClient(TestTokens.Admin());

        foreach (var userId in new[] { "id-bob", "%7B%22$ne%22:null%7D", new string('x', 2000) })
        {
            using var response = await client.DeleteAsync($"/api/groups/{id}/members/{userId}");
            Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        }
        CollectionAssert.AreEqual(new[] { "id-alice" }, factory.Groups.Find(id)!.MemberIds);
    }

    [TestMethod]
    [DataRow("nobody-here", HttpStatusCode.NotFound)]
    [DataRow("carol", HttpStatusCode.NotFound)]
    [DataRow("id-bob", HttpStatusCode.NotFound)]
    [DataRow("  ", HttpStatusCode.BadRequest)]
    [DataRow(null, HttpStatusCode.BadRequest)]
    public async Task AddMember_AcceptsOnlyEnabledKeycloakUsers(string? username, HttpStatusCode expected)
    {
        using var factory = CreateFactory();
        var id = factory.Groups.Add("Family");
        using var client = factory.CreateClient(TestTokens.Admin());

        using var response = await SendAsync(client, "POST", $"/api/groups/{id}/members", new { username });

        Assert.AreEqual(expected, response.StatusCode);
        Assert.AreEqual(0, factory.Groups.Find(id)!.MemberIds.Count);
    }

    [TestMethod]
    public async Task List_ShowsUsernamesOnlyAndKeepsMembersWithoutAccount()
    {
        using var factory = CreateFactory();
        var id = factory.Groups.Add("Family", "id-gone", "id-alice");
        using var client = factory.CreateClient(TestTokens.Admin());

        var body = await client.GetStringAsync("/api/groups");

        Assert.AreEqual($$"""[{"id":"{{id}}","name":"Family","members":[{"userId":"id-gone","username":null,"accountDeleted":true},{"userId":"id-alice","username":"alice","accountDeleted":false}],"isBeingDeleted":false}]""", body);
    }

    [TestMethod]
    [DataRow("Family", "Family")]
    [DataRow("  Family  ", "Family")]
    [DataRow("<img src=x onerror=alert(1)>", "<img src=x onerror=alert(1)>")]
    [DataRow("12345678901234567890123456789012345678901234567890", "12345678901234567890123456789012345678901234567890")]
    [DataRow("123456789012345678901234567890123456789012345678901", null)]
    [DataRow("The \u00A0  Smiths", "The Smiths")]
    [DataRow("\U0001F468\u200D\U0001F469\u200D\U0001F467", "\U0001F468\u200D\U0001F469\u200D\U0001F467")]
    [DataRow("two\nlines", null)]
    [DataRow("two\u2028lines", null)]
    [DataRow("tab\tbed", null)]
    [DataRow("Fam\u202Eily", null)]
    [DataRow("Fam\u2066ily", null)]
    [DataRow("\u200B\u200D", null)]
    [DataRow("\u3164", null)]
    [DataRow("\u0301", null)]
    [DataRow("   ", null)]
    [DataRow(null, null)]
    public async Task GroupName_IsTrimmedLimitedAndStoredAsWritten(string? sent, string? stored)
    {
        using var factory = CreateFactory();
        var id = factory.Groups.Add("Old name");
        using var client = factory.CreateClient(TestTokens.Admin());

        using var renamed = await SendAsync(client, "PUT", $"/api/groups/{id}", new { name = sent });
        var renamedTo = factory.Groups.Find(id)!.Name;
        // Two groups cannot share a name.
        using var moved = await SendAsync(client, "PUT", $"/api/groups/{id}", new { name = "Out of the way" });
        using var created = await SendAsync(client, "POST", "/api/groups", new { name = sent });

        Assert.AreEqual(stored is null ? HttpStatusCode.BadRequest : HttpStatusCode.Created, created.StatusCode);
        Assert.AreEqual(stored is null ? HttpStatusCode.BadRequest : HttpStatusCode.NoContent, renamed.StatusCode);
        Assert.AreEqual(stored ?? "Old name", renamedTo);
        if (stored is not null)
        {
            Assert.AreEqual(stored, (await created.Content.ReadFromJsonAsync<GroupDtoV1>())!.Name);
        }
    }

    [TestMethod]
    public async Task DuplicateName_Returns409ForCreateAndRename()
    {
        using var factory = CreateFactory();
        factory.Groups.Add("Family");
        var friends = factory.Groups.Add("Friends");
        using var client = factory.CreateClient(TestTokens.Admin());

        using var create = await SendAsync(client, "POST", "/api/groups", new { name = " fAMILY " });
        using var rename = await SendAsync(client, "PUT", $"/api/groups/{friends}", new { name = "family" });
        using var ownName = await SendAsync(client, "PUT", $"/api/groups/{friends}", new { name = "FRIENDS" });

        Assert.AreEqual(HttpStatusCode.Conflict, create.StatusCode);
        Assert.AreEqual("""{"message":"There is already a group with this name."}""", await create.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.Conflict, rename.StatusCode);
        Assert.AreEqual(HttpStatusCode.NoContent, ownName.StatusCode);
        Assert.AreEqual(2, factory.Groups.Count);
        Assert.AreEqual("FRIENDS", factory.Groups.Find(friends)!.Name);
    }

    [TestMethod]
    public async Task Mine_WithTokenWithoutUserId_Returns401()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(TestTokens.Create("alice", [], withSubject: false));

        Assert.AreEqual(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/groups/mine")).StatusCode);
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("{\"name\":")]
    [DataRow("{\"name\":{\"$ne\":null}}")]
    public async Task Create_WithMalformedBody_Returns400(string json)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient(TestTokens.Admin());

        using var response = await client.PostAsync("/api/groups", new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual(0, factory.Groups.Count);
    }

    [TestMethod]
    public async Task Create_AboveTheLimit_Returns409()
    {
        using var factory = CreateFactory();
        for (var i = 0; i < GroupRepository.MaxGroups - 1; i++)
        {
            factory.Groups.Add($"Group {i}");
        }
        using var client = factory.CreateClient(TestTokens.Admin());

        using var last = await SendAsync(client, "POST", "/api/groups", new { name = "Last" });
        using var tooMany = await SendAsync(client, "POST", "/api/groups", new { name = "Too many" });

        Assert.AreEqual(HttpStatusCode.Created, last.StatusCode);
        Assert.AreEqual(HttpStatusCode.Conflict, tooMany.StatusCode);
        Assert.AreEqual(GroupRepository.MaxGroups, factory.Groups.Count);
    }

    [TestMethod]
    public async Task ConcurrentAdds_LoseNobodyAndRespectTheLimit()
    {
        const int Candidates = GroupRepository.MaxMembers + 10;
        using var factory = CreateFactory(extraUsers: Candidates);
        var small = factory.Groups.Add("Small", "id-alice");
        var full = factory.Groups.Add("Full");
        using var client = factory.CreateClient(TestTokens.Admin());

        var smallAdds = await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            SendAsync(client, "POST", $"/api/groups/{small}/members", new { username = $"user{i % 10}" })));
        var fullAdds = await Task.WhenAll(Enumerable.Range(0, Candidates).Select(i =>
            SendAsync(client, "POST", $"/api/groups/{full}/members", new { username = $"user{i}" })));

        Assert.IsTrue(smallAdds.All(r => r.StatusCode == HttpStatusCode.NoContent));
        CollectionAssert.AreEquivalent(
            Enumerable.Range(0, 10).Select(i => $"id-user{i}").Append("id-alice").ToArray(),
            factory.Groups.Find(small)!.MemberIds);
        Assert.AreEqual(GroupRepository.MaxMembers, factory.Groups.Find(full)!.MemberIds.Count);
        Assert.AreEqual(10, fullAdds.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        // Someone who is already in a full group can be added again.
        var existing = factory.Groups.Find(full)!.MemberIds[0]["id-".Length..];
        using var again = await SendAsync(client, "POST", $"/api/groups/{full}/members", new { username = existing });
        Assert.AreEqual(HttpStatusCode.NoContent, again.StatusCode);
    }

    [TestMethod]
    public async Task RateLimit_CountsPerUserAndIgnoresForwardedFor()
    {
        using var factory = CreateFactory();
        using var alice = factory.CreateClient(TestTokens.User("alice"));
        using var bob = factory.CreateClient(TestTokens.User("bob"));

        for (var i = 0; i < UserRateLimit.RequestsPerMinute; i++)
        {
            Assert.AreEqual(HttpStatusCode.OK, (await alice.GetAsync("/api/groups/mine")).StatusCode);
        }
        // A new token of the same user and another address change nothing.
        using var again = factory.CreateClient(TestTokens.User("alice"));
        again.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.7");
        using var rejected = await again.GetAsync("/api/groups/mine");

        Assert.AreEqual(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.IsNotNull(rejected.Headers.RetryAfter);
        Assert.AreEqual(HttpStatusCode.OK, (await bob.GetAsync("/api/groups/mine")).StatusCode);
    }

    [TestMethod]
    public async Task DatabaseError_IsAnsweredWithAGeneralMessage()
    {
        using var factory = CreateFactory();
        var id = factory.Groups.Add("Family", "id-alice");
        factory.Groups.Failure = new MongoException("secret-host.example.net refused");
        using var client = factory.CreateClient(TestTokens.Admin());

        foreach (var (method, path, body) in new (string, string, object?)[]
        {
            ("GET", "/api/groups/mine", null),
            ("GET", "/api/groups", null),
            ("PUT", $"/api/groups/{id}", new { name = "x" }),
        })
        {
            using var response = await SendAsync(client, method, path, body);
            Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode);
            var text = await response.Content.ReadAsStringAsync();
            StringAssert.Contains(text, "The request failed.");
            Assert.IsFalse(text.Contains("secret-host"), text);
        }
    }

    [TestMethod]
    public async Task KeycloakError_StillListsAndRemovesMembersButAddsNobody()
    {
        using var factory = CreateFactory();
        var id = factory.Groups.Add("Family", "id-alice", "id-gone");
        factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns<IReadOnlyList<KeycloakUser>>(_ => throw new HttpRequestException("secret-host"));
        factory.Keycloak.FindUserAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns<KeycloakUser?>(_ => throw new TaskCanceledException());
        using var client = factory.CreateClient(TestTokens.Admin());

        using var list = await client.GetAsync("/api/groups");
        using var add = await SendAsync(client, "POST", $"/api/groups/{id}/members", new { username = "bob" });

        using var remove = await client.DeleteAsync($"/api/groups/{id}/members/id-gone");

        Assert.AreEqual(HttpStatusCode.OK, list.StatusCode);
        Assert.AreEqual($$"""[{"id":"{{id}}","name":"Family","members":[{"userId":"id-alice","username":null,"accountDeleted":false},{"userId":"id-gone","username":null,"accountDeleted":false}],"isBeingDeleted":false}]""",
            await list.Content.ReadAsStringAsync());
        Assert.AreEqual(HttpStatusCode.NoContent, remove.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadGateway, add.StatusCode);
        CollectionAssert.AreEqual(new[] { "id-alice" }, factory.Groups.Find(id)!.MemberIds);
    }
}

[TestClass]
public sealed class GroupMembershipTests
{
    private static ClaimsPrincipal Caller(string? subject, bool verified = true) =>
        new(new ClaimsIdentity(subject is null ? [] : [new Claim("sub", subject)], verified ? "Bearer" : null));

    [TestMethod]
    public async Task FindGroup_DependsOnTheVerifiedCallerAndTheDatabase()
    {
        var groups = new InMemoryGroups();
        var family = groups.Add("Family", "id-alice", "");
        var friends = groups.Add("Friends", "id-bob");
        var membership = new GroupMembership(groups.Client);

        Assert.AreEqual(family, (await membership.FindGroupAsync(Caller("id-alice"), family, default))?.Id);
        Assert.AreEqual(family, (await membership.FindGroupAsync(Caller("id-alice"), family.ToUpperInvariant(), default))?.Id, "the id as stored");
        Assert.IsNull(await membership.FindGroupAsync(Caller("id-alice"), friends, default), "other group");
        Assert.IsNull(await membership.FindGroupAsync(Caller("id-alice", verified: false), family, default), "unverified");
        Assert.IsNull(await membership.FindGroupAsync(Caller(null), family, default), "no user id");
        Assert.IsNull(await membership.FindGroupAsync(Caller(""), family, default), "empty user id");
        foreach (var id in new[] { null, "", "not-an-id", "0123456789abcdef01234567" })
        {
            Assert.IsNull(await membership.FindGroupAsync(Caller("id-alice"), id, default), id);
        }

        await new GroupRepository(groups.Client, TimeProvider.System).RemoveMemberAsync(family, "id-alice", default);
        Assert.IsNull(await membership.FindGroupAsync(Caller("id-alice"), family, default), "removed");
    }

    [TestMethod]
    public void Membership_TakesNoUserIdAsText()
    {
        // A user id from a request body must never decide what the caller may see.
        foreach (var method in typeof(IGroupMembership).GetMethods())
        {
            Assert.AreEqual(typeof(ClaimsPrincipal), method.GetParameters()[0].ParameterType, method.Name);
            Assert.IsFalse(method.GetParameters().Any(p => p.Name!.Contains("user", StringComparison.OrdinalIgnoreCase)), method.Name);
        }
    }
}

[TestClass]
public sealed class StartUpServiceTests
{
    internal static GroupDeletion NothingToRelease() => Deletion(new InMemoryGroups().Client);

    internal static GroupDeletion Deletion(IMongoClient client) =>
        new(
            new GroupRepository(client, TimeProvider.System),
            [new GroupEntries<RecipeDaoV1>(client, RecipeDaoV1.CollectionName), new GroupEntries<PlaceDaoV1>(client, PlaceDaoV1.CollectionName)],
            NullLogger<GroupDeletion>.Instance);

    [TestMethod]
    public async Task GroupIndexes_AreCreatedAlthoughTheOtherStepsFail()
    {
        var client = Substitute.For<IMongoClient>();
        var database = Substitute.For<IMongoDatabase>();
        client.GetDatabase("gateKeeper").Returns(database);
        database.CreateCollectionAsync(Arg.Any<string>(), Arg.Any<CreateCollectionOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new MongoException("down")));
        var groups = Substitute.For<IMongoCollection<GroupDaoV1>>();
        database.GetCollection<GroupDaoV1>("groups").Returns(groups);

        await new StartUpService(client, NothingToRelease(), NullLogger<StartUpService>.Instance).StartAsync(default);

        await groups.Indexes.Received(1).CreateOneAsync(Arg.Is<CreateIndexModel<GroupDaoV1>>(m => m.Options.Name == "memberIds"), Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>());
        await groups.Indexes.Received(1).CreateOneAsync(
            Arg.Is<CreateIndexModel<GroupDaoV1>>(m => m.Options.Name == "name_unique" && m.Options.Unique == true && m.Options.Collation.Strength == CollationStrength.Secondary),
            Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task OneGroupIndexFails_TheOtherIsStillCreated()
    {
        var client = Substitute.For<IMongoClient>();
        var groups = client.GetDatabase("gateKeeper").GetCollection<GroupDaoV1>("groups");
        groups.Indexes.CreateOneAsync(Arg.Is<CreateIndexModel<GroupDaoV1>>(m => m.Options.Name == "memberIds"), Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new MongoException("down")));

        await new StartUpService(client, NothingToRelease(), NullLogger<StartUpService>.Instance).StartAsync(default);

        await groups.Indexes.Received(1).CreateOneAsync(Arg.Is<CreateIndexModel<GroupDaoV1>>(m => m.Options.Name == "name_unique"), Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task GroupIndexFailure_StopsNeitherTheStartNorTheOtherSteps()
    {
        var client = Substitute.For<IMongoClient>();
        var database = Substitute.For<IMongoDatabase>();
        client.GetDatabase("gateKeeper").Returns(database);
        database.GetCollection<GroupDaoV1>("groups").Returns(_ => throw new MongoException("down"));

        await new StartUpService(client, NothingToRelease(), NullLogger<StartUpService>.Instance).StartAsync(default);

        await database.Received(1).CreateCollectionAsync("players", Arg.Any<CreateCollectionOptions>(), Arg.Any<CancellationToken>());
    }
}
