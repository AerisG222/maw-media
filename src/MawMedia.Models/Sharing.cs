using NodaTime;

namespace MawMedia.Models;

// a group the caller owns or is in.  the counts are null in one that is not theirs: members
// are told whose it is, and not who else is in it
public sealed record OwnGroup(
    Guid Id,
    string Name,
    Guid? OwnerId,
    string? OwnerName,
    long? MemberCount,
    long? CategoryCount,
    long? RestrictedMediaCount
);

public sealed record GroupMember(
    Guid Id,
    string? Name,
    string? Email,
    bool EmailVerified,
    Instant Added
);

// somebody the caller may add to a group or share with.  GroupIds are the caller's own
// groups that they are in
public sealed record KnownPerson(
    Guid Id,
    string? Name,
    IReadOnlyList<Guid> GroupIds
);

public sealed record SharedPerson(
    Guid Id,
    string? Name
);

// who one category is shared with, and could be.
public sealed record CategorySharing(
    IReadOnlyList<SharingGroup> Groups,

    // shared with by themselves.  never its owner, who always sees it
    IReadOnlyList<SharedPerson> People,

    // from everybody but its owner and the admins
    bool HideLocations
);

public sealed record SharingGroup(
    Guid Id,
    string Name,
    Guid? OwnerId,
    string? OwnerName,

    // the group everything is shown to.  whoever owns the category is told so, and can not
    // take it away
    bool IsAdmin,
    bool IsShared,

    // an admin has to agree first
    bool NeedsReview,

    // waiting or declined, or null if nobody has asked
    string? Request
)
{
    // whether the people in it may add photos, for the category's owner to approve
    public bool CanContribute { get; init; }
}

public sealed record ShareRequest(
    Guid CategoryId,
    string CategoryName,
    short CategoryYear,
    string CategorySlug,
    long MediaCount,
    Guid GroupId,
    string GroupName,
    long MemberCount,
    Guid RequestedBy,
    string? RequestedByName,
    Instant Created
);
