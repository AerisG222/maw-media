using MawMedia.Services.Abstractions;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawMedia.Routes;

// how the routes that manage access answer
static class AccessAnswers
{
    public static Results<NoContent, ProblemHttpResult> Answer(AccessOutcome outcome) =>
        outcome == AccessOutcome.Applied
            ? TypedResults.NoContent()
            : Refuse(outcome);

    public static ProblemHttpResult Invalid(string detail) =>
        TypedResults.Problem(detail, statusCode: StatusCodes.Status400BadRequest);

    // the same outcomes, as told to somebody running their own groups and categories
    public static Results<NoContent, ProblemHttpResult> SharingAnswer(AccessOutcome outcome) =>
        outcome == AccessOutcome.Applied
            ? TypedResults.NoContent()
            : RefuseSharing(outcome);

    public static ProblemHttpResult RefuseSharing(AccessOutcome outcome)
    {
        var (status, detail) = outcome switch
        {
            AccessOutcome.NotAllowed => (StatusCodes.Status403Forbidden, "You need a category of your own before you can do this."),
            AccessOutcome.NotFound => (StatusCodes.Status404NotFound, "This no longer exists, or is not yours to change."),
            AccessOutcome.Self => (StatusCodes.Status400BadRequest, "It is theirs, so they can always see it."),
            AccessOutcome.UnknownGroup => (StatusCodes.Status400BadRequest, "Sharing with this group does not need to be asked for, or is not possible."),
            AccessOutcome.DuplicateName => (StatusCodes.Status409Conflict, "You already have a group with that name."),
            AccessOutcome.InUse => (StatusCodes.Status409Conflict, "Some media is restricted to this group, and would no longer be. Change that first."),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
        };

        return TypedResults.Problem(detail, statusCode: status);
    }

    // told to whoever sends an invitation, or opens one
    public static ProblemHttpResult RefuseInvitation(AccessOutcome outcome)
    {
        var (status, detail) = outcome switch
        {
            AccessOutcome.NotAllowed => (StatusCodes.Status403Forbidden, "You need a category of your own before you can invite people."),
            AccessOutcome.NotFound => (StatusCodes.Status404NotFound, "This no longer exists, or is not yours."),
            AccessOutcome.Self => (StatusCodes.Status400BadRequest, "This is your own invitation. Send it to the person you want to invite."),
            AccessOutcome.EmailInUse => (StatusCodes.Status409Conflict, "Somebody here already has this email address. If that is you, sign in the way you did before, and open the invitation again."),
            AccessOutcome.UserDisabled or AccessOutcome.SignInTaken => (StatusCodes.Status403Forbidden, "This account can not be let in."),
            AccessOutcome.InvalidToken => (StatusCodes.Status410Gone, "This invitation has already been used, or no longer works. Please ask for a new one."),
            AccessOutcome.InvitationForSomebodyElse => (StatusCodes.Status403Forbidden, "This invitation is for another email address. Sign in with the account it was sent to."),
            AccessOutcome.TooManyInvitations => (StatusCodes.Status409Conflict, "You have too many invitations waiting. Revoke some of those first."),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
        };

        return TypedResults.Problem(detail, statusCode: status);
    }

    // told to somebody who wants to keep access to what a view only link shows
    public static ProblemHttpResult RefuseJoining(AccessOutcome outcome)
    {
        var (status, detail) = outcome switch
        {
            AccessOutcome.InvalidToken => (StatusCodes.Status410Gone, "This link has been turned off, or no longer lets people keep access. Ask whoever sent it to you."),
            AccessOutcome.EmailInUse => (StatusCodes.Status409Conflict, "Somebody here already has this email address. If that is you, sign in the way you did before, and try again."),
            AccessOutcome.UserDisabled or AccessOutcome.SignInTaken or AccessOutcome.RemovedBefore => (StatusCodes.Status403Forbidden, "This account can not be given access. Ask whoever sent you the link."),
            AccessOutcome.NotFound => (StatusCodes.Status404NotFound, "This account is not known here yet. Sign in again."),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
        };

        return TypedResults.Problem(detail, statusCode: status);
    }

    // told to whoever makes a view only link, or changes one
    public static Results<NoContent, ProblemHttpResult> LinkAnswer(AccessOutcome outcome) =>
        outcome == AccessOutcome.Applied
            ? TypedResults.NoContent()
            : RefuseLink(outcome);

    public static ProblemHttpResult RefuseLink(AccessOutcome outcome)
    {
        var (status, detail) = outcome switch
        {
            AccessOutcome.NotAllowed => (StatusCodes.Status403Forbidden, "Only the category's owner or an admin can let people join by a link, or remove those who did."),
            AccessOutcome.NotFound => (StatusCodes.Status404NotFound, "This no longer exists, has been turned off, or is not yours to share."),
            AccessOutcome.EndsInThePast => (StatusCodes.Status400BadRequest, "The end has to be in the future."),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
        };

        return TypedResults.Problem(detail, statusCode: status);
    }

    // told to whoever adds photos to a category, or decides about them
    public static Results<NoContent, ProblemHttpResult> SubmissionAnswer(AccessOutcome outcome)
    {
        if (outcome == AccessOutcome.Applied)
        {
            return TypedResults.NoContent();
        }

        var (status, detail) = outcome switch
        {
            AccessOutcome.NotAllowed => (StatusCodes.Status403Forbidden, "You can not add media to this category."),
            AccessOutcome.NotFound => (StatusCodes.Status404NotFound, "Some of this no longer exists, has been dealt with already, or is not yours to change."),
            AccessOutcome.Protected => (StatusCodes.Status409Conflict, "Some of this media is the cover of a place, which everybody sees, so you can not choose which groups see it."),
            AccessOutcome.UnknownGroup => (StatusCodes.Status400BadRequest, "Choose from the groups this category is shared with."),
            AccessOutcome.DeclinedBefore => (StatusCodes.Status409Conflict, "Some of this media was declined for this category before. Whoever runs it can still approve it."),
            AccessOutcome.TooManySubmissions => (StatusCodes.Status409Conflict, "You have too much media waiting for approval. Wait until some of it has been looked at."),
            AccessOutcome.InAnotherCategory => (StatusCodes.Status409Conflict, "Some of this media is in another category, or waiting for one. A photo or video can only be in one."),
            AccessOutcome.CopyIsThere => (StatusCodes.Status409Conflict, "That category has a copy of some of this media already, or had one that was removed from it."),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
        };

        return TypedResults.Problem(detail, statusCode: status);
    }

    // told to whoever sends files to a category
    public static ProblemHttpResult RefuseUpload(AccessOutcome outcome)
    {
        var (status, detail) = outcome switch
        {
            AccessOutcome.NotAllowed => (StatusCodes.Status403Forbidden, "You can not upload to this category."),
            AccessOutcome.NotFound => (StatusCodes.Status404NotFound, "This no longer exists, or is not yours."),
            AccessOutcome.TooManySubmissions => (StatusCodes.Status409Conflict, "You have too much media waiting for approval. Try again once some of it has been looked at."),
            AccessOutcome.OverAllowance => (StatusCodes.Status409Conflict, "This is more than you may upload. Ask an admin for more room."),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
        };

        return TypedResults.Problem(detail, statusCode: status);
    }

    // the detail is written to be shown to whoever tried
    public static ProblemHttpResult Refuse(AccessOutcome outcome)
    {
        var (status, detail) = outcome switch
        {
            AccessOutcome.NotAllowed => (StatusCodes.Status403Forbidden, "Only an admin can do this."),
            AccessOutcome.NotFound => (StatusCodes.Status404NotFound, "This no longer exists, or somebody else has already dealt with it."),
            AccessOutcome.Self => (StatusCodes.Status403Forbidden, "You can not change your own access."),
            AccessOutcome.Protected => (StatusCodes.Status403Forbidden, "This is protected, and you can not change it."),
            AccessOutcome.UnknownGroup => (StatusCodes.Status400BadRequest, "One of the groups does not exist, or does not belong to the site."),
            AccessOutcome.UnknownRole => (StatusCodes.Status400BadRequest, "One of the roles does not exist."),
            AccessOutcome.UnknownPermission => (StatusCodes.Status400BadRequest, "One of the permissions does not exist."),
            AccessOutcome.BeyondYourOwn => (StatusCodes.Status403Forbidden, "You can not give somebody a role that allows more than you may do yourself."),
            AccessOutcome.DuplicateName => (StatusCodes.Status409Conflict, "That name is already taken."),
            AccessOutcome.InUse => (StatusCodes.Status409Conflict, "This is still in use."),
            AccessOutcome.EmailInUse => (StatusCodes.Status409Conflict, "Somebody already has this email address. If it is really them, attach the sign-in to them instead."),
            AccessOutcome.UserDisabled => (StatusCodes.Status409Conflict, "This user is disabled."),
            AccessOutcome.MayNotOwn => (StatusCodes.Status409Conflict, "This user can not create categories, so can not be given one. Give them a role that allows it first."),
            AccessOutcome.AdminGroupFollowsRole => (StatusCodes.Status400BadRequest, "The admin group comes with the admin role. Give or take the role instead."),
            AccessOutcome.InvalidToken => (StatusCodes.Status410Gone, "This has already been used, or is too old. Please ask for a new one."),
            AccessOutcome.SignInTaken => (StatusCodes.Status409Conflict, "This account can not be added. It already belongs to somebody here, or has been turned away."),
            AccessOutcome.LastSignIn => (StatusCodes.Status409Conflict, "This is the only way you can sign in, so it can not be removed."),
            AccessOutcome.SignInUnconfirmed => (StatusCodes.Status403Forbidden, "This way of signing in was added recently. Sign in the way you did before, and confirm it there first."),
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null)
        };

        return TypedResults.Problem(detail, statusCode: status);
    }
}
