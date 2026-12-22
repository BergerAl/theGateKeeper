namespace TheGateKeeper.Server.Configuration
{
    /// <summary>
    /// The VAPID key pair for web push, read from the secrets "vapid_public_key", "vapid_private_key" and "vapid_subject".
    /// Without them the app still runs, but push notifications cannot be sent.
    /// </summary>
    internal sealed class VapidConfig
    {
        public const string SectionName = "Vapid";

        public string PublicKey { get; init; } = "";

        public string PrivateKey { get; init; } = "";

        /// <summary>
        /// A mailto: or https: address the push services can contact.
        /// </summary>
        public string Subject { get; init; } = "";
    }
}
