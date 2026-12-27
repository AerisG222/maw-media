using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using NodaTime;
using Npgsql;

namespace MawMedia.Services;

public sealed class InvitationRepository
    : BaseRepository, IInvitationRepository
{
    readonly HybridCache _cache;

    public InvitationRepository(
        ILogger<InvitationRepository> log,
        NpgsqlConnection conn,
        HybridCache cache
    ) : base(log, conn)
    {
        ArgumentNullException.ThrowIfNull(cache);

        _cache = cache;
    }

    public async Task<IReadOnlyList<Invitation>> GetInvitations(Guid userId, CancellationToken token = default) =>
        (await Query<Invitation>("SELECT * FROM media.get_invitations(@userId);", new { userId }, token)).ToList();

    public async Task<(InvitationLink? Link, AccessOutcome Outcome)> Create(Guid userId, Guid? groupId, string? email, CancellationToken token = default)
    {
        var id = Guid.CreateVersion7();
        var link = SignInToken.Create();

        var outcome = await Run(
            "SELECT media.create_invitation(@userId, @id, @hash, @groupId, @email);",
            new { userId, id, hash = SignInToken.Hash(link), groupId, email },
            token
        );

        if (outcome != AccessOutcome.Applied)
        {
            return (null, outcome);
        }

        var expires = await ExecuteScalar<Instant>("SELECT expires FROM media.invitation WHERE id = @id;", new { id }, token);

        return (new InvitationLink(id, link, expires), outcome);
    }

    public async Task<AccessOutcome> Revoke(Guid userId, Guid id, CancellationToken token = default) =>
        await Run("SELECT media.revoke_invitation(@userId, @id);", new { userId, id }, token);

    public async Task<InvitationPreview?> Preview(string invitationToken, CancellationToken token = default) =>
        await QuerySingle<InvitationPreview>(
            """
            SELECT created_by_name AS invited_by, group_name, has_photos, email IS NOT NULL AS is_for_one_address
            FROM media.get_open_invitation(@hash);
            """,
            new { hash = SignInToken.Hash(invitationToken) },
            token
        );

    public async Task<AccessOutcome> Accept(string externalId, string invitationToken, CancellationToken token = default)
    {
        var outcome = await Run(
            "SELECT media.accept_invitation(@externalId, @hash, @id);",
            new { externalId, hash = SignInToken.Hash(invitationToken), id = Guid.CreateVersion7() },
            token
        );

        // so they are in from their next request, and not cancelled with this one, for the
        // reasons AccessRepository.ForgetUserState gives
        if (outcome == AccessOutcome.Applied)
        {
            await _cache.RemoveAsync(CacheKeyBuilder.UserState(externalId), CancellationToken.None);
        }

        return outcome;
    }

    async Task<AccessOutcome> Run(string statement, object param, CancellationToken token) =>
        (AccessOutcome)await ExecuteScalarInTransaction<int>(statement, param, token);
}
