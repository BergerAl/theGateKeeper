using System.ComponentModel.DataAnnotations;

namespace TheGateKeeper.Server.Configuration
{
    /// <summary>
    /// The VAPID key pair for web push, read from the secrets "vapid_public_key", "vapid_private_key" and "vapid_subject".
    /// Optional: without them the app still runs, but push notifications cannot be sent. Setting only some of them
    /// is a mistake and fails at startup.
    /// </summary>
    internal sealed class VapidConfig : IValidatableObject
    {
        public const string SectionName = "Vapid";

        public string PublicKey { get; init; } = "";

        public string PrivateKey { get; init; } = "";

        /// <summary>
        /// A mailto: or https: address the push services can contact.
        /// </summary>
        public string Subject { get; init; } = "";

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            var values = new[] { PublicKey, PrivateKey, Subject };
            var setCount = values.Count(v => !string.IsNullOrWhiteSpace(v));
            if (setCount is > 0 and < 3)
            {
                yield return new ValidationResult(
                    "Set all three VAPID secrets (vapid_public_key, vapid_private_key, vapid_subject) or none of them.",
                    [nameof(PublicKey), nameof(PrivateKey), nameof(Subject)]);
            }
        }
    }
}
