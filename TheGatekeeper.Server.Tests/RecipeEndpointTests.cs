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
using TheGateKeeper.Server.Recipes;
using TheGatekeeper.Contracts;

namespace TheGatekeeper.Server.Tests;

[TestClass]
public sealed class RecipeEndpointTests
{
    private const string UnknownId = "0123456789abcdef01234567";
    private const string NotFoundBody = """{"message":"This recipe does not exist."}""";
    private static readonly HttpStatusCode s_ok = HttpStatusCode.OK;

    /// <summary>
    /// alice and bob are in Family; carol is in no group, like the admin.
    /// </summary>
    private sealed class Setup : IDisposable
    {
        public GateKeeperApiFactory Factory { get; } = new();
        public InMemoryCollection<RecipeDaoV1> Recipes => Factory.Groups.Recipes;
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
        /// Stores a recipe directly, without the API.
        /// </summary>
        public string Add(string creator, string? groupId = null, string title = "Soup")
        {
            var recipe = new RecipeDaoV1
            {
                Id = ObjectId.GenerateNewId().ToString(),
                CreatorId = $"id-{creator}",
                GroupId = groupId,
                Title = title,
                SearchText = EntryText.ToSearchForm(title),
            };
            Recipes.Add(recipe);
            return recipe.Id;
        }

        public RecipeDaoV1? Find(string id) => Recipes.All().FirstOrDefault(r => r.Id == id);

        public string Snapshot() => string.Join('\n', Recipes.All().Select(r => r.ToJson()));

        public void Dispose() => Factory.Dispose();
    }

    private static Dictionary<string, object?> Body(string? title = "Soup", string? groupId = null, long? version = 1, params (string Key, object? Value)[] more)
    {
        var body = new Dictionary<string, object?> { ["title"] = title, ["groupId"] = groupId, ["version"] = version };
        foreach (var (key, value) in more)
        {
            body[key] = value;
        }
        return body;
    }

    private static async Task<(HttpStatusCode Status, string Text)> SendAsync(HttpClient client, string method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), "/api/recipes" + path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<string[]> TitlesAsync(HttpClient client, string query = "")
    {
        var (status, text) = await SendAsync(client, "GET", query);
        Assert.AreEqual(s_ok, status, text);
        return Read<RecipePageDtoV1>(text).Recipes.Select(r => r.Title).ToArray();
    }

    private static T Read<T>(string text) => JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!;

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
    [DataRow("PUT", "/{id}/favourite", false, 401, 401, 404, 404, 204, 404)]
    [DataRow("DELETE", "/{id}", false, 401, 401, 404, 404, 204, 404)]
    [DataRow("GET", "", true, 401, 401, 200, 200, 200, 200)]
    [DataRow("GET", "/{id}", true, 401, 401, 404, 200, 200, 404)]
    [DataRow("PUT", "/{id}", true, 401, 401, 404, 200, 200, 404)]
    [DataRow("PUT", "/{id}/favourite", true, 401, 401, 404, 204, 204, 404)]
    [DataRow("DELETE", "/{id}", true, 401, 401, 404, 403, 204, 204)]
    [DataRow("POST", "", true, 401, 401, 403, 201, 201, 403)]
    [DataRow("POST", "", false, 401, 401, 201, 201, 201, 201)]
    public async Task EveryEndpoint_FollowsTheTablesOfThePlan(string method, string path, bool inGroup, int nobody, int forged, int stranger, int member, int creator, int admin)
    {
        foreach (var (caller, expected) in new[] { ("nobody", nobody), ("forged", forged), ("stranger", stranger), ("member", member), ("creator", creator), ("admin", admin) })
        {
            using var setup = new Setup();
            var groupId = inGroup ? setup.Family : null;
            var id = setup.Add("alice", groupId, "Secret soup");
            var before = setup.Snapshot();
            using var client = setup.Factory.CreateClient(TokenOf(caller));

            var (status, text) = await SendAsync(client, method, path.Replace("{id}", id), method is "POST" or "PUT"
                ? Body("Changed", groupId, 1, ("favourite", true))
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
                CollectionAssert.AreEqual(maySee ? ["Secret soup"] : Array.Empty<string>(), Read<RecipePageDtoV1>(text).Recipes.Select(r => r.Title).ToArray(), caller);
            }
        }
    }

    [TestMethod]
    public async Task UnknownMalformedAndForeignIds_GiveTheSameAnswer()
    {
        using var setup = new Setup();
        var foreign = setup.Add("carol");
        foreach (var id in new[] { UnknownId, foreign, "not-an-id", "%7B%22$ne%22:null%7D", new string('a', 500) })
        {
            foreach (var (method, path, body) in new (string, string, object?)[]
            {
                ("GET", "", null), ("PUT", "", Body()), ("PUT", "/favourite", new { favourite = true }), ("DELETE", "", null),
            })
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
    public async Task FormerMembers_LoseEverythingAlsoTheirOwnGroupRecipes()
    {
        using var setup = new Setup();
        var group = setup.Factory.Groups.Add("Club", "id-former", "id-bob");
        var id = setup.Add("former", group);
        using var former = setup.Factory.CreateClient(TokenOf("former creator"));
        Assert.AreEqual(s_ok, (await SendAsync(former, "GET", $"/{id}")).Status);

        (await setup.Admin.DeleteAsync($"/api/groups/{group}/members/id-former")).Dispose();

        foreach (var (method, path, body) in new (string, string, object?)[]
        {
            ("GET", "", null), ("PUT", "", Body(groupId: group)), ("PUT", "", Body()), ("PUT", "/favourite", new { favourite = true }), ("DELETE", "", null),
        })
        {
            var (status, text) = await SendAsync(former, method, $"/{id}{path}", body);
            Assert.AreEqual(HttpStatusCode.NotFound, status, method);
            Assert.AreEqual(NotFoundBody, text);
        }
        Assert.AreEqual(0, (await TitlesAsync(former)).Length);
        Assert.AreEqual(HttpStatusCode.Forbidden, (await SendAsync(former, "POST", "", Body(groupId: group))).Status);
        Assert.AreEqual(s_ok, (await SendAsync(setup.Bob, "GET", $"/{id}")).Status, "stays in the group");
    }

    [TestMethod]
    public async Task Admin_ReadsAndChangesGroupRecipesOnlyAsMember()
    {
        using var setup = new Setup();
        var other = setup.Factory.Groups.Add("Club", "id-admin");
        var shared = setup.Factory.Groups.Add("Both", "id-admin", "id-alice");
        var id = setup.Add("alice", shared);

        var (status, text) = await SendAsync(setup.Admin, "GET", $"/{id}");
        Assert.AreEqual(s_ok, status);
        Assert.IsTrue(Read<RecipeDtoV1>(text) is { IsMine: false, MayDeleteAndMove: true, GroupName: "Both" });

        Assert.AreEqual(HttpStatusCode.Forbidden, (await SendAsync(setup.Admin, "PUT", $"/{id}", Body())).Status, "only the creator makes it personal");
        Assert.AreEqual(HttpStatusCode.Forbidden, (await SendAsync(setup.Admin, "PUT", $"/{id}", Body(groupId: setup.Family))).Status, "not a member of the target");
        Assert.AreEqual(shared, setup.Find(id)!.GroupId);
        Assert.AreEqual(s_ok, (await SendAsync(setup.Admin, "PUT", $"/{id}", Body(groupId: other))).Status);
        Assert.AreEqual(other, setup.Find(id)!.GroupId);
        Assert.AreEqual("id-alice", setup.Find(id)!.CreatorId);
    }

    [TestMethod]
    public async Task Move_NeedsTheRightAndMembershipOfTheTarget()
    {
        using var setup = new Setup();
        var second = setup.Factory.Groups.Add("Second", "id-alice", "id-bob");
        var foreign = setup.Factory.Groups.Add("Foreign", "id-carol");
        var id = setup.Add("alice", setup.Family);

        foreach (var target in new[] { null, second })
        {
            var (status, text) = await SendAsync(setup.Bob, "PUT", $"/{id}", Body("Changed", target));
            Assert.AreEqual(HttpStatusCode.Forbidden, status, target);
            StringAssert.Contains(text, "can move it");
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
        Assert.AreEqual("Soup", setup.Find(id)!.Title);
        Assert.AreEqual(1, setup.Recipes.All().Count);

        // The id is stored as the group has it, not as it was sent.
        Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "PUT", $"/{id}", Body(groupId: second.ToUpperInvariant()))).Status);
        Assert.AreEqual(second, setup.Find(id)!.GroupId);
        Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "PUT", $"/{id}", Body(version: 2))).Status);
        Assert.IsNull(setup.Find(id)!.GroupId);
        Assert.AreEqual(HttpStatusCode.NotFound, (await SendAsync(setup.Bob, "GET", $"/{id}")).Status);
    }

    [TestMethod]
    public async Task CreateReadChangeDelete_KeepsAllFields()
    {
        using var setup = new Setup();
        var body = Body("  Tomato \t soup ", setup.Family, null,
            ("servings", 4), ("preparationMinutes", 10), ("cookingMinutes", 25),
            ("ingredients", new object?[] { new { amount = "1/2", unit = "kg", name = "Tomatoes" }, new { name = "Salt" }, new { amount = " ", unit = "", name = "" }, null }),
            ("steps", new[] { "Chop.\r\nThen cook.", "  ", "Serve." }), ("notes", "Good\ncold"), ("tags", new[] { "Vegan", " vegan ", "Quick" }),
            ("sourceLink", "https://example.com/soup?a=1&b=2#top"));

        var (status, text) = await SendAsync(setup.Alice, "POST", "", body);
        Assert.AreEqual(HttpStatusCode.Created, status, text);
        var created = Read<RecipeDtoV1>(text);
        Assert.IsTrue(created is { Title: "Tomato soup", Servings: 4, PreparationMinutes: 10, CookingMinutes: 25, Notes: "Good\ncold", Version: 1, IsMine: true, MayDeleteAndMove: true, GroupName: "Family", Favourite: false }, text);
        Assert.AreEqual("1/2|kg|Tomatoes, ||Salt", string.Join(", ", created.Ingredients.Select(i => $"{i.Amount}|{i.Unit}|{i.Name}")));
        CollectionAssert.AreEqual(new[] { "Chop.\nThen cook.", "Serve." }, created.Steps);
        CollectionAssert.AreEqual(new[] { "vegan", "quick" }, created.Tags);
        Assert.AreEqual("https://example.com/soup?a=1&b=2#top", created.SourceLink);
        Assert.IsFalse(text.Contains("id-alice", StringComparison.Ordinal), "user ids stay on the server");

        var forBob = Read<RecipeDtoV1>((await SendAsync(setup.Bob, "GET", $"/{created.Id}")).Text);
        Assert.IsTrue(forBob is { IsMine: false, MayDeleteAndMove: false, Title: "Tomato soup" });

        var changed = Read<RecipeDtoV1>((await SendAsync(setup.Bob, "PUT", $"/{created.Id}", Body("Cold soup", setup.Family))).Text);
        Assert.IsTrue(changed is { Title: "Cold soup", Servings: null, SourceLink: null, Notes: "", Version: 2 });
        Assert.AreEqual(0, changed.Ingredients.Count + changed.Steps.Count + changed.Tags.Count);
        Assert.AreEqual("id-alice", setup.Find(created.Id)!.CreatorId);
        Assert.AreEqual(0, (await TitlesAsync(setup.Bob, "?search=tomato")).Length, "the search follows a change");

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
            ("id", existing), ("_id", existing), ("creatorId", "id-carol"), ("CreatorId", "id-carol"), ("isMine", true), ("mayDeleteAndMove", true),
            ("createdAt", "2001-01-01T00:00:00Z"), ("updatedAt", "2001-01-01T00:00:00Z"), ("searchText", "hidden"), ("favourite", true), ("$set", new { CreatorId = "id-carol" }),
        ];

        var created = Read<RecipeDtoV1>((await SendAsync(setup.Alice, "POST", "", Body("New", null, 99, extra))).Text);
        Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "PUT", $"/{created.Id}", Body("Newer", null, 1, extra))).Status);

        var stored = setup.Find(created.Id)!;
        Assert.AreNotEqual(existing, created.Id);
        Assert.AreEqual(("id-alice", "newer", false, 2L), (stored.CreatorId, stored.SearchText, stored.Favourite, stored.Version));
        Assert.IsTrue(stored.CreatedAt.Year > 2001 && stored.UpdatedAt.Year > 2001);
        Assert.AreEqual(2, setup.Recipes.All().Count);
    }

    [TestMethod]
    public async Task StaleChange_Returns409WithTheCurrentRecipe()
    {
        using var setup = new Setup();
        var id = setup.Add("alice", setup.Family);
        Assert.AreEqual(s_ok, (await SendAsync(setup.Bob, "PUT", $"/{id}", Body("From Bob", setup.Family))).Status);

        // Also when the outdated change would move the recipe or names a group that is not hers.
        foreach (var target in new[] { setup.Family, null, UnknownId })
        {
            var (status, text) = await SendAsync(setup.Alice, "PUT", $"/{id}", Body("From Alice", target));
            Assert.AreEqual(HttpStatusCode.Conflict, status);
            var conflict = Read<RecipeConflictDtoV1>(text);
            Assert.AreEqual(("From Bob", 2L, "Family", true), (conflict.Current.Title, conflict.Current.Version, conflict.Current.GroupName, conflict.Current.IsMine));
        }
        Assert.AreEqual("From Bob", setup.Find(id)!.Title);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Alice, "PUT", $"/{id}", Body(version: null))).Status);
        Assert.AreEqual(HttpStatusCode.Conflict, (await SendAsync(setup.Alice, "PUT", $"/{id}", Body(version: 3))).Status);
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
        var winner = Read<RecipeDtoV1>(results.Single(r => r.Status == s_ok).Text);
        Assert.AreEqual((winner.Title, 2L), (setup.Find(id)!.Title, setup.Find(id)!.Version));
        Assert.IsTrue(results.Where(r => r.Status == HttpStatusCode.Conflict).All(r => Read<RecipeConflictDtoV1>(r.Text).Current.Title == winner.Title));
    }

    /// <summary>
    /// The change passes every check first. Only the filter of the update can stop it then.
    /// </summary>
    [TestMethod]
    public async Task ChangeBetweenCheckAndUpdate_IsStoppedByTheUpdateItself()
    {
        using var setup = new Setup();
        var second = setup.Factory.Groups.Add("Second", "id-alice");
        var id = setup.Add("alice", setup.Family);
        var acted = false;
        setup.Recipes.Before = async method =>
        {
            if (method == "FindOneAndUpdate" && !acted)
            {
                acted = true;
                Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "PUT", $"/{id}", Body("Moved away", second))).Status);
            }
        };

        var (status, text) = await SendAsync(setup.Bob, "PUT", $"/{id}", Body("Too late", setup.Family));

        Assert.AreEqual(HttpStatusCode.NotFound, status, text);
        Assert.AreEqual("Moved away", setup.Find(id)!.Title);
    }

    [TestMethod]
    public async Task Repository_ChecksTheAccessWithoutHelpFromTheEndpoint()
    {
        using var setup = new Setup();
        var repository = new RecipeRepository(setup.Factory.Groups.Client, StartUpServiceTests.Deletion(setup.Factory.Groups.Client), TimeProvider.System);
        var personal = setup.Add("alice");
        var shared = setup.Add("alice", setup.Family);
        var club = setup.Factory.Groups.Add("Club", "id-carol", "id-admin");
        var before = setup.Snapshot();
        foreach (var (user, isAdmin) in new[] { ("id-carol", false), ("id-admin", true) })
        {
            var claims = new List<Claim> { new("sub", user), new("realm_access", isAdmin ? """{"roles":["Admin"]}""" : "{}") };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
            var membership = new GroupMembership(setup.Factory.Groups.Client);
            var caller = (await EntryCaller.ReadAsync(principal, membership, default))!;
            var toPersonal = (await EntryTarget.ReadAsync(principal, membership, null, default))!;
            var toOwnGroup = (await EntryTarget.ReadAsync(principal, membership, club, default))!;
            Assert.IsNull(await EntryTarget.ReadAsync(principal, membership, setup.Family, default));
            Assert.AreEqual(isAdmin, caller.IsAdmin);
            foreach (var id in new[] { personal, shared })
            {
                Assert.IsNull(await repository.FindAsync(caller, id, default));
                Assert.AreEqual(EntryChange.NotFound, (await repository.ChangeAsync(caller, id, 1, new RecipeDaoV1 { Title = "x" }, toPersonal, default)).Change);
                Assert.AreEqual(EntryChange.NotFound, (await repository.ChangeAsync(caller, id, 1, new RecipeDaoV1 { Title = "x" }, toOwnGroup, default)).Change);
                Assert.IsFalse(await repository.SetFavouriteAsync(caller, id, true, default));
            }
            Assert.AreEqual(EntryChange.NotFound, await repository.DeleteAsync(caller, personal, default));
        }
        Assert.AreEqual(before, setup.Snapshot());
    }

    [TestMethod]
    public async Task Favourite_LosesNoEditAndNoEditResetsIt()
    {
        using var setup = new Setup();
        var id = setup.Add("alice", setup.Family);

        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Bob, "PUT", $"/{id}/favourite", new { favourite = true })).Status);
        var (status, text) = await SendAsync(setup.Alice, "PUT", $"/{id}", Body("Edited meanwhile", setup.Family, 1, ("favourite", false)));

        Assert.AreEqual(s_ok, status);
        Assert.IsTrue(Read<RecipeDtoV1>(text) is { Favourite: true, Title: "Edited meanwhile" });
        CollectionAssert.AreEqual(new[] { "Edited meanwhile" }, await TitlesAsync(setup.Bob, "?favourite=true"));
        Assert.AreEqual(HttpStatusCode.NoContent, (await SendAsync(setup.Bob, "PUT", $"/{id}/favourite", new { favourite = false })).Status);
        Assert.AreEqual(0, (await TitlesAsync(setup.Bob, "?favourite=true")).Length);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Bob, "PUT", $"/{id}/favourite", new { })).Status);
    }

    [TestMethod]
    public async Task DeletedGroup_MakesItsRecipesPersonalAgain()
    {
        using var setup = new Setup();
        var other = setup.Factory.Groups.Add("Other", "id-alice");
        var fromAlice = setup.Add("alice", setup.Family, "From Alice");
        var fromBob = setup.Add("bob", setup.Family, "From Bob");
        var elsewhere = setup.Add("alice", other, "Elsewhere");

        using (var deleted = await setup.Admin.DeleteAsync($"/api/groups/{setup.Family.ToUpperInvariant()}"))
        {
            Assert.AreEqual(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        Assert.IsNull(setup.Factory.Groups.Find(setup.Family));
        Assert.AreEqual(other, setup.Find(elsewhere)!.GroupId);
        CollectionAssert.AreEquivalent(new[] { "From Alice", "Elsewhere" }, await TitlesAsync(setup.Alice));
        CollectionAssert.AreEqual(new[] { "From Bob" }, await TitlesAsync(setup.Bob));
        Assert.AreEqual(HttpStatusCode.NotFound, (await SendAsync(setup.Bob, "GET", $"/{fromAlice}")).Status);

        // A form that was open the whole time gets the personal version, not "you are not a member".
        var (status, text) = await SendAsync(setup.Bob, "PUT", $"/{fromBob}", Body("Late", setup.Family));
        Assert.AreEqual(HttpStatusCode.Conflict, status);
        Assert.IsNull(Read<RecipeConflictDtoV1>(text).Current.GroupId);
    }

    [TestMethod]
    [DataRow("Insert")]
    [DataRow("FindOneAndUpdate")]
    public async Task GroupDeletedDuringASave_LeavesNoRecipeInTheDeletedGroup(string lateWrite)
    {
        using var setup = new Setup();
        var id = setup.Add("alice");
        var acted = false;
        setup.Recipes.Before = async method =>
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

        Assert.IsTrue(acted);
        Assert.IsTrue(status is HttpStatusCode.Created or HttpStatusCode.OK, text);
        Assert.IsNull(Read<RecipeDtoV1>(text).GroupId);
        Assert.IsTrue(setup.Recipes.All().All(r => r.GroupId is null));
        CollectionAssert.Contains(await TitlesAsync(setup.Alice), "Late");
        Assert.AreEqual(0, (await TitlesAsync(setup.Bob)).Length);
    }

    [TestMethod]
    [DataRow("UpdateMany", false)]
    [DataRow("UpdateMany", true)]
    [DataRow("Delete", false)]
    [DataRow("Delete", true)]
    public async Task DeletionThatBreaksOff_IsFinishedByTheAdminOrTheNextStart(string failing, bool restart)
    {
        using var setup = new Setup();
        var id = setup.Add("alice", setup.Family);
        Task Fail(string method) => method == failing ? throw new MongoException("down") : Task.CompletedTask;
        setup.Recipes.Before = setup.Factory.Groups.Before = Fail;
        using var broken = await setup.Admin.DeleteAsync($"/api/groups/{setup.Family}");
        setup.Recipes.Before = setup.Factory.Groups.Before = null;

        Assert.AreEqual(HttpStatusCode.InternalServerError, broken.StatusCode);
        Assert.AreEqual(0, setup.Factory.Groups.Find(setup.Family)!.MemberIds.Count);
        Assert.IsTrue((await setup.Admin.GetFromJsonAsync<GroupDtoV1[]>("/api/groups"))!.Single().IsBeingDeleted);
        var client = setup.Factory.Groups.Client;
        Assert.AreEqual(GroupChange.GroupNotFound, await new GroupRepository(client, TimeProvider.System).AddMemberAsync(setup.Family, "id-bob", default));

        if (restart)
        {
            await new StartUpService(client, StartUpServiceTests.Deletion(client), NullLogger<StartUpService>.Instance).StartAsync(default);
        }
        else
        {
            using var again = await setup.Admin.DeleteAsync($"/api/groups/{setup.Family}");
            Assert.AreEqual(HttpStatusCode.NoContent, again.StatusCode);
        }
        Assert.IsNull(setup.Factory.Groups.Find(setup.Family));
        Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "GET", $"/{id}")).Status);
    }

    [TestMethod]
    public void EveryTypeOfEntry_IsReleasedWithItsGroup()
    {
        using var setup = new Setup();
        var types = typeof(EntryDaoV1).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(EntryDaoV1)) && !t.IsAbstract).ToList();
        var registered = setup.Factory.Services.GetServices<IGroupEntries>().Select(e => e.GetType()).ToList();

        CollectionAssert.Contains(types, typeof(RecipeDaoV1));
        CollectionAssert.AreEquivalent(types.Select(t => typeof(GroupEntries<>).MakeGenericType(t)).ToList(), registered);
    }

    [TestMethod]
    public async Task UnusualCharacters_GiveNoServerError()
    {
        using var setup = new Setup();
        var id = setup.Add("alice");
        foreach (var text in new[] { "\uFFFE", "\uFFFF", "\0", "a\0b", "\u00AD", "\uFEFF", "mu\u0308sli", "\u0301", "\U0001F468\u200D\U0001F373" })
        {
            var escaped = Uri.EscapeDataString(text);
            foreach (var query in new[] { $"?search={escaped}", $"?tag={escaped}", $"?groupId={escaped}", $"?before={escaped}" })
            {
                Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "GET", query)).Status, query);
            }
            var body = Body($"x{text}", null, 1, ("notes", text), ("tags", new[] { text }), ("steps", new[] { text }), ("ingredients", new[] { new { name = $"x{text}" } }));
            Assert.AreEqual(HttpStatusCode.Created, (await SendAsync(setup.Alice, "POST", "", body)).Status, escaped);
        }
        foreach (var query in new[] { "?search=%ED%A0%80", "?tag=%FF", "?search=%00" })
        {
            Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "GET", query)).Status, query);
        }
        // Half of a character pair, as raw JSON.
        foreach (var json in new[] { """{"title":"a\ud800","version":1}""", """{"title":"a","version":1,"tags":["\udc00"]}""", """{"title":"a","version":1,"steps":["\ud800x"]}""" })
        {
            using var response = await setup.Alice.PutAsync($"/api/recipes/{id}", new StringContent(json, Encoding.UTF8, "application/json"));
            Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode, json);
        }
    }

    [TestMethod]
    public async Task Search_IgnoresSoftHyphens()
    {
        using var setup = new Setup();
        await SendAsync(setup.Alice, "POST", "", Body("To\u00ADma\u00ADto soup", more: ("tags", new[] { "ve\u00ADgan", "vegan" })));

        Assert.AreEqual(1, (await TitlesAsync(setup.Alice, "?search=tomato")).Length);
        Assert.AreEqual(1, (await TitlesAsync(setup.Alice, "?search=to%C2%ADmato&tag=ve%C2%ADgan")).Length);
        CollectionAssert.AreEqual(new[] { "vegan" }, setup.Recipes.All().Single().Tags);
    }

    [TestMethod]
    public async Task Start_ReleasesRecipesOfGroupsThatNoLongerExist()
    {
        using var setup = new Setup();
        var orphan = setup.Add("alice", UnknownId);
        var shared = setup.Add("alice", setup.Family);
        Assert.AreEqual(HttpStatusCode.NotFound, (await SendAsync(setup.Alice, "GET", $"/{orphan}")).Status);
        var client = setup.Factory.Groups.Client;
        var start = new StartUpService(client, StartUpServiceTests.Deletion(client), NullLogger<StartUpService>.Instance);

        setup.Factory.Groups.Failure = new MongoException("down");
        await start.StartAsync(default);
        Assert.AreEqual(setup.Family, setup.Find(shared)!.GroupId, "unknown groups are not deleted groups");

        setup.Factory.Groups.Failure = null;
        await start.StartAsync(default);
        Assert.AreEqual(s_ok, (await SendAsync(setup.Alice, "GET", $"/{orphan}")).Status);
        Assert.AreEqual(setup.Family, setup.Find(shared)!.GroupId);
        Assert.AreEqual(1L, setup.Find(shared)!.Version);
    }

    public static IEnumerable<object?[]> Limits()
    {
        static string Text(int length) => new('x', length);
        static object[] Ingredients(int count) => Enumerable.Range(0, count).Select(i => (object)new { name = $"n{i}" }).ToArray();
        static string[] Texts(int count) => Enumerable.Range(0, count).Select(i => $"t{i}").ToArray();

        yield return ["title", Text(120), true];
        yield return ["title", Text(121), false];
        yield return ["title", "   ", false];
        yield return ["title", null, false];
        yield return ["title", "\u200B\u202E", false];
        yield return ["title", new Dictionary<string, object?> { ["$ne"] = null }, false];
        yield return ["servings", 1, true];
        yield return ["servings", 100, true];
        yield return ["servings", 0, false];
        yield return ["servings", 101, false];
        yield return ["servings", -1, false];
        yield return ["servings", 1.5, false];
        yield return ["servings", 99999999999, false];
        yield return ["servings", "4", true];
        yield return ["preparationMinutes", 0, true];
        yield return ["preparationMinutes", 10081, false];
        yield return ["cookingMinutes", 10080, true];
        yield return ["cookingMinutes", -1, false];
        yield return ["ingredients", Ingredients(100), true];
        yield return ["ingredients", Ingredients(101), false];
        yield return ["ingredients", new object[] { new { amount = "1", unit = "kg" } }, false];
        yield return ["ingredients", new object[] { new { amount = Text(20), unit = Text(20), name = Text(100) } }, true];
        yield return ["ingredients", new object[] { new { amount = Text(21), name = "x" } }, false];
        yield return ["ingredients", new object[] { new { unit = Text(21), name = "x" } }, false];
        yield return ["ingredients", new object[] { new { name = Text(101) } }, false];
        yield return ["steps", Texts(50), true];
        yield return ["steps", Texts(51), false];
        yield return ["steps", Enumerable.Repeat("", 51).ToArray(), false];
        yield return ["steps", new[] { Text(1000) }, true];
        yield return ["steps", new[] { Text(1001) }, false];
        yield return ["steps", new[] { (string?)null }, true];
        yield return ["steps", "no list", false];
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
        Assert.AreEqual(accepted ? 2 : 1, setup.Recipes.All().Count);
    }

    [TestMethod]
    [DataRow("https://example.com", "https://example.com/")]
    [DataRow("  HTTPS://Example.com:8443/a%20b?q=%0d#x ", "https://example.com:8443/a%20b?q=%0d#x")]
    [DataRow("https://www.example.com/@cook/soup", "https://www.example.com/@cook/soup")]
    [DataRow("", null)]
    [DataRow("http://example.com", "")]
    [DataRow("javascript:alert(1)", "")]
    [DataRow("java\nscript:alert(1)", "")]
    [DataRow("data:text/html,x", "")]
    [DataRow("//example.com", "")]
    [DataRow("/recipes/", "")]
    [DataRow("example.com", "")]
    [DataRow("https:example.com", "")]
    [DataRow("https:/example.com", "")]
    [DataRow("https://192.168.1.10/a", "https://192.168.1.10/a")]
    [DataRow("https://[::1]/", "https://[::1]/")]
    [DataRow("https://3sat.example/", "https://3sat.example/")]
    [DataRow("https://192.168.1.300/recipe", "")]
    [DataRow("https://1.2.3.4.5/", "")]
    [DataRow("https://example.1/", "")]
    [DataRow("https://example.1./", "")]
    [DataRow("https://example.0x1/", "")]
    [DataRow("https://./", "")]
    [DataRow("https://", "")]
    [DataRow("https:///path", "")]
    [DataRow("https://user:secret@example.com/", "")]
    [DataRow("https://example.com@evil.example/", "")]
    [DataRow("https://@example.com/", "")]
    [DataRow("https://example.com\\@evil.example/", "")]
    [DataRow("https:\\\\example.com", "")]
    [DataRow("https://example.com/\u202Egnp.exe", "")]
    [DataRow("https://exa mple.com/", "")]
    [DataRow("https://example.com/a\r\nb", "")]
    public async Task SourceLink_AcceptsOnlyPlainHttps(string sent, string? stored)
    {
        using var setup = new Setup();

        var (status, text) = await SendAsync(setup.Alice, "POST", "", Body(more: ("sourceLink", sent)));

        if (stored == "")
        {
            Assert.AreEqual(HttpStatusCode.BadRequest, status, text);
            Assert.AreEqual(0, setup.Recipes.All().Count);
        }
        else
        {
            Assert.AreEqual(HttpStatusCode.Created, status, text);
            Assert.AreEqual(stored, setup.Recipes.All().Single().SourceLink);
        }
    }

    [TestMethod]
    public async Task HostileText_IsStoredAsWrittenWithoutInvisibleCharacters()
    {
        using var setup = new Setup();
        const string Html = "<img src=x onerror=alert(1)>{{7*7}}${jndi}";

        var (status, _) = await SendAsync(setup.Alice, "POST", "", Body($"{Html}\u202E\0", more: ("steps", new[] { $"{Html}\n\u0007second" })));

        Assert.AreEqual(HttpStatusCode.Created, status);
        Assert.AreEqual(Html, setup.Recipes.All().Single().Title);
        Assert.AreEqual($"{Html}\nsecond", setup.Recipes.All().Single().Steps.Single());
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("")]
    [DataRow("[]")]
    [DataRow("{\"title\":")]
    [DataRow("{\"title\":\"\\ud800\"}")]
    public async Task MalformedBody_Returns400(string json)
    {
        using var setup = new Setup();
        var id = setup.Add("alice");

        using var create = await setup.Alice.PostAsync("/api/recipes", new StringContent(json, Encoding.UTF8, "application/json"));
        using var change = await setup.Alice.PutAsync($"/api/recipes/{id}", new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.AreEqual(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, change.StatusCode);
    }

    [TestMethod]
    [DataRow("tomato", "Tomato (fresh) 50% soup")]
    [DataRow("SOUP TOMATO", "Tomato (fresh) 50% soup")]
    [DataRow("(fresh)", "Tomato (fresh) 50% soup")]
    [DataRow("50%", "Tomato (fresh) 50% soup")]
    [DataRow("(", "Tomato (fresh) 50% soup")]
    [DataRow("a.b*c", "a.b*c [x] $1 ^\\d+|")]
    [DataRow("[x]", "a.b*c [x] $1 ^\\d+|")]
    [DataRow("$1", "a.b*c [x] $1 ^\\d+|")]
    [DataRow("^\\d+|", "a.b*c [x] $1 ^\\d+|")]
    [DataRow("m\u00DCSLI", "M\u00FCsli")]
    [DataRow(".*", null)]
    [DataRow("t.mato", null)]
    [DataRow("a|b", null)]
    [DataRow("\\Q", null)]
    [DataRow("{\"$ne\":null}", null)]
    [DataRow("(?i)tomato", null)]
    [DataRow("(a+)+$", null)]
    [DataRow("tomato rice", null)]
    public async Task Search_IsLiteral(string search, string? expected)
    {
        using var setup = new Setup();
        foreach (var title in new[] { "Tomato (fresh) 50% soup", "a.b*c [x] $1 ^\\d+|", "M\u00FCsli" })
        {
            setup.Add("alice", title: title);
        }

        CollectionAssert.AreEqual(expected is null ? [] : new[] { expected }, await TitlesAsync(setup.Alice, $"?search={Uri.EscapeDataString(search)}"));
    }

    [TestMethod]
    public async Task ListFilters_CombineAndNeverShowMore()
    {
        using var setup = new Setup();
        var foreign = setup.Factory.Groups.Add("Foreign", "id-carol");
        setup.Add("carol", foreign, "Foreign soup");
        setup.Add("carol", null, "Private soup");
        await SendAsync(setup.Alice, "POST", "", Body("Personal soup", null, null, ("tags", new[] { "Vegan" }), ("ingredients", new[] { new { name = "Leek" } })));
        await SendAsync(setup.Alice, "POST", "", Body("Family cake", setup.Family, null, ("tags", new[] { "vegan", "sweet" })));

        async Task Check(string query, params string[] expected) => CollectionAssert.AreEqual(expected, await TitlesAsync(setup.Alice, query), query);
        await Check("", "Family cake", "Personal soup");
        await Check("?personal=true", "Personal soup");
        await Check($"?groupId={setup.Family}", "Family cake");
        await Check($"?groupId={foreign}");
        await Check("?groupId=not-an-id");
        await Check("?groupId=");
        await Check("?before=not-an-id");
        await Check("?tag=VEGAN", "Family cake", "Personal soup");
        await Check("?tag=veg");
        await Check("?tag=vegan&search=soup&personal=true", "Personal soup");
        await Check("?search=leek", "Personal soup");
        await Check("?search=sweet", "Family cake");
        await Check("?search=private");
        await Check("?creatorId=id-carol&search=soup", "Personal soup");
        await Check("?tag=a&tag=b");
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Alice, "GET", $"?search={new string('x', 101)}")).Status);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendAsync(setup.Alice, "GET", "?favourite=x")).Status);
        await Check($"?search={new string('x', 100)}");
    }

    [TestMethod]
    public async Task List_ComesInPagesWithoutGapsOrLongTexts()
    {
        using var setup = new Setup();
        for (var i = 0; i < 2 * EntrySearch.PageSize; i++)
        {
            setup.Add("alice", i % 2 == 0 ? setup.Family : null, $"Recipe {i}");
        }
        setup.Recipes.Add(new RecipeDaoV1 { Id = ObjectId.GenerateNewId().ToString(), CreatorId = "id-alice", Title = "Last", Steps = ["long text"], Notes = "long text" });

        var titles = new List<string>();
        var sizes = new List<int>();
        for (string? before = null; ;)
        {
            var (_, text) = await SendAsync(setup.Alice, "GET", before is null ? "" : $"?before={before}");
            Assert.IsFalse(text.Contains("long text", StringComparison.Ordinal));
            var page = Read<RecipePageDtoV1>(text);
            titles.AddRange(page.Recipes.Select(r => r.Title));
            sizes.Add(page.Recipes.Count);
            if (!page.HasMore)
            {
                break;
            }
            before = page.Recipes[^1].Id;
            // A new recipe does not shift the pages.
            setup.Add("alice", title: "Added meanwhile");
        }

        CollectionAssert.AreEqual(new[] { 50, 50, 1 }, sizes);
        CollectionAssert.AreEqual(Enumerable.Range(0, 100).Reverse().Select(i => $"Recipe {i}").Prepend("Last").ToArray(), titles);
    }

    [TestMethod]
    public async Task Create_AboveTheLimitPerCreator_Returns409()
    {
        using var setup = new Setup();
        for (var i = 0; i < EntryAccess.MaxPerCreator; i++)
        {
            setup.Add("alice", i % 2 == 0 ? setup.Family : null);
        }

        Assert.AreEqual(HttpStatusCode.Conflict, (await SendAsync(setup.Alice, "POST", "", Body())).Status);
        Assert.AreEqual(HttpStatusCode.Created, (await SendAsync(setup.Bob, "POST", "", Body())).Status);
    }

    [TestMethod]
    public async Task RateLimit_AppliesToRecipes()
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
    public async Task TokenWithoutUserId_Returns401()
    {
        using var setup = new Setup();
        setup.Recipes.Add(new RecipeDaoV1 { Id = UnknownId, CreatorId = "", Title = "Nobody's" });
        using var client = setup.Factory.CreateClient(TestTokens.Create("alice", ["Admin"], withSubject: false));

        foreach (var (method, path) in new[] { ("GET", ""), ("GET", $"/{UnknownId}"), ("POST", ""), ("PUT", $"/{UnknownId}"), ("PUT", $"/{UnknownId}/favourite"), ("DELETE", $"/{UnknownId}") })
        {
            Assert.AreEqual(HttpStatusCode.Unauthorized, (await SendAsync(client, method, path, method is "POST" or "PUT" ? Body(more: ("favourite", true)) : null)).Status, method);
        }
    }

    [TestMethod]
    public async Task DatabaseError_IsAnsweredWithAGeneralMessage()
    {
        using var setup = new Setup();
        var id = setup.Add("alice");
        foreach (var groupsFail in new[] { true, false })
        {
            setup.Factory.Groups.Failure = groupsFail ? new MongoException("secret-host") : null;
            setup.Recipes.Failure = groupsFail ? null : new MongoException("secret-host");
            foreach (var (method, path, body) in new (string, string, object?)[]
            {
                ("GET", "", null), ("GET", $"/{id}", null), ("POST", "", Body()), ("PUT", $"/{id}", Body()), ("PUT", $"/{id}/favourite", new { favourite = true }), ("DELETE", $"/{id}", null),
            })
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
        var recipes = client.GetDatabase("gateKeeper").GetCollection<RecipeDaoV1>("recipes");
        recipes.Indexes.CreateOneAsync(Arg.Is<CreateIndexModel<RecipeDaoV1>>(m => m.Options.Name == "creatorId_groupId"), Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new MongoException("down")));

        await new StartUpService(client, StartUpServiceTests.NothingToRelease(), NullLogger<StartUpService>.Instance).StartAsync(default);

        await recipes.Indexes.Received(1).CreateOneAsync(Arg.Is<CreateIndexModel<RecipeDaoV1>>(m => m.Options.Name == "groupId"), Arg.Any<CreateOneIndexOptions>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The answer has no such fields, so only the repository shows whether they were read.
    /// </summary>
    [TestMethod]
    public async Task List_DoesNotReadLongContent()
    {
        using var setup = new Setup();
        setup.Recipes.Add(new RecipeDaoV1 { Id = UnknownId, CreatorId = "id-alice", Notes = "x", SearchText = "x", Steps = ["x"], Ingredients = [new() { Name = "x" }] });
        var client = setup.Factory.Groups.Client;
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "id-alice")], "Bearer"));
        var caller = (await EntryCaller.ReadAsync(principal, new GroupMembership(client), default))!;
        var repository = new RecipeRepository(client, StartUpServiceTests.Deletion(client), TimeProvider.System);

        var (entries, _) = await repository.SearchAsync(caller, new RecipeQuery(new EntryQuery(null, false, null, null, null), false), default);

        var entry = entries.Single();
        Assert.IsTrue(entry.Steps.Count + entry.Ingredients.Count == 0 && entry.Notes == "" && entry.SearchText == "", entry.ToJson());
    }
}
