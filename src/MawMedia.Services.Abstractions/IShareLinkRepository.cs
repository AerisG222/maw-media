using MawMedia.Models;
using NodaTime;

namespace MawMedia.Services.Abstractions;

// links anyone can open to look at a category.  see docs/content-management.md, section 4.9
public interface IShareLinkRepository
{
    // to every category the caller may share, or to one of those
    Task<IReadOnlyList<ShareLink>> GetLinks(Guid userId, Guid? categoryId = null, CancellationToken token = default);
    Task<(ShareLink? Link, AccessOutcome Outcome)> Create(Guid userId, Guid categoryId, string? label, Instant? expires, bool canJoin, CancellationToken token = default);

    // with no canJoin that stays as it is
    Task<AccessOutcome> Update(Guid userId, Guid id, string? label, Instant? expires, bool? canJoin, CancellationToken token = default);

    // for good.  those who joined keep their access unless removeJoined
    Task<AccessOutcome> Revoke(Guid userId, Guid id, bool removeJoined, CancellationToken token = default);

    // who joined by it, and still has access by themselves
    Task<IReadOnlyList<GroupMember>> GetPeople(Guid userId, Guid id, CancellationToken token = default);

    // whether somebody signed in has no need to join
    Task<SharedAccess> GetAccess(string externalId, string linkToken, CancellationToken token = default);

    // takes the sign-in, as they may not be a user yet
    Task<AccessOutcome> Join(string externalId, string linkToken, CancellationToken token = default);
}
