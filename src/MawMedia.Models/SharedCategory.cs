using NodaTime;

namespace MawMedia.Models;

// what somebody with a view only link sees: all there is, so a new property here is something
// told to anyone.  see docs/content-management.md, section 4.9
public sealed record SharedCategory(
    string Name,
    LocalDate EffectiveDate,

    // by signing in
    bool CanJoin,
    IReadOnlyList<SharedMedia> Media
);

public sealed record SharedMedia(
    Guid Id,
    string Type,
    IReadOnlyList<MediaFile> Files
);

// the link just opened, which is what /shared/{id} takes, and how long the cookie given with it
// lasts
public sealed record SharedSession(
    Guid Id,
    int ExpiresInSeconds
);

// whether somebody signed in sees the category without the link, and where it is if so
public sealed record SharedAccess(
    bool HasAccess,
    short? Year,
    string? Slug
);
