using NodaTime;

namespace MawMedia.Models;

// one somebody has sent.  State is waiting, accepted, revoked or expired
public sealed record Invitation(
    Guid Id,
    Guid? GroupId,
    string? GroupName,
    string? Email,
    Instant Created,
    Instant Expires,
    string State,
    Instant? AcceptedAt,
    Guid? AcceptedBy,
    string? AcceptedByName
);

// for the web app to make an address of.  the token is given this once, and not kept
public sealed record InvitationLink(
    Guid Id,
    string Token,
    Instant Expires
);

// what whoever opened one is told before accepting it
public sealed record InvitationPreview(
    string InvitedBy,
    string? GroupName,

    // false when there would be nothing to see yet
    bool HasPhotos,

    // it only works for one email address.  which is not said, as this may not be them
    bool IsForOneAddress
);
