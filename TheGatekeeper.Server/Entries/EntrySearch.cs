using MongoDB.Bson;
using MongoDB.Driver;
using System.Text.RegularExpressions;

namespace TheGateKeeper.Server.Entries
{
    /// <summary>
    /// The filters every list has.
    /// </summary>
    /// <param name="Text">Every word must occur in the search text of the entry.</param>
    /// <param name="PersonalOnly">Only entries without a group.</param>
    /// <param name="Before">The id of the last entry of the previous page.</param>
    internal sealed record EntryQuery(string? Text, bool PersonalOnly, string? GroupId, string? Tag, string? Before);

    internal static class EntrySearch
    {
        public const int PageSize = 50;

        /// <returns>One page of the entries the caller may see, the newest first, without notes and <paramref name="leftOut"/>.</returns>
        public static async Task<(IReadOnlyList<T> Entries, bool HasMore)> SearchAsync<T>(
            this IMongoCollection<T> entries, EntryCaller caller, EntryQuery query, FilterDefinition<T> condition, ProjectionDefinition<T> leftOut, CancellationToken cancellationToken)
            where T : EntryDaoV1
        {
            // The driver would throw on a malformed id.
            if ((query.GroupId is not null && !EntryAccess.IsId(query.GroupId)) || (query.Before is not null && !EntryAccess.IsId(query.Before)))
            {
                return ([], false);
            }

            var filter = Builders<T>.Filter;
            var filters = new List<FilterDefinition<T>> { EntryAccess.MaySee<T>(caller), condition };
            foreach (var word in EntryText.ToSearchForm(query.Text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                filters.Add(filter.Regex(e => e.SearchText, new BsonRegularExpression(Regex.Escape(word))));
            }
            if (query.PersonalOnly)
            {
                filters.Add(filter.Eq(e => e.GroupId, null));
            }
            if (query.GroupId is not null)
            {
                filters.Add(filter.Eq(e => e.GroupId, query.GroupId));
            }
            if (!string.IsNullOrWhiteSpace(query.Tag))
            {
                filters.Add(filter.AnyEq(e => e.Tags, EntryText.ToTag(query.Tag)));
            }
            if (query.Before is not null)
            {
                filters.Add(filter.Lt(e => e.Id, query.Before));
            }

            var found = await entries.Find(filter.And(filters))
                .SortByDescending(e => e.Id)
                .Limit(PageSize + 1)
                .Project<T>(leftOut.Exclude(e => e.Notes).Exclude(e => e.SearchText))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return (found.Take(PageSize).ToList(), found.Count > PageSize);
        }
    }
}
