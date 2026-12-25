using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.InfrastructureService;

namespace TheGateKeeper.Server.Endpoints
{
    public record SubscribeRequest(string Endpoint, string P256DH, string Auth);
    public record BroadcastRequest(string Title, string Body);

    public static class NotificationEndpoints
    {
        private const int MaxTitleLength = 100;
        private const int MaxBodyLength = 500;

        public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapGroup("api/notifications")
                .WithTags("Notifications");

            // Public: the frontend needs the key before the user subscribes.
            group.MapGet("vapid-public-key", (IWebPushNotificationService pushService) =>
                Results.Ok(new { publicKey = pushService.GetVapidPublicKey() }))
                .WithName("GetVapidPublicKey");

            group.MapPost("subscribe", SubscribeAsync)
                .RequireAuthorization()
                .WithName("Subscribe");

            group.MapPost("claim", ClaimAsync)
                .RequireAuthorization()
                .WithName("ClaimSubscription");

            group.MapDelete("unsubscribe", UnsubscribeAsync)
                .RequireAuthorization()
                .WithName("Unsubscribe");

            group.MapPost("broadcast", BroadcastAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("BroadcastNotification");

            return endpoints;
        }

        /// <summary>
        /// Saves the push subscription of the calling user.
        /// </summary>
        internal static async Task<IResult> SubscribeAsync([FromBody] SubscribeRequest request, ClaimsPrincipal user, IWebPushNotificationService pushService)
        {
            var userId = KeycloakClaims.GetSubject(user);
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Results.Unauthorized();
            }

            if (!IsValid(request))
            {
                return Results.BadRequest("Invalid subscription data.");
            }

            await pushService.SaveSubscriptionAsync(userId, request.Endpoint, request.P256DH, request.Auth).ConfigureAwait(false);
            return Results.Created("/api/notifications/subscribe", null);
        }

        /// <summary>
        /// Takes over the push subscription of a browser that somebody else used before.
        /// </summary>
        internal static async Task<IResult> ClaimAsync([FromBody] SubscribeRequest request, ClaimsPrincipal user, IWebPushNotificationService pushService)
        {
            var userId = KeycloakClaims.GetSubject(user);
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Results.Unauthorized();
            }

            if (!IsValid(request))
            {
                return Results.BadRequest("Invalid subscription data.");
            }

            await pushService.ClaimSubscriptionAsync(userId, request.Endpoint, request.P256DH, request.Auth).ConfigureAwait(false);
            return Results.NoContent();
        }

        private static bool IsValid(SubscribeRequest request) =>
            !string.IsNullOrWhiteSpace(request.Endpoint)
            && !string.IsNullOrWhiteSpace(request.P256DH)
            && !string.IsNullOrWhiteSpace(request.Auth)
            && Uri.TryCreate(request.Endpoint, UriKind.Absolute, out var endpointUri)
            && endpointUri.Scheme == Uri.UriSchemeHttps;

        /// <summary>
        /// Removes the push subscription of the calling user.
        /// </summary>
        internal static async Task<IResult> UnsubscribeAsync(ClaimsPrincipal user, IWebPushNotificationService pushService)
        {
            var userId = KeycloakClaims.GetSubject(user);
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Results.Unauthorized();
            }

            await pushService.RemoveSubscriptionAsync(userId).ConfigureAwait(false);
            return Results.Ok();
        }

        /// <summary>
        /// Sends a custom push notification to all subscribers.
        /// </summary>
        internal static async Task<IResult> BroadcastAsync([FromBody] BroadcastRequest request, IWebPushNotificationService pushService)
        {
            if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Body))
            {
                return Results.BadRequest("Title and Body are required.");
            }

            if (request.Title.Length > MaxTitleLength || request.Body.Length > MaxBodyLength)
            {
                return Results.BadRequest($"Title is limited to {MaxTitleLength} and Body to {MaxBodyLength} characters.");
            }

            await pushService.SendNotificationToAllAsync(request.Title, request.Body).ConfigureAwait(false);
            return Results.Ok();
        }
    }
}
