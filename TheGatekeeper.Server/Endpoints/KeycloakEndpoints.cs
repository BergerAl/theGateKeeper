using System.Security.Claims;
using TheGateKeeper.Server.AppControl;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.Logging;
using TheGateKeeper.Server.UserVotes;

namespace TheGateKeeper.Server.Endpoints
{
    public record KeycloakUserDto(string Username, string? FirstName, string? LastName);

    public static class KeycloakEndpoints
    {
        public static IEndpointRouteBuilder MapKeycloakEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapGroup("api/keycloak")
                .WithTags("Keycloak");

            group.MapGet("users", GetUsersAsync)
                .RequireAuthorization()
                .WithName("GetKeycloakUsers");

            group.MapGet("userVotes", GetUserVotesAsync)
                .RequireAuthorization()
                .WithName("GetKeycloakUserVotes");

            group.MapPost("users/{username}/vote", VoteForUserAsync)
                .RequireAuthorization()
                .WithName("VoteForKeycloakUser");

            group.MapPost("userVotes/reset", ResetUserVotesAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("ResetKeycloakUserVotes");

            return endpoints;
        }

        /// <summary>
        /// Lists the enabled users of the realm.
        /// </summary>
        internal static async Task<IResult> GetUsersAsync(IKeycloakAdminClient keycloak, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            try
            {
                var users = await keycloak.GetUsersAsync(cancellationToken).ConfigureAwait(false);
                return Results.Ok(users
                    .Where(u => u.Enabled)
                    .Select(u => new KeycloakUserDto(u.Username, u.FirstName, u.LastName)));
            }
            catch (Exception ex) when (IsKeycloakFailure(ex, cancellationToken))
            {
                CreateLogger(loggerFactory).KeycloakUsersUnavailable(ex);
                return Results.Problem("Could not read users from Keycloak.", statusCode: StatusCodes.Status502BadGateway);
            }
        }

        /// <summary>
        /// Everything that can go wrong talking to Keycloak (network, timeout, status, missing secret, unexpected body)
        /// becomes a logged 502. Only a request the client aborted itself is left to the framework.
        /// </summary>
        private static bool IsKeycloakFailure(Exception ex, CancellationToken requestAborted) =>
            !(ex is OperationCanceledException && requestAborted.IsCancellationRequested);

        private static ILogger CreateLogger(ILoggerFactory loggerFactory) =>
            loggerFactory.CreateLogger(typeof(KeycloakEndpoints).FullName!);

        /// <summary>
        /// Returns the votes received and cast per user.
        /// </summary>
        internal static async Task<IResult> GetUserVotesAsync(IUserVoteRepository repository, CancellationToken cancellationToken)
        {
            var votes = await repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(votes.Select(v => new { username = v.Username, votes = v.VoteCount, votesCast = v.VotesCast }));
        }

        /// <summary>
        /// Counts a vote of the calling user for another enabled user while voting is open.
        /// </summary>
        internal static async Task<IResult> VoteForUserAsync(
            string username,
            ClaimsPrincipal user,
            IUserVoteRepository repository,
            IKeycloakAdminClient keycloak,
            IAppControl appControl,
            TimeProvider timeProvider,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken)
        {
            var voter = KeycloakClaims.GetUsername(user);
            if (string.IsNullOrWhiteSpace(voter))
            {
                return Results.Unauthorized();
            }

            var config = await appControl.GetConfigurationAsync().ConfigureAwait(false);
            if (config is null || config.VotingDisabled)
            {
                return Results.BadRequest(new { message = "Voting is currently disabled." });
            }

            if (string.Equals(voter, username, StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { message = "You cannot vote for yourself." });
            }

            // Not the cached list: a user disabled or created a moment ago must count right away.
            KeycloakUser? target;
            try
            {
                target = await keycloak.FindUserAsync(username, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsKeycloakFailure(ex, cancellationToken))
            {
                CreateLogger(loggerFactory).VoteTargetUnavailable(username, ex);
                return Results.Problem("Could not validate the vote.", statusCode: StatusCodes.Status502BadGateway);
            }

            if (target is null || !target.Enabled)
            {
                return Results.NotFound(new { message = $"User {username} does not exist." });
            }

            var cooldown = TimeSpan.FromSeconds(Math.Max(config.VoteBlockCooldownSeconds, 0));
            var counted = await repository.TryVoteAsync(target.Username, cooldown, timeProvider.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false);
            if (!counted)
            {
                return Results.BadRequest(new { message = $"Voting for {target.Username} is currently blocked." });
            }

            await repository.IncrementVotesCastAsync(voter, cancellationToken).ConfigureAwait(false);
            return Results.Ok();
        }

        /// <summary>
        /// Resets all received and cast votes to zero.
        /// </summary>
        internal static async Task<IResult> ResetUserVotesAsync(IUserVoteRepository repository, CancellationToken cancellationToken)
        {
            await repository.ResetAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok();
        }
    }
}
