using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Servers;
using NSubstitute;
using System.Net;
using System.Reflection;
using TheGateKeeper.Server.Groups;

namespace TheGatekeeper.Server.Tests;

/// <summary>
/// Stands in for the groups collection. The real repository code runs against it: each call is atomic, as in MongoDB,
/// and the rendered filters and updates are applied to the stored documents. Only the operators the groups use are
/// known, any other one throws. It does not prove that a real MongoDB accepts the commands.
/// </summary>
internal sealed class InMemoryGroups
{
    private readonly Lock _lock = new();
    private readonly List<BsonDocument> _documents = [];

    public IMongoClient Client { get; } = Substitute.For<IMongoClient>();

    /// <summary>
    /// When set, every database call throws it.
    /// </summary>
    public Exception? Failure { get; set; }

    public InMemoryGroups()
    {
        var database = Substitute.For<IMongoDatabase>();
        var collection = Substitute.For<IMongoCollection<GroupDaoV1>>();
        Client.GetDatabase("gateKeeper").Returns(database);
        database.GetCollection<GroupDaoV1>("groups").Returns(collection);
        var serializer = BsonSerializer.LookupSerializer<GroupDaoV1>();
        collection.DocumentSerializer.Returns(serializer);

        collection.CountDocumentsAsync(Arg.Any<FilterDefinition<GroupDaoV1>>(), Arg.Any<CountOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => Run(() => (long)Matching(call.Arg<FilterDefinition<GroupDaoV1>>()).Count));
        collection.FindAsync(Arg.Any<FilterDefinition<GroupDaoV1>>(), Arg.Any<FindOptions<GroupDaoV1, GroupDaoV1>>(), Arg.Any<CancellationToken>())
            .Returns(call => Run(() => Cursor(Matching(call.Arg<FilterDefinition<GroupDaoV1>>()))));
        collection.InsertOneAsync(Arg.Any<GroupDaoV1>(), Arg.Any<InsertOneOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => Run(() => { EnsureNameIsFree(call.Arg<GroupDaoV1>().Name, null); _documents.Add(call.Arg<GroupDaoV1>().ToBsonDocument()); return true; }));
        collection.DeleteOneAsync(Arg.Any<FilterDefinition<GroupDaoV1>>(), Arg.Any<CancellationToken>())
            .Returns(call => Run<DeleteResult>(() =>
            {
                var found = Matching(call.Arg<FilterDefinition<GroupDaoV1>>()).Take(1).ToList();
                found.ForEach(d => _documents.Remove(d));
                return new DeleteResult.Acknowledged(found.Count);
            }));
        collection.UpdateOneAsync(Arg.Any<FilterDefinition<GroupDaoV1>>(), Arg.Any<UpdateDefinition<GroupDaoV1>>(), Arg.Any<UpdateOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => Run<UpdateResult>(() =>
            {
                var found = Matching(call.Arg<FilterDefinition<GroupDaoV1>>()).FirstOrDefault();
                if (found is not null)
                {
                    Apply(found, call.Arg<UpdateDefinition<GroupDaoV1>>().Render(Args()).AsBsonDocument);
                }
                return new UpdateResult.Acknowledged(found is null ? 0 : 1, null, null);
            }));
    }

    /// <summary>
    /// Stores a group and returns its id.
    /// </summary>
    public string Add(string name, params string[] memberIds)
    {
        var group = new GroupDaoV1 { Id = ObjectId.GenerateNewId().ToString(), Name = name, MemberIds = [.. memberIds] };
        lock (_lock)
        {
            _documents.Add(group.ToBsonDocument());
        }
        return group.Id;
    }

    public GroupDaoV1? Find(string id)
    {
        lock (_lock)
        {
            return _documents.Select(d => BsonSerializer.Deserialize<GroupDaoV1>(d)).FirstOrDefault(g => g.Id == id);
        }
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _documents.Count;
            }
        }
    }

    // Leaves the caller's thread first, so that concurrent requests really interleave between two calls.
    private async Task<T> Run<T>(Func<T> operation)
    {
        await Task.Yield();
        lock (_lock)
        {
            return Failure is null ? operation() : throw Failure;
        }
    }

    /// <summary>
    /// Does what the unique index does in MongoDB. The driver offers no public way to create the error.
    /// </summary>
    private void EnsureNameIsFree(string name, BsonDocument? self)
    {
        if (_documents.Any(d => d != self && string.Equals(d["Name"].AsString, name, StringComparison.OrdinalIgnoreCase)))
        {
            var error = (WriteError)Activator.CreateInstance(typeof(WriteError), BindingFlags.Instance | BindingFlags.NonPublic, null,
                [ServerErrorCategory.DuplicateKey, 11000, "duplicate key", new BsonDocument()], null)!;
            throw new MongoWriteException(new ConnectionId(new ServerId(new ClusterId(), new DnsEndPoint("test.invalid", 27017))), error, null, null);
        }
    }

    private static RenderArgs<GroupDaoV1> Args() =>
        new(BsonSerializer.LookupSerializer<GroupDaoV1>(), BsonSerializer.SerializerRegistry);

    private List<BsonDocument> Matching(FilterDefinition<GroupDaoV1> filter)
    {
        var rendered = filter.Render(Args());
        return _documents.Where(d => Matches(d, rendered)).ToList();
    }

    private static bool Matches(BsonDocument document, BsonDocument filter) => filter.All(condition => condition.Name switch
    {
        "$and" => condition.Value.AsBsonArray.All(f => Matches(document, f.AsBsonDocument)),
        "$or" => condition.Value.AsBsonArray.Any(f => Matches(document, f.AsBsonDocument)),
        var name when name.StartsWith('$') => throw new NotSupportedException(name),
        var path => MatchesField(Read(document, path), condition.Value),
    });

    private static bool MatchesField(BsonValue? actual, BsonValue expected)
    {
        if (expected is BsonDocument { ElementCount: > 0 } operators && operators.GetElement(0).Name.StartsWith('$'))
        {
            return operators.All(o => o.Name == "$exists" ? o.Value.AsBoolean == actual is not null : throw new NotSupportedException(o.Name));
        }
        return actual is BsonArray array ? array.Contains(expected) : expected.Equals(actual);
    }

    private static BsonValue? Read(BsonDocument document, string path)
    {
        BsonValue? value = document;
        foreach (var part in path.Split('.'))
        {
            value = value switch
            {
                BsonDocument d => d.GetValue(part, null),
                BsonArray a when int.Parse(part) < a.Count => a[int.Parse(part)],
                _ => null,
            };
        }
        return value;
    }

    private void Apply(BsonDocument document, BsonDocument update)
    {
        foreach (var (operation, field) in update.SelectMany(o => o.Value.AsBsonDocument.Select(f => (o.Name, f))))
        {
            switch (operation)
            {
                case "$set":
                    if (field.Name == nameof(GroupDaoV1.Name))
                    {
                        EnsureNameIsFree(field.Value.AsString, document);
                    }
                    document[field.Name] = field.Value;
                    break;
                case "$addToSet":
                    if (!document[field.Name].AsBsonArray.Contains(field.Value))
                    {
                        document[field.Name].AsBsonArray.Add(field.Value);
                    }
                    break;
                case "$pull":
                    while (document[field.Name].AsBsonArray.Remove(field.Value)) { }
                    break;
                default:
                    throw new NotSupportedException(operation);
            }
        }
    }

    private static IAsyncCursor<GroupDaoV1> Cursor(List<BsonDocument> documents)
    {
        var batch = documents.Select(d => BsonSerializer.Deserialize<GroupDaoV1>(d)).ToList();
        var cursor = Substitute.For<IAsyncCursor<GroupDaoV1>>();
        cursor.Current.Returns(batch);
        cursor.MoveNextAsync(Arg.Any<CancellationToken>()).Returns(true, false);
        return cursor;
    }
}
