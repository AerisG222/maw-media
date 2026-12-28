using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Extensions;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static MawMedia.Routes.AccessAnswers;

namespace MawMedia.Routes;

public static class AuthRoutes
{
    public static RouteGroupBuilder MapAuthRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/account-status", GetAccountState)
            .WithName("auth-account-status")
            .WithSummary("Account Status")
            .WithDescription("Identifies if user is activated, if they are an admin, and what else they may do")
            .RequireAuthorization(AuthorizationPolicies.User);

        group
            .MapPost("/asset-session", CreateAssetSession)
            .WithName("auth-create-asset-session")
            .WithSummary("Create Asset Session")
            .WithDescription("Sets the cookie a browser uses to load media files, which can not carry a bearer token")
            .RequireAuthorization(AuthorizationPolicies.User);

        // anonymous so a browser can still clear its cookie once its token is gone.
        // cors refuses the preflight from any other origin, and all it can do is
        // remove the caller's own cookie.
        group
            .MapDelete("/asset-session", DeleteAssetSession)
            .WithName("auth-delete-asset-session")
            .WithSummary("Delete Asset Session")
            .WithDescription("Clears the cookie set by creating an asset session")
            .AllowAnonymous();

        // somebody's own ways to sign in - docs/content-management.md, section 3.10.  the last
        // two are for whoever is being added, so they can not ask for a user
        group
            .MapGet("/sign-ins", GetSignIns)
            .WithName("auth-sign-ins")
            .WithSummary("Your Sign-ins")
            .WithDescription("The ways you can sign in, and whether each has been confirmed as yours")
            .RequireAuthorization(AuthorizationPolicies.User);

        group
            .MapPost("/sign-ins/start", StartAddingSignIn)
            .WithName("auth-sign-ins-start")
            .WithSummary("Start Adding a Sign-in")
            .WithDescription("Answers with a code that adds another sign-in to your account. Takes the id token of a sign-in from the last few minutes")
            .RequireAuthorization(AuthorizationPolicies.User);

        group
            .MapPost("/sign-ins/confirm", ConfirmSignIn)
            .WithName("auth-sign-ins-confirm")
            .WithSummary("Confirm a Sign-in")
            .WithDescription("Says that a sign-in added to your account is yours")
            .RequireAuthorization(AuthorizationPolicies.User);

        group
            .MapPost("/sign-ins/remove", RemoveSignIn)
            .WithName("auth-sign-ins-remove")
            .WithSummary("Remove a Sign-in")
            .WithDescription("Removes one of the ways you can sign in, but never the last")
            .RequireAuthorization(AuthorizationPolicies.User);

        group
            .MapPost("/sign-ins/preview", PreviewSignInToken)
            .WithName("auth-sign-ins-preview")
            .WithSummary("Preview a Sign-in Link or Code")
            .WithDescription("Whose account it would add a sign-in to")
            .RequireAuthorization(AuthorizationPolicies.User);

        group
            .MapPost("/sign-ins/complete", UseSignInToken)
            .WithName("auth-sign-ins-complete")
            .WithSummary("Use a Sign-in Link or Code")
            .WithDescription("Adds the account you are signed in with to the user it was made for")
            .RequireAuthorization(AuthorizationPolicies.User);

        return group;
    }

    static async Task<Results<Ok<UserStatus>, ForbidHttpResult>> GetAccountState(
        IAuthRepository repo,
        ClaimsPrincipal user,
        CancellationToken token
    )
    {
        return TypedResults.Ok(new UserStatus(
            user.GetUserStatus(),
            user.GetIsAdmin(),
            user.GetPermissions(),
            user.GetMediaUserId() is { } userId ? await repo.GetAccessChanged(userId, token) : null,
            user.GetMediaUserId()
        ));
    }

    static async Task<Ok<AssetSession>> CreateAssetSession(
        HttpContext ctx,
        ClaimsPrincipal user,
        IOptions<OAuthConfig> oauth
    )
    {
        var lifetime = await ctx.SignInToAssetSession(user, oauth.Value);

        return TypedResults.Ok(new AssetSession((int)lifetime.TotalSeconds));
    }

    static async Task<Ok<IReadOnlyList<OwnSignIn>>> GetSignIns(
        ClaimsPrincipal user,
        ISignInRepository repo,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetSignIns(GetExternalId(user), token));

    static async Task<Results<Ok<string>, ProblemHttpResult>> StartAddingSignIn(
        ClaimsPrincipal user,
        ISignInRepository repo,
        RecentSignIn recent,
        [FromBody] StartSignInRequest request,
        CancellationToken token
    )
    {
        if (!await recent.IsProvenBy(request.IdToken, user, token))
        {
            return TypedResults.Problem("Please sign in again first.", statusCode: StatusCodes.Status403Forbidden);
        }

        var (code, outcome) = await repo.CreateCode(GetExternalId(user), token);

        return code == null
            ? RefuseOwn(outcome)
            : TypedResults.Ok(code);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> ConfirmSignIn(
        ClaimsPrincipal user,
        ISignInRepository repo,
        [FromBody] SignInRequest request,
        CancellationToken token
    ) => AnswerOwn(await repo.Confirm(GetExternalId(user), request.ExternalId, token));

    static async Task<Results<NoContent, ProblemHttpResult>> RemoveSignIn(
        ClaimsPrincipal user,
        ISignInRepository repo,
        [FromBody] SignInRequest request,
        CancellationToken token
    ) => AnswerOwn(await repo.Remove(GetExternalId(user), request.ExternalId, token));

    static async Task<Results<Ok<string>, ProblemHttpResult>> PreviewSignInToken(
        ISignInRepository repo,
        [FromBody] SignInTokenRequest request,
        CancellationToken token
    ) =>
        !string.IsNullOrEmpty(request.Token) && await repo.GetUserName(request.Token, request.Kind, token) is { } name
            ? TypedResults.Ok(name)
            : Refuse(AccessOutcome.InvalidToken);

    static async Task<Results<NoContent, ProblemHttpResult>> UseSignInToken(
        ClaimsPrincipal user,
        ISignInRepository repo,
        [FromBody] SignInTokenRequest request,
        CancellationToken token
    ) =>
        string.IsNullOrEmpty(request.Token)
            ? Refuse(AccessOutcome.InvalidToken)
            : AnswerOwn(await repo.UseToken(GetExternalId(user), request.Token, request.Kind, token));

    static Results<NoContent, ProblemHttpResult> AnswerOwn(AccessOutcome outcome) =>
        outcome == AccessOutcome.Applied
            ? TypedResults.NoContent()
            : RefuseOwn(outcome);

    // about their own account, where the same answer means something else
    static ProblemHttpResult RefuseOwn(AccessOutcome outcome) =>
        outcome == AccessOutcome.NotAllowed
            ? TypedResults.Problem("This account has not been let in.", statusCode: StatusCodes.Status403Forbidden)
            : Refuse(outcome);

    // what the token itself says, which the provider signed.  the identity added from the
    // database does not have one
    internal static string GetExternalId(ClaimsPrincipal user) =>
        user.FindFirstValue("sub") ?? throw new InvalidOperationException("The caller's token does not say who they are.");

    static async Task DeleteAssetSession(HttpContext ctx)
    {
        await ctx.SignOutOfAssetSession();

        ctx.Response.StatusCode = StatusCodes.Status204NoContent;
    }
}
