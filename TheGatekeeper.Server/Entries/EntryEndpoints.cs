using Microsoft.AspNetCore.Mvc;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.Logging;

namespace TheGateKeeper.Server.Entries
{
    /// <summary>
    /// The protection and the answers that the endpoints of all entries share.
    /// </summary>
    internal static class EntryEndpoints
    {
        /// <summary>
        /// Far above the largest valid entry, also when every character takes several bytes.
        /// </summary>
        private const int MaxBodyBytes = 1024 * 1024;

        /// <summary>
        /// Endpoints with a login, a limit per user and general messages for unexpected errors.
        /// </summary>
        /// <param name="idName">The name of the id in the routes.</param>
        /// <param name="logFailure">Takes the user id, the id of the entry or "", and the error.</param>
        public static RouteGroupBuilder MapEntryGroup(this IEndpointRouteBuilder endpoints, string prefix, string tag, string idName, Action<ILogger, string, string, Exception> logFailure) =>
            endpoints.MapGroup(prefix)
                .WithTags(tag)
                .RequireAuthorization()
                .RequireRateLimiting(UserRateLimit.PolicyName)
                .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes))
                .AddEndpointFilter((context, next) => HideErrorsAsync(context, next, idName, logFailure));

        public static string? GroupNameOf(EntryCaller caller, EntryDaoV1 entry) =>
            entry.GroupId is null ? null : caller.Groups.FirstOrDefault(g => g.Id == entry.GroupId)?.Name;

        public static IResult BadRequest(string message) => Results.BadRequest(new { message });

        public static IResult Forbidden(string message) => Results.Json(new { message }, statusCode: StatusCodes.Status403Forbidden);

        /// <summary>
        /// The same for an unknown group and one the caller is not in.
        /// </summary>
        public static IResult NotInGroup() => Forbidden("You are not a member of this group.");

        public static IResult TooMany(string entries) => Results.Conflict(new { message = $"You can add at most {EntryAccess.MaxPerCreator} {entries}." });

        public static IResult? SearchTooLong(string? search, string? tag) =>
            search?.Length > EntryText.MaxSearchLength || tag?.Length > EntryText.MaxSearchLength
                ? BadRequest($"The search can have at most {EntryText.MaxSearchLength} characters.")
                : null;

        public static IResult TokenWithoutUserId(ILoggerFactory loggerFactory)
        {
            CreateLogger(loggerFactory).TokenWithoutUserId();
            return Results.Unauthorized();
        }

        /// <summary>
        /// Logs an unexpected error and answers with a general message.
        /// </summary>
        private static async ValueTask<object?> HideErrorsAsync(
            EndpointFilterInvocationContext context, EndpointFilterDelegate next, string idName, Action<ILogger, string, string, Exception> logFailure)
        {
            var http = context.HttpContext;
            try
            {
                return await next(context).ConfigureAwait(false);
            }
            catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
            {
                // Anything else in the address could be a text a user typed.
                var entryId = http.Request.RouteValues[idName] as string is { } id && EntryAccess.IsId(id) ? id : "";
                logFailure(CreateLogger(http.RequestServices.GetRequiredService<ILoggerFactory>()), KeycloakClaims.GetSubject(http.User) ?? "", entryId, ex);
                return Results.Problem("The request failed. Please try again later.");
            }
        }

        private static ILogger CreateLogger(ILoggerFactory loggerFactory) =>
            loggerFactory.CreateLogger(typeof(EntryEndpoints).FullName!);
    }
}
