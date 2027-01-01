using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Routes.Extensions;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using static MawMedia.Routes.AccessAnswers;

namespace MawMedia.Routes;

// adding photos to a category, and approving what others add: see docs/content-management.md,
// section 4.10
public static class SubmissionRoutes
{
    public const int MAX_MEDIA = 1_000;
    public const int MAX_REASON_LENGTH = 500;

    public static RouteGroupBuilder MapSubmissionRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/", GetSubmissions)
            .WithName("submissions")
            .WithSummary("Photos Not Yet Approved")
            .WithDescription("Every photo waiting for you to approve it, and those you added that are waiting or were declined")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapGet("/unfiled", GetUnfiledMedia)
            .WithName("unfiled-media")
            .WithSummary("Photos in No Category")
            .WithDescription("Your own photos that are in no category, and not waiting for one")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        return group;
    }

    public static RouteGroupBuilder MapCategorySubmissionRoutes(this RouteGroupBuilder group)
    {
        // apart from the photos in the category, which everybody gets the same answer to:
        // nobody else is told that something is waiting
        group
            .MapGet("/{id:guid}/submissions", GetCategorySubmissions)
            .WithName("category-submissions")
            .WithSummary("Photos Not Yet Approved in a Category")
            .WithDescription("Whether you may add photos to it, and those not in it yet that you added or decide about")
            .RequireAuthorization(AuthorizationPolicies.MediaReader);

        group
            .MapPost("/{id:guid}/media", AddMedia)
            .WithName("category-add-media")
            .WithSummary("Add Photos to a Category")
            .WithDescription("Adds photos of yours. Unless you run the category, they wait to be approved")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        // POST for the reason MediaRoutes gives for clearing gps overrides
        group
            .MapPost("/{id:guid}/media/remove", RemoveMedia)
            .WithName("category-remove-media")
            .WithSummary("Take Photos Out of a Category")
            .WithDescription("Removes your own photos, approved or not, or any that are in a category you run. The photos are kept")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPost("/{id:guid}/media/move", MoveMedia)
            .WithName("category-move-media")
            .WithSummary("Move Photos to Another Category")
            .WithDescription("Moves your own photos from one category you run to another, with everything about them. An admin can move any")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPost("/{id:guid}/submissions/approve", Approve)
            .WithName("category-approve-media")
            .WithSummary("Approve Photos")
            .WithDescription("Puts photos others added into a category you run, for everybody who sees it or some of its groups")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPost("/{id:guid}/submissions/decline", Decline)
            .WithName("category-decline-media")
            .WithSummary("Decline Photos")
            .WithDescription("Turns down photos others added, who keep them and are told why if you say")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        return group;
    }

    static async Task<Ok<IReadOnlyList<Submission>>> GetSubmissions(
        ISubmissionRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetSubmissions(Caller(user), request.GetBaseUrl(), token));

    static async Task<Ok<IReadOnlyList<UnfiledMedia>>> GetUnfiledMedia(
        ISubmissionRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetUnfiledMedia(Caller(user), request.GetBaseUrl(), token));

    static async Task<Results<Ok<CategorySubmissions>, NotFound>> GetCategorySubmissions(
        ISubmissionRepository repo,
        ClaimsPrincipal user,
        HttpRequest request,
        [FromRoute] Guid id,
        CancellationToken token
    ) =>
        await repo.GetCategorySubmissions(Caller(user), request.GetBaseUrl(), id, token) is { } submissions
            ? TypedResults.Ok(submissions)
            : TypedResults.NotFound();

    static async Task<Results<NoContent, ProblemHttpResult>> AddMedia(
        ISubmissionRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] AddMediaRequest request,
        CancellationToken token
    )
    {
        if (Validate(request.MediaIds) is { } problem)
        {
            return problem;
        }

        var outcome = await repo.Add(Caller(user), id, request.MediaIds!, request.Wait, token);

        return outcome == AccessOutcome.InUse
            ? IsPlaceCover()
            : SubmissionAnswer(outcome);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> RemoveMedia(
        ISubmissionRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] RemoveMediaRequest request,
        CancellationToken token
    )
    {
        if (Validate(request.MediaIds) is { } problem)
        {
            return problem;
        }

        var outcome = await repo.Remove(Caller(user), id, request.MediaIds!, token);

        return outcome == AccessOutcome.InUse
            ? TypedResults.Problem(
                "Some of this media belongs to the site's library, and nobody could find it again.",
                statusCode: StatusCodes.Status409Conflict)
            : SubmissionAnswer(outcome);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> MoveMedia(
        ISubmissionRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] MoveMediaRequest request,
        CancellationToken token
    )
    {
        if (Validate(request.MediaIds) is { } problem)
        {
            return problem;
        }

        if (request.CategoryId == id)
        {
            return Invalid("Choose another category to move them to.");
        }

        var outcome = await repo.Move(Caller(user), id, request.MediaIds!, request.CategoryId, token);

        return outcome switch
        {
            AccessOutcome.InUse => IsPlaceCover(),
            AccessOutcome.UnknownGroup => TypedResults.Problem(
                "Some of this media is only for groups that the other category is not shared with. Share the category with those groups first, or change who sees the media.",
                statusCode: StatusCodes.Status409Conflict),
            _ => SubmissionAnswer(outcome)
        };
    }

    static async Task<Results<NoContent, ProblemHttpResult>> Approve(
        ISubmissionRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] ApproveMediaRequest request,
        CancellationToken token
    )
    {
        if (Validate(request.MediaIds) is { } problem)
        {
            return problem;
        }

        var outcome = await repo.Approve(Caller(user), id, request.MediaIds!, request.Groups, token);

        return outcome == AccessOutcome.InUse
            ? IsPlaceCover()
            : SubmissionAnswer(outcome);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> Decline(
        ISubmissionRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        [FromBody] DeclineMediaRequest request,
        CancellationToken token
    )
    {
        if (Validate(request.MediaIds) is { } problem)
        {
            return problem;
        }

        return request.Reason?.Length > MAX_REASON_LENGTH
            ? Invalid($"A reason may be at most {MAX_REASON_LENGTH} characters.")
            : SubmissionAnswer(await repo.Decline(Caller(user), id, request.MediaIds!, request.Reason, token));
    }

    static ProblemHttpResult? Validate(Guid[]? mediaIds) =>
        mediaIds switch
        {
            not { Length: > 0 } => Invalid("At least one photo or video is required."),
            { Length: > MAX_MEDIA } => Invalid($"At most {MAX_MEDIA} media items can be changed at once."),
            _ => null
        };

    static ProblemHttpResult IsPlaceCover() =>
        TypedResults.Problem(
            "Some of this media is the cover of a place, which shows everybody where it was taken, and this category hides that. Choose another cover first.",
            statusCode: StatusCodes.Status409Conflict);

    // nobody has the empty id, so somebody signed in and not let in yet is refused like a stranger
    static Guid Caller(ClaimsPrincipal user) => user.GetMediaUserId() ?? Guid.Empty;
}
