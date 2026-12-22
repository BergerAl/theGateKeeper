using System.ComponentModel.DataAnnotations;

namespace TheGateKeeper.Server.Configuration
{
    /// <summary>
    /// Settings for reading users from the Keycloak admin API with a service-account client.
    /// The client secret is read from the docker secret "keycloak_backend_client_secret".
    /// </summary>
    internal sealed class KeycloakAdminConfig
    {
        public const string SectionName = "KeycloakAdmin";

        /// <summary>
        /// Base URL of the Keycloak server without the realm, for example https://auth.bergeral.me.
        /// </summary>
        [Required]
        public required string BaseUrl { get; init; }

        /// <summary>
        /// The realm whose users are read.
        /// </summary>
        [Required]
        public required string Realm { get; init; }

        /// <summary>
        /// The confidential client with "Service accounts roles" enabled and the realm-management role "view-users".
        /// </summary>
        [Required]
        public required string ClientId { get; init; }

        /// <summary>
        /// The secret of <see cref="ClientId"/>, from the secret "keycloak_backend_client_secret".
        /// Not required at startup, so the rest of the app runs without it; reading users then fails with a clear error.
        /// </summary>
        public string ClientSecret { get; init; } = "";
    }
}
