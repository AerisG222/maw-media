using NodaTime;

namespace MawMedia.Models;

// a view only link to a category, for whoever may share it.  State is working, off
// or ended
public sealed record ShareLink(
    Guid Id,
    Guid CategoryId,
    string CategoryName,
    short CategoryYear,
    string CategorySlug,
    string? Label,

    // for the web app to make an address of.  null for one turned off, and for one
    // whose key is lost
    string? Token,
    string State,
    Instant Created,
    Guid CreatedBy,
    string CreatedByName,
    Instant? Expires,
    Instant? LastUsed,

    // whether somebody looking may sign in to keep access, and how many of those who did still
    // have it by themselves
    bool CanJoin,
    int JoinedCount
);
