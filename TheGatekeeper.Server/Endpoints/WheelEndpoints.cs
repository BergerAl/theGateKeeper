using Microsoft.AspNetCore.SignalR;
using System.Security.Claims;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.WheelService;

namespace TheGateKeeper.Server.Endpoints
{
    /// <param name="SelectedUser">Ignored by the server, which uses the calling user. Kept for older clients.</param>
    /// <param name="Result">The option the wheel landed on. Must be one of the configured options.</param>
    public record WheelSpinRequest(string? SelectedUser, string Result);
    public record WheelOptionsUpdateRequest(List<string> Options);
    public record WheelOpenRequest(string SelectedUser);

    public static class WheelEndpoints
    {
        private const int MaxOptions = 50;
        private const int MaxOptionLength = 100;

        public static IEndpointRouteBuilder MapWheelEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapGroup("api/wheel")
                .WithTags("Wheel");

            // Public: get the current wheel options
            group.MapGet("options", async (IWheelService wheelService) =>
                Results.Ok(new { options = await wheelService.GetOptionsAsync().ConfigureAwait(false) }))
                .WithName("GetWheelOptions");

            group.MapPut("options", UpdateOptionsAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("UpdateWheelOptions");

            group.MapPost("spin", SpinAsync)
                .RequireAuthorization()
                .WithName("SpinWheel");

            group.MapPost("open", OpenAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("OpenWheelFor");

            return endpoints;
        }

        /// <summary>
        /// Replaces the wheel options. Admins only.
        /// </summary>
        internal static async Task<IResult> UpdateOptionsAsync(WheelOptionsUpdateRequest body, IWheelService wheelService)
        {
            var options = (body.Options ?? [])
                .Select(o => o?.Trim() ?? "")
                .Where(o => o.Length > 0)
                .ToList();

            if (options.Count > MaxOptions || options.Any(o => o.Length > MaxOptionLength))
            {
                return Results.BadRequest(new { message = $"At most {MaxOptions} options of up to {MaxOptionLength} characters are allowed." });
            }

            await wheelService.SaveOptionsAsync(options).ConfigureAwait(false);
            return Results.NoContent();
        }

        /// <summary>
        /// Records the spin result of the user the admin opened the wheel for, and notifies all subscribers.
        /// </summary>
        internal static async Task<IResult> SpinAsync(WheelSpinRequest body, ClaimsPrincipal user, IWheelService wheelService)
        {
            var caller = KeycloakClaims.GetUsername(user);
            if (string.IsNullOrWhiteSpace(caller))
            {
                return Results.Unauthorized();
            }

            if (string.IsNullOrWhiteSpace(body.Result))
            {
                return Results.BadRequest(new { message = "Result is required." });
            }

            var options = await wheelService.GetOptionsAsync().ConfigureAwait(false);
            var result = options.FirstOrDefault(o => string.Equals(o, body.Result, StringComparison.Ordinal));
            if (result is null)
            {
                return Results.BadRequest(new { message = "Result is not one of the wheel options." });
            }

            var spinner = wheelService.TryClaimPendingSpin(caller);
            if (spinner is null)
            {
                return Results.Forbid();
            }

            await wheelService.NotifySpinResultAsync(spinner, result).ConfigureAwait(false);
            return Results.Ok();
        }

        /// <summary>
        /// Opens the spin wheel on the screen of one user. Admins only.
        /// </summary>
        internal static async Task<IResult> OpenAsync(WheelOpenRequest body, IHubContext<EventHub> hub, IWheelService wheelService)
        {
            if (string.IsNullOrWhiteSpace(body.SelectedUser))
            {
                return Results.BadRequest(new { message = "SelectedUser is required." });
            }

            wheelService.SetPendingSpinUser(body.SelectedUser);
            await hub.Clients.All.SendAsync("OpenWheelFor", body.SelectedUser).ConfigureAwait(false);
            return Results.Ok();
        }
    }
}
