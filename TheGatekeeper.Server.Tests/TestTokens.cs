using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;

namespace TheGatekeeper.Server.Tests;

/// <summary>
/// Creates access tokens shaped like Keycloak's, signed with a key the test server trusts or with a foreign key.
/// </summary>
internal static class TestTokens
{
    public const string Issuer = "https://auth.test.local/realms/thegatekeeper";
    public const string Audience = "thegatekeeper-api";

    public static readonly SymmetricSecurityKey TrustedKey = new(RandomNumberGenerator.GetBytes(32)) { KeyId = "trusted" };
    private static readonly SymmetricSecurityKey ForeignKey = new(RandomNumberGenerator.GetBytes(32)) { KeyId = "trusted" };

    public static string User(string username = "alice") => Create(username, realmRoles: []);

    public static string Admin(string username = "admin") => Create(username, realmRoles: ["Admin"]);

    /// <summary>
    /// An admin token signed with a key the server does not know: what an attacker could forge.
    /// </summary>
    public static string ForgedAdmin() => Create("mallory", realmRoles: ["Admin"], key: ForeignKey);

    public static string Create(
        string username,
        string[] realmRoles,
        string[]? realmManagementRoles = null,
        SymmetricSecurityKey? key = null,
        string issuer = Issuer,
        string audience = Audience,
        DateTime? expires = null,
        bool withSubject = true)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = $"id-{username}",
            ["preferred_username"] = username,
            ["realm_access"] = new Dictionary<string, object> { ["roles"] = realmRoles },
        };
        if (!withSubject)
        {
            claims.Remove("sub");
        }
        if (realmManagementRoles is not null)
        {
            claims["resource_access"] = new Dictionary<string, object>
            {
                ["realm-management"] = new Dictionary<string, object> { ["roles"] = realmManagementRoles },
            };
        }

        var expiresAt = expires ?? DateTime.UtcNow.AddMinutes(5);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = expiresAt.AddMinutes(-10),
            NotBefore = expiresAt.AddMinutes(-10),
            Expires = expiresAt,
            SigningCredentials = new SigningCredentials(key ?? TrustedKey, SecurityAlgorithms.HmacSha256),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
