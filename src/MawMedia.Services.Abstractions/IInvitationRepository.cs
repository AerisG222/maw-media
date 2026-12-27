using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

// letting people in without an admin having to agree.  see docs/content-management.md,
// section 4.3
public interface IInvitationRepository
{
    // those the caller has sent
    Task<IReadOnlyList<Invitation>> GetInvitations(Guid userId, CancellationToken token = default);
    Task<(InvitationLink? Link, AccessOutcome Outcome)> Create(Guid userId, Guid? groupId, string? email, CancellationToken token = default);
    Task<AccessOutcome> Revoke(Guid userId, Guid id, CancellationToken token = default);

    // null for one that can not be used
    Task<InvitationPreview?> Preview(string invitationToken, CancellationToken token = default);

    // by the sign-in rather than a user, as whoever accepts one usually has none yet
    Task<AccessOutcome> Accept(string externalId, string invitationToken, CancellationToken token = default);
}
