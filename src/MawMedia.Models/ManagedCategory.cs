using NodaTime;

namespace MawMedia.Models;

// a category as whoever is working on it sees it.  apart from Category because that one
// always has a teaser, and these may have no photos yet.
public sealed record ManagedCategory(
    Guid Id,
    short Year,
    string Slug,
    string Name,
    LocalDate EffectiveDate,
    Instant Modified,

    // null for one in the library
    Guid? OwnerId,
    string? OwnerName,

    // shared with nobody but its owner and the admins
    bool IsDraft,
    long MediaCount
);
