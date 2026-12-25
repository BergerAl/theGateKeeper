using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using TheGatekeeper.Contracts;
using TheGateKeeper.Server.Entries;
using TheGateKeeper.Server.Groups;
using TheGateKeeper.Server.Logging;
using static TheGateKeeper.Server.Entries.EntryEndpoints;

namespace TheGateKeeper.Server.Places
{
    /// <summary>
    /// The personal places of the caller and those of their groups. <see cref="EntryAccess"/> holds the access rules.
    /// </summary>
    public static class PlaceEndpoints
    {
        public static IEndpointRouteBuilder MapPlaceEndpoints(this IEndpointRouteBuilder endpoints)
        {
            var group = endpoints.MapEntryGroup("api/places", "Places", "placeId", Log.PlaceRequestFailed);

            group.MapGet("", SearchAsync)
                .WithName("GetPlaces")
                .Produces<PlacePageDtoV1>();

            group.MapGet("{placeId}", GetAsync)
                .WithName("GetPlace")
                .Produces<PlaceDtoV1>();

            group.MapPost("", CreateAsync)
                .WithName("CreatePlace")
                .Produces<PlaceDtoV1>(StatusCodes.Status201Created);

            group.MapPut("{placeId}", ChangeAsync)
                .WithName("ChangePlace")
                .Produces<PlaceDtoV1>()
                .Produces<PlaceConflictDtoV1>(StatusCodes.Status409Conflict);

            group.MapPut("{placeId}/status", SetStatusAsync)
                .WithName("SetPlaceStatus")
                .Produces(StatusCodes.Status204NoContent)
                .Produces<PlaceConflictDtoV1>(StatusCodes.Status409Conflict);

            group.MapDelete("{placeId}", DeleteAsync)
                .WithName("DeletePlace");

            return endpoints;
        }

        /// <summary>
        /// Lists the places the caller may see. A group the caller is not in gives an empty list.
        /// </summary>
        internal static async Task<IResult> SearchAsync(
            string? search, bool? personal, string? groupId, string? tag, string? category, bool? visited, string? before,
            ClaimsPrincipal user, IGroupMembership membership, IPlaceRepository repository, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (SearchTooLong(search, tag) is { } problem)
            {
                return problem;
            }
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            var query = new PlaceQuery(new EntryQuery(search, personal == true, groupId, tag, before), category, visited);
            var (places, hasMore) = await repository.SearchAsync(caller, query, cancellationToken).ConfigureAwait(false);
            return Results.Ok(new PlacePageDtoV1
            {
                HasMore = hasMore,
                Places = places.Select(p => new PlaceSummaryDtoV1
                {
                    Id = p.Id,
                    Name = p.Name,
                    City = p.City,
                    Category = p.Category,
                    Tags = p.Tags,
                    Visited = p.Visited,
                    VisitedOn = p.VisitedOn,
                    GroupId = p.GroupId,
                    GroupName = GroupNameOf(caller, p),
                }).ToList(),
            });
        }

        internal static async Task<IResult> GetAsync(
            string placeId, ClaimsPrincipal user, IGroupMembership membership, IPlaceRepository repository, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            return await repository.FindAsync(caller, placeId, cancellationToken).ConfigureAwait(false) is { } place
                ? Results.Ok(ToDto(caller, place))
                : PlaceNotFound();
        }

        /// <summary>
        /// Creates a place of the caller, personal or in one of their groups.
        /// </summary>
        internal static async Task<IResult> CreateAsync(
            [FromBody] PlaceInputDtoV1 body, ClaimsPrincipal user, IGroupMembership membership, IPlaceRepository repository,
            ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (PlaceInput.TryRead(body, out var content) is { } problem)
            {
                return BadRequest(problem);
            }
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            if (await EntryTarget.ReadAsync(user, membership, body.GroupId, cancellationToken).ConfigureAwait(false) is not { } target)
            {
                return NotInGroup();
            }

            var place = await repository.CreateAsync(caller, content, target, cancellationToken).ConfigureAwait(false);
            if (place is null)
            {
                return TooMany("places");
            }
            return Results.Created($"/api/places/{place.Id}", ToDto(caller, place));
        }

        /// <summary>
        /// Replaces the content of a place and can move it to another group.
        /// </summary>
        internal static async Task<IResult> ChangeAsync(
            string placeId, [FromBody] PlaceInputDtoV1 body, ClaimsPrincipal user, IGroupMembership membership, IPlaceRepository repository,
            ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (body.Version is not { } version)
            {
                return BadRequest("The version is missing.");
            }
            if (PlaceInput.TryRead(body, out var content) is { } problem)
            {
                return BadRequest(problem);
            }
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            // The update checks both again. Checked here first, because after the group was deleted the newer version
            // explains more than "not a member".
            var current = await repository.FindAsync(caller, placeId, cancellationToken).ConfigureAwait(false);
            if (current is null)
            {
                return PlaceNotFound();
            }
            if (current.Version != version)
            {
                return Outdated(caller, current);
            }

            if (await EntryTarget.ReadAsync(user, membership, body.GroupId, cancellationToken).ConfigureAwait(false) is not { } target)
            {
                return NotInGroup();
            }

            var (change, place) = await repository.ChangeAsync(caller, placeId, version, content, target, cancellationToken).ConfigureAwait(false);
            return change switch
            {
                EntryChange.Done => Results.Ok(ToDto(caller, place!)),
                EntryChange.Outdated => Outdated(caller, place!),
                EntryChange.NotAllowed => Forbidden("Only the person who added this place or the admin can move it, and only the person who added it can make it personal."),
                _ => PlaceNotFound(),
            };
        }

        /// <summary>
        /// Marks a place as visited, on a day or without one, or as a place to go to, which has no date. The status counts
        /// for the whole group, so every member can set it.
        /// </summary>
        internal static async Task<IResult> SetStatusAsync(
            string placeId, [FromBody] PlaceStatusDtoV1 body, ClaimsPrincipal user, IGroupMembership membership, IPlaceRepository repository,
            TimeProvider timeProvider, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (PlaceInput.TryReadStatus(body, timeProvider.GetUtcNow().UtcDateTime, out var status, out var old) is { } problem)
            {
                return BadRequest(problem);
            }
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            var (change, current) = await repository.SetStatusAsync(caller, placeId, status, old, cancellationToken).ConfigureAwait(false);
            return change switch
            {
                EntryChange.Done => Results.NoContent(),
                EntryChange.Outdated => Results.Conflict(new PlaceConflictDtoV1 { Message = "Somebody else has changed the status in the meantime.", Current = ToDto(caller, current!) }),
                _ => PlaceNotFound(),
            };
        }

        internal static async Task<IResult> DeleteAsync(
            string placeId, ClaimsPrincipal user, IGroupMembership membership, IPlaceRepository repository, ILoggerFactory loggerFactory, CancellationToken cancellationToken)
        {
            if (await EntryCaller.ReadAsync(user, membership, cancellationToken).ConfigureAwait(false) is not { } caller)
            {
                return TokenWithoutUserId(loggerFactory);
            }

            return await repository.DeleteAsync(caller, placeId, cancellationToken).ConfigureAwait(false) switch
            {
                EntryChange.Done => Results.NoContent(),
                EntryChange.NotAllowed => Forbidden("Only the person who added this place or the admin can delete it."),
                _ => PlaceNotFound(),
            };
        }

        private static PlaceDtoV1 ToDto(EntryCaller caller, PlaceDaoV1 place) => new()
        {
            Id = place.Id,
            Version = place.Version,
            Name = place.Name,
            City = place.City,
            Category = place.Category,
            MapsLink = place.MapsLink,
            Links = place.Links.Select(l => new PlaceLinkDtoV1 { Label = l.Label, Link = l.Link }).ToList(),
            Notes = place.Notes,
            Tags = place.Tags,
            Visited = place.Visited,
            VisitedOn = place.VisitedOn,
            GroupId = place.GroupId,
            GroupName = GroupNameOf(caller, place),
            IsMine = place.CreatorId == caller.UserId,
            MayDeleteAndMove = EntryAccess.MayDeleteAndMove(caller, place),
            CreatedAt = place.CreatedAt,
            UpdatedAt = place.UpdatedAt,
        };

        private static IResult PlaceNotFound() => Results.NotFound(new { message = "This place does not exist." });

        private static IResult Outdated(EntryCaller caller, PlaceDaoV1 current) =>
            Results.Conflict(new PlaceConflictDtoV1 { Message = "There is a newer version of this place.", Current = ToDto(caller, current) });
    }
}
