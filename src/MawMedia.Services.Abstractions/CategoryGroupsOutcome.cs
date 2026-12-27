using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

// why a change to a category's groups succeeded or did not; see
// media.set_category_groups.  the same shape as MediaRestrictionOutcome, and for
// the same reason: each is an ordinary answer, mapped to its own status.
public enum CategoryGroupsOutcome
{
    Ok,

    // the caller neither owns it nor has category:share
    NotAllowed,

    NotFound,

    // refused for the reasons in its problems; nothing was changed
    Invalid
}

public sealed record CategoryGroupsResult(
    CategoryGroupsOutcome Outcome,
    IReadOnlyList<CategoryGroupsProblem> Problems
);

// the groups a category is granted to; only meaningful when Outcome is Ok
public sealed record CategoryGroupsLookup(
    CategoryGroupsOutcome Outcome,
    IReadOnlyList<Guid> Groups
);
