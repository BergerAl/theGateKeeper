using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using TheGatekeeper.Contracts;
using TheGateKeeper.Server.Authorization;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.Logging;

namespace TheGateKeeper.Server.Groups
{
    public static class GroupEndpoints
    {
        internal const int MaxNameLength = 50;
        private const int MaxUsernameLength = 255;

        public static IEndpointRouteBuilder MapGroupEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapGroup("api/groups")
                .WithTags("Groups")
                .RequireRateLimiting(UserRateLimit.PolicyName)
                .AddEndpointFilter(HideErrorsAsync);

            group.MapGet("mine", GetMineAsync)
                .RequireAuthorization()
                .WithName("GetMyGroups")
                .Produces<IEnumerable<MyGroupDtoV1>>();

            group.MapGet("", GetAllAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("GetGroups")
                .Produces<IEnumerable<GroupDtoV1>>();

            group.MapPost("", CreateAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("CreateGroup")
                .Produces<GroupDtoV1>(StatusCodes.Status201Created);

            group.MapPut("{groupId}", RenameAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("RenameGroup");

            group.MapDelete("{groupId}", DeleteAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("DeleteGroup");

            // The username is in the body, not in the address, because addresses are logged.
            group.MapPost("{groupId}/members", AddMemberAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("AddGroupMember");

            group.MapDelete("{groupId}/members/{userId}", RemoveMemberAsync)
                .RequireAuthorization(Policies.Admin)
                .WithName("RemoveGroupMember");

            return endpoints;
        }

        /// <summary>
        /// Lists the groups of the calling user, with id and name only.
        /// </summary>
        internal static async Task<IResult> GetMineAsync(ClaimsPrincipal user, IGroupMembership membership, CancellationToken cancellationToken)
        {
            var groups = await membership.GetGroupsAsync(user, cancellationToken).ConfigureAwait(false);
            return Results.Ok(groups
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => new MyGroupDtoV1 { Id = g.Id, Name = g.Name }));
        }

        /// <summary>
        /// Lists all groups with their members. Admins only.
        /// </summary>
        internal static async Task<IResult> GetAllAsync(IGroupRepository repository, IKeycloakAdminClient keycloak, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            var groups = await repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
            IReadOnlyList<KeycloakUser> users;
            try
            {
                users = await keycloak.GetUsersAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                return KeycloakUnavailable(loggerFactory, ex);
            }

            var usernames = users.ToDictionary(u => u.Id, u => u.Username, StringComparer.Ordinal);
            return Results.Ok(groups
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => new GroupDtoV1
                {
                    Id = g.Id,
                    Name = g.Name,
                    Members = g.MemberIds
                        .Select(id => new GroupMemberDtoV1 { UserId = id, Username = usernames.GetValueOrDefault(id) })
                        .OrderBy(m => m.Username, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
                }));
        }

        /// <summary>
        /// Creates an empty group. Admins only.
        /// </summary>
        internal static async Task<IResult> CreateAsync([FromBody] GroupNameDtoV1 body, IGroupRepository repository, CancellationToken cancellationToken)
        {
            if (!TryReadName(body, out var name))
            {
                return InvalidName();
            }

            var group = await repository.TryCreateAsync(name, cancellationToken).ConfigureAwait(false);
            return group is null
                ? Results.Conflict(new { message = $"There can be at most {GroupRepository.MaxGroups} groups." })
                : Results.Created($"/api/groups/{group.Id}", new GroupDtoV1 { Id = group.Id, Name = group.Name });
        }

        /// <summary>
        /// Renames a group. Admins only.
        /// </summary>
        internal static async Task<IResult> RenameAsync(string groupId, [FromBody] GroupNameDtoV1 body, IGroupRepository repository, CancellationToken cancellationToken)
        {
            if (!TryReadName(body, out var name))
            {
                return InvalidName();
            }

            return await repository.RenameAsync(groupId, name, cancellationToken).ConfigureAwait(false)
                ? Results.NoContent()
                : GroupNotFound();
        }

        /// <summary>
        /// Deletes a group. Its members lose access to it at once. Admins only.
        /// </summary>
        internal static async Task<IResult> DeleteAsync(string groupId, IGroupRepository repository, CancellationToken cancellationToken)
        {
            return await repository.DeleteAsync(groupId, cancellationToken).ConfigureAwait(false)
                ? Results.NoContent()
                : GroupNotFound();
        }

        /// <summary>
        /// Adds an enabled Keycloak user to a group. Admins only.
        /// </summary>
        internal static async Task<IResult> AddMemberAsync(
            string groupId,
            [FromBody] AddGroupMemberDtoV1 body,
            IGroupRepository repository,
            IKeycloakAdminClient keycloak,
            ILoggerFactory loggerFactory,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(body.Username) || body.Username.Length > MaxUsernameLength)
            {
                return Results.BadRequest(new { message = "A username is required." });
            }

            KeycloakUser? user;
            try
            {
                user = await keycloak.FindUserAsync(body.Username, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                return KeycloakUnavailable(loggerFactory, ex);
            }

            if (user is null || !user.Enabled)
            {
                return Results.NotFound(new { message = "This user does not exist." });
            }

            return await repository.AddMemberAsync(groupId, user.Id, cancellationToken).ConfigureAwait(false) switch
            {
                AddMemberResult.Added => Results.NoContent(),
                AddMemberResult.GroupFull => Results.Conflict(new { message = $"A group can have at most {GroupRepository.MaxMembers} members." }),
                _ => GroupNotFound(),
            };
        }

        /// <summary>
        /// Removes a member from a group, also one whose account no longer exists. Admins only.
        /// </summary>
        internal static async Task<IResult> RemoveMemberAsync(string groupId, string userId, IGroupRepository repository, CancellationToken cancellationToken)
        {
            return await repository.RemoveMemberAsync(groupId, userId, cancellationToken).ConfigureAwait(false)
                ? Results.NoContent()
                : GroupNotFound();
        }

        private static bool TryReadName(GroupNameDtoV1 body, out string name)
        {
            name = body.Name?.Trim() ?? "";
            return name.Length is > 0 and <= MaxNameLength && !name.Any(char.IsControl);
        }

        private static IResult InvalidName() =>
            Results.BadRequest(new { message = $"The name must have 1 to {MaxNameLength} characters on one line." });

        private static IResult GroupNotFound() => Results.NotFound(new { message = "This group does not exist." });

        private static IResult KeycloakUnavailable(ILoggerFactory loggerFactory, Exception ex)
        {
            CreateLogger(loggerFactory).KeycloakUsersUnavailable(ex);
            return Results.Problem("Could not read users from Keycloak.", statusCode: StatusCodes.Status502BadGateway);
        }

        /// <summary>
        /// Logs an unexpected error and answers with a general message.
        /// </summary>
        private static async ValueTask<object?> HideErrorsAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            var http = context.HttpContext;
            try
            {
                return await next(context).ConfigureAwait(false);
            }
            catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
            {
                CreateLogger(http.RequestServices.GetRequiredService<ILoggerFactory>())
                    .GroupRequestFailed(KeycloakClaims.GetSubject(http.User) ?? "", http.Request.RouteValues["groupId"] as string ?? "", ex);
                return Results.Problem("The request failed. Please try again later.");
            }
        }

        private static ILogger CreateLogger(ILoggerFactory loggerFactory) =>
            loggerFactory.CreateLogger(typeof(GroupEndpoints).FullName!);
    }
}
