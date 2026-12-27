namespace MawMedia.Models;

// one reason a change to a category's groups was refused.  every problem found is
// returned, not just the first.
//
// Reason is a stable, lowercase code; see media.set_category_groups for the list.
// MediaId is set only for restriction_depends - the restricted media whose
// restriction names a group being removed - and Detail carries the
// name of the group.
public sealed record CategoryGroupsProblem(
    Guid? MediaId,
    string Reason,
    string? Detail
);
