using TypeGen.Core.TypeAnnotations;

namespace TheGatekeeper.Contracts;

/// <summary>
/// A group with its members, for the admin only.
/// </summary>
[ExportTsInterface]
public class GroupDtoV1
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<GroupMemberDtoV1> Members { get; set; } = [];
}

[ExportTsInterface]
public class GroupMemberDtoV1
{
    public string UserId { get; set; } = "";

    /// <summary>
    /// Null when the account no longer exists in Keycloak.
    /// </summary>
    [TsNull]
    public string? Username { get; set; }
}

/// <summary>
/// A group of the calling user. Says nothing about its members.
/// </summary>
[ExportTsInterface]
public class MyGroupDtoV1
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

[ExportTsInterface]
public class GroupNameDtoV1
{
    public string? Name { get; set; }
}

[ExportTsInterface]
public class AddGroupMemberDtoV1
{
    public string? Username { get; set; }
}
