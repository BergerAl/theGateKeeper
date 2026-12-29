using MongoDB.Bson.Serialization.Attributes;
using TheGateKeeper.Server.Entries;

namespace TheGateKeeper.Server.Places
{
    [BsonIgnoreExtraElements]
    internal sealed class PlaceDaoV1 : EntryDaoV1
    {
        public const string CollectionName = "places";

        public string Name { get; set; } = "";
        public string City { get; set; } = "";

        /// <summary>
        /// One of <see cref="PlaceInput.Categories"/>, or null.
        /// </summary>
        public string? Category { get; set; }
        public string? MapsLink { get; set; }
        public List<PlaceLinkDaoV1> Links { get; set; } = [];
        public bool Visited { get; set; }

        /// <summary>
        /// A calendar day (yyyy-MM-dd) as text. As a point in time it could become the day before in another time zone.
        /// </summary>
        public string? VisitedOn { get; set; }
    }

    [BsonIgnoreExtraElements]
    internal sealed class PlaceLinkDaoV1
    {
        public string Label { get; set; } = "";
        public string Link { get; set; } = "";
    }
}
