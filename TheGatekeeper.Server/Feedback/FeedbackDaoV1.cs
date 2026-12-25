using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace TheGateKeeper.Server.Feedback
{
    [BsonIgnoreExtraElements]
    internal sealed class FeedbackDaoV1
    {
        public const string CollectionName = "feedback";

        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string Id { get; set; } = "";

        /// <summary>
        /// Keycloak user id (the "sub" claim of the token). The only thing stored about the sender besides
        /// <see cref="Browser"/>.
        /// </summary>
        public string CreatorId { get; set; } = "";
        public string Type { get; set; } = "";
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Page { get; set; } = "";
        public string Browser { get; set; } = "";
        public string Status { get; set; } = FeedbackInput.NewStatus;
        public string Answer { get; set; } = "";

        /// <summary>
        /// The sender has not been told about the answer yet.
        /// </summary>
        public bool IsAnswerUnannounced { get; set; }
        public long Version { get; set; } = 1;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
