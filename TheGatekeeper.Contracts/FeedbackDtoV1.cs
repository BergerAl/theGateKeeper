using TypeGen.Core.TypeAnnotations;

namespace TheGatekeeper.Contracts;

/// <summary>
/// A report as its sender gets it.
/// </summary>
[ExportTsInterface]
public class FeedbackDtoV1
{
    public string Id { get; set; } = "";

    /// <summary>
    /// issue or wish.
    /// </summary>
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>
    /// The path of the page the form was opened from, such as /recipes/. Empty when it is not known.
    /// </summary>
    public string Page { get; set; } = "";

    /// <summary>
    /// What the browser says about itself. Empty when it is not known.
    /// </summary>
    public string Browser { get; set; } = "";

    /// <summary>
    /// new, planned, done or declined.
    /// </summary>
    public string Status { get; set; } = "";

    /// <summary>
    /// Empty until the admin answers.
    /// </summary>
    public string Answer { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// One page of the own reports, the newest first. The next page starts after the id of the last report.
/// </summary>
[ExportTsInterface]
public class FeedbackPageDtoV1
{
    public List<FeedbackDtoV1> Reports { get; set; } = [];
    public bool HasMore { get; set; }
}

/// <summary>
/// What a user can send. Everything else, such as the sender and the status, is set by the server.
/// </summary>
[ExportTsInterface]
public class FeedbackInputDtoV1
{
    public string? Type { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Page { get; set; }
    public string? Browser { get; set; }
}

/// <summary>
/// A report as the admin gets it.
/// </summary>
[ExportTsInterface]
public class AdminFeedbackDtoV1
{
    public FeedbackDtoV1 Report { get; set; } = new();

    /// <summary>
    /// Goes back with a change. A change based on an older version is refused.
    /// </summary>
    public long Version { get; set; }

    /// <summary>
    /// The Keycloak user id.
    /// </summary>
    public string SenderId { get; set; } = "";

    /// <summary>
    /// The Keycloak username. Null for a deleted account, and while Keycloak does not answer.
    /// </summary>
    [TsNull]
    public string? SenderName { get; set; }

    /// <summary>
    /// Keycloak answered and has no such user any more.
    /// </summary>
    public bool SenderDeleted { get; set; }
}

[ExportTsInterface]
public class AdminFeedbackPageDtoV1
{
    public List<AdminFeedbackDtoV1> Reports { get; set; } = [];
    public bool HasMore { get; set; }
}

/// <summary>
/// What the admin decides about a report. An empty answer removes it.
/// </summary>
[ExportTsInterface]
public class FeedbackDecisionDtoV1
{
    public string? Status { get; set; }
    public string? Answer { get; set; }

    /// <summary>
    /// The version the change is based on.
    /// </summary>
    [TsNull]
    public long? Version { get; set; }
}

/// <summary>
/// The answer to a change that was based on an older version.
/// </summary>
[ExportTsInterface]
public class FeedbackConflictDtoV1
{
    public string Message { get; set; } = "";
    public AdminFeedbackDtoV1 Current { get; set; } = new();
}
