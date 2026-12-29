using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;
using NSubstitute;
using System.Net;
using System.Reflection;
using TheGateKeeper.Server.Feedback;
using TheGateKeeper.Server.Groups;
using TheGateKeeper.Server.Places;
using TheGateKeeper.Server.Recipes;

namespace TheGatekeeper.Server.Tests;

/// <summary>
/// The groups, recipes, places and reports in memory (see <see cref="InMemoryCollection{T}"/>), behind one database client.
/// </summary>
internal sealed class InMemoryGroups
{
    private readonly InMemoryCollection<GroupDaoV1> _groups;

    public IMongoClient Client { get; } = Substitute.For<IMongoClient>();

    public InMemoryCollection<RecipeDaoV1> Recipes { get; }

    public InMemoryCollection<PlaceDaoV1> Places { get; }

    public InMemoryCollection<FeedbackDaoV1> Feedback { get; }

    public InMemoryGroups()
    {
        var database = Substitute.For<IMongoDatabase>();
        Client.GetDatabase("gateKeeper").Returns(database);
        _groups = new InMemoryCollection<GroupDaoV1>(database, "groups", EnsureNameIsFree);
        Recipes = new InMemoryCollection<RecipeDaoV1>(database, "recipes");
        Places = new InMemoryCollection<PlaceDaoV1>(database, "places");
        Feedback = new InMemoryCollection<FeedbackDaoV1>(database, "feedback");
    }

    /// <summary>
    /// When set, every call to the groups throws it.
    /// </summary>
    public Exception? Failure
    {
        get => _groups.Failure;
        set => _groups.Failure = value;
    }

    /// <inheritdoc cref="InMemoryCollection{T}.Before"/>
    public Func<string, Task>? Before
    {
        get => _groups.Before;
        set => _groups.Before = value;
    }

    /// <summary>
    /// Stores a group and returns its id.
    /// </summary>
    public string Add(string name, params string[] memberIds)
    {
        var group = new GroupDaoV1 { Id = ObjectId.GenerateNewId().ToString(), Name = name, MemberIds = [.. memberIds] };
        _groups.Add(group);
        return group.Id;
    }

    public GroupDaoV1? Find(string id) => _groups.All().FirstOrDefault(g => g.Id == id);

    public int Count => _groups.All().Count;

    /// <summary>
    /// Does what the unique index does in MongoDB. The driver offers no public way to create the error.
    /// </summary>
    private static void EnsureNameIsFree(BsonDocument group, IEnumerable<BsonDocument> others)
    {
        if (others.Any(d => string.Equals(d["Name"].AsString, group["Name"].AsString, StringComparison.OrdinalIgnoreCase)))
        {
            var error = (WriteError)Activator.CreateInstance(typeof(WriteError), BindingFlags.Instance | BindingFlags.NonPublic, null,
                [ServerErrorCategory.DuplicateKey, 11000, "duplicate key", new BsonDocument()], null)!;
            throw new MongoWriteException(new ConnectionId(new ServerId(new ClusterId(), new DnsEndPoint("test.invalid", 27017))), error, null, null);
        }
    }
}
