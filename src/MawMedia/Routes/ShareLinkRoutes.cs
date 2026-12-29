using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using static MawMedia.Routes.AccessAnswers;

namespace MawMedia.Routes;

// making and reviewing view only links, for whoever may share the category.  see
// docs/content-management.md, section 4.9
public static class ShareLinkRoutes
{
    const int MaxLabelLength = 100;

    public static RouteGroupBuilder MapShareLinkRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/", GetLinks)
            .WithName("share-links")
            .WithSummary("View Only Links")
            .WithDescription("The links to the categories you may share, or to one of them")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPost("/", CreateLink)
            .WithName("share-link-create")
            .WithSummary("Make a View Only Link")
            .WithDescription("Lets anyone who has it look at a category, until it is turned off or reaches its end date")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPut("/{id:guid}", UpdateLink)
            .WithName("share-link-update")
            .WithSummary("Change a View Only Link")
            .WithDescription("Its label, and when it ends if at all.  The address stays the same")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapDelete("/{id:guid}", RevokeLink)
            .WithName("share-link-revoke")
            .WithSummary("Turn Off a View Only Link")
            .WithDescription("For good")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        return group;
    }

    static async Task<Ok<IReadOnlyList<ShareLink>>> GetLinks(
        IShareLinkRepository repo,
        ClaimsPrincipal user,
        HttpResponse response,
        [FromQuery] Guid? categoryId,
        CancellationToken token
    )
    {
        // the links are in it
        response.Headers.CacheControl = "no-store";

        return TypedResults.Ok(await repo.GetLinks(Caller(user), categoryId, token));
    }

    static async Task<Results<Ok<ShareLink>, ProblemHttpResult>> CreateLink(
        IShareLinkRepository repo,
        ClaimsPrincipal user,
        HttpResponse response,
        [FromBody] ShareLinkRequest request,
        CancellationToken token
    )
    {
        if (request.Label?.Length > MaxLabelLength)
        {
            return LabelTooLong();
        }

        var (link, outcome) = await repo.Create(Caller(user), request.CategoryId, request.Label, request.Expires, token);

        if (link == null)
        {
            return RefuseLink(outcome);
        }

        response.Headers.CacheControl = "no-store";

        return TypedResults.Ok(link);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> UpdateLink(
        IShareLinkRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] ShareLinkUpdateRequest request,
        CancellationToken token
    ) =>
        request.Label?.Length > MaxLabelLength
            ? LabelTooLong()
            : LinkAnswer(await repo.Update(Caller(user), id, request.Label, request.Expires, token));

    static async Task<Results<NoContent, ProblemHttpResult>> RevokeLink(
        IShareLinkRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    ) => LinkAnswer(await repo.Revoke(Caller(user), id, token));

    static ProblemHttpResult LabelTooLong() => Invalid($"The label can be at most {MaxLabelLength} characters.");

    // nobody has the empty id, so somebody signed in and not let in yet is refused like a stranger
    static Guid Caller(ClaimsPrincipal user) => user.GetMediaUserId() ?? Guid.Empty;
}
