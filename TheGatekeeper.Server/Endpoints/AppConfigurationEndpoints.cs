using Microsoft.AspNetCore.Mvc;
using TheGateKeeper.Server.AppControl;
using TheGateKeeper.Server.Authorization;
using TheGatekeeper.Contracts;

namespace TheGateKeeper.Server.Endpoints
{
    public static class AppConfigurationEndpoints
    {
        private const double MaxVoteBlockCooldownSeconds = 3600;

        public static IEndpointRouteBuilder MapAppConfigurationEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapGroup("api/AppConfiguration")
                .WithTags("AppConfiguration");

            group.MapGet("getConfiguration", async (IAppControl appControl) =>
                Results.Ok(await appControl.GetConfigurationAsync().ConfigureAwait(false)))
                .WithName("GetAppConfiguration")
                .Produces<AppConfigurationDtoV1>();

            group.MapGet("getGateKeeperInfo", async (IAppControl appControl) =>
                Results.Ok(await appControl.GetGateKeeperInformation().ConfigureAwait(false)))
                .WithName("GetGateKeeperInformation")
                .Produces<GateKeeperInformationDtoV1>();

            group.MapPut("", UpdateConfigurationAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("UpdateConfiguration");

            return endpoints;
        }

        /// <summary>
        /// Replaces the app configuration. Admins only.
        /// </summary>
        internal static async Task<IResult> UpdateConfigurationAsync([FromBody] AppConfigurationDtoV1 config, IAppControl appControl)
        {
            if (!Enum.IsDefined(config.DisplayedView))
            {
                return Results.BadRequest(new { message = "Unknown displayed view." });
            }

            if (config.VoteBlockCooldownSeconds is < 0 or > MaxVoteBlockCooldownSeconds || double.IsNaN(config.VoteBlockCooldownSeconds))
            {
                return Results.BadRequest(new { message = $"The vote cooldown must be between 0 and {MaxVoteBlockCooldownSeconds} seconds." });
            }

            config.EnabledTabs ??= [];
            await appControl.UpdateConfigurationAsync(config).ConfigureAwait(false);
            return Results.Ok();
        }
    }
}
