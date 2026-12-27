using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using static MawMedia.Routes.AccessAnswers;

namespace MawMedia.Routes;

// groups, for whoever shares things: those to pick from for the library, and the ones people
// make for themselves.
//
// every other route takes and answers with ids, since two people can each have a group of
// the same name.  under the write scope because nothing but sharing needs it, and what
// somebody may do is decided in the database.  managing the site's own groups is AccessRoutes.
//
// see docs/content-management.md, section 4.3
public static class GroupRoutes
{
    public const int MAX_NAME_LENGTH = 100;

    public static RouteGroupBuilder MapGroupRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/", GetGroups)
            .WithName("groups")
            .WithSummary("Groups")
            .WithDescription("Every group you can share a library category with, or restrict its media to. Needs category:share")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapGet("/mine", GetOwnGroups)
            .WithName("groups-mine")
            .WithSummary("Your Groups")
            .WithDescription("The groups you own, and those you are in")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapGet("/people", GetPeople)
            .WithName("groups-people")
            .WithSummary("People You Know")
            .WithDescription("Who you may add to a group, or share a category with")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPost("/", CreateGroup)
            .WithName("group-create")
            .WithSummary("Create Group")
            .WithDescription("Makes a group that belongs to you, with nobody in it")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPut("/{id:guid}", UpdateGroup)
            .WithName("group-update")
            .WithSummary("Rename Group")
            .WithDescription("Renames a group of yours")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapDelete("/{id:guid}", DeleteGroup)
            .WithName("group-delete")
            .WithSummary("Delete Group")
            .WithDescription("Deletes a group of yours, and what it let people see")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapGet("/{id:guid}/members", GetMembers)
            .WithName("group-members")
            .WithSummary("Group Members")
            .WithDescription("Who is in a group of yours")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPut("/{id:guid}/members/{userId:guid}", AddMember)
            .WithName("group-add-member")
            .WithSummary("Add Group Member")
            .WithDescription("Puts somebody you know in a group of yours")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        // reading is enough to leave a group somebody else put you in
        group
            .MapDelete("/{id:guid}/members/{userId:guid}", RemoveMember)
            .WithName("group-remove-member")
            .WithSummary("Remove Group Member")
            .WithDescription("Takes somebody out of a group of yours, or yourself out of anybody's")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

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

    static async Task<Results<Ok<IReadOnlyList<OwnGroup>>, ForbidHttpResult>> GetOwnGroups(
        ISharingRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    ) =>
        user.GetMediaUserId() is { } userId
            ? TypedResults.Ok(await repo.GetGroups(userId, token))
            : TypedResults.Forbid();

    static async Task<Results<Ok<IReadOnlyList<KnownPerson>>, ForbidHttpResult>> GetPeople(
        ISharingRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    ) =>
        user.GetMediaUserId() is { } userId
            ? TypedResults.Ok(await repo.GetPeople(userId, token))
            : TypedResults.Forbid();

    static async Task<Results<Ok<Guid>, ProblemHttpResult, ForbidHttpResult>> CreateGroup(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromBody] GroupRequest request,
        CancellationToken token
    )
    {
        if (user.GetMediaUserId() is not { } userId)
        {
            return TypedResults.Forbid();
        }

        if (ValidateName(request.Name) is { } problem)
        {
            return Invalid(problem);
        }

        var (id, outcome) = await repo.CreateGroup(userId, request.Name, token);

        return outcome == AccessOutcome.Applied
            ? TypedResults.Ok(id)
            : RefuseSharing(outcome);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> UpdateGroup(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] GroupRequest request,
        CancellationToken token
    ) =>
        ValidateName(request.Name) is { } problem
            ? Invalid(problem)
            : SharingAnswer(await repo.UpdateGroup(Caller(user), id, request.Name, token));

    static async Task<Results<NoContent, ProblemHttpResult>> DeleteGroup(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    ) => SharingAnswer(await repo.DeleteGroup(Caller(user), id, token));

    static async Task<Results<Ok<IReadOnlyList<GroupMember>>, ForbidHttpResult>> GetMembers(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    ) =>
        user.GetMediaUserId() is { } userId
            ? TypedResults.Ok(await repo.GetMembers(userId, id, token))
            : TypedResults.Forbid();

    static async Task<Results<NoContent, ProblemHttpResult>> AddMember(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromRoute] Guid userId,
        CancellationToken token
    ) => SharingAnswer(await repo.AddMember(Caller(user), id, userId, token));

    static async Task<Results<NoContent, ProblemHttpResult>> RemoveMember(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromRoute] Guid userId,
        CancellationToken token
    ) => SharingAnswer(await repo.RemoveMember(Caller(user), id, userId, token));

    // nobody has the empty id, so somebody signed in and not let in yet is refused like a stranger
    static Guid Caller(ClaimsPrincipal user) => user.GetMediaUserId() ?? Guid.Empty;

    static string? ValidateName(string? name) =>
        name switch
        {
            _ when string.IsNullOrWhiteSpace(name) => "A group needs a name.",
            { Length: > MAX_NAME_LENGTH } => $"A group name may be at most {MAX_NAME_LENGTH} characters; received {name.Length}.",
            _ => null
        };
}
