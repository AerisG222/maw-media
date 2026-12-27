using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using static MawMedia.Routes.AccessAnswers;

namespace MawMedia.Routes;

// links that let people in: see docs/content-management.md, section 4.3.
//
// the token is always in the body.  in an address it would be kept by logs and histories
public static class InvitationRoutes
{
    public static RouteGroupBuilder MapInvitationRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/", GetInvitations)
            .WithName("invitations")
            .WithSummary("Your Invitations")
            .WithDescription("The invitations you have sent, and what became of each")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapPost("/", CreateInvitation)
            .WithName("invitation-create")
            .WithSummary("Invite Somebody")
            .WithDescription("Answers with a link's token that lets one person in within 7 days, into a group of yours if you name one. It is not shown again")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        group
            .MapDelete("/{id:guid}", RevokeInvitation)
            .WithName("invitation-revoke")
            .WithSummary("Revoke an Invitation")
            .WithDescription("Stops one that has not been accepted")
            .RequireAuthorization(AuthorizationPolicies.MediaWriter);

        // anonymous, as somebody should know who is asking before they sign in.  it says no
        // more than whoever sent the link chose to tell its holder, and a token can not be
        // guessed
        group
            .MapPost("/preview", PreviewInvitation)
            .WithName("invitation-preview")
            .WithSummary("Preview an Invitation")
            .WithDescription("Who it is from, and to what")
            .AllowAnonymous();

        // for whoever is being let in, so it can not ask for a user, nor for a scope
        group
            .MapPost("/accept", AcceptInvitation)
            .WithName("invitation-accept")
            .WithSummary("Accept an Invitation")
            .WithDescription("Lets in the account you are signed in with, or adds you to the group if you were in already")
            .RequireAuthorization(AuthorizationPolicies.User);

        return group;
    }

    static async Task<Results<Ok<IReadOnlyList<Invitation>>, ForbidHttpResult>> GetInvitations(
        IInvitationRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    ) =>
        user.GetMediaUserId() is { } userId
            ? TypedResults.Ok(await repo.GetInvitations(userId, token))
            : TypedResults.Forbid();

    static async Task<Results<Ok<InvitationLink>, ProblemHttpResult, ForbidHttpResult>> CreateInvitation(
        IInvitationRepository repo,
        ClaimsPrincipal user,
        [FromBody] InvitationRequest request,
        CancellationToken token
    )
    {
        if (user.GetMediaUserId() is not { } userId)
        {
            return TypedResults.Forbid();
        }

        if (!string.IsNullOrWhiteSpace(request.Email) && AccessRoutes.ValidateEmail(request.Email) != null)
        {
            return Invalid("This is not an email address.");
        }

        var (link, outcome) = await repo.Create(userId, request.GroupId, request.Email, token);

        return link == null
            ? RefuseInvitation(outcome)
            : TypedResults.Ok(link);
    }

    static async Task<Results<NoContent, ProblemHttpResult, ForbidHttpResult>> RevokeInvitation(
        IInvitationRepository repo,
        ClaimsPrincipal user,
        [FromRoute] Guid id,
        CancellationToken token
    )
    {
        if (user.GetMediaUserId() is not { } userId)
        {
            return TypedResults.Forbid();
        }

        var outcome = await repo.Revoke(userId, id, token);

        return outcome == AccessOutcome.Applied
            ? TypedResults.NoContent()
            : RefuseInvitation(outcome);
    }

    static async Task<Results<Ok<InvitationPreview>, ProblemHttpResult>> PreviewInvitation(
        IInvitationRepository repo,
        [FromBody] InvitationTokenRequest request,
        CancellationToken token
    ) =>
        !string.IsNullOrEmpty(request.Token) && await repo.Preview(request.Token, token) is { } preview
            ? TypedResults.Ok(preview)
            : RefuseInvitation(AccessOutcome.InvalidToken);

    static async Task<Results<NoContent, ProblemHttpResult>> AcceptInvitation(
        IInvitationRepository repo,
        ClaimsPrincipal user,
        [FromBody] InvitationTokenRequest request,
        CancellationToken token
    )
    {
        var outcome = string.IsNullOrEmpty(request.Token)
            ? AccessOutcome.InvalidToken
            : await repo.Accept(AuthRoutes.GetExternalId(user), request.Token, token);

        return outcome == AccessOutcome.Applied
            ? TypedResults.NoContent()
            : RefuseInvitation(outcome);
    }
}
