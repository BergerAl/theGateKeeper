using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheGateKeeper.Server.Entries
{
    /// <summary>
    /// The fields that decide who may do what with an entry, and whether a change is based on its latest version.
    /// </summary>
    internal abstract class EntryDaoV1
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string Id { get; set; } = "";

        /// <summary>
        /// Keycloak user id (the "sub" claim of the token).
        /// </summary>
        public string CreatorId { get; set; } = "";

        /// <summary>
        /// Null for a personal entry.
        /// </summary>
        [BsonRepresentation(BsonType.ObjectId)]
        public string? GroupId { get; set; }
        public long Version { get; set; } = 1;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
