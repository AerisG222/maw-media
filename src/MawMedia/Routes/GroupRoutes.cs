using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawMedia.Routes;

// the groups a category can be shared with and a media restricted to, for the admin
// screen's picker.
//
// the one place their names are: every other route takes and answers with ids, since
// two people can each have a group of the same name.  admin only, which the database enforces, and under the
// write scope because nothing but restriction editing needs it.
public static class GroupRoutes
{
    public static RouteGroupBuilder MapGroupRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/", GetGroups)
            .WithName("groups")
            .WithSummary("Groups")
            .WithDescription("Every group a category can be shared with, or a media restricted to")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        return group;
    }

    static async Task<Results<Ok<IReadOnlyList<Group>>, NotFound, ForbidHttpResult>> GetGroups(
        IMediaRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    )
    {
        var userId = user.GetMediaUserId();

        if (userId == null)
        {
            return TypedResults.NotFound();
        }

        var groups = await repo.GetGroups(userId.Value, token);

        return groups == null
            ? TypedResults.Forbid()
            : TypedResults.Ok(groups);
    }
}
