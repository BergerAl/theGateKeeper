namespace TheGateKeeper.Server.Configuration
{
    /// <summary>
    /// Discord settings. The webhook comes from the secret "discordWebhook"; without it no Discord messages are sent.
    /// </summary>
    internal sealed class DiscordConfig
    {
        public const string SectionName = "Discord";

        public string Webhook { get; init; } = "";
    }
}
