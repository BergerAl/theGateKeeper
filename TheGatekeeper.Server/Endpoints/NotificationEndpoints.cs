using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.Security.Claims;
using TheGatekeeper.Contracts;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.InfrastructureService;

namespace TheGateKeeper.Server.Endpoints
{
    public record SubscribeRequest(string Endpoint, string P256DH, string Auth);
    public record UnsubscribeRequest(string? Endpoint);
    public record BroadcastRequest(string Title, string Body);

    public static class NotificationEndpoints
    {
        private const int MaxTitleLength = 100;
        private const int MaxBodyLength = 500;
        private const int MaxEndpointLength = 2048;
        private const int MaxP256DHLength = 200;
        private const int MaxAuthLength = 100;

        /// <summary>
        /// Far above the largest valid subscription, also when every character is escaped.
        /// </summary>
        private const int MaxSubscriptionBytes = 16 * 1024;

        public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapGroup("api/notifications")
                .WithTags("Notifications");

            // Public: the frontend needs the key before the user subscribes.
            group.MapGet("vapid-public-key", (IWebPushNotificationService pushService) =>
                Results.Ok(new { publicKey = pushService.GetVapidPublicKey() }))
                .WithName("GetVapidPublicKey");

            var subscriptions = group.MapGroup("")
                .RequireAuthorization()
                .RequireRateLimiting(UserRateLimit.PolicyName)
                .WithMetadata(new RequestSizeLimitAttribute(MaxSubscriptionBytes));

            subscriptions.MapPost("subscribe", SubscribeAsync)
                .WithName("Subscribe");

            subscriptions.MapPost("claim", ClaimAsync)
                .WithName("ClaimSubscription")
                .Produces<PushClaimDtoV1>();

            subscriptions.MapDelete("unsubscribe", UnsubscribeAsync)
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

            return await pushService.SaveSubscriptionAsync(userId, request.Endpoint, request.P256DH, request.Auth).ConfigureAwait(false)
                ? Results.Created("/api/notifications/subscribe", null)
                : Refused();
        }

        /// <summary>
        /// Takes over the push subscription of a browser that somebody else used before, and answers whether the messages
        /// of the calling user go to it.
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

            var claim = await pushService.ClaimSubscriptionAsync(userId, request.Endpoint, request.P256DH, request.Auth).ConfigureAwait(false);
            return claim == PushClaim.Refused ? Refused() : Results.Ok(new PushClaimDtoV1 { IsActive = claim == PushClaim.Active });
        }

        private static IResult Refused() => Results.Json("This browser could not be subscribed.", statusCode: StatusCodes.Status403Forbidden);

        private static bool IsValid(SubscribeRequest request) =>
            !string.IsNullOrWhiteSpace(request.Endpoint)
            && !string.IsNullOrWhiteSpace(request.P256DH)
            && !string.IsNullOrWhiteSpace(request.Auth)
            && request.Endpoint.Length <= MaxEndpointLength
            && request.P256DH.Length <= MaxP256DHLength
            && request.Auth.Length <= MaxAuthLength
            && Uri.TryCreate(request.Endpoint, UriKind.Absolute, out var endpointUri)
            && endpointUri.Scheme == Uri.UriSchemeHttps;

        /// <summary>
        /// Removes the push subscription of the calling user, if it is the one of this browser. A cached older frontend sends
        /// no body. Nobody knows then which device it means, so nothing is removed.
        /// </summary>
        internal static async Task<IResult> UnsubscribeAsync(
            [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] UnsubscribeRequest? request, ClaimsPrincipal user, IWebPushNotificationService pushService)
        {
            var userId = KeycloakClaims.GetSubject(user);
            if (string.IsNullOrWhiteSpace(userId))
            {
                return Results.Unauthorized();
            }

            if (string.IsNullOrWhiteSpace(request?.Endpoint) || request.Endpoint.Length > MaxEndpointLength)
            {
                return Results.BadRequest("Invalid subscription data.");
            }

            await pushService.RemoveSubscriptionAsync(userId, request.Endpoint).ConfigureAwait(false);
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
