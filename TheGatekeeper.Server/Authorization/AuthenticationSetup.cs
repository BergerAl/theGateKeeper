using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using TheGateKeeper.Server.Configuration;
using TheGateKeeper.Server.Logging;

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
                    options.Events = ReportMissingSigningKeys();
                });

            services.AddAuthorizationBuilder()
                // Login by default: applies to every endpoint that is not in PublicEndpoints.
                .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
                .AddPolicy(Policies.Admin, policy => policy
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context => KeycloakClaims.IsAdmin(context.User)));

            return services;
        }

        /// <summary>
        /// Without the signing keys of Keycloak every token is refused, which the framework logs like a forged token.
        /// Logs this once per outage. Invalid tokens are not logged.
        /// </summary>
        internal static JwtBearerEvents ReportMissingSigningKeys()
        {
            var isOutage = false;
            return new JwtBearerEvents
            {
                OnAuthenticationFailed = async context =>
                {
                    var aborted = context.HttpContext.RequestAborted;
                    if (Volatile.Read(ref isOutage) || context.Options.ConfigurationManager is not { } keycloak)
                    {
                        return;
                    }
                    try
                    {
                        await keycloak.GetConfigurationAsync(aborted).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (!aborted.IsCancellationRequested)
                    {
                        if (!Interlocked.Exchange(ref isOutage, true))
                        {
                            CreateLogger(context.HttpContext).SigningKeysUnavailable(ex);
                        }
                    }
                },
                OnTokenValidated = context =>
                {
                    if (Volatile.Read(ref isOutage) && Interlocked.Exchange(ref isOutage, false))
                    {
                        CreateLogger(context.HttpContext).LoginsWorkAgain();
                    }
                    return Task.CompletedTask;
                },
            };
        }

        private static ILogger CreateLogger(HttpContext context) =>
            context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AuthenticationSetup).FullName!);
    }
}
