using TypeGen.Core.TypeAnnotations;

namespace TheGatekeeper.Contracts;

/// <summary>
/// A complete recipe as its readers get it. The user id of the creator stays on the server.
/// </summary>
[ExportTsInterface]
public class RecipeDtoV1
{
    public string Id { get; set; } = "";

    /// <summary>
    /// Goes back with a change. A change based on an older version is refused.
    /// </summary>
    public long Version { get; set; }
    public string Title { get; set; } = "";
    [TsNull]
    public int? Servings { get; set; }
    [TsNull]
    public int? PreparationMinutes { get; set; }
    [TsNull]
    public int? CookingMinutes { get; set; }
    public List<IngredientDtoV1> Ingredients { get; set; } = [];
    public List<string> Steps { get; set; } = [];
    public string Notes { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    [TsNull]
    public string? SourceLink { get; set; }
    public bool Favourite { get; set; }

    /// <summary>
    /// Null for a personal recipe.
    /// </summary>
    [TsNull]
    public string? GroupId { get; set; }
    [TsNull]
    public string? GroupName { get; set; }

    /// <summary>
    /// The caller created it. Only the creator can make it personal.
    /// </summary>
    public bool IsMine { get; set; }
    public bool MayDeleteAndMove { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

[ExportTsInterface]
public class IngredientDtoV1
{
    /// <summary>
    /// Text, because recipes say "1/2" or "2-3".
    /// </summary>
    public string? Amount { get; set; }
    public string? Unit { get; set; }
    public string? Name { get; set; }
}

[ExportTsInterface]
public class RecipeSummaryDtoV1
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    [TsNull]
    public int? Servings { get; set; }
    [TsNull]
    public int? PreparationMinutes { get; set; }
    [TsNull]
    public int? CookingMinutes { get; set; }
    public List<string> Tags { get; set; } = [];
    public bool Favourite { get; set; }
    [TsNull]
    public string? GroupId { get; set; }
    [TsNull]
    public string? GroupName { get; set; }
}

/// <summary>
/// One page of the list, the newest recipe first. The next page starts after the id of the last recipe.
/// </summary>
[ExportTsInterface]
public class RecipePageDtoV1
{
    public List<RecipeSummaryDtoV1> Recipes { get; set; } = [];
    public bool HasMore { get; set; }
}

/// <summary>
/// What a user can write. The favourite has its own call, so that a form that was open for a while does not reset it.
/// </summary>
[ExportTsInterface]
public class RecipeInputDtoV1
{
    public string? Title { get; set; }
    [TsNull]
    public int? Servings { get; set; }
    [TsNull]
    public int? PreparationMinutes { get; set; }
    [TsNull]
    public int? CookingMinutes { get; set; }
    public List<IngredientDtoV1>? Ingredients { get; set; }
    public List<string>? Steps { get; set; }
    public string? Notes { get; set; }
    public List<string>? Tags { get; set; }
    [TsNull]
    public string? SourceLink { get; set; }
    [TsNull]
    public string? GroupId { get; set; }

    /// <summary>
    /// The version the change is based on. Required for a change, not used for a new recipe.
    /// </summary>
    [TsNull]
    public long? Version { get; set; }
}

[ExportTsInterface]
public class RecipeFavouriteDtoV1
{
    public bool? Favourite { get; set; }
}

/// <summary>
/// The answer to a change that was based on an older version.
/// </summary>
[ExportTsInterface]
public class RecipeConflictDtoV1
{
    public string Message { get; set; } = "";
    public RecipeDtoV1 Current { get; set; } = new();
}
