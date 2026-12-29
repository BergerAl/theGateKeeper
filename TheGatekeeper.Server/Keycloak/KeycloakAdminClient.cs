using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.Configuration;
using TheGateKeeper.Server.Logging;

namespace TheGateKeeper.Server.Keycloak
{
    /// <summary>
    /// A realm user. Real names are deliberately not read: the app shows and needs only the username.
    /// </summary>
    internal sealed record KeycloakUser(string Id, string Username, bool Enabled);

    internal interface IKeycloakAdminClient
    {
        /// <summary>
        /// Returns all users of the realm. The list is cached for a minute; use it for display only.
        /// </summary>
        Task<IReadOnlyList<KeycloakUser>> GetUsersAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Looks up one user by exact username, without the cache, so enabling or disabling a user counts at once.
        /// </summary>
        /// <returns>The user, or null when no user has that username.</returns>
        Task<KeycloakUser?> FindUserAsync(string username, CancellationToken cancellationToken);

        /// <summary>
        /// Finds the enabled users among these who are admins by the same rule as <see cref="KeycloakClaims.IsAdmin"/>.
        /// Asks Keycloak about each one, so only pass a few. Leaves out, and logs, users whose roles cannot be read.
        /// </summary>
        Task<IReadOnlyList<string>> FindAdminsAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Reads users from the Keycloak admin API with the client credentials of a service-account client.
    /// The client only needs the realm-management role "view-users"; the master admin is not used.
    /// </summary>
    internal sealed class KeycloakAdminClient(
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        IOptions<KeycloakAdminConfig> options,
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

            var result = await QueryUsersAsync("max=500&briefRepresentation=true", cancellationToken).ConfigureAwait(false);
            cache.Set(UsersCacheKey, result, UsersCacheDuration);
            return result;
        }

        public async Task<KeycloakUser?> FindUserAsync(string username, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(username);

            var users = await QueryUsersAsync(
                $"username={Uri.EscapeDataString(username)}&exact=true&briefRepresentation=true",
                cancellationToken).ConfigureAwait(false);
            return users.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase));
        }

        private async Task<IReadOnlyList<KeycloakUser>> QueryUsersAsync(string query, CancellationToken cancellationToken)
        {
            using var response = await GetAsync($"users?{query}", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.KeycloakRequestRejected("user query", (int)response.StatusCode);
                throw new HttpRequestException($"Reading users from Keycloak failed with status {(int)response.StatusCode}.");
            }

            var users = await response.Content.ReadFromJsonAsync<List<UserRepresentation>>(cancellationToken).ConfigureAwait(false) ?? [];
            return users
                .Where(u => !string.IsNullOrWhiteSpace(u.Id) && !string.IsNullOrWhiteSpace(u.Username))
                .Select(u => new KeycloakUser(u.Id!, u.Username!, u.Enabled ?? true))
                .ToList();
        }

        public async Task<IReadOnlyList<string>> FindAdminsAsync(IReadOnlyCollection<string> userIds, CancellationToken cancellationToken)
        {
            var enabled = (await GetUsersAsync(cancellationToken).ConfigureAwait(false)).Where(u => u.Enabled).Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
            var admins = new List<string>();
            foreach (var userId in userIds.Where(enabled.Contains))
            {
                try
                {
                    if (await IsAdminAsync(userId, cancellationToken).ConfigureAwait(false))
                    {
                        admins.Add(userId);
                    }
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.KeycloakRolesUnavailable(userId, ex);
                }
            }
            return admins;
        }

        /// <summary>
        /// Listing the users of a role would need the role "view-realm". The roles of one user only need "view-users".
        /// </summary>
        private async Task<bool> IsAdminAsync(string userId, CancellationToken cancellationToken)
        {
            var path = $"users/{Uri.EscapeDataString(userId)}/role-mappings";
            // Effective roles, which include the ones that come from a group or another role.
            var realmRoles = await GetRolesAsync<List<RoleRepresentation>>($"{path}/realm/composite", cancellationToken).ConfigureAwait(false);
            if (realmRoles?.Any(r => r.Name == KeycloakClaims.AdminRealmRole) == true)
            {
                return true;
            }

            // Only roles assigned to the user directly. The effective ones need the internal id of the client, which
            // "view-users" does not give.
            var mappings = await GetRolesAsync<RoleMappingsRepresentation>(path, cancellationToken).ConfigureAwait(false);
            return mappings?.ClientMappings?.GetValueOrDefault(KeycloakClaims.RealmManagementClient)?.Mappings?
                .Any(r => r.Name == KeycloakClaims.RealmAdminClientRole) == true;
        }

        /// <returns>Null when the user was deleted a moment ago.</returns>
        private async Task<T?> GetRolesAsync<T>(string path, CancellationToken cancellationToken) where T : class
        {
            using var response = await GetAsync(path, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }
            if (!response.IsSuccessStatusCode)
            {
                logger.KeycloakRequestRejected("role query", (int)response.StatusCode);
                throw new HttpRequestException($"Reading roles from Keycloak failed with status {(int)response.StatusCode}.");
            }
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false);
        }

        /// <param name="path">Below the address of the realm in the admin API.</param>
        private async Task<HttpResponseMessage> GetAsync(string path, CancellationToken cancellationToken)
        {
            var config = options.Value;
            var token = await GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"{config.BaseUrl.TrimEnd('/')}/admin/realms/{Uri.EscapeDataString(config.Realm)}/{path}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await httpClientFactory.CreateClient(HttpClientName).SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        private async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
        {
            if (cache.TryGetValue(TokenCacheKey, out string? cachedToken) && cachedToken is not null)
            {
                return cachedToken;
            }

            var config = options.Value;
            if (string.IsNullOrWhiteSpace(config.ClientSecret))
            {
                throw new InvalidOperationException(
                    "The Keycloak client secret is missing. Put it into the secret file keycloak_backend_client_secret.");
            }

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = config.ClientId,
                ["client_secret"] = config.ClientSecret,
            });

            using var response = await httpClientFactory.CreateClient(HttpClientName).PostAsync(
                new Uri($"{config.BaseUrl.TrimEnd('/')}/realms/{Uri.EscapeDataString(config.Realm)}/protocol/openid-connect/token"),
                content,
                cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                logger.KeycloakRequestRejected("service-account login", (int)response.StatusCode);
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

        private sealed class RoleRepresentation
        {
            [JsonPropertyName("name")]
            public string? Name { get; init; }
        }

        private sealed class RoleMappingsRepresentation
        {
            [JsonPropertyName("clientMappings")]
            public Dictionary<string, ClientMappingsRepresentation>? ClientMappings { get; init; }
        }

        private sealed class ClientMappingsRepresentation
        {
            [JsonPropertyName("mappings")]
            public List<RoleRepresentation>? Mappings { get; init; }
        }

        private sealed class UserRepresentation
        {
            [JsonPropertyName("id")]
            public string? Id { get; init; }

            [JsonPropertyName("username")]
            public string? Username { get; init; }

            [JsonPropertyName("enabled")]
            public bool? Enabled { get; init; }
        }
    }
}
