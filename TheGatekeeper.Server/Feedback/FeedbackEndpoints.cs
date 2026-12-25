using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using System.Security.Claims;
using TheGatekeeper.Contracts;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.Entries;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.Logging;
using static TheGateKeeper.Server.Entries.EntryEndpoints;

namespace TheGateKeeper.Server.Feedback
{
    /// <summary>
    /// Issues and wishes. Only the sender and the admin can see a report. Groups play no role here.
    /// </summary>
    public static class FeedbackEndpoints
    {
        /// <summary>
        /// The list is worth more without names than late.
        /// </summary>
        private static readonly TimeSpan s_maxWaitForNames = TimeSpan.FromSeconds(5);

        public static IEndpointRouteBuilder MapFeedbackEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapEntryGroup("api/feedback", "Feedback", "feedbackId", Log.FeedbackRequestFailed);

            group.MapPost("", CreateAsync)
                .WithName("CreateFeedback")
                .Produces<FeedbackDtoV1>(StatusCodes.Status201Created)
                .Produces(StatusCodes.Status429TooManyRequests);

            group.MapGet("mine", GetMineAsync)
                .WithName("GetMyFeedback")
                .Produces<FeedbackPageDtoV1>();

            group.MapGet("{feedbackId}", GetOwnAsync)
                .WithName("GetFeedback")
                .Produces<FeedbackDtoV1>();

            group.MapGet("", GetAllAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("GetAllFeedback")
                .Produces<AdminFeedbackPageDtoV1>();

            group.MapPut("{feedbackId}", DecideAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("DecideFeedback")
                .Produces<AdminFeedbackDtoV1>()
                .Produces<FeedbackConflictDtoV1>(StatusCodes.Status409Conflict);

            group.MapDelete("{feedbackId}", DeleteAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("DeleteFeedback");

            return endpoints;
        }

        /// <summary>
        /// Sends a report. The sender comes from the token.
        /// </summary>
        internal static async Task<IResult> CreateAsync(
            [FromBody] FeedbackInputDtoV1 body, ClaimsPrincipal user, IFeedbackRepository repository, IFeedbackNotifier notifier,
            HttpContext context, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (FeedbackInput.TryRead(body, out var content) is { } problem)
            {
                return BadRequest(problem);
            }
            if (UserIdOf(user) is not { } userId)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            var (report, wait) = await repository.CreateAsync(userId, content, cancellationToken).ConfigureAwait(false);
            if (report is null)
            {
                context.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                var minutes = (int)Math.Ceiling(wait.TotalMinutes);
                return Results.Json(
                    new { message = $"You can send at most {FeedbackRepository.MaxPerHour} reports per hour. Please try again in {minutes} {(minutes == 1 ? "minute" : "minutes")}." },
                    statusCode: StatusCodes.Status429TooManyRequests);
            }

            notifier.ReportSent(userId);
            return Results.Created($"/api/feedback/{report.Id}", ToDto(report));
        }

        /// <summary>
        /// Lists the reports of the calling user, also for the admin.
        /// </summary>
        internal static async Task<IResult> GetMineAsync(
            string? before, ClaimsPrincipal user, IFeedbackRepository repository, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (UserIdOf(user) is not { } userId)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            var (reports, hasMore) = await repository.GetOwnAsync(userId, before, cancellationToken).ConfigureAwait(false);
            return Results.Ok(new FeedbackPageDtoV1 { Reports = reports.Select(ToDto).ToList(), HasMore = hasMore });
        }

        /// <summary>
        /// Reads one report of the calling user. A report of somebody else gives the same answer as an unknown one.
        /// </summary>
        internal static async Task<IResult> GetOwnAsync(
            string feedbackId, ClaimsPrincipal user, IFeedbackRepository repository, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (UserIdOf(user) is not { } userId)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            return await repository.FindOwnAsync(userId, feedbackId, cancellationToken).ConfigureAwait(false) is { } report
                ? Results.Ok(ToDto(report))
                : ReportNotFound();
        }

        /// <summary>
        /// Lists the reports of all users, without usernames while Keycloak does not answer. Admins only.
        /// </summary>
        internal static async Task<IResult> GetAllAsync(
            string? type, string? status, string? before, IFeedbackRepository repository, IKeycloakAdminClient keycloak, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if ((type is not null && !FeedbackInput.IsType(type)) || (status is not null && !FeedbackInput.IsStatus(status)))
            {
                return BadRequest("This type or status does not exist.");
            }

            var (reports, hasMore) = await repository.GetAllAsync(type, status, before, cancellationToken).ConfigureAwait(false);
            var usernames = reports.Count == 0 ? null : await ReadUsernamesAsync(keycloak, loggerFactory, cancellationToken).ConfigureAwait(false);
            return Results.Ok(new AdminFeedbackPageDtoV1 { Reports = reports.Select(r => ToAdminDto(r, usernames)).ToList(), HasMore = hasMore });
        }

        /// <summary>
        /// Sets the status and the answer. Admins only.
        /// </summary>
        internal static async Task<IResult> DecideAsync(
            string feedbackId, [FromBody] FeedbackDecisionDtoV1 body, ClaimsPrincipal user, IFeedbackRepository repository, IFeedbackNotifier notifier,
            IKeycloakAdminClient keycloak, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (body.Version is not { } version)
            {
                return BadRequest("The version is missing.");
            }
            if (FeedbackInput.TryReadDecision(body, out var status, out var answer) is { } problem)
            {
                return BadRequest(problem);
            }

            var (change, report, hasNewAnswer) = await repository.DecideAsync(feedbackId, version, status, answer, cancellationToken).ConfigureAwait(false);
            if (report is null)
            {
                return ReportNotFound();
            }
            if (hasNewAnswer)
            {
                notifier.ReportAnswered(report.CreatorId, UserIdOf(user) ?? "");
            }

            var current = ToAdminDto(report, await ReadUsernamesAsync(keycloak, loggerFactory, cancellationToken).ConfigureAwait(false));
            return change == FeedbackChange.Done
                ? Results.Ok(current)
                : Results.Conflict(new FeedbackConflictDtoV1 { Message = "This report was changed in the meantime.", Current = current });
        }

        /// <summary>
        /// Deletes a report. Admins only.
        /// </summary>
        internal static async Task<IResult> DeleteAsync(string feedbackId, IFeedbackRepository repository, CancellationToken cancellationToken) =>
            await repository.DeleteAsync(feedbackId, cancellationToken).ConfigureAwait(false) ? Results.NoContent() : ReportNotFound();

        private static string? UserIdOf(ClaimsPrincipal user) =>
            KeycloakClaims.GetSubject(user) is { } id && !string.IsNullOrWhiteSpace(id) ? id : null;

        private static IResult ReportNotFound() => Results.NotFound(new { message = "This report does not exist." });

        /// <returns>The usernames by user id, or null when Keycloak does not answer in time.</returns>
        private static async Task<Dictionary<string, string>?> ReadUsernamesAsync(IKeycloakAdminClient keycloak, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(s_maxWaitForNames);
            try
            {
                var users = await keycloak.GetUsersAsync(limit.Token).ConfigureAwait(false);
                return users.ToDictionary(u => u.Id, u => u.Username, StringComparer.Ordinal);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                loggerFactory.CreateLogger(typeof(FeedbackEndpoints).FullName!).KeycloakUsersUnavailable(ex);
                return null;
            }
        }

        private static FeedbackDtoV1 ToDto(FeedbackDaoV1 report) => new()
        {
            Id = report.Id,
            Type = report.Type,
            Title = report.Title,
            Description = report.Description,
            Page = report.Page,
            Browser = report.Browser,
            Status = report.Status,
            Answer = report.Answer,
            CreatedAt = report.CreatedAt,
        };

        private static AdminFeedbackDtoV1 ToAdminDto(FeedbackDaoV1 report, Dictionary<string, string>? usernames) => new()
        {
            Report = ToDto(report),
            Version = report.Version,
            SenderId = report.CreatorId,
            SenderName = usernames?.GetValueOrDefault(report.CreatorId),
            SenderDeleted = usernames?.ContainsKey(report.CreatorId) == false,
        };
    }
}
