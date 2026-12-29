using TypeGen.Core.TypeAnnotations;

namespace TheGatekeeper.Contracts;

/// <summary>
/// A complete place as its readers get it. The user id of the creator stays on the server.
/// </summary>
[ExportTsInterface]
public class PlaceDtoV1
{
    public string Id { get; set; } = "";

    /// <summary>
    /// Goes back with a change. A change based on an older version is refused.
    /// </summary>
    public long Version { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";

    /// <summary>
    /// restaurant, cafe, bar, trip, sight, hotel or other.
    /// </summary>
    [TsNull]
    public string? Category { get; set; }
    [TsNull]
    public string? MapsLink { get; set; }
    public List<PlaceLinkDtoV1> Links { get; set; } = [];
    public string Notes { get; set; } = "";
    public List<string> Tags { get; set; } = [];

    /// <summary>
    /// False for a place somebody wants to go to.
    /// </summary>
    public bool Visited { get; set; }

    /// <summary>
    /// A calendar day such as 2026-12-25, without a time and a time zone. Null when it is not known.
    /// </summary>
    [TsNull]
    public string? VisitedOn { get; set; }

    /// <summary>
    /// Null for a personal place.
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
public class PlaceLinkDtoV1
{
    public string? Label { get; set; }
    public string? Link { get; set; }
}

[ExportTsInterface]
public class PlaceSummaryDtoV1
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    [TsNull]
    public string? Category { get; set; }
    public List<string> Tags { get; set; } = [];
    public bool Visited { get; set; }
    [TsNull]
    public string? VisitedOn { get; set; }
    [TsNull]
    public string? GroupId { get; set; }
    [TsNull]
    public string? GroupName { get; set; }
}

/// <summary>
/// One page of the list, the newest place first. The next page starts after the id of the last place.
/// </summary>
[ExportTsInterface]
public class PlacePageDtoV1
{
    public List<PlaceSummaryDtoV1> Places { get; set; } = [];
    public bool HasMore { get; set; }
}

/// <summary>
/// What a user can write. The status has its own call, so that a form that was open for a while does not reset it.
/// </summary>
[ExportTsInterface]
public class PlaceInputDtoV1
{
    public string? Name { get; set; }
    public string? City { get; set; }
    [TsNull]
    public string? Category { get; set; }

    /// <summary>
    /// A Google Maps link, or a text that holds one, as the share dialog of Google Maps gives it.
    /// </summary>
    [TsNull]
    public string? MapsLink { get; set; }
    public List<PlaceLinkDtoV1>? Links { get; set; }
    public string? Notes { get; set; }
    public List<string>? Tags { get; set; }
    [TsNull]
    public string? GroupId { get; set; }

    /// <summary>
    /// The version the change is based on. Required for a change, not used for a new place.
    /// </summary>
    [TsNull]
    public long? Version { get; set; }
}

/// <summary>
/// The new status with the one it replaces, so that nobody overwrites the date of somebody else without seeing it.
/// </summary>
[ExportTsInterface]
public class PlaceStatusDtoV1
{
    public bool? Visited { get; set; }

    /// <summary>
    /// A calendar day such as 2026-12-25, or null. Only a visited place has one.
    /// </summary>
    [TsNull]
    public string? VisitedOn { get; set; }
    public bool? OldVisited { get; set; }
    [TsNull]
    public string? OldVisitedOn { get; set; }
}

/// <summary>
/// The answer to a change that was based on an older version or on another status.
/// </summary>
[ExportTsInterface]
public class PlaceConflictDtoV1
{
    public string Message { get; set; } = "";
    public PlaceDtoV1 Current { get; set; } = new();
}
