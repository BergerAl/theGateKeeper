using System.ComponentModel.DataAnnotations;

namespace TheGateKeeper.Server.Configuration
{
    /// <summary>
    /// Riot API settings. The key comes from the secret "api_key" and is read once at startup:
    /// to rotate it, replace the secret and restart the container. Checked at startup.
    /// </summary>
    internal sealed class RiotConfig
    {
        public const string SectionName = "Riot";

        [Required]
        public required string ApiKey { get; init; }
    }
}
