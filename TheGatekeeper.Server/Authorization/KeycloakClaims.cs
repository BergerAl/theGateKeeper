using System.Security.Claims;
using System.Text.Json;

namespace TheGateKeeper.Server.Authorization
{
    /// <summary>
    /// Reads Keycloak specific claims from a user whose token the JWT bearer handler has already validated.
    /// Never use it on a token that has not been validated.
    /// </summary>
    internal static class KeycloakClaims
    {
        public const string AdminRealmRole = "Admin";
        public const string RealmManagementClient = "realm-management";
        public const string RealmAdminClientRole = "realm-admin";

        public static string? GetUsername(ClaimsPrincipal user) => user.FindFirst("preferred_username")?.Value;

        public static string? GetSubject(ClaimsPrincipal user) => user.FindFirst("sub")?.Value;

        /// <summary>
        /// Returns the roles in the "realm_access" claim.
        /// </summary>
        public static IReadOnlySet<string> GetRealmRoles(ClaimsPrincipal user)
        {
            return ReadRoles(user.FindFirst("realm_access")?.Value);
        }

        /// <summary>
        /// Returns the roles the user has on one client, from the "resource_access" claim.
        /// </summary>
        public static IReadOnlySet<string> GetClientRoles(ClaimsPrincipal user, string clientId)
        {
            var resourceAccess = user.FindFirst("resource_access")?.Value;
            if (string.IsNullOrWhiteSpace(resourceAccess))
            {
                return new HashSet<string>();
            }

            try
            {
                using var document = JsonDocument.Parse(resourceAccess);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty(clientId, out var client))
                {
                    return ReadRoles(client.GetRawText());
                }
            }
            catch (JsonException)
            {
                // A malformed claim grants no roles.
            }

            return new HashSet<string>();
        }

        /// <summary>
        /// A user is an admin with the realm role "Admin" or the built-in client role realm-management/realm-admin.
        /// </summary>
        public static bool IsAdmin(ClaimsPrincipal user)
        {
            return GetRealmRoles(user).Contains(AdminRealmRole)
                || GetClientRoles(user, RealmManagementClient).Contains(RealmAdminClientRole);
        }

        private static HashSet<string> ReadRoles(string? json)
        {
            var roles = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(json))
            {
                return roles;
            }

            try
            {
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("roles", out var roleArray)
                    && roleArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var role in roleArray.EnumerateArray())
                    {
                        if (role.ValueKind == JsonValueKind.String && role.GetString() is { } value)
                        {
                            roles.Add(value);
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // A malformed claim grants no roles.
            }

            return roles;
        }
    }
}
