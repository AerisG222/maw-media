namespace MawMedia.Models;

// IsAdmin says no more than holding every permission would, but stays: the android app
// refuses an answer without it
public sealed record UserStatus(
    string Status,
    bool IsAdmin,
    IReadOnlyList<string> Permissions
);
