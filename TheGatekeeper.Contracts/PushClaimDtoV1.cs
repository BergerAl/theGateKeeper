using TypeGen.Core.TypeAnnotations;

namespace TheGatekeeper.Contracts;

/// <summary>
/// The answer to a browser that has a push subscription and tells who is logged in there now.
/// </summary>
[ExportTsInterface]
public class PushClaimDtoV1
{
    /// <summary>
    /// The messages of the user go to this browser. False when they go to another device.
    /// </summary>
    public bool IsActive { get; set; }
}
