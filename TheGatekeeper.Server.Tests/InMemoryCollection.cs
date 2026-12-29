using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using NSubstitute;
using System.Text.RegularExpressions;

namespace TheGatekeeper.Server.Tests;

/// <summary>
/// Stands in for a collection. The real repository code runs against it: each call is atomic, as in MongoDB, and the
/// rendered filters and updates are applied to the stored documents. Only the operators the app uses are known, any
/// other one throws. It does not prove that a real MongoDB accepts the commands.
/// </summary>
internal sealed class InMemoryCollection<T> where T : class
{
    private readonly Lock _lock = new();
    private readonly List<BsonDocument> _documents = [];

    /// <summary>
    /// Does what a unique index does: throws when the value of the field is taken by another document.
    /// </summary>
    private readonly Action<BsonDocument, IEnumerable<BsonDocument>>? _checkUnique;

    /// <summary>
    /// When set, every database call throws it.
    /// </summary>
    public Exception? Failure { get; set; }

    /// <summary>
    /// Runs before a call, outside the lock, with the name of the driver method. Lets a test act between two calls.
    /// </summary>
    public Func<string, Task>? Before { get; set; }

    /// <summary>
    /// Runs after a call was applied. Throwing here is a lost answer of the database.
    /// </summary>
    public Action<string>? After { get; set; }

    /// <summary>
    /// The last rendered filter.
    /// </summary>
    public BsonDocument? LastFilter { get; private set; }

    public InMemoryCollection(IMongoDatabase database, string name, Action<BsonDocument, IEnumerable<BsonDocument>>? checkUnique = null)
    {
        _checkUnique = checkUnique;
        var collection = Substitute.For<IMongoCollection<T>>();
        database.GetCollection<T>(name).Returns(collection);
        var serializer = BsonSerializer.LookupSerializer<T>();
        collection.DocumentSerializer.Returns(serializer);

        collection.CountDocumentsAsync(Arg.Any<FilterDefinition<T>>(), Arg.Any<CountOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => Run("Count", () => (long)Matching(call.Arg<FilterDefinition<T>>()).Count));
        collection.FindAsync(Arg.Any<FilterDefinition<T>>(), Arg.Any<FindOptions<T, T>>(), Arg.Any<CancellationToken>())
            .Returns(call => Run("Find", () => Cursor(Matching(call.Arg<FilterDefinition<T>>()), call.Arg<FindOptions<T, T>>())));
        collection.InsertOneAsync(Arg.Any<T>(), Arg.Any<InsertOneOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => Run("Insert", () =>
            {
                var document = call.Arg<T>().ToBsonDocument();
                document.ToBson();
                _checkUnique?.Invoke(document, _documents);
                _documents.Add(document);
                return true;
            }, call.Arg<CancellationToken>()));
        collection.DeleteOneAsync(Arg.Any<FilterDefinition<T>>(), Arg.Any<CancellationToken>())
            .Returns(call => Run<DeleteResult>("Delete", () =>
            {
                var found = Matching(call.Arg<FilterDefinition<T>>()).Take(1).ToList();
                found.ForEach(d => _documents.Remove(d));
                return new DeleteResult.Acknowledged(found.Count);
            }));
        collection.UpdateOneAsync(Arg.Any<FilterDefinition<T>>(), Arg.Any<UpdateDefinition<T>>(), Arg.Any<UpdateOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => Run("Update", () => Update(call.Arg<FilterDefinition<T>>(), call.Arg<UpdateDefinition<T>>(), 1), call.Arg<CancellationToken>()));
        collection.UpdateManyAsync(Arg.Any<FilterDefinition<T>>(), Arg.Any<UpdateDefinition<T>>(), Arg.Any<UpdateOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => Run("UpdateMany", () => Update(call.Arg<FilterDefinition<T>>(), call.Arg<UpdateDefinition<T>>(), int.MaxValue)));
        collection.FindOneAndUpdateAsync(Arg.Any<FilterDefinition<T>>(), Arg.Any<UpdateDefinition<T>>(), Arg.Any<FindOneAndUpdateOptions<T, T>>(), Arg.Any<CancellationToken>())
            .Returns(call => Run("FindOneAndUpdate", () =>
            {
                if (call.Arg<FindOneAndUpdateOptions<T, T>>()?.ReturnDocument != ReturnDocument.After)
                {
                    throw new NotSupportedException("ReturnDocument.Before");
                }
                var found = Matching(call.Arg<FilterDefinition<T>>()).FirstOrDefault();
                if (found is null)
                {
                    return null!;
                }
                Apply(found, call.Arg<UpdateDefinition<T>>());
                return BsonSerializer.Deserialize<T>(found);
            }, call.Arg<CancellationToken>()));
        collection.ReplaceOneAsync(Arg.Any<FilterDefinition<T>>(), Arg.Any<T>(), Arg.Any<ReplaceOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => Run<ReplaceOneResult>("Replace", () =>
            {
                var found = Matching(call.Arg<FilterDefinition<T>>()).Take(1).ToList();
                found.ForEach(d => _documents.Remove(d));
                if (found.Count == 1 || call.Arg<ReplaceOptions>()?.IsUpsert == true)
                {
                    _documents.Add(call.Arg<T>().ToBsonDocument());
                }
                return new ReplaceOneResult.Acknowledged(found.Count, null, null);
            }));
        collection.DeleteManyAsync(Arg.Any<FilterDefinition<T>>(), Arg.Any<CancellationToken>())
            .Returns(call => Run<DeleteResult>("DeleteMany", () =>
            {
                var found = Matching(call.Arg<FilterDefinition<T>>());
                found.ForEach(d => _documents.Remove(d));
                return new DeleteResult.Acknowledged(found.Count);
            }));
    }

    public void Add(T item)
    {
        lock (_lock)
        {
            _documents.Add(item.ToBsonDocument());
        }
    }

    public List<T> All()
    {
        lock (_lock)
        {
            return _documents.Select(d => BsonSerializer.Deserialize<T>(d)).ToList();
        }
    }

    // Leaves the caller's thread first, so that concurrent requests really interleave between two calls.
    private async Task<TResult> Run<TResult>(string method, Func<TResult> operation, CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        if (Before is { } before)
        {
            await before(method);
        }
        TResult result;
        lock (_lock)
        {
            result = Failure is null ? operation() : throw Failure;
        }
        After?.Invoke(method);
        // The worst moment to cancel: the change is stored, but the caller does not learn it.
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    private static RenderArgs<T> Args() => new(BsonSerializer.LookupSerializer<T>(), BsonSerializer.SerializerRegistry);

    private List<BsonDocument> Matching(FilterDefinition<T> filter)
    {
        var rendered = filter.Render(Args());
        rendered.ToBson(); // Throws, as the real driver does, on text that cannot be sent.
        LastFilter = rendered;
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
            return operators.All(o => o.Name switch
            {
                "$exists" => o.Value.AsBoolean == actual is not null,
                "$ne" => !MatchesField(actual, o.Value),
                "$in" => o.Value.AsBsonArray.Any(v => MatchesField(actual, v)),
                "$gt" => actual is not null && actual.BsonType == o.Value.BsonType && actual > o.Value,
                "$lt" => actual is not null && actual.BsonType == o.Value.BsonType && actual < o.Value,
                _ => throw new NotSupportedException(o.Name),
            });
        }
        if (expected is BsonRegularExpression regex)
        {
            return regex.Options.Length == 0
                ? actual is BsonString text && Regex.IsMatch(text.Value, regex.Pattern, RegexOptions.CultureInvariant)
                : throw new NotSupportedException(regex.Options);
        }
        return actual is BsonArray array ? array.Contains(expected) : expected.Equals(actual ?? BsonNull.Value);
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

    private UpdateResult Update(FilterDefinition<T> filter, UpdateDefinition<T> update, int limit)
    {
        var found = Matching(filter).Take(limit).ToList();
        found.ForEach(d => Apply(d, update));
        return new UpdateResult.Acknowledged(found.Count, null, null);
    }

    private void Apply(BsonDocument document, UpdateDefinition<T> update)
    {
        // Works on a copy, because MongoDB applies an update completely or not at all.
        var changed = document.DeepClone().AsBsonDocument;
        foreach (var (operation, field) in update.Render(Args()).AsBsonDocument.SelectMany(o => o.Value.AsBsonDocument.Select(f => (o.Name, f))))
        {
            switch (operation)
            {
                case "$set":
                    changed[field.Name] = field.Value;
                    break;
                case "$inc":
                    changed[field.Name] = changed[field.Name].AsInt64 + field.Value.ToInt64();
                    break;
                case "$addToSet":
                    if (!changed[field.Name].AsBsonArray.Contains(field.Value))
                    {
                        changed[field.Name].AsBsonArray.Add(field.Value);
                    }
                    break;
                case "$pull":
                    while (changed[field.Name].AsBsonArray.Remove(field.Value)) { }
                    break;
                default:
                    throw new NotSupportedException(operation);
            }
        }
        changed.ToBson();
        _checkUnique?.Invoke(changed, _documents.Where(d => !ReferenceEquals(d, document)));
        document.Clear();
        document.AddRange(changed);
    }

    private static IAsyncCursor<T> Cursor(List<BsonDocument> documents, FindOptions<T, T>? options)
    {
        IEnumerable<BsonDocument> result = documents;
        foreach (var key in options?.Sort?.Render(Args()).Elements ?? [])
        {
            result = key.Value.AsInt32 < 0 ? result.OrderByDescending(d => d[key.Name]) : result.OrderBy(d => d[key.Name]);
        }
        if (options?.Limit is { } limit)
        {
            result = result.Take(limit);
        }
        if (options?.Projection?.Render(Args()).Document is { } projection)
        {
            var isInclusion = projection.Elements.Any(e => e.Value.ToInt32() == 1);
            result = result.Select(d => new BsonDocument(d.Where(e => e.Name == "_id" || projection.Contains(e.Name) == isInclusion)));
        }

        var batch = result.Select(d => BsonSerializer.Deserialize<T>(d)).ToList();
        var cursor = Substitute.For<IAsyncCursor<T>>();
        cursor.Current.Returns(batch);
        cursor.MoveNextAsync(Arg.Any<CancellationToken>()).Returns(true, false);
        return cursor;
    }
}
