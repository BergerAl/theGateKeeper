using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using TheGateKeeper.Server.Configuration;

namespace TheGateKeeper.Server.Keycloak
{
    internal sealed record KeycloakUser(string Id, string Username, string? FirstName, string? LastName, bool Enabled);

    internal interface IKeycloakAdminClient
    {
        /// <summary>
        /// Returns all users of the realm. The list is cached for a minute.
        /// </summary>
        Task<IReadOnlyList<KeycloakUser>> GetUsersAsync(CancellationToken cancellationToken);
    }

    /// <summary>
    /// Reads users from the Keycloak admin API with the client credentials of a service-account client.
    /// The client only needs the realm-management role "view-users"; the master admin is not used.
    /// </summary>
    internal sealed class KeycloakAdminClient(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        IOptions<KeycloakAdminConfig> options,
        IConfiguration configuration,
        ILogger<KeycloakAdminClient> logger) : IKeycloakAdminClient
    {
        public const string HttpClientName = "keycloak-admin";
        private const string TokenCacheKey = "keycloak-admin-token";
        private const string UsersCacheKey = "keycloak-users";
        private static readonly TimeSpan UsersCacheDuration = TimeSpan.FromMinutes(1);

        public async Task<IReadOnlyList<KeycloakUser>> GetUsersAsync(CancellationToken cancellationToken)
        {
            if (cache.TryGetValue(UsersCacheKey, out IReadOnlyList<KeycloakUser>? cached) && cached is not null)
            {
                return cached;
            }

            var config = options.Value;
            var token = await GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"{config.BaseUrl.TrimEnd('/')}/admin/realms/{Uri.EscapeDataString(config.Realm)}/users?max=500&briefRepresentation=true");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var response = await httpClientFactory.CreateClient(HttpClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Reading users from Keycloak failed with status {StatusCode}.", response.StatusCode);
                throw new HttpRequestException($"Reading users from Keycloak failed with status {(int)response.StatusCode}.");
            }

            var users = await response.Content.ReadFromJsonAsync<List<UserRepresentation>>(cancellationToken).ConfigureAwait(false) ?? [];
            IReadOnlyList<KeycloakUser> result = users
                .Where(u => !string.IsNullOrWhiteSpace(u.Id) && !string.IsNullOrWhiteSpace(u.Username))
                .Select(u => new KeycloakUser(u.Id!, u.Username!, u.FirstName, u.LastName, u.Enabled ?? true))
                .ToList();

            cache.Set(UsersCacheKey, result, UsersCacheDuration);
            return result;
        }

        private async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
        {
            if (cache.TryGetValue(TokenCacheKey, out string? cachedToken) && cachedToken is not null)
            {
                return cachedToken;
            }

            var config = options.Value;
            var clientSecret = SecretsHelper.GetSecret(configuration, "keycloak_backend_client_secret").Trim();

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = config.ClientId,
                ["client_secret"] = clientSecret,
            });

            using var response = await httpClientFactory.CreateClient(HttpClientName).PostAsync(
                $"{config.BaseUrl.TrimEnd('/')}/realms/{Uri.EscapeDataString(config.Realm)}/protocol/openid-connect/token",
                content,
                cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Keycloak service-account login failed with status {StatusCode}.", response.StatusCode);
                throw new HttpRequestException($"Keycloak service-account login failed with status {(int)response.StatusCode}.");
            }

            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(token?.AccessToken))
            {
                throw new HttpRequestException("Keycloak returned no access token.");
            }

            // Renew a little before the token expires.
            var lifetime = TimeSpan.FromSeconds(Math.Max(token.ExpiresIn - 30, 5));
            cache.Set(TokenCacheKey, token.AccessToken, lifetime);
            return token.AccessToken;
        }

        private sealed class TokenResponse
        {
            [JsonPropertyName("access_token")]
            public string? AccessToken { get; init; }

            [JsonPropertyName("expires_in")]
            public int ExpiresIn { get; init; }
        }

        private sealed class UserRepresentation
        {
            [JsonPropertyName("id")]
            public string? Id { get; init; }

            [JsonPropertyName("username")]
            public string? Username { get; init; }

            [JsonPropertyName("firstName")]
            public string? FirstName { get; init; }

            [JsonPropertyName("lastName")]
            public string? LastName { get; init; }

            [JsonPropertyName("enabled")]
            public bool? Enabled { get; init; }
        }
    }
}
