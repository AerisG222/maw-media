using MawMedia.Models;
using NodaTime;

namespace MawMedia.Services.Abstractions;

// links anyone can open to look at a category.  see docs/content-management.md, section 4.9
public interface IShareLinkRepository
{
    // to every category the caller may share, or to one of those
    Task<IReadOnlyList<ShareLink>> GetLinks(Guid userId, Guid? categoryId = null, CancellationToken token = default);
    Task<(ShareLink? Link, AccessOutcome Outcome)> Create(Guid userId, Guid categoryId, string? label, Instant? expires, CancellationToken token = default);
    Task<AccessOutcome> Update(Guid userId, Guid id, string? label, Instant? expires, CancellationToken token = default);

    // for good
    Task<AccessOutcome> Revoke(Guid userId, Guid id, CancellationToken token = default);
}
