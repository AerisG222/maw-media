using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

// the groups people own, and who they share their categories with.  the site's groups are
// IAccessRepository's, and choosing the groups of a category is ICategoryRepository's.
//
// see docs/content-management.md, sections 4.3 and 4.4
public interface ISharingRepository
{
    Task<IReadOnlyList<OwnGroup>> GetGroups(Guid userId, CancellationToken token = default);
    Task<IReadOnlyList<KnownPerson>> GetPeople(Guid userId, CancellationToken token = default);
    Task<IReadOnlyList<SharedPerson>> GetCategoryOwners(Guid userId, CancellationToken token = default);

    // empty for a group that is not the caller's
    Task<IReadOnlyList<GroupMember>> GetMembers(Guid userId, Guid groupId, CancellationToken token = default);

    Task<(Guid Id, AccessOutcome Outcome)> CreateGroup(Guid userId, string name, CancellationToken token = default);
    Task<AccessOutcome> UpdateGroup(Guid userId, Guid groupId, string name, CancellationToken token = default);
    Task<AccessOutcome> DeleteGroup(Guid userId, Guid groupId, CancellationToken token = default);
    Task<AccessOutcome> AddMember(Guid userId, Guid groupId, Guid memberId, CancellationToken token = default);
    Task<AccessOutcome> RemoveMember(Guid userId, Guid groupId, Guid memberId, CancellationToken token = default);

    // null when there is none whose sharing the caller may change
    Task<CategorySharing?> GetCategorySharing(Guid userId, Guid categoryId, CancellationToken token = default);
    Task<AccessOutcome> SetCategoryPerson(Guid userId, Guid categoryId, Guid personId, bool shared, CancellationToken token = default);

    // for admins: to somebody else, or with null to the library.  InUse if one of its photos is
    // the cover of a place, which takes one of the library's
    Task<AccessOutcome> SetCategoryOwner(Guid userId, Guid categoryId, Guid? ownerId, CancellationToken token = default);

    // from those it is shared with.  InUse if one of its photos is the cover of a place
    Task<AccessOutcome> SetHideLocations(Guid userId, Guid categoryId, bool hide, CancellationToken token = default);

    // whether the people in a group may add photos to a category it is shared with
    Task<AccessOutcome> SetCanContribute(Guid userId, Guid categoryId, Guid groupId, bool canContribute, CancellationToken token = default);

    // asking an admin to let a site group see it, and their answer
    Task<AccessOutcome> RequestShare(Guid userId, Guid categoryId, Guid groupId, CancellationToken token = default);
    Task<AccessOutcome> CancelShareRequest(Guid userId, Guid categoryId, Guid groupId, CancellationToken token = default);
    Task<IReadOnlyList<ShareRequest>> GetShareRequests(Guid userId, CancellationToken token = default);
    Task<AccessOutcome> DecideShareRequest(Guid userId, Guid categoryId, Guid groupId, bool approve, CancellationToken token = default);
}
