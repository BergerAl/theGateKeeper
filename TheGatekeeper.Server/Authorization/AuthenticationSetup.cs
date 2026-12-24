using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using TheGateKeeper.Server.Configuration;

namespace TheGateKeeper.Server.Authorization
{
    /// <summary>
    /// Names of the authorization policies the endpoints use.
    /// </summary>
    internal static class Policies
    {
        /// <summary>
        /// Requires a valid token with the realm role "Admin" (or realm-management/realm-admin).
        /// </summary>
        public const string Admin = "Admin";
    }

    internal static class AuthenticationSetup
    {
        /// <summary>
        /// Validates Keycloak access tokens (signature, issuer, audience, lifetime) and registers the policies.
        /// </summary>
        public static IServiceCollection AddGateKeeperAuthentication(this IServiceCollection services)
        {
            services.AddOptions<AuthenticationConfig>()
                .BindConfiguration(AuthenticationConfig.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer();

            services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IOptions<AuthenticationConfig>>((options, authOptions) =>
                {
                    var config = authOptions.Value;
                    options.Authority = config.Authority;
                    options.Audience = config.Audience;
                    options.RequireHttpsMetadata = config.RequireHttpsMetadata;
                    if (!string.IsNullOrWhiteSpace(config.MetadataAddress))
                    {
                        options.MetadataAddress = config.MetadataAddress;
                    }

                    // Keep the claim names Keycloak uses (sub, preferred_username, realm_access).
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters.ValidIssuer = config.Authority;
                    options.TokenValidationParameters.ValidAudience = config.Audience;
                    options.TokenValidationParameters.NameClaimType = "preferred_username";
                });

            services.AddAuthorizationBuilder()
                // Login by default: applies to every endpoint that is not in PublicEndpoints.
                .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
                .AddPolicy(Policies.Admin, policy => policy
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context => KeycloakClaims.IsAdmin(context.User)));

            return services;
        }
    }
}
