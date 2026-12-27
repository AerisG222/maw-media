using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

// who may see and do what.  every method is for userId, and the lists are empty for one
// who may not manage users
public interface IAccessRepository
{
    Task<IReadOnlyList<AccessUser>> GetUsers(Guid userId, CancellationToken token = default);
    Task<IReadOnlyList<PendingSignIn>> GetPendingSignIns(Guid userId, CancellationToken token = default);
    Task<IReadOnlyList<AccessGroup>> GetGroups(Guid userId, CancellationToken token = default);
    Task<IReadOnlyList<Role>> GetRoles(Guid userId, CancellationToken token = default);
    Task<IReadOnlyList<Permission>> GetPermissions(Guid userId, CancellationToken token = default);
    Task<SearchResult<AuditEvent>> GetAuditEvents(Guid userId, Guid? subjectId, int offset, int limit, CancellationToken token = default);

    // the id is the new user's, and means nothing unless the outcome is Applied
    Task<(Guid Id, AccessOutcome Outcome)> ApproveSignIn(Guid userId, string externalId, Guid[] groupIds, Guid[] roleIds, CancellationToken token = default);
    Task<AccessOutcome> AttachSignIn(Guid userId, string externalId, Guid targetUserId, CancellationToken token = default);
    Task<AccessOutcome> RejectSignIn(Guid userId, string externalId, CancellationToken token = default);

    // somebody who has not signed in yet, and needs a link to
    Task<(Guid Id, AccessOutcome Outcome)> CreateUser(Guid userId, string name, string email, Guid[] groupIds, Guid[] roleIds, CancellationToken token = default);
    // the link is null unless the outcome is Applied.  it is not kept, so it can not be asked for again
    Task<(SignInLink? Link, AccessOutcome Outcome)> CreateSignInLink(Guid userId, Guid targetUserId, CancellationToken token = default);
    Task<AccessOutcome> RemoveSignIn(Guid userId, Guid targetUserId, string externalId, CancellationToken token = default);

    Task<AccessOutcome> SetUserGroups(Guid userId, Guid targetUserId, Guid[] groupIds, CancellationToken token = default);
    Task<AccessOutcome> SetUserRoles(Guid userId, Guid targetUserId, Guid[] roleIds, CancellationToken token = default);
    Task<AccessOutcome> SetUserDisabled(Guid userId, Guid targetUserId, bool disabled, CancellationToken token = default);

    Task<(Guid Id, AccessOutcome Outcome)> CreateGroup(Guid userId, string name, CancellationToken token = default);
    Task<AccessOutcome> UpdateGroup(Guid userId, Guid groupId, string name, CancellationToken token = default);
    Task<AccessOutcome> DeleteGroup(Guid userId, Guid groupId, CancellationToken token = default);

    Task<(Guid Id, AccessOutcome Outcome)> CreateRole(Guid userId, string name, string description, string[] permissions, CancellationToken token = default);
    Task<AccessOutcome> UpdateRole(Guid userId, Guid roleId, string name, string description, string[] permissions, CancellationToken token = default);
    Task<AccessOutcome> DeleteRole(Guid userId, Guid roleId, CancellationToken token = default);
}
