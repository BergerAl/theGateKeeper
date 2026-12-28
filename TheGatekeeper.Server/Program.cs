using Mcrio.Configuration.Provider.Docker.Secrets;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Serilog;
using System.Text.Json.Serialization;
using TheGateKeeper.Server;
using TheGateKeeper.Server.AppControl;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.BackgroundWorker;
using TheGateKeeper.Server.Configuration;
using TheGateKeeper.Server.ConnectionManager;
using TheGateKeeper.Server.Endpoints;
using TheGateKeeper.Server.Entries;
using TheGateKeeper.Server.Feedback;
using TheGateKeeper.Server.Groups;
using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.Logging;
using TheGateKeeper.Server.Places;
using TheGateKeeper.Server.Recipes;
using TheGateKeeper.Server.RiotsApiService;
using TheGateKeeper.Server.UserVotes;
using TheGateKeeper.Server.VotingService;
using TheGateKeeper.Server.WheelService;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddDockerSecrets();

#if DEBUG
builder.Configuration.SetBasePath(builder.Environment.ContentRootPath)
    .AddJsonFile("appsettings.json", optional: false);

builder.Configuration.AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json",
    optional: true);
#endif

// Makes the secrets bindable through IOptions (for example KeycloakAdmin:ClientSecret, Vapid:PrivateKey).
builder.Configuration.AddSecretFiles();

var logger = LogSetup.CreateLogger(builder.Configuration, builder.Environment.EnvironmentName, sinks => sinks.Console());

// Add services to the container.
// Disposed with the app, which sends the last lines to Grafana Cloud.
builder.Services.AddSerilog(logger, dispose: true);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<IRiotApi, RiotApi>();
builder.Services.AddSingleton<IVotingService, VotingService>();
builder.Services.AddSingleton<IAppControl, AppControl>();
builder.Services.AddSingleton<IConnectionManager, ConnectionManager>();
builder.Services.AddSingleton<IUserVoteRepository, UserVoteRepository>();
builder.Services.AddSingleton<IGroupRepository, GroupRepository>();
builder.Services.AddSingleton<IGroupMembership, GroupMembership>();
builder.Services.AddSingleton<IRecipeRepository, RecipeRepository>();
builder.Services.AddSingleton<IPlaceRepository, PlaceRepository>();
builder.Services.AddSingleton<IFeedbackRepository, FeedbackRepository>();
builder.Services.AddSingleton<IFeedbackNotifier, FeedbackNotifier>();
// Needed for every type of entry, or deleting a group hides its entries from everyone. A test checks this.
builder.Services.AddSingleton<IGroupEntries>(sp => new GroupEntries<RecipeDaoV1>(sp.GetRequiredService<IMongoClient>(), RecipeDaoV1.CollectionName));
builder.Services.AddSingleton<IGroupEntries>(sp => new GroupEntries<PlaceDaoV1>(sp.GetRequiredService<IMongoClient>(), PlaceDaoV1.CollectionName));
builder.Services.AddSingleton<GroupDeletion>();
builder.Services.AddSingleton<DtoMapper>();
builder.Services.AddHttpClient();
builder.Services.AddTransient<RiotApiKeyHandler>();
builder.Services.AddHttpClient(RiotApiKeyHandler.HttpClientName)
    .AddHttpMessageHandler<RiotApiKeyHandler>();
builder.Services.AddHttpClient(KeycloakAdminClient.HttpClientName);
builder.Services.AddOptions<KeycloakAdminConfig>()
    .BindConfiguration(KeycloakAdminConfig.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<IKeycloakAdminClient, KeycloakAdminClient>();
builder.Services.AddOptions<VapidConfig>()
    .BindConfiguration(VapidConfig.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<RiotConfig>()
    .BindConfiguration(RiotConfig.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<DiscordConfig>()
    .BindConfiguration(DiscordConfig.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<MongoDbConfig>()
    .BindConfiguration(MongoDbConfig.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

// The Next dev server (port 3000) calls the API and the SignalR hub across origins. This depends on the
// environment, not the build: the Docker image is a Release build but runs as Development locally.
const string DevFrontendCorsPolicy = "DevFrontend";
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddCors(options =>
    {
        options.AddPolicy(DevFrontendCorsPolicy, policy =>
        {
            policy.WithOrigins("http://localhost:3000", "https://localhost:3000")
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        });
    });
}
builder.Services.AddSingleton<IMongoClient>(sp =>
{
    var settings = sp.GetRequiredService<IOptions<MongoDbConfig>>().Value.CreateClientSettings();
    // Set the ServerApi field of the settings object to set the version of the Stable API on the client
    settings.ServerApi = new ServerApi(ServerApiVersion.V1);
    // Create a new client and connect to the server
    return new MongoClient(settings);
});
builder.Services.AddHealthChecks()
    .AddCheck<HealthCheck>("Riot Api Health Check", failureStatus: HealthStatus.Unhealthy)
    .AddMongoDb();
builder.Services.Configure<HostOptions>(hostOptions =>
{
    hostOptions.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
});
builder.Services.AddSingleton<IWebPushNotificationService, WebPushNotificationService>();
builder.Services.AddSingleton<IWheelService, WheelService>();
builder.Services.AddHostedService<StartUpService>();
#if !DEBUG
builder.Services.AddHostedService<ItemSeedService>();
builder.Services.AddHostedService<BackgroundWorker>();
builder.Services.AddHostedService<ScheduledTaskService>();
builder.Services.AddHostedService<MatchWatcherService>();
#endif
builder.Services.AddSignalR();

builder.Services.AddGateKeeperAuthentication();
builder.Services.AddUserRateLimit();

// Configure JSON options for minimal APIs
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
// Built-in OpenAPI document at /openapi/v1.json; Swagger UI only renders it.
builder.Services.AddOpenApi();

var app = builder.Build();
// Every endpoint is mapped here, so that the public list applies to it.
var endpoints = app.MapWithPublicList();
if (app.Environment.IsDevelopment())
{
    endpoints.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "TheGateKeeper API"));
    app.UseCors(DevFrontendCorsPolicy);
}

endpoints.MapHealthChecks("/api/health", new HealthCheckOptions
{
    Predicate = _ => true,
});
// Liveness only: answers as long as the process runs, without calling MongoDB or Riot.
endpoints.MapHealthChecks("/api/health/live", new HealthCheckOptions
{
    Predicate = _ => false,
});
app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
// After the login check, because the limit counts per user.
app.UseRateLimiter();
endpoints.MapHub<EventHub>("/backendUpdate");

endpoints.MapRiotApiEndpoints();
endpoints.MapAppConfigurationEndpoints();
endpoints.MapNotificationEndpoints();
endpoints.MapKeycloakEndpoints();
endpoints.MapWheelEndpoints();
endpoints.MapGroupEndpoints();
endpoints.MapRecipeEndpoints();
endpoints.MapPlaceEndpoints();
endpoints.MapFeedbackEndpoints();

app.Run();

/// <summary>
/// Entry point; partial and public so integration tests can start the app with WebApplicationFactory.
/// </summary>
public partial class Program;
