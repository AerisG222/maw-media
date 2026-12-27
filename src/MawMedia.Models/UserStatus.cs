using NodaTime;

namespace MawMedia.Models;

// IsAdmin says no more than holding every permission would, but stays: the android app
// refuses an answer without it
//
// AccessChanged is for clients that sync: one that has not seen this value before should fetch
// everything again, as what they may see has changed in a way the usual sync would miss
public sealed record UserStatus(
    string Status,
    bool IsAdmin,
    IReadOnlyList<string> Permissions,
    Instant? AccessChanged
);
