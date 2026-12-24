using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheGateKeeper.Server.Groups
{
    [BsonIgnoreExtraElements]
    internal sealed class GroupDaoV1
    {
        public const string CollectionName = "groups";

        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";

        /// <summary>
        /// Keycloak user ids (the "sub" claim of the token).
        /// </summary>
        public List<string> MemberIds { get; set; } = [];

        /// <summary>
        /// Set at the start of a deletion. It stays set when the deletion fails, until the admin deletes the
        /// group again or the app starts again.
        /// </summary>
        public bool IsBeingDeleted { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
