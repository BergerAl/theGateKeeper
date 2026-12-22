using Microsoft.AspNetCore.Mvc;
using TheGateKeeper.Server.Logging;
using TheGateKeeper.Server.RiotsApiService;
using TheGateKeeper.Server.VotingService;
using TheGatekeeper.Contracts;

namespace TheGateKeeper.Server.Endpoints
{
    public static class RiotApiEndpoints
    {
        public static IEndpointRouteBuilder MapRiotApiEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapGroup("api/TheGateKeeper")
                .WithTags("TheGateKeeper");

            group.MapGet("getCurrentRanks", async (IRiotApi riotApi) =>
                Results.Ok(await riotApi.GetAllRanks().ConfigureAwait(false)))
                .WithName("GetCurrentRanks")
                .Produces<IEnumerable<FrontEndInfoDtoV1>>();

            group.MapGet("getCurrentVoteStandings", async (IVotingService votingService) =>
                Results.Ok(await votingService.GetVoteStandings().ConfigureAwait(false)))
                .WithName("GetCurrentVoteStandings")
                .Produces<IEnumerable<VoteStandingsDtoV1>>();

            group.MapGet("getHistory", async ([FromQuery] string userName, IRiotApi riotApi) =>
                Results.Ok(await riotApi.GetHistory(userName).ConfigureAwait(false)))
                .WithName("GetHistory")
                .Produces<RankTimeLineEntryDaoV1>();

            // Public on purpose: everyone on the standings page may vote; a per-player cooldown limits it.
            group.MapPost("voteForUser", VoteForUserAsync)
                .WithName("VoteForUser");

            return endpoints;
        }

        /// <summary>
        /// Counts a vote for a player on the standings page.
        /// </summary>
        internal static async Task<IResult> VoteForUserAsync([FromBody] string? userName, IVotingService votingService, ILoggerFactory loggerFactory)
        {
            if (string.IsNullOrWhiteSpace(userName))
            {
                return Results.BadRequest(new { message = "No userName provided" });
            }

            try
            {
                var result = await votingService.VoteForUser(userName).ConfigureAwait(false);
                return result.Success
                    ? Results.Ok()
                    : Results.BadRequest(new { message = result.ErrorMessage });
            }
            catch (Exception ex)
            {
                loggerFactory.CreateLogger(typeof(RiotApiEndpoints).FullName!).PlayerVoteFailed(userName, ex);
                return Results.Problem("Voting failed.");
            }
        }
    }
}
