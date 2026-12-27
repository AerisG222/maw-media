using System.Text.Json;
using NodaTime;

namespace MawMedia.Models;

// managing who may see and do what: what /access answers with

public sealed record AccessUser(
    Guid Id,
    string Name,
    string Email,
    string? PictureUrl,
    Instant Created,
    Instant? DisabledAt,
    bool IsPrimaryAdmin,
    // whether the caller may change this one, by the rules in media.can_manage_user
    bool CanManage,
    // includes groups people own, which are not in AccessGroup
    IReadOnlyList<Guid> GroupIds,
    IReadOnlyList<Guid> RoleIds,
    IReadOnlyList<SignIn> SignIns,
    // who let them in, for one who came by an invitation
    Inviter? InvitedBy
);

public sealed record Inviter(
    Guid Id,
    string Name
);

public sealed record SignIn(
    string ExternalId,
    string Name,
    string Email,
    bool EmailVerified,
    string? PictureUrl,
    Instant Created,
    // false for one added since they had another, until they say that it is theirs
    bool IsConfirmed
);

// somebody who signed in and has not been let in.  EmailUserId is a user with the same
// address: a warning that the two need telling apart, not that they are one person
public sealed record PendingSignIn(
    string ExternalId,
    string Name,
    string Email,
    bool EmailVerified,
    string? PictureUrl,
    Instant Created,
    Instant? RejectedAt,
    Guid? EmailUserId
);

// one of the site's own.  IsAdmin is the group everything is shown to, which comes and
// goes with the admin role; the counts are what stops one being deleted
public sealed record AccessGroup(
    Guid Id,
    string Name,
    bool IsAdmin,
    long CategoryCount,
    long RestrictedMediaCount
);

public sealed record Role(
    Guid Id,
    string Name,
    string Description,
    bool IsSystem,
    IReadOnlyList<string> Permissions
);

public sealed record Permission(
    string Code,
    string Label,
    string Description
);

// SubjectId is null for a sign-in, and SubjectName when there is none to give.  what is
// in Detail depends on Action: see media.audit_event
public sealed record AuditEvent(
    Guid Id,
    Instant Created,
    Guid UserId,
    string UserName,
    string Action,
    string SubjectType,
    Guid? SubjectId,
    string? SubjectName,
    JsonElement Detail
);
