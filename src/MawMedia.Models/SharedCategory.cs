using NodaTime;

namespace MawMedia.Models;

// what somebody with a view only link sees: all there is, so a new property here is something
// told to anyone.  see docs/content-management.md, section 4.9
public sealed record SharedCategory(
    string Name,
    LocalDate EffectiveDate,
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
