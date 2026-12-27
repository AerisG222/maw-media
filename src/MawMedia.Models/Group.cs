namespace MawMedia.Models;

// people who may see the same things: a category is shared with groups, and a photo
// can be restricted to some of them.
//
// identified by id everywhere, because a name is only unique per owner.  OwnerId is
// null for a group that belongs to the site rather than to a person.
public sealed record Group(
    Guid Id,
    string Name,
    Guid? OwnerId
);
