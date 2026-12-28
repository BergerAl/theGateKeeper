using MongoDB.Bson;
using MongoDB.Driver;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using TheGateKeeper.Server.Feedback;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Keycloak;
using TheGatekeeper.Contracts;

namespace TheGatekeeper.Server.Tests;

[TestClass]
public sealed class FeedbackEndpointTests
{
    private const string UnknownId = "0123456789abcdef01234567";
    private const string NotFoundBody = """{"message":"This report does not exist."}""";
    private const string PageAddress = "/feedback/";

    /// <summary>
    /// Nobody is in a group. admin and boss are admins.
    /// </summary>
    private sealed class Setup : IDisposable
    {
        public GateKeeperApiFactory Factory { get; } = new();
        public InMemoryCollection<FeedbackDaoV1> Reports => Factory.Groups.Feedback;
        public HttpClient Alice { get; }
        public HttpClient Bob { get; }
        public HttpClient Admin { get; }

        public Setup()
        {
            Factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns([new("id-alice", "alice", true), new("id-bob", "bob", true), new("id-admin", "admin", true)]);
            Alice = Factory.CreateClient(TestTokens.User("alice"));
            Bob = Factory.CreateClient(TestTokens.User("bob"));
            Admin = Factory.CreateClient(TestTokens.Admin());
        }

        public string Add(string creator, string title = "Broken", string type = "issue", string status = "new", DateTime? createdAt = null, string answer = "")
        {
            var report = new FeedbackDaoV1
            {
                Id = ObjectId.GenerateNewId().ToString(),
                CreatorId = $"id-{creator}",
                Title = title,
                Description = "Details",
                Type = type,
                Status = status,
                Answer = answer,
                CreatedAt = createdAt ?? DateTime.UtcNow.AddDays(-1),
            };
            Reports.Add(report);
            return report.Id;
        }

        public FeedbackDaoV1? Find(string id) => Reports.All().FirstOrDefault(r => r.Id == id);

        public string Snapshot() => string.Join('\n', Reports.All().Select(r => r.ToJson()));

        /// <summary>
        /// Subscribes these users and collects who gets a message, with its text.
        /// </summary>
        public List<string> CollectPushes(params string[] subscribers)
        {
            var sent = new List<string>();
            Factory.Push.GetSubscribedUserIdsAsync(Arg.Any<CancellationToken>()).Returns(subscribers);
            Factory.Keycloak.FindAdminsAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
                .Returns(call => call.Arg<IReadOnlyCollection<string>>().Where(id => id is "id-admin" or "id-boss").ToList());
            Factory.Push.SendNotificationToUserAsync("", "", "").ReturnsForAnyArgs(call =>
            {
                lock (sent)
                {
                    sent.Add(string.Join('|', call.Args().Select(a => a?.ToString())));
                }
                return Task.CompletedTask;
            });
            return sent;
        }

        public void Dispose() => Factory.Dispose();
    }

    private static Dictionary<string, object?> Body(params (string Key, object? Value)[] more)
    {
        var body = new Dictionary<string, object?>
        {
            ["type"] = "issue", ["title"] = "Broken", ["description"] = "It does not open.", ["page"] = "/recipes/", ["browser"] = "Mozilla/5.0",
        };
        foreach (var (key, value) in more)
        {
            body[key] = value;
        }
        return body;
    }

    private static object Decision(string? status = "planned", string? answer = "Next week", long? version = 1) => new { status, answer, version };

    private static async Task<(HttpStatusCode Status, string Text)> SendAsync(HttpClient client, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/feedback" + path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static T Read<T>(string text) => JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!;

    private static async Task<string[]> TitlesAsync(HttpClient client, string query = "/mine")
    {
        var (status, text) = await SendAsync(client, "GET", query);
        Assert.AreEqual(HttpStatusCode.OK, status, text);
        return query.StartsWith("/mine", StringComparison.Ordinal)
            ? Read<FeedbackPageDtoV1>(text).Reports.Select(r => r.Title).ToArray()
            : Read<AdminFeedbackPageDtoV1>(text).Reports.Select(r => r.Report.Title).ToArray();
    }

    /// <summary>
    /// Messages are sent after the answer. Waits for this many, and a little longer for one too many.
    /// </summary>
    private static async Task<string[]> WaitForPushesAsync(List<string> sent, int count)
    {
        for (var i = 0; i < 100; i++)
        {
            lock (sent)
            {
                if (sent.Count >= count)
                {
                    break;
                }
            }
            await Task.Delay(20);
        }
        await Task.Delay(100);
        lock (sent)
        {
            return [.. sent.Order(StringComparer.Ordinal)];
        }
    }

    // The statuses belong to: nobody, forged, stranger, sender, admin.
    [TestMethod]
    [DataRow("POST", "", 401, 401, 201, 201, 201)]
    [DataRow("GET", "/mine", 401, 401, 200, 200, 200)]
    [DataRow("GET", "", 401, 401, 403, 403, 200)]
    [DataRow("PUT", "/{id}", 401, 401, 403, 403, 200)]
    [DataRow("DELETE", "/{id}", 401, 401, 403, 403, 204)]
    public async Task EveryEndpoint_FollowsTheTablesOfThePlan(string method, string path, int nobody, int forged, int stranger, int sender, int admin)
    {
        foreach (var (caller, token, expected) in new[]
        {
            ("nobody", null, nobody), ("forged", TestTokens.ForgedAdmin(), forged), ("stranger", TestTokens.User("bob"), stranger),
            ("sender", TestTokens.User("alice"), sender), ("admin", TestTokens.Admin(), admin),
        })
        {
            using var setup = new Setup();
            var id = setup.Add("alice", "Secret report");
            var before = setup.Snapshot();
            using var client = setup.Factory.CreateClient(token);

            var (status, text) = await SendAsync(client, method, path.Replace("{id}", id), method switch { "POST" => Body(), "PUT" => Decision(), _ => null });

            Assert.AreEqual(expected, (int)status, $"{caller}: {text}");
            var sees = method != "DELETE" && method != "POST" && (caller == "sender" || (caller == "admin" && path != "/mine")) && expected == 200;
            Assert.AreEqual(sees, text.Contains("Secret", StringComparison.Ordinal), $"{caller}: {text}");
            if (expected == 404)
            {
                Assert.AreEqual(NotFoundBody, text, caller);
            }
            if (expected >= 400)
            {
                Assert.AreEqual(before, setup.Snapshot(), caller);
            }
        }
    }

    [TestMethod]
    public async Task UnknownMalformedAndForeignIds_GiveTheSameAnswer()
    {
        using var setup = new Setup();
        var foreign = setup.Add("bob");
        foreach (var id in new[] { UnknownId, foreign, "not-an-id", "%7B%22$ne%22:null%7D", new string('a', 500) })
        {
            Assert.AreEqual(HttpStatusCode.MethodNotAllowed, (await SendAsync(setup.Alice, "GET", $"/{id}")).Status, id);
            Assert.AreEqual(HttpStatusCode.Forbidden, (await SendAsync(setup.Alice, "PUT", $"/{id}", Decision())).Status, id);
            Assert.AreEqual(HttpStatusCode.Forbidden, (await SendAsync(setup.Alice, "DELETE", $"/{id}")).Status, id);
            if (id != foreign)
            {
                Assert.AreEqual((HttpStatusCode.NotFound, NotFoundBody), await SendAsync(setup.Admin, "PUT", $"/{id}", Decision()), id);
                Assert.AreEqual((HttpStatusCode.NotFound, NotFoundBody), await SendAsync(setup.Admin, "DELETE", $"/{id}"), id);
            }
        }
    }

    [TestMethod]
    public async Task IssueAndWish_AreAnsweredAndSeenByTheirSenderOnly()
    {
        using var setup = new Setup();
        foreach (var type in new[] { "issue", "wish" })
        {
            Assert.AreEqual(HttpStatusCode.Created, (await SendAsync(setup.Alice, "POST", "", Body(("type", type), ("title", $"My {type}")))).Status);
        }

        var all = Read<AdminFeedbackPageDtoV1>((await SendAsync(setup.Admin, "GET", "")).Text).Reports;
        CollectionAssert.AreEqual(new[] { "My wish", "My issue" }, all.Select(r => r.Report.Title).ToArray());
        Assert.IsTrue(all.All(r => r is { SenderName: "alice", SenderDeleted: false, Version: 1, Report.Status: "new", Report.Answer: "" }));
        foreach (var report in all)
        {
            Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(setup.Admin, "PUT", $"/{report.Report.Id}", Decision("done", $"Answer to {report.Report.Title}"))).Status);
        }

        var (_, text) = await SendAsync(setup.Alice, "GET", "/mine");
        var mine = Read<FeedbackPageDtoV1>(text).Reports;
        CollectionAssert.AreEqual(new[] { "Answer to My wish", "Answer to My issue" }, mine.Select(r => r.Answer).ToArray());
        Assert.IsTrue(mine.All(r => r.Status == "done" && r.Page == "/recipes/" && r.Browser == "Mozilla/5.0"));
        Assert.IsFalse(text.Contains("id-", StringComparison.Ordinal), "no user ids for users");
        Assert.AreEqual(0, (await TitlesAsync(setup.Bob)).Length);
        Assert.AreEqual(0, (await TitlesAsync(setup.Admin)).Length, "the own list of the admin");
    }

    [TestMethod]
    public async Task FieldsTheUserMayNotSet_AreIgnored()
    {
        using var setup = new Setup();
        var (_, text) = await SendAsync(setup.Alice, "POST", "", Body(
            ("id", UnknownId), ("creatorId", "id-bob"), ("senderId", "id-bob"), ("status", "done"), ("answer", "Yes"), ("version", 9), ("createdAt", "2020-01-01T00:00:00Z")));

        var stored = setup.Reports.All().Single();
        Assert.AreEqual(Read<FeedbackDtoV1>(text).Id, stored.Id);
        Assert.AreNotEqual(UnknownId, stored.Id);
        Assert.IsTrue(stored is { CreatorId: "id-alice", Status: "new", Answer: "", Version: 1 } && stored.CreatedAt > DateTime.UtcNow.AddMinutes(-1), stored.ToJson());

        var body = new { status = "planned", answer = "Ok", version = 1, title = "Changed", description = "Changed", creatorId = "id-bob", type = "wish", id = UnknownId };
        Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(setup.Admin, "PUT", $"/{stored.Id}", body)).Status);
        Assert.IsTrue(setup.Find(stored.Id) is { CreatorId: "id-alice", Title: "Broken", Description: "It does not open.", Type: "issue", Status: "planned", Version: 2 });
    }

    [TestMethod]
    public async Task Admin_FiltersByTypeAndStatusInPages()
    {
        using var setup = new Setup();
        setup.Add("alice", "Old wish", "wish", "done");
        setup.Add("bob", "New wish", "wish");
        setup.Add("bob", "New issue");

        CollectionAssert.AreEqual(new[] { "New issue", "New wish", "Old wish" }, await TitlesAsync(setup.Admin, ""));
        CollectionAssert.AreEqual(new[] { "New wish", "Old wish" }, await TitlesAsync(setup.Admin, "?type=wish"));
        CollectionAssert.AreEqual(new[] { "New issue", "New wish" }, await TitlesAsync(setup.Admin, "?status=new"));
        CollectionAssert.AreEqual(new[] { "New wish" }, await TitlesAsync(setup.Admin, "?type=wish&status=new"));
        CollectionAssert.AreEqual(Array.Empty<string>(), await TitlesAsync(setup.Admin, "?before=$ne"));
        foreach (var query in new[] { "?type=other", "?status=New", "?type=", "?status=$ne" })
        {
            Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Admin, "GET", query)).Status, query);
        }

        for (var i = 0; i < 60; i++)
        {
            setup.Add("carol", $"Report {i}");
        }
        using var carol = setup.Factory.CreateClient(TestTokens.User("carol"));
        var first = Read<FeedbackPageDtoV1>((await SendAsync(carol, "GET", "/mine")).Text);
        var second = Read<FeedbackPageDtoV1>((await SendAsync(carol, "GET", $"/mine?before={first.Reports[^1].Id}")).Text);
        Assert.IsTrue(first is { Reports.Count: 50, HasMore: true } && second is { Reports.Count: 10, HasMore: false });
        Assert.AreEqual("Report 0", second.Reports[^1].Title);
        Assert.AreEqual(50, (await TitlesAsync(setup.Admin, "")).Length);
    }

    [TestMethod]
    public async Task StaleDecision_Returns409AndKeepsTheOtherAnswer()
    {
        using var setup = new Setup();
        var id = setup.Add("alice");
        Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(setup.Admin, "PUT", $"/{id}", Decision("planned", "First tab"))).Status);

        var (status, text) = await SendAsync(setup.Admin, "PUT", $"/{id}", Decision("done", "Second tab"));

        var conflict = Read<FeedbackConflictDtoV1>(text);
        Assert.AreEqual(HttpStatusCode.Conflict, status);
        Assert.IsTrue(conflict.Current is { Version: 2, Report.Answer: "First tab", SenderName: "alice" }, text);
        Assert.AreEqual("First tab", setup.Find(id)!.Answer);
        Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(setup.Admin, "PUT", $"/{id}", Decision("planned", "First tab"))).Status, "sent again after a lost answer");
        Assert.AreEqual(2, setup.Find(id)!.Version);
        Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(setup.Admin, "PUT", $"/{id}", Decision("done", "", 2))).Status, "an answer can be removed");
        Assert.AreEqual("", setup.Find(id)!.Answer);
    }

    [TestMethod]
    public async Task ParallelDecisions_ExactlyOneWins()
    {
        using var setup = new Setup();
        var id = setup.Add("alice");

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => SendAsync(setup.Admin, "PUT", $"/{id}", Decision("planned", $"Answer {i}"))));

        Assert.AreEqual(1, results.Count(r => r.Status == HttpStatusCode.OK));
        Assert.AreEqual(19, results.Count(r => r.Status == HttpStatusCode.Conflict));
        Assert.AreEqual(2, setup.Find(id)!.Version);
    }

    [TestMethod]
    public async Task Limit_HoldsForParallelRequestsAndAfterARestart()
    {
        using var setup = new Setup();
        setup.Add("alice", createdAt: DateTime.UtcNow.AddMinutes(-61));
        setup.Add("alice", createdAt: DateTime.UtcNow.AddMinutes(-50));

        var results = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => SendAsync(setup.Alice, "POST", "", Body())));

        Assert.AreEqual(FeedbackRepository.MaxPerHour - 1, results.Count(r => r.Status == HttpStatusCode.Created));
        var refused = results.Where(r => r.Status == HttpStatusCode.TooManyRequests).ToList();
        Assert.AreEqual(40 - FeedbackRepository.MaxPerHour + 1, refused.Count);
        Assert.IsTrue(refused.All(r => r.Text == """{"message":"You can send at most 10 reports per hour. Please try again in 10 minutes."}"""), refused[0].Text);
        Assert.AreEqual(FeedbackRepository.MaxPerHour + 1, setup.Reports.All().Count);
        Assert.AreEqual(HttpStatusCode.Created, (await SendAsync(setup.Bob, "POST", "", Body())).Status, "others are not affected");

        // A new repository knows nothing from before, like after a restart.
        var restarted = new FeedbackRepository(setup.Factory.Groups.Client, TimeProvider.System);
        var (report, wait) = await restarted.CreateAsync("id-alice", new FeedbackDaoV1(), default);
        Assert.IsNull(report);
        Assert.IsTrue(wait > TimeSpan.FromMinutes(9) && wait <= TimeSpan.FromMinutes(10), wait.ToString());
    }

    [TestMethod]
    public async Task Limit_FailedReportsDoNotBlockTheSender()
    {
        using var setup = new Setup();
        setup.Reports.Failure = new MongoException("secret-host");
        for (var i = 0; i < 3; i++)
        {
            var (status, text) = await SendAsync(setup.Alice, "POST", "", Body());
            Assert.AreEqual(HttpStatusCode.InternalServerError, status);
            Assert.IsFalse(text.Contains("secret-host", StringComparison.Ordinal), text);
        }
        setup.Reports.Failure = null;

        Assert.AreEqual(HttpStatusCode.Created, (await SendAsync(setup.Alice, "POST", "", Body())).Status);
    }

    [TestMethod]
    [DataRow("type", "bug", 400)]
    [DataRow("type", "Issue", 400)]
    [DataRow("type", null, 400)]
    [DataRow("title", null, 400)]
    [DataRow("title", " \u200B\n ", 400)]
    [DataRow("title", "x*120", 201)]
    [DataRow("title", "x*121", 400)]
    [DataRow("description", "", 400)]
    [DataRow("description", "x*5000", 201)]
    [DataRow("description", "x*5001", 400)]
    [DataRow("title", 5, 400)]
    [DataRow("page", "x*100000", 201)]
    [DataRow("browser", "x*100000", 201)]
    public async Task Texts_AreLimited(string field, object? value, int expected)
    {
        using var setup = new Setup();
        var sent = value is string text && text.StartsWith("x*", StringComparison.Ordinal) ? new string('x', int.Parse(text[2..])) : value;

        var (status, answer) = await SendAsync(setup.Alice, "POST", "", Body((field, sent)));

        Assert.AreEqual(expected, (int)status, answer);
        Assert.AreEqual(expected == 201 ? 1 : 0, setup.Reports.All().Count);
        Assert.IsTrue(setup.Reports.All().All(r => r.Page.Length <= 100 && r.Browser.Length <= 300));
    }

    [TestMethod]
    [DataRow("/", "/")]
    [DataRow("/recipes/", "/recipes/")]
    [DataRow("/recipes", "/recipes")]
    [DataRow("/recipes/?id=0123456789abcdef01234567&edit=1", "/recipes/")]
    [DataRow("/?code=secret&state=x&session_state=y", "/")]
    [DataRow("/places/#code=secret", "/places/")]
    [DataRow("/places/?search=doctor", "/places/")]
    [DataRow("https://bergeral.me/recipes/?code=secret", "")]
    [DataRow("//evil.example/x", "")]
    [DataRow("/recipes/%3Fcode=secret", "")]
    [DataRow("/recipes/;code=secret", "")]
    [DataRow("/<script>alert(1)</script>", "")]
    [DataRow("/recipes/\n", "")]
    [DataRow("javascript:alert(1)", "")]
    [DataRow(null, "")]
    public async Task Page_IsStoredWithoutAnythingBehindThePath(string? sent, string stored)
    {
        using var setup = new Setup();

        var (status, text) = await SendAsync(setup.Alice, "POST", "", Body(("page", sent)));

        Assert.AreEqual(HttpStatusCode.Created, status, text);
        Assert.AreEqual(stored, setup.Reports.All().Single().Page);
        Assert.IsFalse(setup.Snapshot().Contains("secret", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task HostileTexts_AreStoredAsPlainText()
    {
        using var setup = new Setup();
        const string html = "<img src=x onerror=alert(1)> {\"$gt\":\"\"} 😀";

        await SendAsync(setup.Alice, "POST", "", Body(("title", $"\u202E{html}\r\nsecond line"), ("description", $"{html}\r\n\u0000line 2"), ("browser", "Moz\u202Eilla\n<b> 😀é")));

        var stored = setup.Reports.All().Single();
        Assert.AreEqual($"{html} second line", stored.Title);
        Assert.AreEqual($"{html}\nline 2", stored.Description);
        Assert.AreEqual("Mozilla<b>", stored.Browser);
        CollectionAssert.AreEqual(new[] { stored.Title }, await TitlesAsync(setup.Admin, ""));
    }

    [TestMethod]
    [DataRow("POST", "")]
    [DataRow("POST", "null")]
    [DataRow("POST", "[]")]
    [DataRow("POST", """{"type":"issue","title":"\ud800","description":"x"}""")]
    [DataRow("POST", """{"type":"issue","title":{"$ne":1},"description":"x"}""")]
    [DataRow("PUT", "null")]
    [DataRow("PUT", """{"status":"done","answer":"x"}""")]
    [DataRow("PUT", """{"status":"open","answer":"x","version":1}""")]
    [DataRow("PUT", """{"answer":"x","version":1}""")]
    [DataRow("PUT", """{"status":"done","answer":"x","version":"1; drop"}""")]
    public async Task MalformedBody_Returns400(string method, string json)
    {
        using var setup = new Setup();
        var id = setup.Add("alice");
        var before = setup.Snapshot();
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/feedback" + (method == "PUT" ? $"/{id}" : "")) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        using var response = await setup.Admin.SendAsync(request);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.AreEqual(before, setup.Snapshot());
    }

    [TestMethod]
    public async Task Answer_AboveTheLimit_Returns400()
    {
        using var setup = new Setup();
        var id = setup.Add("alice");

        Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(setup.Admin, "PUT", $"/{id}", Decision(answer: new string('x', 5000)))).Status);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Admin, "PUT", $"/{id}", Decision(answer: new string('x', 5001), version: 2))).Status);
    }

    [TestMethod]
    public async Task Sender_IsLookedUpAndMayBeUnknown()
    {
        using var setup = new Setup();
        var gone = setup.Add("gone");
        setup.Add("alice");

        var reports = Read<AdminFeedbackPageDtoV1>((await SendAsync(setup.Admin, "GET", "")).Text).Reports;
        Assert.IsTrue(reports[0] is { SenderName: "alice", SenderDeleted: false } && reports[1] is { SenderName: null, SenderDeleted: true, SenderId: "id-gone" });

        setup.Factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns<IReadOnlyList<KeycloakUser>>(_ => throw new HttpRequestException("secret-host"));
        var (status, text) = await SendAsync(setup.Admin, "GET", "");
        Assert.AreEqual(HttpStatusCode.OK, status);
        Assert.IsTrue(Read<AdminFeedbackPageDtoV1>(text).Reports.All(r => r is { SenderName: null, SenderDeleted: false }), text);
        Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(setup.Admin, "PUT", $"/{gone}", Decision())).Status);
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Admin, "DELETE", $"/{gone}")).Status);
        Assert.IsFalse(setup.Snapshot().Contains("\"alice\"", StringComparison.Ordinal), "the username is not stored");
    }

    /// <summary>
    /// Keycloak does not answer until the caller gives up.
    /// </summary>
    private static async Task<IReadOnlyList<KeycloakUser>> HangAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return [];
    }

    [TestMethod]
    public async Task KeycloakThatHangs_DelaysOnlyTheFirstRequestAFewSeconds()
    {
        using var setup = new Setup();
        var id = setup.Add("alice", "Still here");
        setup.Factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns(call => HangAsync(call.Arg<CancellationToken>()));

        CollectionAssert.AreEqual(new[] { "Still here" }, await TitlesAsync(setup.Admin, "").WaitAsync(TimeSpan.FromSeconds(15)));

        for (var version = 1; version < 4; version++)
        {
            Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(setup.Admin, "GET", "")).Status);
            Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(setup.Admin, "PUT", $"/{id}", Decision(answer: $"{version}", version: version))).Status);
        }
        await setup.Factory.Keycloak.Received(1).GetUsersAsync(Arg.Any<CancellationToken>());
    }

    private sealed class CacheClock : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    [TestMethod]
    public async Task KeycloakFailure_IsForgottenAfterHalfAMinute()
    {
        using var setup = new Setup();
        setup.Add("alice");
        var clock = new CacheClock();
        using var app = setup.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IMemoryCache>(_ => new MemoryCache(new MemoryCacheOptions { Clock = clock }))));
        using var admin = app.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.Admin());
        async Task<string?> SenderAsync() => Read<AdminFeedbackPageDtoV1>((await SendAsync(admin, "GET", "")).Text).Reports.Single().SenderName;
        var isDown = true;
        setup.Factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns<IReadOnlyList<KeycloakUser>>(_ =>
            isDown ? throw new HttpRequestException("down") : [new("id-alice", "alice", true)]);
        Assert.IsNull(await SenderAsync());
        isDown = false;

        clock.UtcNow += TimeSpan.FromSeconds(29);
        Assert.IsNull(await SenderAsync());
        clock.UtcNow += TimeSpan.FromSeconds(2);
        Assert.AreEqual("alice", await SenderAsync());
    }

    [TestMethod]
    public async Task ClientGoneWhileKeycloakIsAsked_IsNoFailureOfKeycloak()
    {
        using var setup = new Setup();
        setup.Add("alice");
        using var gone = new CancellationTokenSource();
        var hasEnded = new TaskCompletionSource();
        setup.Factory.Keycloak.GetUsersAsync(Arg.Any<CancellationToken>()).Returns(
            async call =>
            {
                await gone.CancelAsync();
                try
                {
                    return await HangAsync(call.Arg<CancellationToken>());
                }
                finally
                {
                    hasEnded.SetResult();
                }
            },
            _ => Task.FromResult<IReadOnlyList<KeycloakUser>>([new("id-alice", "alice", true)]));

        await Assert.ThrowsAsync<OperationCanceledException>(() => setup.Admin.GetAsync("/api/feedback", gone.Token));
        await hasEnded.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await Task.Delay(200);

        Assert.AreEqual("alice", Read<AdminFeedbackPageDtoV1>((await SendAsync(setup.Admin, "GET", "")).Text).Reports.Single().SenderName);
    }

    [TestMethod]
    [DataRow("Insert")]
    [DataRow("FindOneAndUpdate")]
    public async Task ClientGoneDuringTheWrite_TheMessageIsStillSent(string write)
    {
        using var setup = new Setup();
        var sent = setup.CollectPushes("id-admin", "id-alice");
        var id = setup.Add("alice");
        using var gone = new CancellationTokenSource();
        setup.Reports.Before = async method =>
        {
            if (method == write)
            {
                await gone.CancelAsync();
                await Task.Delay(300);
            }
        };

        using var request = write == "Insert"
            ? new HttpRequestMessage(HttpMethod.Post, "/api/feedback") { Content = JsonContent.Create(Body()) }
            : new HttpRequestMessage(HttpMethod.Put, $"/api/feedback/{id}") { Content = JsonContent.Create(Decision()) };
        await Assert.ThrowsAsync<OperationCanceledException>(() => (write == "Insert" ? setup.Alice : setup.Admin).SendAsync(request, gone.Token));

        Assert.AreEqual(1, (await WaitForPushesAsync(sent, 1)).Length);
    }

    [TestMethod]
    [DataRow("FindOneAndUpdate")]
    [DataRow("Update")]
    public async Task LostDatabaseAnswer_SavingAgainSendsTheMessageOnce(string failing)
    {
        using var setup = new Setup();
        var sent = setup.CollectPushes("id-alice");
        var id = setup.Add("alice");
        var isLost = false;
        setup.Reports.After = method =>
        {
            if (failing == "FindOneAndUpdate" && method == failing && !isLost)
            {
                isLost = true;
                throw new MongoException("no answer");
            }
        };
        setup.Reports.Before = method =>
        {
            // Before the message is marked as sent.
            if (failing == "Update" && method == failing && !isLost)
            {
                isLost = true;
                throw new MongoException("down");
            }
            return Task.CompletedTask;
        };

        Assert.AreEqual(HttpStatusCode.InternalServerError, (await SendAsync(setup.Admin, "PUT", $"/{id}", Decision())).Status);
        for (var i = 0; i < 3; i++)
        {
            Assert.AreEqual(HttpStatusCode.OK, (await SendAsync(setup.Admin, "PUT", $"/{id}", Decision())).Status);
        }

        Assert.AreEqual(1, (await WaitForPushesAsync(sent, 1)).Length);
    }

    [TestMethod]
    public async Task TokenWithoutUserId_Returns401()
    {
        using var setup = new Setup();
        setup.Add("");
        using var client = setup.Factory.CreateClient(TestTokens.Create("alice", [], withSubject: false));

        Assert.AreEqual(HttpStatusCode.Unauthorized, (await SendAsync(client, "POST", "", Body())).Status);
        Assert.AreEqual(HttpStatusCode.Unauthorized, (await SendAsync(client, "GET", "/mine")).Status);
    }

    [TestMethod]
    public async Task NewReport_GoesToSubscribedAdminsWithoutItsText()
    {
        using var setup = new Setup();
        var sent = setup.CollectPushes("id-admin", "id-boss", "id-alice", "id-bob");

        await SendAsync(setup.Alice, "POST", "", Body(("title", "Secret title")));

        CollectionAssert.AreEqual(
            new[] { $"id-admin|The GateKeeper|There is a new report.||{PageAddress}", $"id-boss|The GateKeeper|There is a new report.||{PageAddress}" },
            await WaitForPushesAsync(sent, 2));
        await setup.Factory.Push.DidNotReceiveWithAnyArgs().SendNotificationToAllAsync("", "");
    }

    [TestMethod]
    public async Task NewReport_OfAnAdmin_GoesToTheOtherAdminsOnly()
    {
        using var setup = new Setup();
        var sent = setup.CollectPushes("id-admin", "id-boss");

        await SendAsync(setup.Admin, "POST", "", Body());

        CollectionAssert.AreEqual(new[] { $"id-boss|The GateKeeper|There is a new report.||{PageAddress}" }, await WaitForPushesAsync(sent, 1));
    }

    [TestMethod]
    public async Task NobodySubscribed_AsksNobody()
    {
        using var setup = new Setup();
        var sent = setup.CollectPushes();

        Assert.AreEqual(HttpStatusCode.Created, (await SendAsync(setup.Alice, "POST", "", Body())).Status);

        Assert.AreEqual(0, (await WaitForPushesAsync(sent, 0)).Length);
        await setup.Factory.Keycloak.DidNotReceiveWithAnyArgs().FindAdminsAsync([], default);
    }

    [TestMethod]
    public async Task Answer_GoesToTheSenderOncePerNewText()
    {
        using var setup = new Setup();
        var sent = setup.CollectPushes("id-admin", "id-boss", "id-alice", "id-bob");
        var id = setup.Add("alice");

        await SendAsync(setup.Admin, "PUT", $"/{id}", Decision("planned", ""));
        await SendAsync(setup.Admin, "PUT", $"/{id}", Decision("planned", "Secret answer", 2));
        await SendAsync(setup.Admin, "PUT", $"/{id}", Decision("done", "Secret answer", 3));
        await SendAsync(setup.Admin, "PUT", $"/{id}", Decision("done", "Lost race", 3));
        await SendAsync(setup.Admin, "PUT", $"/{id}", Decision("done", "", 4));

        CollectionAssert.AreEqual(new[] { $"id-alice|The GateKeeper|There is an answer to your report.||{PageAddress}" }, await WaitForPushesAsync(sent, 1));

        var own = setup.Add("admin");
        await SendAsync(setup.Admin, "PUT", $"/{own}", Decision());
        Assert.AreEqual(1, (await WaitForPushesAsync(sent, 1)).Length, "no message about the own answer");
    }

    [TestMethod]
    [DataRow("subscriptions throw")]
    [DataRow("subscriptions hang")]
    [DataRow("keycloak throws")]
    [DataRow("push throws")]
    [DataRow("push hangs")]
    public async Task FailingOrSlowPush_NeitherFailsNorDelaysTheRequest(string problem)
    {
        using var setup = new Setup();
        setup.CollectPushes("id-admin", "id-alice");
        var (push, keycloak) = (setup.Factory.Push, setup.Factory.Keycloak);
        var never = new TaskCompletionSource<IReadOnlyList<string>>().Task;
        switch (problem)
        {
            case "subscriptions throw": push.GetSubscribedUserIdsAsync(Arg.Any<CancellationToken>()).Returns<IReadOnlyList<string>>(_ => throw new MongoException("down")); break;
            case "subscriptions hang": push.GetSubscribedUserIdsAsync(Arg.Any<CancellationToken>()).Returns(never); break;
            case "keycloak throws": keycloak.FindAdminsAsync([], default).ReturnsForAnyArgs<IReadOnlyList<string>>(_ => throw new HttpRequestException("down")); break;
            case "push throws": push.SendNotificationToUserAsync("", "", "").ReturnsForAnyArgs(_ => throw new InvalidOperationException("down")); break;
            // Blocks its thread, which is worse than a slow answer.
            case "push hangs": push.SendNotificationToUserAsync("", "", "").ReturnsForAnyArgs(_ => { Thread.Sleep(20_000); return Task.CompletedTask; }); break;
        }

        var (status, text) = await SendAsync(setup.Alice, "POST", "", Body()).WaitAsync(TimeSpan.FromSeconds(8));
        var answer = await SendAsync(setup.Admin, "PUT", $"/{Read<FeedbackDtoV1>(text).Id}", Decision()).WaitAsync(TimeSpan.FromSeconds(8));

        Assert.AreEqual(HttpStatusCode.Created, status);
        Assert.AreEqual(HttpStatusCode.OK, answer.Status);
        Assert.AreEqual("Next week", setup.Reports.All().Single().Answer);
    }

    [TestMethod]
    public async Task Index_IsCreatedAlthoughOthersFail()
    {
        var client = Substitute.For<IMongoClient>();
        var database = client.GetDatabase("gateKeeper");
        database.GetCollection<TheGateKeeper.Server.Places.PlaceDaoV1>("places").Returns(_ => throw new MongoException("down"));
        var reports = database.GetCollection<FeedbackDaoV1>("feedback");

        await new StartUpService(client, StartUpServiceTests.NothingToRelease(), NullLogger<StartUpService>.Instance).StartAsync(default);

        await reports.Indexes.Received(1).CreateOneAsync(Arg.Is<CreateIndexModel<FeedbackDaoV1>>(m => m.Options.Name == "creatorId"), Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>());
    }
}
