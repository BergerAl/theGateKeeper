using MongoDB.Bson.Serialization.Attributes;
using TheGateKeeper.Server.Entries;

namespace TheGateKeeper.Server.Recipes
{
    [BsonIgnoreExtraElements]
    internal sealed class RecipeDaoV1 : EntryDaoV1
    {
        public const string CollectionName = "recipes";

        public string Title { get; set; } = "";
        public int? Servings { get; set; }
        public int? PreparationMinutes { get; set; }
        public int? CookingMinutes { get; set; }
        public List<IngredientDaoV1> Ingredients { get; set; } = [];
        public List<string> Steps { get; set; } = [];
        public string? SourceLink { get; set; }
        public bool Favourite { get; set; }
    }

    [BsonIgnoreExtraElements]
    internal sealed class IngredientDaoV1
    {
        public string Amount { get; set; } = "";
        public string Unit { get; set; } = "";
        public string Name { get; set; } = "";
    }
}
