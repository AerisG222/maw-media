using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using static MawMedia.Routes.AccessAnswers;

namespace MawMedia.Routes;

// what the sharing screen of a category needs beyond choosing its groups, which is
// PUT /categories/{id}/groups.  see docs/content-management.md, section 4.4
public static class CategorySharingRoutes
{
    public static RouteGroupBuilder MapCategorySharingRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/{id:guid}/sharing", GetSharing)
            .WithName("category-sharing")
            .WithSummary("Category Sharing")
            .WithDescription("Who a category is shared with, and the groups it could be")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPut("/{id:guid}/people/{userId:guid}", AddPerson)
            .WithName("category-add-person")
            .WithSummary("Share With a Person")
            .WithDescription("Shares a category of yours with somebody you know")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapDelete("/{id:guid}/people/{userId:guid}", RemovePerson)
            .WithName("category-remove-person")
            .WithSummary("Stop Sharing With a Person")
            .WithDescription("Leaves what they see through a group as it is")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapGet("/owners", GetOwners)
            .WithName("category-owners")
            .WithSummary("Possible Owners")
            .WithDescription("Who a category can be given to, which is whoever can create one.  For admins, and empty for anybody else")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPut("/{id:guid}/owner", SetOwner)
            .WithName("category-owner")
            .WithSummary("Change Owner")
            .WithDescription("Gives a category, and the photos its owner put in it, to somebody else or to the library.  For admins")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPut("/{id:guid}/hide-locations", SetHideLocations)
            .WithName("category-hide-locations")
            .WithSummary("Hide Locations")
            .WithDescription("Says whether those a category is shared with can see where its photos were taken")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPut("/{id:guid}/groups/{groupId:guid}/can-contribute", SetCanContribute)
            .WithName("category-can-contribute")
            .WithSummary("Let a Group Add Photos")
            .WithDescription("Says whether the people in a group may add photos to a category of yours, which you then approve")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPut("/{id:guid}/share-requests/{groupId:guid}", RequestShare)
            .WithName("category-request-share")
            .WithSummary("Ask to Share")
            .WithDescription("Asks an admin to let a site group see a category of yours")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapDelete("/{id:guid}/share-requests/{groupId:guid}", CancelRequest)
            .WithName("category-cancel-share-request")
            .WithSummary("Stop Asking to Share")
            .WithDescription("Takes back a request nobody has decided yet")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        return group;
    }

    static async Task<Results<Ok<CategorySharing>, NotFound>> GetSharing(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    ) =>
        await repo.GetCategorySharing(Caller(user), id, token) is { } sharing
            ? TypedResults.Ok(sharing)
            : TypedResults.NotFound();

    static async Task<Results<NoContent, ProblemHttpResult>> AddPerson(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromRoute] Guid userId,
        CancellationToken token
    ) => SharingAnswer(await repo.SetCategoryPerson(Caller(user), id, userId, true, token));

    static async Task<Results<NoContent, ProblemHttpResult>> RemovePerson(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromRoute] Guid userId,
        CancellationToken token
    ) => SharingAnswer(await repo.SetCategoryPerson(Caller(user), id, userId, false, token));

    static async Task<Ok<IReadOnlyList<SharedPerson>>> GetOwners(
        ISharingRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetCategoryOwners(Caller(user), token));

    static async Task<Results<NoContent, ProblemHttpResult>> SetOwner(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] CategoryOwnerRequest request,
        CancellationToken token
    )
    {
        var outcome = await repo.SetCategoryOwner(Caller(user), id, request.OwnerId, token);

        return outcome == AccessOutcome.InUse
            ? TypedResults.Problem(
                "Some of this media is the cover of a place, and only the library's can be. Choose another cover first.",
                statusCode: StatusCodes.Status409Conflict)
            : Answer(outcome);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> SetHideLocations(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] HideLocationsRequest request,
        CancellationToken token
    )
    {
        var outcome = await repo.SetHideLocations(Caller(user), id, request.Hide, token);

        return outcome == AccessOutcome.InUse
            ? TypedResults.Problem(
                "Some of this media is the cover of a place, which shows everybody where it was taken. Choose another cover first.",
                statusCode: StatusCodes.Status409Conflict)
            : SharingAnswer(outcome);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> SetCanContribute(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromRoute] Guid groupId,
        [FromBody] CanContributeRequest request,
        CancellationToken token
    )
    {
        var outcome = await repo.SetCanContribute(Caller(user), id, groupId, request.CanContribute, token);

        return outcome == AccessOutcome.UnknownGroup
            ? Invalid("Share the category with this group first.")
            : SharingAnswer(outcome);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> RequestShare(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromRoute] Guid groupId,
        CancellationToken token
    ) => SharingAnswer(await repo.RequestShare(Caller(user), id, groupId, token));

    static async Task<Results<NoContent, ProblemHttpResult>> CancelRequest(
        ISharingRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromRoute] Guid groupId,
        CancellationToken token
    ) => SharingAnswer(await repo.CancelShareRequest(Caller(user), id, groupId, token));

    // nobody has the empty id, so somebody signed in and not let in yet is refused like a stranger
    static Guid Caller(ClaimsPrincipal user) => user.GetMediaUserId() ?? Guid.Empty;
}
