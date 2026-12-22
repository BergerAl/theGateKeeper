using System.ComponentModel.DataAnnotations;

namespace TheGateKeeper.Server.Configuration
{
    /// <summary>
    /// Settings for validating the Keycloak access tokens the frontend sends as bearer tokens.
    /// </summary>
    internal sealed class AuthenticationConfig
    {
        public const string SectionName = "Authentication";

        /// <summary>
        /// The realm URL that issues the tokens, for example https://auth.bergeral.me/realms/thegatekeeper.
        /// It must match the "iss" claim of the tokens exactly.
        /// </summary>
        [Required]
        public required string Authority { get; init; }

        /// <summary>
        /// The audience the tokens must contain in their "aud" claim.
        /// Keycloak adds it through an Audience mapper on the frontend client.
        /// </summary>
        [Required]
        public required string Audience { get; init; }

        /// <summary>
        /// Optional address of the OpenID discovery document, used when the backend must reach Keycloak
        /// through another URL than the public one, for example http://keycloak:8080 inside Docker.
        /// </summary>
        public string? MetadataAddress { get; init; }

        /// <summary>
        /// Whether the discovery document must be fetched over HTTPS. Only set it to false for local development.
        /// </summary>
        public bool RequireHttpsMetadata { get; init; } = true;
    }
}
