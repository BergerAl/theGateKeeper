using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using TheGateKeeper.Server.Entries;
using TheGateKeeper.Server.Groups;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Places;
using TheGateKeeper.Server.Recipes;
using TheGatekeeper.Contracts;

namespace TheGatekeeper.Server.Tests;

[TestClass]
public sealed class PlaceEndpointTests
{
    private const string UnknownId = "0123456789abcdef01234567";
    private const string NotFoundBody = """{"message":"This place does not exist."}""";
    private const string MapsLink = "https://maps.app.goo.gl/AbC123xyz";
    private static readonly HttpStatusCode s_ok = HttpStatusCode.OK;

    /// <summary>
    /// alice and bob are in Family; carol is in no group, like the admin.
    /// </summary>
    private sealed class Setup : IDisposable
    {
        public GateKeeperApiFactory Factory { get; } = new();
        public InMemoryCollection<PlaceDaoV1> Places => Factory.Groups.Places;
        public string Family { get; }
        public HttpClient Alice { get; }
        public HttpClient Bob { get; }
        public HttpClient Carol { get; }
        public HttpClient Admin { get; }

        public Setup()
        {
            Family = Factory.Groups.Add("Family", "id-alice", "id-bob");
            Alice = Factory.CreateClient(TestTokens.User("alice"));
            Bob = Factory.CreateClient(TestTokens.User("bob"));
            Carol = Factory.CreateClient(TestTokens.User("carol"));
            Admin = Factory.CreateClient(TestTokens.Admin());
        }

        /// <summary>
        /// Stores a place directly, without the API.
        /// </summary>
        public string Add(string creator, string? groupId = null, string name = "Harbour", string? visitedOn = null)
        {
            var place = new PlaceDaoV1
            {
                Id = ObjectId.GenerateNewId().ToString(),
                CreatorId = $"id-{creator}",
                GroupId = groupId,
                Name = name,
                SearchText = EntryText.ToSearchForm(name),
                Visited = visitedOn is not null,
                VisitedOn = visitedOn,
            };
            Places.Add(place);
            return place.Id;
        }

        public PlaceDaoV1? Find(string id) => Places.All().FirstOrDefault(p => p.Id == id);

        public (bool Visited, string? On) StatusOf(string id) => (Find(id)!.Visited, Find(id)!.VisitedOn);

        public string Snapshot() => string.Join('\n', Places.All().Select(p => p.ToJson()));

        public void Dispose() => Factory.Dispose();
    }

    private static Dictionary<string, object?> Body(string? name = "Harbour", string? groupId = null, long? version = 1, params (string Key, object? Value)[] more)
    {
        var body = new Dictionary<string, object?> { ["name"] = name, ["groupId"] = groupId, ["version"] = version };
        foreach (var (key, value) in more)
        {
            body[key] = value;
        }
        return body;
    }

    private static object Status(bool visited, string? visitedOn = null, bool oldVisited = false, string? oldVisitedOn = null) =>
        new { visited, visitedOn, oldVisited, oldVisitedOn };

    private static async Task<(HttpStatusCode Status, string Text)> SendAsync(HttpClient client, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/places" + path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<string[]> NamesAsync(HttpClient client, string query = "")
    {
        var (status, text) = await SendAsync(client, "GET", query);
        Assert.AreEqual(s_ok, status, text);
        return Read<PlacePageDtoV1>(text).Places.Select(p => p.Name).ToArray();
    }

    private static T Read<T>(string text) => JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!;

    private static string Day(int fromToday) => DateTime.UtcNow.AddDays(fromToday).ToString("yyyy-MM-dd");

    private static string? TokenOf(string caller) => caller switch
    {
        "nobody" => null,
        "forged" => TestTokens.ForgedAdmin(),
        "stranger" => TestTokens.User("stranger"),
        "member" => TestTokens.User("bob"),
        "creator" => TestTokens.User("alice"),
        "former creator" => TestTokens.User("former"),
        "admin" => TestTokens.Admin(),
        _ => throw new ArgumentOutOfRangeException(nameof(caller)),
    };

    // The statuses belong to: nobody, forged, stranger, member, creator, admin outside the group.
    [TestMethod]
    [DataRow("GET", "", false, 401, 401, 200, 200, 200, 200)]
    [DataRow("GET", "/{id}", false, 401, 401, 404, 404, 200, 404)]
    [DataRow("PUT", "/{id}", false, 401, 401, 404, 404, 200, 404)]
    [DataRow("PUT", "/{id}/status", false, 401, 401, 404, 404, 204, 404)]
    [DataRow("DELETE", "/{id}", false, 401, 401, 404, 404, 204, 404)]
    [DataRow("GET", "", true, 401, 401, 200, 200, 200, 200)]
    [DataRow("GET", "/{id}", true, 401, 401, 404, 200, 200, 404)]
    [DataRow("PUT", "/{id}", true, 401, 401, 404, 200, 200, 404)]
    [DataRow("PUT", "/{id}/status", true, 401, 401, 404, 204, 204, 404)]
    [DataRow("DELETE", "/{id}", true, 401, 401, 404, 403, 204, 204)]
    [DataRow("POST", "", true, 401, 401, 403, 201, 201, 403)]
    [DataRow("POST", "", false, 401, 401, 201, 201, 201, 201)]
    public async Task EveryEndpoint_FollowsTheTablesOfThePlan(string method, string path, bool inGroup, int nobody, int forged, int stranger, int member, int creator, int admin)
    {
        foreach (var (caller, expected) in new[] { ("nobody", nobody), ("forged", forged), ("stranger", stranger), ("member", member), ("creator", creator), ("admin", admin) })
        {
            using var setup = new Setup();
            var groupId = inGroup ? setup.Family : null;
            var id = setup.Add("alice", groupId, "Secret beach");
            var before = setup.Snapshot();
            using var client = setup.Factory.CreateClient(TokenOf(caller));

            var (status, text) = await SendAsync(client, method, path.Replace("{id}", id), method is "POST" or "PUT"
                ? Body("Changed", groupId, 1, ("visited", true), ("oldVisited", false))
                : null);

            Assert.AreEqual(expected, (int)status, $"{caller}: {text}");
            var maySee = caller == "creator" || (caller == "member" && inGroup);
            if (!maySee)
            {
                Assert.IsFalse(text.Contains("Secret", StringComparison.Ordinal), $"{caller}: {text}");
            }
            if (expected == 404)
            {
                Assert.AreEqual(NotFoundBody, text, caller);
            }
            if (expected >= 400)
            {
                Assert.AreEqual(before, setup.Snapshot(), caller);
            }
            if (method == "GET" && path.Length == 0 && expected == 200)
            {
                CollectionAssert.AreEqual(maySee ? ["Secret beach"] : Array.Empty<string>(), Read<PlacePageDtoV1>(text).Places.Select(p => p.Name).ToArray(), caller);
            }
        }
    }

    private static readonly (string Method, string Path, object? Body)[] s_callsForOnePlace =
    [
        ("GET", "", null), ("PUT", "", Body()), ("PUT", "/status", Status(true)), ("PUT", "/status", Status(false)), ("DELETE", "", null),
    ];

    [TestMethod]
    public async Task UnknownMalformedAndForeignIds_GiveTheSameAnswer()
    {
        using var setup = new Setup();
        var foreign = setup.Add("carol", visitedOn: "2026-05-01");
        foreach (var id in new[] { UnknownId, foreign, "not-an-id", "%7B%22$ne%22:null%7D", new string('a', 500) })
        {
            foreach (var (method, path, body) in s_callsForOnePlace)
            {
                foreach (var client in new[] { setup.Alice, setup.Admin })
                {
                    var (status, text) = await SendAsync(client, method, $"/{id}{path}", body);
                    Assert.AreEqual(HttpStatusCode.NotFound, status, $"{method} {id}");
                    Assert.AreEqual(NotFoundBody, text);
                }
            }
        }
    }

    [TestMethod]
    public async Task FormerMembers_LoseEverythingAlsoTheirOwnGroupPlaces()
    {
        using var setup = new Setup();
        var group = setup.Factory.Groups.Add("Club", "id-former", "id-bob");
        var id = setup.Add("former", group);
        using var former = setup.Factory.CreateClient(TokenOf("former creator"));
        Assert.AreEqual(s_ok, (await SendAsync(former, "GET", $"/{id}")).Status);

        (await setup.Admin.DeleteAsync($"/api/groups/{group}/members/id-former")).Dispose();

        foreach (var (method, path, body) in s_callsForOnePlace.Append(("PUT", "", Body(groupId: group))))
        {
            var (status, text) = await SendAsync(former, method, $"/{id}{path}", body);
            Assert.AreEqual(HttpStatusCode.NotFound, status, method);
            Assert.AreEqual(NotFoundBody, text);
        }
        Assert.AreEqual(0, (await NamesAsync(former)).Length);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await SendAsync(former, "POST", "", Body(groupId: group))).Status);
        Assert.AreEqual(s_ok, (await SendAsync(setup.Bob, "GET", $"/{id}")).Status, "stays in the group");
    }

    [TestMethod]
    public async Task Move_NeedsTheRightAndMembershipOfTheTarget()
    {
        using var setup = new Setup();
        var shared = setup.Factory.Groups.Add("Both", "id-admin", "id-alice", "id-bob");
        var foreign = setup.Factory.Groups.Add("Foreign", "id-carol");
        var id = setup.Add("alice", shared);

        foreach (var target in new[] { null, setup.Family })
        {
            Assert.AreEqual(HttpStatusCode.Forbidden, (await SendAsync(setup.Bob, "PUT", $"/{id}", Body(groupId: target))).Status, "a member cannot move it");
            Assert.AreEqual(HttpStatusCode.Forbidden, (await SendAsync(setup.Admin, "PUT", $"/{id}", Body(groupId: target))).Status, "not personal, and not where the admin is no member");
        }

        // An unknown group and a foreign one cannot be told apart.
        var answers = new List<(HttpStatusCode, string)>();
        foreach (var target in new[] { foreign, UnknownId, "not-an-id", "" })
        {
            answers.Add(await SendAsync(setup.Alice, "PUT", $"/{id}", Body("Changed", target)));
            answers.Add(await SendAsync(setup.Alice, "POST", "", Body("New", target)));
        }
        Assert.AreEqual(1, answers.Distinct().Count());
        Assert.AreEqual(HttpStatusCode.Forbidden, answers[0].Item1);
        Assert.AreEqual(("Harbour", shared, 1), (setup.Find(id)!.Name, setup.Find(id)!.GroupId, setup.Places.All().Count));

        Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "PUT", $"/{id}", Body(groupId: setup.Family.ToUpperInvariant()))).Status);
        Assert.AreEqual(setup.Family, setup.Find(id)!.GroupId, "stored as the group has it, not as sent");
        Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "PUT", $"/{id}", Body(version: 2))).Status);
        Assert.AreEqual(HttpStatusCode.NotFound, (await SendAsync(setup.Bob, "GET", $"/{id}")).Status);
    }

    [TestMethod]
    public async Task CreateReadChangeDelete_KeepsAllFields()
    {
        using var setup = new Setup();
        var body = Body("  Caf\u00E9 \t Anker ", setup.Family, null,
            ("city", " Kiel  Nord "), ("category", "cafe"), ("mapsLink", MapsLink + "?g_st=ic"),
            ("links", new object?[] { new { label = " Menu ", link = "https://example.com/menu?a=1&b=2#top" }, new { link = "https://example.org" }, new { label = " ", link = "" }, null }),
            ("notes", "Book\r\nearly"), ("tags", new[] { "Cake", " cake ", "Quiet" }));

        var (status, text) = await SendAsync(setup.Alice, "POST", "", body);
        Assert.AreEqual(HttpStatusCode.Created, status, text);
        var created = Read<PlaceDtoV1>(text);
        Assert.IsTrue(created is
        {
            Name: "Caf\u00E9 Anker", City: "Kiel Nord", Category: "cafe", MapsLink: MapsLink + "?g_st=ic", Notes: "Book\nearly", Visited: false, VisitedOn: null,
            Version: 1, IsMine: true, MayDeleteAndMove: true, GroupName: "Family",
        }, text);
        Assert.AreEqual("Menu|https://example.com/menu?a=1&b=2#top, |https://example.org/", string.Join(", ", created.Links.Select(l => $"{l.Label}|{l.Link}")));
        CollectionAssert.AreEqual(new[] { "cake", "quiet" }, created.Tags);
        Assert.IsFalse(text.Contains("id-alice", StringComparison.Ordinal), "user ids stay on the server");

        var forBob = Read<PlaceDtoV1>((await SendAsync(setup.Bob, "GET", $"/{created.Id}")).Text);
        Assert.IsTrue(forBob is { IsMine: false, MayDeleteAndMove: false, MapsLink: MapsLink + "?g_st=ic" });

        var changed = Read<PlaceDtoV1>((await SendAsync(setup.Bob, "PUT", $"/{created.Id}", Body("Pier", setup.Family))).Text);
        Assert.IsTrue(changed is { Name: "Pier", City: "", Category: null, MapsLink: null, Notes: "", Version: 2 });
        Assert.AreEqual(0, changed.Links.Count + changed.Tags.Count);
        Assert.AreEqual("id-alice", setup.Find(created.Id)!.CreatorId);
        Assert.AreEqual(0, (await NamesAsync(setup.Bob, "?search=anker")).Length, "the search follows a change");

        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Alice, "DELETE", $"/{created.Id}")).Status);
        Assert.AreEqual(HttpStatusCode.NotFound, (await SendAsync(setup.Alice, "GET", $"/{created.Id}")).Status);
        Assert.AreEqual(HttpStatusCode.NotFound, (await SendAsync(setup.Alice, "DELETE", $"/{created.Id}")).Status);
    }

    [TestMethod]
    public async Task FieldsTheUserMayNotSet_AreIgnored()
    {
        using var setup = new Setup();
        var existing = setup.Add("carol");
        (string, object?)[] extra =
        [
            ("id", existing), ("_id", existing), ("creatorId", "id-carol"), ("isMine", true), ("createdAt", "2001-01-01T00:00:00Z"),
            ("searchText", "hidden"), ("visited", true), ("visitedOn", "2026-01-01"), ("$set", new { CreatorId = "id-carol" }),
        ];

        var created = Read<PlaceDtoV1>((await SendAsync(setup.Alice, "POST", "", Body("New", null, 99, extra))).Text);
        Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "PUT", $"/{created.Id}", Body("Newer", null, 1, extra))).Status);

        var stored = setup.Find(created.Id)!;
        Assert.AreNotEqual(existing, created.Id);
        Assert.AreEqual(("id-alice", "newer", false, 2L), (stored.CreatorId, stored.SearchText, stored.Visited, stored.Version));
        Assert.IsNull(stored.VisitedOn);
        Assert.IsTrue(stored.CreatedAt.Year > 2001);
    }

    [TestMethod]
    public async Task StaleChange_Returns409WithTheCurrentPlace()
    {
        using var setup = new Setup();
        var id = setup.Add("alice", setup.Family);
        Assert.AreEqual(s_ok, (await SendAsync(setup.Bob, "PUT", $"/{id}", Body("From Bob", setup.Family))).Status);

        // Also when the outdated change would move the place or names a group that is not hers.
        foreach (var target in new[] { setup.Family, null, UnknownId })
        {
            var (status, text) = await SendAsync(setup.Alice, "PUT", $"/{id}", Body("From Alice", target));
            Assert.AreEqual(HttpStatusCode.Conflict, status);
            var current = Read<PlaceConflictDtoV1>(text).Current;
            Assert.AreEqual(("From Bob", 2L, "Family", true), (current.Name, current.Version, current.GroupName, current.IsMine));
        }
        Assert.AreEqual("From Bob", setup.Find(id)!.Name);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Alice, "PUT", $"/{id}", Body(version: null))).Status);
    }

    [TestMethod]
    public async Task ParallelChanges_ExactlyOneWinsPerVersion()
    {
        using var setup = new Setup();
        var id = setup.Add("alice", setup.Family);

        var results = await Task.WhenAll(Enumerable.Range(0, 30).Select(i =>
            SendAsync(i % 2 == 0 ? setup.Alice : setup.Bob, "PUT", $"/{id}", Body($"Change {i}", setup.Family))));

        Assert.AreEqual(1, results.Count(r => r.Status == s_ok));
        Assert.AreEqual(29, results.Count(r => r.Status == HttpStatusCode.Conflict));
        Assert.AreEqual(2L, setup.Find(id)!.Version);
    }

    [TestMethod]
    public async Task Repository_ChecksTheAccessWithoutHelpFromTheEndpoint()
    {
        using var setup = new Setup();
        var client = setup.Factory.Groups.Client;
        var repository = new PlaceRepository(client, StartUpServiceTests.Deletion(client), TimeProvider.System);
        var personal = setup.Add("alice");
        var shared = setup.Add("alice", setup.Family);
        var before = setup.Snapshot();
        foreach (var (user, roles) in new[] { ("id-carol", "{}"), ("id-admin", """{"roles":["Admin"]}""") })
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", user), new Claim("realm_access", roles)], "Bearer"));
            var membership = new GroupMembership(client);
            var caller = (await EntryCaller.ReadAsync(principal, membership, default))!;
            var target = (await EntryTarget.ReadAsync(principal, membership, null, default))!;
            foreach (var id in new[] { personal, shared })
            {
                Assert.IsNull(await repository.FindAsync(caller, id, default));
                Assert.AreEqual(EntryChange.NotFound, (await repository.ChangeAsync(caller, id, 1, new PlaceDaoV1 { Name = "x" }, target, default)).Change);
                Assert.AreEqual(EntryChange.NotFound, (await repository.SetStatusAsync(caller, id, new PlaceStatus(true, null), new PlaceStatus(false, null), default)).Change);
            }
            Assert.AreEqual(EntryChange.NotFound, await repository.DeleteAsync(caller, personal, default));
        }
        Assert.AreEqual(before, setup.Snapshot());
    }

    [TestMethod]
    public async Task Status_CountsForTheGroupAndGoesBackWithoutADate()
    {
        using var setup = new Setup();
        var id = setup.Add("alice", setup.Family);

        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Bob, "PUT", $"/{id}/status", Status(true, "2026-05-01"))).Status);
        var forAlice = Read<PlaceDtoV1>((await SendAsync(setup.Alice, "GET", $"/{id}")).Text);
        Assert.IsTrue(forAlice is { Visited: true, VisitedOn: "2026-05-01", Version: 1 });
        CollectionAssert.AreEqual(new[] { "Harbour" }, await NamesAsync(setup.Alice, "?visited=true"));
        Assert.AreEqual(0, (await NamesAsync(setup.Alice, "?visited=false")).Length);

        // Another day, no day, and back.
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Alice, "PUT", $"/{id}/status", Status(true, "2026-04-30", true, "2026-05-01"))).Status);
        Assert.AreEqual((true, "2026-04-30"), setup.StatusOf(id));
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Alice, "PUT", $"/{id}/status", Status(true, null, true, "2026-04-30"))).Status);
        Assert.AreEqual((true, null), setup.StatusOf(id));
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Alice, "PUT", $"/{id}/status", Status(false, null, true))).Status);
        Assert.AreEqual((false, null), setup.StatusOf(id));
        CollectionAssert.AreEqual(new[] { "Harbour" }, await NamesAsync(setup.Bob, "?visited=false"));
    }

    [TestMethod]
    public async Task Status_BasedOnAnotherOne_DoesNotReplaceItsDate()
    {
        using var setup = new Setup();
        var id = setup.Add("alice", setup.Family, visitedOn: "2026-05-01");

        // Bob still sees "want to go" and taps "visited".
        var (status, text) = await SendAsync(setup.Bob, "PUT", $"/{id}/status", Status(true, "2026-06-01"));
        Assert.AreEqual(HttpStatusCode.Conflict, status);
        Assert.IsTrue(Read<PlaceConflictDtoV1>(text) is { Current: { Visited: true, VisitedOn: "2026-05-01", GroupName: "Family" }, Message.Length: > 0 });
        Assert.AreEqual((true, "2026-05-01"), setup.StatusOf(id));

        // The same status again, for example after a lost answer, is no conflict.
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Bob, "PUT", $"/{id}/status", Status(true, "2026-05-01"))).Status);

        var results = await Task.WhenAll(Enumerable.Range(1, 20).Select(i =>
            SendAsync(i % 2 == 0 ? setup.Alice : setup.Bob, "PUT", $"/{id}/status", Status(true, $"2026-03-{i:00}", true, "2026-05-01"))));
        Assert.AreEqual(1, results.Count(r => r.Status == HttpStatusCode.NoContent));
        Assert.AreEqual(19, results.Count(r => r.Status == HttpStatusCode.Conflict));
    }

    /// <summary>
    /// Both are stored, whichever comes first, also when one of them arrives in the middle of the other.
    /// </summary>
    [TestMethod]
    [DataRow("before")]
    [DataRow("during the edit")]
    [DataRow("during the status")]
    public async Task StatusAndEditAtTheSameTime_LoseNothing(string when)
    {
        using var setup = new Setup();
        var id = setup.Add("alice", setup.Family);
        async Task SetStatusAsync() => Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Bob, "PUT", $"/{id}/status", Status(true, "2026-05-01"))).Status);
        async Task EditAsync()
        {
            var (status, text) = await SendAsync(setup.Alice, "PUT", $"/{id}", Body("Edited", setup.Family, 1, ("visited", false), ("visitedOn", null)));
            Assert.AreEqual(s_ok, status, text);
        }
        var acted = false;
        setup.Places.Before = async method =>
        {
            if (!acted && method == (when == "during the edit" ? "FindOneAndUpdate" : when == "during the status" ? "Update" : ""))
            {
                acted = true;
                await (when == "during the edit" ? SetStatusAsync() : EditAsync());
            }
        };

        if (when != "during the edit")
        {
            await SetStatusAsync();
        }
        if (when != "during the status")
        {
            await EditAsync();
        }

        Assert.AreEqual(when != "before", acted);
        Assert.AreEqual(("Edited", 2L), (setup.Find(id)!.Name, setup.Find(id)!.Version));
        Assert.AreEqual((true, "2026-05-01"), setup.StatusOf(id));
    }

    [TestMethod]
    [DataRow("""{}""")]
    [DataRow("""{"visited":true}""")]
    [DataRow("""{"oldVisited":false}""")]
    [DataRow("""{"visited":null,"oldVisited":false}""")]
    [DataRow("""{"visited":false,"visitedOn":"2026-05-01","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":"","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":"2026-02-30","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":"2025-02-29","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":"2026-5-1","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":"01.05.2026","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":" 2026-05-01","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":"2026-05-01T00:00:00+02:00","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":"2026-04-30T22:00:00Z","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":"1899-12-31","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":"9999-12-31","oldVisited":false}""")]
    [DataRow("""{"visited":true,"visitedOn":{"$ne":null},"oldVisited":false}""")]
    [DataRow("null")]
    public async Task Status_ThatMakesNoSense_Returns400(string json)
    {
        using var setup = new Setup();
        var id = setup.Add("alice");

        using var response = await setup.Alice.PutAsync($"/api/places/{id}/status", new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual((false, null), setup.StatusOf(id));
    }

    [TestMethod]
    [DataRow("2028-02-29", "2028-03-01T10:00:00Z", true)]
    [DataRow("1900-01-01", "2026-12-25T10:00:00Z", true)]
    // 00:30 on 1 July in Berlin is 22:30 on 30 June in UTC, where the server may run.
    [DataRow("2026-07-01", "2026-06-30T22:30:00Z", true)]
    // The same half an hour after midnight on New Year's Day, and in the zone that is 14 hours ahead.
    [DataRow("2027-01-01", "2026-12-31T23:30:00Z", true)]
    [DataRow("2027-01-01", "2026-12-31T10:00:00Z", true)]
    [DataRow("2027-01-02", "2026-12-31T23:59:59Z", false)]
    // The days on which the clocks change.
    [DataRow("2026-03-29", "2026-03-28T23:30:00Z", true)]
    [DataRow("2026-10-25", "2026-10-24T22:30:00Z", true)]
    public void Date_IsNotInTheFutureAnywhere(string day, string utcNow, bool accepted)
    {
        var input = new PlaceStatusDtoV1 { Visited = true, VisitedOn = day, OldVisited = false };

        var problem = PlaceInput.TryReadStatus(input, DateTimeOffset.Parse(utcNow, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime, out var status, out _);

        Assert.AreEqual(accepted, problem is null, problem);
        Assert.AreEqual(day, status.VisitedOn);
    }

    [TestMethod]
    public async Task Date_ComesBackAsItWasSent()
    {
        using var setup = new Setup();
        foreach (var day in new[] { Day(1), Day(0), "2026-03-29", "2026-10-25", "2024-02-29", "2026-01-01" })
        {
            var id = setup.Add("alice");
            Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Alice, "PUT", $"/{id}/status", Status(true, day))).Status, day);
            Assert.AreEqual(day, Read<PlaceDtoV1>((await SendAsync(setup.Alice, "GET", $"/{id}")).Text).VisitedOn);
            Assert.AreEqual(day, Read<PlacePageDtoV1>((await SendAsync(setup.Alice, "GET", "")).Text).Places[0].VisitedOn);
        }
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Alice, "PUT", $"/{setup.Add("alice")}/status", Status(true, Day(3)))).Status);
    }

    private const string Same = "same";

    [TestMethod]
    // The kinds of links Google Maps hands out.
    [DataRow("https://maps.app.goo.gl/AbC123", Same)]
    [DataRow("https://maps.app.goo.gl/AbC123?g_st=ac", Same)]
    [DataRow("https://goo.gl/maps/AbC123", Same)]
    [DataRow("https://www.google.com/maps/place/Caf%C3%A9+X/@54.32,10.13,17z/data=!3m1!4b1!4m6!3m5!1s0x0:0x1!8m2!3d54.3!4d10.1", Same)]
    [DataRow("https://www.google.de/maps/place/X/@54.32,10.13,17z", Same)]
    [DataRow("https://google.co.uk/maps?q=1,2", Same)]
    [DataRow("https://www.google.com.au/maps", Same)]
    [DataRow("https://maps.google.com/?cid=123", Same)]
    [DataRow("https://maps.google.de/maps?q=Kiel", Same)]
    [DataRow("https://www.google.com/maps/search/?api=1&query=Kiel", Same)]
    [DataRow("  HTTPS://WWW.Google.com:443/maps/x ", "https://www.google.com/maps/x")]
    // Text around the link.
    [DataRow("Caf\u00E9 Anker\nHafenstr. 1, 24103 Kiel\nhttps://maps.app.goo.gl/AbC123", "https://maps.app.goo.gl/AbC123")]
    [DataRow("Look at https://maps.app.goo.gl/AbC123, it is nice!", "https://maps.app.goo.gl/AbC123")]
    [DataRow("Here:https://maps.app.goo.gl/AbC123.", "https://maps.app.goo.gl/AbC123")]
    [DataRow("<https://maps.app.goo.gl/AbC123>", "https://maps.app.goo.gl/AbC123")]
    [DataRow("Anker (https://maps.app.goo.gl/AbC123).", "https://maps.app.goo.gl/AbC123")]
    [DataRow("\"https://maps.app.goo.gl/AbC123\"", "https://maps.app.goo.gl/AbC123")]
    [DataRow("See https://www.google.com/maps/place/Pier+(old) now", "https://www.google.com/maps/place/Pier+(old)")]
    [DataRow("\u200E\u202Ahttps://maps.app.goo.gl/AbC123\u202C", "https://maps.app.goo.gl/AbC123")]
    [DataRow("https://example.com/menu and https://maps.app.goo.gl/AbC123 and https://maps.app.goo.gl/Second", "https://maps.app.goo.gl/AbC123")]
    [DataRow("", null)]
    [DataRow(" \n ", null)]
    // Pasted behind another link: nobody can tell where the first one ends.
    [DataRow("https://maps.app.goo.gl/AbC123https://maps.app.goo.gl/NEW999", "")]
    [DataRow("https://maps.app.goo.gl/AbC123HTTPS://maps.app.goo.gl/NEW999", "")]
    [DataRow("https://www.google.com/maps/place/Xhttp://example.com", "")]
    [DataRow("Anker https://maps.app.goo.gl/AbC123https://maps.app.goo.gl/NEW999", "")]
    [DataRow("https://www.google.com/maps/place/X/data=!6shttps:%2F%2Flh5.example%2Fp", Same)]
    // No Google Maps link.
    [DataRow("Caf\u00E9 Anker, Kiel", "")]
    [DataRow("https://example.com/maps/", "")]
    [DataRow("http://maps.app.goo.gl/AbC123", "")]
    [DataRow("maps.app.goo.gl/AbC123", "")]
    [DataRow("https://maps.app.goo.gl/", "")]
    [DataRow("https://goo.gl/AbC123", "")]
    [DataRow("https://www.google.com/search?q=maps", "")]
    [DataRow("https://www.google.com/mapsx", "")]
    [DataRow("https://www.google.com/url?q=https://evil.example", "")]
    [DataRow("https://maps.google.com/url?q=https://evil.example", "")]
    [DataRow("https://www.google.com/maps/../url?q=https://evil.example", "")]
    [DataRow("https://www.google.com/maps/%2e%2e/url?q=https://evil.example", "")]
    [DataRow("https://www.google.com:8443/maps/x", "")]
    [DataRow("https://www.google.com./maps/x", "")]
    [DataRow("https://maps.app.goo.gl.evil.example/x", "")]
    [DataRow("https://www.google.com.evil.example/maps/x", "")]
    [DataRow("https://www.google.evil/maps/x", "")]
    [DataRow("https://www.google.zip/maps/x", "")]
    [DataRow("https://maps.google.example/", "")]
    [DataRow("https://evil-google.com/maps/x", "")]
    [DataRow("https://evilmaps.app.goo.gl/x", "")]
    [DataRow("https://evil.maps.google.com/", "")]
    [DataRow("https://evil.example/https://www.google.com/maps/x", "")]
    [DataRow("https://www.google.com@evil.example/maps/x", "")]
    [DataRow("https://www.google.com\\@evil.example/maps/x", "")]
    [DataRow("https://www.goog\u0131e.com/maps/x", "")]
    [DataRow("https://www.g\u043E\u043Egle.com/maps/x", "")]
    [DataRow("javascript:alert(1)//https://www.google.com/maps/x", "https://www.google.com/maps/x")]
    [DataRow("javascript:alert(1)", "")]
    [DataRow("data:text/html,<script>alert(1)</script>", "")]
    public async Task MapsLink_IsPickedOutOfTheTextAndOnlyFromGoogleMaps(string sent, string? stored)
    {
        using var setup = new Setup();
        var id = setup.Add("alice");

        var (status, text) = await SendAsync(setup.Alice, "PUT", $"/{id}", Body(more: ("mapsLink", sent)));

        Assert.AreEqual(stored == "" ? HttpStatusCode.BadRequest : s_ok, status, text);
        Assert.AreEqual(stored switch { "" => null, Same => sent, _ => stored }, setup.Find(id)!.MapsLink);
    }

    [TestMethod]
    public async Task MapsLink_InAVeryLongText_IsReadQuickly()
    {
        using var setup = new Setup();
        foreach (var part in new[] { "https://", "https://a.b/ ", "(", "https://maps.app.goo.gl/)))) ", "x" })
        {
            var text = string.Concat(Enumerable.Repeat(part, 900_000 / part.Length));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await SendAsync(setup.Alice, "POST", "", Body(more: ("mapsLink", text)));
            Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(5), $"{part}: {watch.Elapsed}");
        }
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Alice, "POST", "", Body(more: ("mapsLink", "https://maps.app.goo.gl/" + new string('x', 2000))))).Status);
    }

    [TestMethod]
    [DataRow("https://192.168.1.10/a", true)]
    [DataRow("http://example.com", false)]
    [DataRow("javascript:alert(1)", false)]
    [DataRow("//example.com", false)]
    [DataRow("https://192.168.1.300/", false)]
    [DataRow("https://user:secret@example.com/", false)]
    [DataRow("https://example.com\\@evil.example/", false)]
    [DataRow("https://example.com/\u202Egnp.exe", false)]
    [DataRow("See https://example.com", false)]
    [DataRow("", false)]
    public async Task FurtherLinks_FollowTheRulesOfRecipes(string sent, bool accepted)
    {
        using var setup = new Setup();

        var (status, text) = await SendAsync(setup.Alice, "POST", "", Body(more: ("links", new[] { new { label = "Site", link = sent } })));

        Assert.AreEqual(accepted ? HttpStatusCode.Created : HttpStatusCode.BadRequest, status, text);
        Assert.AreEqual(accepted ? 1 : 0, setup.Places.All().Count);
    }

    public static IEnumerable<object?[]> Limits()
    {
        static string Text(int length) => new('x', length);
        static object[] Links(int count) => Enumerable.Range(0, count).Select(i => (object)new { link = $"https://example.com/{i}" }).ToArray();
        static string[] Texts(int count) => Enumerable.Range(0, count).Select(i => $"t{i}").ToArray();

        yield return ["name", Text(120), true];
        yield return ["name", Text(121), false];
        yield return ["name", "   ", false];
        yield return ["name", null, false];
        yield return ["name", "\u200B\u202E", false];
        yield return ["name", new Dictionary<string, object?> { ["$ne"] = null }, false];
        yield return ["city", Text(80), true];
        yield return ["city", Text(81), false];
        yield return ["city", null, true];
        foreach (var category in new[] { "restaurant", "cafe", "bar", "trip", "sight", "hotel", "other", "", null })
        {
            yield return ["category", category, true];
        }
        yield return ["category", "Restaurant", false];
        yield return ["category", "club", false];
        yield return ["category", 1, false];
        yield return ["links", Links(10), true];
        yield return ["links", Links(11), false];
        yield return ["links", Enumerable.Repeat(new { label = "" }, 11).ToArray(), false];
        yield return ["links", new[] { new { label = Text(60), link = "https://example.com" } }, true];
        yield return ["links", new[] { new { label = Text(61), link = "https://example.com" } }, false];
        yield return ["links", new[] { new { link = "https://example.com/" + Text(1981) } }, false];
        yield return ["links", "no list", false];
        yield return ["notes", Text(5000), true];
        yield return ["notes", Text(5001), false];
        yield return ["tags", Texts(10), true];
        yield return ["tags", Texts(11), false];
        yield return ["tags", new[] { Text(30) }, true];
        yield return ["tags", new[] { Text(31) }, false];
    }

    [TestMethod]
    [DynamicData(nameof(Limits))]
    public async Task Limits_ApplyToCreateAndChange(string field, object? value, bool accepted)
    {
        using var setup = new Setup();
        var id = setup.Add("alice");

        var create = await SendAsync(setup.Alice, "POST", "", Body(more: (field, value)));
        var change = await SendAsync(setup.Alice, "PUT", $"/{id}", Body(more: (field, value)));

        Assert.AreEqual(accepted ? HttpStatusCode.Created : HttpStatusCode.BadRequest, create.Status, create.Text);
        Assert.AreEqual(accepted ? s_ok : HttpStatusCode.BadRequest, change.Status, change.Text);
        Assert.AreEqual(accepted ? 2 : 1, setup.Places.All().Count);
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("")]
    [DataRow("[]")]
    [DataRow("{\"name\":")]
    [DataRow("{\"name\":\"\\ud800\"}")]
    [DataRow("{\"name\":\"a\",\"version\":1,\"mapsLink\":\"\\ud800\"}")]
    public async Task MalformedBody_Returns400(string json)
    {
        using var setup = new Setup();
        var id = setup.Add("alice");

        using var create = await setup.Alice.PostAsync("/api/places", new StringContent(json, Encoding.UTF8, "application/json"));
        using var change = await setup.Alice.PutAsync($"/api/places/{id}", new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.AreEqual(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, change.StatusCode);
    }

    [TestMethod]
    public async Task UnusualCharacters_GiveNoServerError()
    {
        using var setup = new Setup();
        foreach (var text in new[] { "\uFFFE", "\0", "a\0b", "\u00AD", "\uFEFF", "mu\u0308", "\U0001F468\u200D\U0001F373" })
        {
            var escaped = Uri.EscapeDataString(text);
            foreach (var query in new[] { "search", "tag", "groupId", "before", "category" })
            {
                Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "GET", $"?{query}={escaped}")).Status, query);
            }
            var body = Body($"x{text}", null, 1, ("city", text), ("notes", text), ("tags", new[] { text }), ("links", new[] { new { label = text, link = "https://example.com" } }));
            Assert.AreEqual(HttpStatusCode.Created, (await SendAsync(setup.Alice, "POST", "", body)).Status, escaped);
        }
    }

    [TestMethod]
    public async Task ListFilters_CombineAndNeverShowMore()
    {
        using var setup = new Setup();
        var foreign = setup.Factory.Groups.Add("Foreign", "id-carol");
        setup.Add("carol", foreign, "Foreign bar");
        setup.Add("carol", null, "Private bar");
        await SendAsync(setup.Alice, "POST", "", Body("Anker (new) 50%", null, null, ("city", "Kiel"), ("category", "bar"), ("tags", new[] { "Quiet" })));
        await SendAsync(setup.Alice, "POST", "", Body("Sea bridge", setup.Family, null, ("city", "L\u00DCbeck"), ("category", "sight"), ("tags", new[] { "quiet", "walk" }), ("notes", "windy")));
        var visited = setup.Find(setup.Places.All()[^1].Id)!;
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Bob, "PUT", $"/{visited.Id}/status", Status(true, "2026-05-01"))).Status);

        async Task Check(string query, params string[] expected) => CollectionAssert.AreEqual(expected, await NamesAsync(setup.Alice, query), query);
        const string Bar = "Anker (new) 50%", Bridge = "Sea bridge";
        await Check("", Bridge, Bar);
        await Check("?personal=true", Bar);
        await Check($"?groupId={setup.Family}", Bridge);
        await Check($"?groupId={foreign}");
        await Check("?groupId=not-an-id");
        await Check("?before=not-an-id");
        await Check("?visited=true", Bridge);
        await Check("?visited=false", Bar);
        await Check("?category=bar", Bar);
        await Check("?category=", Bridge, Bar);
        await Check("?category=nothing");
        await Check("?category=bar&visited=true");
        await Check("?tag=QUIET", Bridge, Bar);
        await Check("?tag=quiet&category=sight&visited=true&search=sea", Bridge);
        await Check("?search=KIEL", Bar);
        await Check("?search=l%C3%BCbeck%20bridge", Bridge);
        await Check("?search=walk", Bridge);
        await Check("?search=windy");
        await Check("?search=(new)", Bar);
        await Check("?search=.*");
        await Check("?search=private");
        await Check("?creatorId=id-carol&search=anker", Bar);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Alice, "GET", $"?search={new string('x', 101)}")).Status);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Alice, "GET", "?visited=x")).Status);
    }

    [TestMethod]
    public async Task List_ComesInPagesWithoutLongTexts()
    {
        using var setup = new Setup();
        for (var i = 0; i < EntrySearch.PageSize; i++)
        {
            setup.Add("alice", i % 2 == 0 ? setup.Family : null, $"Place {i}");
        }
        setup.Places.Add(new PlaceDaoV1
        {
            Id = ObjectId.GenerateNewId().ToString(), CreatorId = "id-alice", Name = "Last", Notes = "long text", MapsLink = "long text", Links = [new() { Label = "long text" }],
        });

        var (_, text) = await SendAsync(setup.Alice, "GET", "");
        var first = Read<PlacePageDtoV1>(text);
        Assert.IsFalse(text.Contains("long text", StringComparison.Ordinal));
        Assert.IsTrue(first is { HasMore: true, Places.Count: EntrySearch.PageSize });
        Assert.AreEqual("Last", first.Places[0].Name);
        CollectionAssert.AreEqual(new[] { "Place 0" }, await NamesAsync(setup.Alice, $"?before={first.Places[^1].Id}"));
    }

    [TestMethod]
    public async Task Create_AboveTheLimitPerCreator_Returns409()
    {
        using var setup = new Setup();
        for (var i = 0; i < EntryAccess.MaxPerCreator; i++)
        {
            setup.Add("alice", i % 2 == 0 ? setup.Family : null);
        }

        var (status, text) = await SendAsync(setup.Alice, "POST", "", Body());
        Assert.AreEqual(HttpStatusCode.Conflict, status);
        StringAssert.Contains(text, "1000 places");
        Assert.AreEqual(HttpStatusCode.Created, (await SendAsync(setup.Bob, "POST", "", Body())).Status);
        using var recipe = await setup.Alice.PostAsJsonAsync("/api/recipes", new { title = "Soup" });
        Assert.AreEqual(HttpStatusCode.Created, recipe.StatusCode, "recipes count on their own");
    }

    [TestMethod]
    public async Task DeletedGroup_ReleasesRecipesAndPlacesTogether()
    {
        using var setup = new Setup();
        var place = setup.Add("alice", setup.Family, visitedOn: "2026-05-01");
        var fromBob = setup.Add("bob", setup.Family);
        var recipe = new RecipeDaoV1 { Id = ObjectId.GenerateNewId().ToString(), CreatorId = "id-alice", GroupId = setup.Family, Title = "Soup" };
        setup.Factory.Groups.Recipes.Add(recipe);

        // The places fail first. The group stays until both kinds are released.
        setup.Places.Failure = new MongoException("down");
        using (var broken = await setup.Admin.DeleteAsync($"/api/groups/{setup.Family}"))
        {
            Assert.AreEqual(HttpStatusCode.InternalServerError, broken.StatusCode);
        }
        Assert.IsTrue(setup.Factory.Groups.Find(setup.Family)!.IsBeingDeleted);
        setup.Places.Failure = null;
        using (var deleted = await setup.Admin.DeleteAsync($"/api/groups/{setup.Family}"))
        {
            Assert.AreEqual(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        Assert.IsNull(setup.Factory.Groups.Find(setup.Family));
        Assert.IsNull(setup.Factory.Groups.Recipes.All().Single().GroupId);
        Assert.IsTrue(setup.Places.All().All(p => p.GroupId is null));
        Assert.AreEqual((true, "2026-05-01"), setup.StatusOf(place));
        Assert.AreEqual(HttpStatusCode.NotFound, (await SendAsync(setup.Bob, "GET", $"/{place}")).Status);

        // A form that was open the whole time gets the personal version.
        var (status, text) = await SendAsync(setup.Bob, "PUT", $"/{fromBob}", Body("Late", setup.Family));
        Assert.AreEqual(HttpStatusCode.Conflict, status);
        Assert.IsNull(Read<PlaceConflictDtoV1>(text).Current.GroupId);
    }

    [TestMethod]
    [DataRow("Insert")]
    [DataRow("FindOneAndUpdate")]
    public async Task GroupDeletedDuringASave_LeavesNoPlaceInTheDeletedGroup(string lateWrite)
    {
        using var setup = new Setup();
        var id = setup.Add("alice");
        var acted = false;
        setup.Places.Before = async method =>
        {
            if (method == lateWrite && !acted)
            {
                acted = true;
                using var deleted = await setup.Admin.DeleteAsync($"/api/groups/{setup.Family}");
                Assert.AreEqual(HttpStatusCode.NoContent, deleted.StatusCode);
            }
        };

        var (status, text) = lateWrite == "Insert"
            ? await SendAsync(setup.Alice, "POST", "", Body("Late", setup.Family))
            : await SendAsync(setup.Alice, "PUT", $"/{id}", Body("Late", setup.Family));

        Assert.IsTrue(acted && status is HttpStatusCode.Created or HttpStatusCode.OK, text);
        Assert.IsNull(Read<PlaceDtoV1>(text).GroupId);
        Assert.IsTrue(setup.Places.All().All(p => p.GroupId is null));
    }

    [TestMethod]
    public async Task Start_ReleasesPlacesOfGroupsThatNoLongerExist()
    {
        using var setup = new Setup();
        var orphan = setup.Add("alice", UnknownId);
        var shared = setup.Add("alice", setup.Family);
        var client = setup.Factory.Groups.Client;

        await new StartUpService(client, StartUpServiceTests.Deletion(client), NullLogger<StartUpService>.Instance).StartAsync(default);

        Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "GET", $"/{orphan}")).Status);
        Assert.AreEqual(setup.Family, setup.Find(shared)!.GroupId);
    }

    [TestMethod]
    public async Task TokenWithoutUserId_Returns401()
    {
        using var setup = new Setup();
        setup.Places.Add(new PlaceDaoV1 { Id = UnknownId, CreatorId = "", Name = "Nobody's" });
        using var client = setup.Factory.CreateClient(TestTokens.Create("alice", ["Admin"], withSubject: false));

        foreach (var (method, path, body) in s_callsForOnePlace.Select(c => (c.Method, $"/{UnknownId}{c.Path}", c.Body)).Concat([("GET", "", null), ("POST", "", Body())]))
        {
            Assert.AreEqual(HttpStatusCode.Unauthorized, (await SendAsync(client, method, path, body)).Status, method);
        }
    }

    [TestMethod]
    public async Task RateLimit_AppliesToPlaces()
    {
        using var setup = new Setup();
        for (var i = 0; i < TheGateKeeper.Server.Authorization.UserRateLimit.RequestsPerMinute; i++)
        {
            Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "GET", "")).Status);
        }

        Assert.AreEqual(HttpStatusCode.TooManyRequests, (await SendAsync(setup.Alice, "POST", "", Body())).Status);
        Assert.AreEqual(s_ok, (await SendAsync(setup.Bob, "GET", "")).Status);
    }

    [TestMethod]
    public async Task DatabaseError_IsAnsweredWithAGeneralMessage()
    {
        using var setup = new Setup();
        var id = setup.Add("alice");
        foreach (var groupsFail in new[] { true, false })
        {
            setup.Factory.Groups.Failure = groupsFail ? new MongoException("secret-host") : null;
            setup.Places.Failure = groupsFail ? null : new MongoException("secret-host");
            foreach (var (method, path, body) in s_callsForOnePlace.Select(c => (c.Method, $"/{id}{c.Path}", c.Body)).Concat([("GET", "", null), ("POST", "", Body())]))
            {
                var (status, text) = await SendAsync(setup.Alice, method, path, body);
                Assert.AreEqual(HttpStatusCode.InternalServerError, status);
                StringAssert.Contains(text, "The request failed.");
                Assert.IsFalse(text.Contains("secret-host", StringComparison.Ordinal), text);
            }
        }
    }

    [TestMethod]
    public async Task Indexes_AreCreatedEachOnItsOwn()
    {
        var client = Substitute.For<IMongoClient>();
        var places = client.GetDatabase("gateKeeper").GetCollection<PlaceDaoV1>("places");
        places.Indexes.CreateOneAsync(Arg.Is<CreateIndexModel<PlaceDaoV1>>(m => m.Options.Name == "creatorId_groupId"), Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new MongoException("down")));

        await new StartUpService(client, StartUpServiceTests.NothingToRelease(), NullLogger<StartUpService>.Instance).StartAsync(default);

        await places.Indexes.Received(1).CreateOneAsync(Arg.Is<CreateIndexModel<PlaceDaoV1>>(m => m.Options.Name == "groupId"), Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The answer has no such fields, so only the repository shows whether they were read.
    /// </summary>
    [TestMethod]
    public async Task List_DoesNotReadLongContent()
    {
        using var setup = new Setup();
        setup.Places.Add(new PlaceDaoV1 { Id = UnknownId, CreatorId = "id-alice", Notes = "x", SearchText = "x", MapsLink = "x", Links = [new() { Label = "x" }] });
        var client = setup.Factory.Groups.Client;
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "id-alice")], "Bearer"));
        var caller = (await EntryCaller.ReadAsync(principal, new GroupMembership(client), default))!;
        var repository = new PlaceRepository(client, StartUpServiceTests.Deletion(client), TimeProvider.System);

        var (entries, _) = await repository.SearchAsync(caller, new PlaceQuery(new EntryQuery(null, false, null, null, null), null, null), default);

        var entry = entries.Single();
        Assert.IsTrue(entry.MapsLink is null && entry.Links.Count == 0 && entry.Notes == "" && entry.SearchText == "", entry.ToJson());
    }

    /// <summary>
    /// Kestrel enforces it. The test server knows no limit, so this checks that every endpoint declares it.
    /// </summary>
    [TestMethod]
    [DataRow("api/recipes", 6)]
    [DataRow("api/places", 6)]
    [DataRow("api/feedback", 6)]
    public void Bodies_AreLimitedToOneMegabyte(string prefix, int count)
    {
        using var setup = new Setup();
        var limits = setup.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.TrimStart('/').StartsWith(prefix, StringComparison.Ordinal))
            .Select(e => e.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize).ToList();

        Assert.AreEqual(count, limits.Count);
        Assert.IsTrue(limits.All(l => l == 1024 * 1024), string.Join(", ", limits));
    }
}
