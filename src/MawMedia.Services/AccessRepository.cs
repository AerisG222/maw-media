using System.Text.Json;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Models;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using NodaTime;
using Npgsql;

namespace MawMedia.Services;

public sealed class AccessRepository
    : BaseRepository, IAccessRepository
{
    readonly HybridCache _cache;

    public AccessRepository(
        ILogger<AccessRepository> log,
        NpgsqlConnection conn,
        HybridCache cache
    ) : base(log, conn)
    {
        ArgumentNullException.ThrowIfNull(cache);

        _cache = cache;
    }

    public async Task<IReadOnlyList<AccessUser>> GetUsers(Guid userId, CancellationToken token = default)
    {
        var users = await Query<AccessUserRecord>("SELECT * FROM media.get_users(@userId);", new { userId }, token);
        var signIns = (await GetSignIns(userId, token)).ToLookup(s => s.UserId);
        var inviters = (await Query<InviterRecord>("SELECT * FROM media.get_inviters(@userId);", new { userId }, token)).ToDictionary(i => i.UserId);

        return users
            .Select(u => new AccessUser(
                u.Id,
                u.Name,
                u.Email,
                u.PictureUrl,
                u.Created,
                u.DisabledAt,
                u.IsPrimaryAdmin,
                u.CanManage,
                u.GroupIds,
                u.RoleIds,
                signIns[u.Id]
                    .Select(s => new SignIn(s.ExternalId, s.Name, s.Email, s.EmailVerified, s.PictureUrl, s.Created, s.IsConfirmed))
                    .ToList(),
                inviters.TryGetValue(u.Id, out var inviter) ? new Inviter(inviter.InvitedBy, inviter.InvitedByName) : null
            ))
            .ToList();
    }

    public async Task<IReadOnlyList<PendingSignIn>> GetPendingSignIns(Guid userId, CancellationToken token = default) =>
        (await GetSignIns(userId, token))
            .Where(s => s.UserId == null)
            .Select(s => new PendingSignIn(s.ExternalId, s.Name, s.Email, s.EmailVerified, s.PictureUrl, s.Created, s.RejectedAt, s.EmailUserId))
            .ToList();

    public async Task<IReadOnlyList<AccessGroup>> GetGroups(Guid userId, CancellationToken token = default) =>
        (await Query<AccessGroup>("SELECT * FROM media.get_site_groups(@userId);", new { userId }, token)).ToList();

    public async Task<IReadOnlyList<Role>> GetRoles(Guid userId, CancellationToken token = default) =>
        (await Query<RoleRecord>("SELECT * FROM media.get_roles(@userId);", new { userId }, token))
            .Select(r => new Role(r.Id, r.Name, r.Description, r.IsSystem, r.Permissions))
            .ToList();

    public async Task<IReadOnlyList<Permission>> GetPermissions(Guid userId, CancellationToken token = default) =>
        (await Query<Permission>("SELECT * FROM media.get_permissions(@userId);", new { userId }, token)).ToList();

    public async Task<SearchResult<AuditEvent>> GetAuditEvents(Guid userId, Guid? subjectId, int offset, int limit, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        // one more than asked for, to know whether there are more
        var events = (await Query<AuditEventRecord>(
            "SELECT * FROM media.get_audit_events(@userId, @subjectId, @offset, @fetch);",
            new { userId, subjectId, offset, fetch = limit + 1 },
            token
        )).ToList();

        return new SearchResult<AuditEvent>(
            events
                .Take(limit)
                .Select(e => new AuditEvent(
                    e.Id,
                    e.Created,
                    e.UserId,
                    e.UserName,
                    e.Action,
                    e.SubjectType,
                    e.SubjectId,
                    e.SubjectName,
                    JsonElement.Parse(e.Detail)
                ))
                .ToList(),
            events.Count > limit,
            events.Count > limit ? offset + limit : 0
        );
    }

    public async Task<(Guid Id, AccessOutcome Outcome)> ApproveSignIn(Guid userId, string externalId, Guid[] groupIds, Guid[] roleIds, CancellationToken token = default)
    {
        var id = Guid.CreateVersion7();

        var outcome = await Run(
            "SELECT media.approve_sign_in(@userId, @externalId, @id, @groupIds, @roleIds);",
            new { userId, externalId, id, groupIds, roleIds },
            token
        );

        return (id, await ForgetUserState(outcome, id));
    }

    public async Task<AccessOutcome> AttachSignIn(Guid userId, string externalId, Guid targetUserId, CancellationToken token = default) =>
        await ForgetUserState(
            await Run(
                "SELECT media.attach_sign_in(@userId, @externalId, @targetUserId);",
                new { userId, externalId, targetUserId },
                token
            ),
            targetUserId
        );

    // nothing to forget: they were let in nowhere before, and still are not
    public async Task<AccessOutcome> RejectSignIn(Guid userId, string externalId, CancellationToken token = default) =>
        await Run("SELECT media.reject_sign_in(@userId, @externalId);", new { userId, externalId }, token);

    public async Task<(Guid Id, AccessOutcome Outcome)> CreateUser(Guid userId, string name, string email, Guid[] groupIds, Guid[] roleIds, CancellationToken token = default)
    {
        var id = Guid.CreateVersion7();

        return (id, await Run(
            "SELECT media.create_user(@userId, @id, @name, @email, @groupIds, @roleIds);",
            new { userId, id, name, email, groupIds, roleIds },
            token
        ));
    }

    public async Task<(SignInLink? Link, AccessOutcome Outcome)> CreateSignInLink(Guid userId, Guid targetUserId, CancellationToken token = default)
    {
        var id = Guid.CreateVersion7();
        var link = SignInToken.Create();

        var outcome = await Run(
            "SELECT media.create_sign_in_link(@userId, @targetUserId, @id, @hash);",
            new { userId, targetUserId, id, hash = SignInToken.Hash(link) },
            token
        );

        if (outcome != AccessOutcome.Applied)
        {
            return (null, outcome);
        }

        var expires = await ExecuteScalar<Instant>("SELECT expires FROM media.sign_in_token WHERE id = @id;", new { id }, token);

        return (new SignInLink(link, expires), outcome);
    }

    // it no longer belongs to the user by then, so is forgotten by its own name
    public async Task<AccessOutcome> RemoveSignIn(Guid userId, Guid targetUserId, string externalId, CancellationToken token = default)
    {
        var outcome = await Run("SELECT media.remove_user_sign_in(@userId, @targetUserId, @externalId);", new { userId, targetUserId, externalId }, token);

        if (outcome == AccessOutcome.Applied)
        {
            await _cache.RemoveAsync(CacheKeyBuilder.UserState(externalId), CancellationToken.None);
        }

        return outcome;
    }

    // groups are looked up on every read rather than kept in the user's state.  what is
    // cached is whether one file may be seen, for about 30 seconds
    public async Task<AccessOutcome> SetUserGroups(Guid userId, Guid targetUserId, Guid[] groupIds, CancellationToken token = default) =>
        await Run("SELECT media.set_user_groups(@userId, @targetUserId, @groupIds);", new { userId, targetUserId, groupIds }, token);

    public async Task<AccessOutcome> SetUserRoles(Guid userId, Guid targetUserId, Guid[] roleIds, CancellationToken token = default) =>
        await ForgetUserState(
            await Run("SELECT media.set_user_roles(@userId, @targetUserId, @roleIds);", new { userId, targetUserId, roleIds }, token),
            targetUserId
        );

    public async Task<AccessOutcome> SetUserDisabled(Guid userId, Guid targetUserId, bool disabled, CancellationToken token = default) =>
        await ForgetUserState(
            await Run("SELECT media.set_user_disabled(@userId, @targetUserId, @disabled);", new { userId, targetUserId, disabled }, token),
            targetUserId
        );

    public async Task<(Guid Id, AccessOutcome Outcome)> CreateGroup(Guid userId, string name, CancellationToken token = default)
    {
        var id = Guid.CreateVersion7();

        return (id, await Run("SELECT media.create_group(@userId, @id, @name);", new { userId, id, name }, token));
    }

    public async Task<AccessOutcome> UpdateGroup(Guid userId, Guid groupId, string name, CancellationToken token = default) =>
        await Run("SELECT media.update_group(@userId, @groupId, @name);", new { userId, groupId, name }, token);

    public async Task<AccessOutcome> DeleteGroup(Guid userId, Guid groupId, CancellationToken token = default) =>
        await Run("SELECT media.delete_group(@userId, @groupId);", new { userId, groupId }, token);

    public async Task<(Guid Id, AccessOutcome Outcome)> CreateRole(Guid userId, string name, string description, string[] permissions, CancellationToken token = default)
    {
        var id = Guid.CreateVersion7();

        return (id, await Run(
            "SELECT media.create_role(@userId, @id, @name, @description, @permissions);",
            new { userId, id, name, description, permissions },
            token
        ));
    }

    // whoever holds it keeps what it allowed before for about 30 seconds, as their state
    // is cached.  the database is asked again before anything is changed, so that is only
    // about what they are shown
    public async Task<AccessOutcome> UpdateRole(Guid userId, Guid roleId, string name, string description, string[] permissions, CancellationToken token = default) =>
        await Run(
            "SELECT media.update_role(@userId, @roleId, @name, @description, @permissions);",
            new { userId, roleId, name, description, permissions },
            token
        );

    public async Task<AccessOutcome> DeleteRole(Guid userId, Guid roleId, CancellationToken token = default) =>
        await Run("SELECT media.delete_role(@userId, @roleId);", new { userId, roleId }, token);

    async Task<IEnumerable<SignInRecord>> GetSignIns(Guid userId, CancellationToken token) =>
        await Query<SignInRecord>("SELECT * FROM media.get_sign_ins(@userId);", new { userId }, token);

    async Task<AccessOutcome> Run(string statement, object param, CancellationToken token) =>
        (AccessOutcome)await ExecuteScalarInTransaction<int>(statement, param, token);

    // so the change counts from their next request, rather than when the cache expires.
    // not cancelled with the request: the change is made by now, and somebody disabled
    // must not stay in because whoever did it closed the page
    async Task<AccessOutcome> ForgetUserState(AccessOutcome outcome, Guid targetUserId)
    {
        if (outcome == AccessOutcome.Applied)
        {
            var externalIds = await Query<string>(
                "SELECT external_id FROM media.external_identity WHERE user_id = @targetUserId;",
                new { targetUserId },
                CancellationToken.None
            );

            foreach (var externalId in externalIds)
            {
                await _cache.RemoveAsync(CacheKeyBuilder.UserState(externalId), CancellationToken.None);
            }
        }

        return outcome;
    }
}
