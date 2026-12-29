using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;
using NSubstitute;
using System.Net.Http.Headers;
using TheGateKeeper.Server.AppControl;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.RiotsApiService;
using TheGateKeeper.Server.UserVotes;
using TheGateKeeper.Server.VotingService;
using TheGateKeeper.Server.WheelService;
using TheGatekeeper.Contracts;

namespace TheGatekeeper.Server.Tests;

/// <summary>
/// Starts the real API pipeline (authentication, authorization, endpoints) in memory.
/// MongoDB, Keycloak, Riot and web push are substitutes (<see cref="InMemoryGroups"/> stores the groups), and tokens are validated with a test key.
/// </summary>
internal sealed class GateKeeperApiFactory : WebApplicationFactory<Program>
{
    public IAppControl AppControl { get; } = Substitute.For<IAppControl>();
    public IUserVoteRepository UserVotes { get; } = Substitute.For<IUserVoteRepository>();
    public IKeycloakAdminClient Keycloak { get; } = Substitute.For<IKeycloakAdminClient>();
    public IWheelService Wheel { get; } = Substitute.For<IWheelService>();
    public IWebPushNotificationService Push { get; } = Substitute.For<IWebPushNotificationService>();

    public InMemoryGroups Groups { get; } = new();

    private readonly string _environment;

    public GateKeeperApiFactory(string environment = "Testing")
    {
        _environment = environment;
        AppControl.GetConfigurationAsync().Returns(new AppConfigurationDtoV1 { VotingDisabled = false, VoteBlockCooldownSeconds = 1 });
    }

    public HttpClient CreateClient(string? token)
    {
        var client = CreateClient();
        if (token is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        // Added after appsettings.json, so these win over the production values.
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Authority"] = TestTokens.Issuer,
            ["Authentication:Audience"] = TestTokens.Audience,
            // Required at startup; MongoDB and Riot are substitutes, so the values are never used.
            ["MongoDBSettings:ConnectionString"] = "test.invalid",
            ["MongoDBSettings:User"] = "test",
            ["MongoDBSettings:Password"] = "test",
            ["Riot:ApiKey"] = "test",
        }));

        builder.ConfigureTestServices(services =>
        {
            // The app's own background services would talk to MongoDB and Riot.
            var appHostedServices = services
                .Where(d => d.ServiceType == typeof(IHostedService)
                    && d.ImplementationType?.Namespace?.StartsWith("TheGateKeeper.Server", StringComparison.Ordinal) == true)
                .ToList();
            foreach (var descriptor in appHostedServices)
            {
                services.Remove(descriptor);
            }

            services.RemoveAll<IMongoClient>();
            services.AddSingleton(Groups.Client);
            services.RemoveAll<IRiotApi>();
            services.AddSingleton(Substitute.For<IRiotApi>());
            services.RemoveAll<IVotingService>();
            services.AddSingleton(Substitute.For<IVotingService>());
            services.RemoveAll<IAppControl>();
            services.AddSingleton(AppControl);
            services.RemoveAll<IUserVoteRepository>();
            services.AddSingleton(UserVotes);
            services.RemoveAll<IKeycloakAdminClient>();
            services.AddSingleton(Keycloak);
            services.RemoveAll<IWheelService>();
            services.AddSingleton(Wheel);
            services.RemoveAll<IWebPushNotificationService>();
            services.AddSingleton(Push);

            // Validate with the test key instead of fetching Keycloak's signing keys.
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.ConfigurationManager = null;
                options.Configuration = null;
                options.TokenValidationParameters.IssuerSigningKey = TestTokens.TrustedKey;
            });
        });
    }
}
