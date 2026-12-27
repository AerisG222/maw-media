using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.ViewModels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using static MawMedia.Routes.AccessAnswers;

namespace MawMedia.Routes;

// running the site: letting people in, and what each may see and do.
//
// every route takes the user:manage permission, and changing groups or roles themselves
// takes an admin.  who may change whom is decided in the database, by
// media.can_manage_user - see docs/content-management.md, section 3.6
public static class AccessRoutes
{
    public const int MAX_NAME_LENGTH = 100;
    public const int MAX_DESCRIPTION_LENGTH = 500;

    // the longest there can be
    const int MAX_EMAIL_LENGTH = 254;

    const int AUDIT_LIMIT = 50;

    public static RouteGroupBuilder MapAccessRoutes(this RouteGroupBuilder group)
    {
        group
            .MapGet("/users", GetUsers)
            .WithName("access-users")
            .WithSummary("Users")
            .WithDescription("Everybody who has been let in, disabled or not, with their groups, roles and sign-ins")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPost("/users", CreateUser)
            .WithName("access-user-create")
            .WithSummary("Create User")
            .WithDescription("Sets up somebody who has not signed in yet, with groups and roles. They get in with a sign-in link")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPost("/users/{id:guid}/sign-in-link", CreateSignInLink)
            .WithName("access-user-sign-in-link")
            .WithSummary("Create Sign-in Link")
            .WithDescription("Makes a link that adds a sign-in to a user, once. It is shown only this time, and ends the one before")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPost("/users/{id:guid}/sign-ins/remove", RemoveSignIn)
            .WithName("access-user-remove-sign-in")
            .WithSummary("Remove Sign-in")
            .WithDescription("Takes away one of the ways a user can sign in")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPut("/users/{id:guid}/groups", SetUserGroups)
            .WithName("access-user-set-groups")
            .WithSummary("Set User Groups")
            .WithDescription("Replaces the site groups a user is in")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPut("/users/{id:guid}/roles", SetUserRoles)
            .WithName("access-user-set-roles")
            .WithSummary("Set User Roles")
            .WithDescription("Replaces the roles a user holds. The admin role brings the admin group with it")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPost("/users/{id:guid}/disable", DisableUser)
            .WithName("access-user-disable")
            .WithSummary("Disable User")
            .WithDescription("Shuts a user out, from their next request")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPost("/users/{id:guid}/enable", EnableUser)
            .WithName("access-user-enable")
            .WithSummary("Enable User")
            .WithDescription("Lets a disabled user back in, as they were")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapGet("/pending", GetPending)
            .WithName("access-pending")
            .WithSummary("Pending Sign-ins")
            .WithDescription("People who signed in and have not been let in, and those turned away")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPost("/pending/approve", ApproveSignIn)
            .WithName("access-pending-approve")
            .WithSummary("Approve Sign-in")
            .WithDescription("Makes a new user for a sign-in, with groups and roles")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPost("/pending/attach", AttachSignIn)
            .WithName("access-pending-attach")
            .WithSummary("Attach Sign-in")
            .WithDescription("Gives a sign-in to a user who already exists, who can then be signed in as with it")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPost("/pending/reject", RejectSignIn)
            .WithName("access-pending-reject")
            .WithSummary("Reject Sign-in")
            .WithDescription("Turns a sign-in away. It can still be approved later")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapGet("/groups", GetGroups)
            .WithName("access-groups")
            .WithSummary("Site Groups")
            .WithDescription("The groups that belong to the site, and how much is shared with each")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPost("/groups", CreateGroup)
            .WithName("access-group-create")
            .WithSummary("Create Site Group")
            .WithDescription("Makes a group with nobody in it")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPut("/groups/{id:guid}", UpdateGroup)
            .WithName("access-group-update")
            .WithSummary("Rename Site Group")
            .WithDescription("Renames a group")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapDelete("/groups/{id:guid}", DeleteGroup)
            .WithName("access-group-delete")
            .WithSummary("Delete Site Group")
            .WithDescription("Deletes a group nothing is shared with or restricted to")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapGet("/share-requests", GetShareRequests)
            .WithName("access-share-requests")
            .WithSummary("Share Requests")
            .WithDescription("Categories people have asked to share with a site group. Empty for anybody but an admin")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPut("/share-requests/{categoryId:guid}/{groupId:guid}", DecideShareRequest)
            .WithName("access-share-request-decide")
            .WithSummary("Decide Share Request")
            .WithDescription("Shares the category with the group, or turns the request down")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapGet("/roles", GetRoles)
            .WithName("access-roles")
            .WithSummary("Roles")
            .WithDescription("Every role and what it allows")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPost("/roles", CreateRole)
            .WithName("access-role-create")
            .WithSummary("Create Role")
            .WithDescription("Makes a role from a set of permissions")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapPut("/roles/{id:guid}", UpdateRole)
            .WithName("access-role-update")
            .WithSummary("Update Role")
            .WithDescription("Renames a role and replaces what it allows")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapDelete("/roles/{id:guid}", DeleteRole)
            .WithName("access-role-delete")
            .WithSummary("Delete Role")
            .WithDescription("Deletes a role nobody holds")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapGet("/permissions", GetPermissions)
            .WithName("access-permissions")
            .WithSummary("Permissions")
            .WithDescription("What a role can be made of")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        group
            .MapGet("/audit", GetAudit)
            .WithName("access-audit")
            .WithSummary("Audit")
            .WithDescription("Who changed what, latest first. Pass subject=<id> for one user, group, role, category or photo")
            .RequireAuthorization(AuthorizationPolicies.UserManager);

        return group;
    }

    static async Task<Ok<IReadOnlyList<AccessUser>>> GetUsers(
        ClaimsPrincipal user,
        IAccessRepository repo,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetUsers(GetUserId(user), token));

    static async Task<Results<Ok<Guid>, ProblemHttpResult>> CreateUser(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromBody] CreateUserRequest request,
        CancellationToken token
    )
    {
        if ((Validate(request.Name) ?? ValidateEmail(request.Email)) is { } problem)
        {
            return Invalid(problem);
        }

        var (id, outcome) = await repo.CreateUser(GetUserId(user), request.Name, request.Email, request.Groups ?? [], request.Roles ?? [], token);

        return outcome == AccessOutcome.Applied
            ? TypedResults.Ok(id)
            : Refuse(outcome);
    }

    static async Task<Results<Ok<SignInLink>, ProblemHttpResult>> CreateSignInLink(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromRoute] Guid id,
        CancellationToken token
    )
    {
        var (link, outcome) = await repo.CreateSignInLink(GetUserId(user), id, token);

        return link == null
            ? Refuse(outcome)
            : TypedResults.Ok(link);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> RemoveSignIn(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromRoute] Guid id,
        [FromBody] SignInRequest request,
        CancellationToken token
    ) => Answer(await repo.RemoveSignIn(GetUserId(user), id, request.ExternalId, token));

    static async Task<Results<NoContent, ProblemHttpResult>> SetUserGroups(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromRoute] Guid id,
        [FromBody] UserGroupsRequest request,
        CancellationToken token
    ) =>
        // left out is not the same as none: it would take everything they have
        request.Groups == null
            ? Invalid("The groups are needed, even if there are none.")
            : Answer(await repo.SetUserGroups(GetUserId(user), id, request.Groups, token));

    static async Task<Results<NoContent, ProblemHttpResult>> SetUserRoles(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromRoute] Guid id,
        [FromBody] UserRolesRequest request,
        CancellationToken token
    ) =>
        // left out is not the same as none: it would take everything they have
        request.Roles == null
            ? Invalid("The roles are needed, even if there are none.")
            : Answer(await repo.SetUserRoles(GetUserId(user), id, request.Roles, token));

    static async Task<Results<NoContent, ProblemHttpResult>> DisableUser(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromRoute] Guid id,
        CancellationToken token
    ) => Answer(await repo.SetUserDisabled(GetUserId(user), id, true, token));

    static async Task<Results<NoContent, ProblemHttpResult>> EnableUser(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromRoute] Guid id,
        CancellationToken token
    ) => Answer(await repo.SetUserDisabled(GetUserId(user), id, false, token));

    static async Task<Ok<IReadOnlyList<PendingSignIn>>> GetPending(
        ClaimsPrincipal user,
        IAccessRepository repo,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetPendingSignIns(GetUserId(user), token));

    static async Task<Results<Ok<Guid>, ProblemHttpResult>> ApproveSignIn(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromBody] ApproveSignInRequest request,
        CancellationToken token
    )
    {
        var (id, outcome) = await repo.ApproveSignIn(GetUserId(user), request.ExternalId, request.Groups ?? [], request.Roles ?? [], token);

        return outcome == AccessOutcome.Applied
            ? TypedResults.Ok(id)
            : Refuse(outcome);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> AttachSignIn(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromBody] AttachSignInRequest request,
        CancellationToken token
    ) => Answer(await repo.AttachSignIn(GetUserId(user), request.ExternalId, request.UserId, token));

    static async Task<Results<NoContent, ProblemHttpResult>> RejectSignIn(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromBody] RejectSignInRequest request,
        CancellationToken token
    ) => Answer(await repo.RejectSignIn(GetUserId(user), request.ExternalId, token));

    static async Task<Ok<IReadOnlyList<AccessGroup>>> GetGroups(
        ClaimsPrincipal user,
        IAccessRepository repo,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetGroups(GetUserId(user), token));

    static async Task<Results<Ok<Guid>, ProblemHttpResult>> CreateGroup(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromBody] GroupRequest request,
        CancellationToken token
    )
    {
        if (Validate(request.Name) is { } problem)
        {
            return Invalid(problem);
        }

        var (id, outcome) = await repo.CreateGroup(GetUserId(user), request.Name, token);

        return outcome == AccessOutcome.Applied
            ? TypedResults.Ok(id)
            : Refuse(outcome);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> UpdateGroup(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromRoute] Guid id,
        [FromBody] GroupRequest request,
        CancellationToken token
    ) =>
        Validate(request.Name) is { } problem
            ? Invalid(problem)
            : Answer(await repo.UpdateGroup(GetUserId(user), id, request.Name, token));

    static async Task<Results<NoContent, ProblemHttpResult>> DeleteGroup(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromRoute] Guid id,
        CancellationToken token
    ) => Answer(await repo.DeleteGroup(GetUserId(user), id, token));

    static async Task<Ok<IReadOnlyList<ShareRequest>>> GetShareRequests(
        ClaimsPrincipal user,
        ISharingRepository repo,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetShareRequests(GetUserId(user), token));

    static async Task<Results<NoContent, ProblemHttpResult>> DecideShareRequest(
        ClaimsPrincipal user,
        ISharingRepository repo,
        [FromRoute] Guid categoryId,
        [FromRoute] Guid groupId,
        [FromBody] ShareDecisionRequest request,
        CancellationToken token
    ) => Answer(await repo.DecideShareRequest(GetUserId(user), categoryId, groupId, request.Approve, token));

    static async Task<Ok<IReadOnlyList<Role>>> GetRoles(
        ClaimsPrincipal user,
        IAccessRepository repo,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetRoles(GetUserId(user), token));

    static async Task<Results<Ok<Guid>, ProblemHttpResult>> CreateRole(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromBody] RoleRequest request,
        CancellationToken token
    )
    {
        if (Validate(request.Name, request.Description) is { } problem)
        {
            return Invalid(problem);
        }

        var (id, outcome) = await repo.CreateRole(GetUserId(user), request.Name, request.Description ?? "", request.Permissions ?? [], token);

        return outcome == AccessOutcome.Applied
            ? TypedResults.Ok(id)
            : Refuse(outcome);
    }

    static async Task<Results<NoContent, ProblemHttpResult>> UpdateRole(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromRoute] Guid id,
        [FromBody] RoleRequest request,
        CancellationToken token
    ) =>
        Validate(request.Name, request.Description) is { } problem
            ? Invalid(problem)
            : Answer(await repo.UpdateRole(GetUserId(user), id, request.Name, request.Description ?? "", request.Permissions ?? [], token));

    static async Task<Results<NoContent, ProblemHttpResult>> DeleteRole(
        ClaimsPrincipal user,
        IAccessRepository repo,
        [FromRoute] Guid id,
        CancellationToken token
    ) => Answer(await repo.DeleteRole(GetUserId(user), id, token));

    static async Task<Ok<IReadOnlyList<Permission>>> GetPermissions(
        ClaimsPrincipal user,
        IAccessRepository repo,
        CancellationToken token
    ) => TypedResults.Ok(await repo.GetPermissions(GetUserId(user), token));

    static async Task<Results<Ok<SearchResult<AuditEvent>>, ProblemHttpResult>> GetAudit(
        ClaimsPrincipal user,
        IAccessRepository repo,
        CancellationToken token,
        [FromQuery] Guid? subject = null,
        [FromQuery] int o = 0
    ) =>
        o < 0
            ? Invalid("The offset can not be negative.")
            : TypedResults.Ok(await repo.GetAuditEvents(GetUserId(user), subject, o, AUDIT_LIMIT, token));

    // the policy lets nobody through without a permission, which only a user can have
    static Guid GetUserId(ClaimsPrincipal user) =>
        user.GetMediaUserId() ?? throw new InvalidOperationException("The caller holds a permission but is not a user.");

    // enough to catch a slip.  whether anybody has the address is not for this to know
    internal static string? ValidateEmail(string? email) =>
        email?.Trim() is { Length: > 2 and <= MAX_EMAIL_LENGTH } trimmed && trimmed.IndexOf('@') is > 0 and var at && at < trimmed.Length - 1 && !trimmed.Contains(' ')
            ? null
            : "An email address is needed.";

    static string? Validate(string? name, string? description = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "A name is needed.";
        }

        if (name.Length > MAX_NAME_LENGTH)
        {
            return $"A name may be at most {MAX_NAME_LENGTH} characters; received {name.Length}.";
        }

        return description?.Length > MAX_DESCRIPTION_LENGTH
            ? $"A description may be at most {MAX_DESCRIPTION_LENGTH} characters; received {description.Length}."
            : null;
    }
}
