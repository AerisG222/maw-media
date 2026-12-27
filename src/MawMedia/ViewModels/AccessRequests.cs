using MawMedia.Models;

namespace MawMedia.ViewModels;

// lists are always the whole of what somebody or something should have, not a change to
// it, so a call can be repeated

// named in the body rather than the path, as an auth0 id contains a |
public sealed record ApproveSignInRequest(
    string ExternalId,
    Guid[]? Groups,
    Guid[]? Roles
);

public sealed record AttachSignInRequest(
    string ExternalId,
    Guid UserId
);

public sealed record RejectSignInRequest(
    string ExternalId
);

public sealed record UserGroupsRequest(
    Guid[]? Groups
);

public sealed record UserRolesRequest(
    Guid[]? Roles
);

public sealed record GroupRequest(
    string Name
);

public sealed record ShareDecisionRequest(
    bool Approve
);

public sealed record RoleRequest(
    string Name,
    string? Description,
    string[]? Permissions
);

public sealed record CreateUserRequest(
    string Name,
    string Email,
    Guid[]? Groups,
    Guid[]? Roles
);

public sealed record SignInRequest(
    string ExternalId
);

// the id token from having just signed in again
public sealed record StartSignInRequest(
    string IdToken
);

// both optional.  with an email, only that address can accept it
public sealed record InvitationRequest(
    Guid? GroupId,
    string? Email
);

public sealed record InvitationTokenRequest(
    string Token
);

public sealed record SignInTokenRequest(
    string Token,
    SignInTokenKind Kind
);
