using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using NodaTime;
using Npgsql;

namespace MawMedia.Services;

public sealed class ShareLinkRepository
    : BaseRepository, IShareLinkRepository
{
    readonly IShareLinkProtector _protector;
    readonly HybridCache _cache;

    public ShareLinkRepository(
        ILogger<ShareLinkRepository> log,
        NpgsqlConnection conn,
        IShareLinkProtector protector,
        HybridCache cache
    ) : base(log, conn)
    {
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(cache);

        _protector = protector;
        _cache = cache;
    }

    public async Task<IReadOnlyList<ShareLink>> GetLinks(Guid userId, Guid? categoryId = null, CancellationToken token = default) =>
        (await Query<ShareLinkRecord>("SELECT * FROM media.get_share_links(@userId, @categoryId);", new { userId, categoryId }, token))
            .Select(ToLink)
            .ToList();

    public async Task<(ShareLink? Link, AccessOutcome Outcome)> Create(Guid userId, Guid categoryId, string? label, Instant? expires, bool canJoin, CancellationToken token = default)
    {
        var id = Guid.CreateVersion7();
        var link = SignInToken.Create();

        var outcome = await Run(
            "SELECT media.create_share_link(@userId, @id, @categoryId, @hash, @encrypted, @label, @expires, @canJoin);",
            new { userId, id, categoryId, hash = SignInToken.Hash(link), encrypted = _protector.Protect(link), label, expires, canJoin },
            token
        );

        return outcome == AccessOutcome.Applied
            ? ((await GetLinks(userId, categoryId, token)).Single(l => l.Id == id), outcome)
            : (null, outcome);
    }

    public async Task<AccessOutcome> Update(Guid userId, Guid id, string? label, Instant? expires, bool? canJoin, CancellationToken token = default) =>
        await Run("SELECT media.update_share_link(@userId, @id, @label, @expires, @canJoin);", new { userId, id, label, expires, canJoin }, token);

    public async Task<AccessOutcome> Revoke(Guid userId, Guid id, bool removeJoined, CancellationToken token = default) =>
        await Run("SELECT media.revoke_share_link(@userId, @id, @removeJoined);", new { userId, id, removeJoined }, token);

    public async Task<IReadOnlyList<GroupMember>> GetPeople(Guid userId, Guid id, CancellationToken token = default) =>
        (await Query<GroupMember>("SELECT * FROM media.get_share_link_people(@userId, @id);", new { userId, id }, token)).ToList();

    public async Task<SharedAccess> GetAccess(string externalId, string linkToken, CancellationToken token = default) =>
        await QuerySingle<SharedAccess>(
            "SELECT TRUE AS has_access, year, slug FROM media.get_share_link_access(@externalId, @hash);",
            new { externalId, hash = SignInToken.Hash(linkToken) },
            token
        ) ?? new SharedAccess(false, null, null);

    public async Task<AccessOutcome> Join(string externalId, string linkToken, CancellationToken token = default)
    {
        var outcome = await Run(
            "SELECT media.join_share_link(@externalId, @hash, @id);",
            new { externalId, hash = SignInToken.Hash(linkToken), id = Guid.CreateVersion7() },
            token
        );

        // as InvitationRepository.Accept does, and for its reasons
        if (outcome == AccessOutcome.Applied)
        {
            await _cache.RemoveAsync(CacheKeyBuilder.UserState(externalId), CancellationToken.None);
        }

        return outcome;
    }

    // one that is off is not coming back, so there is nothing to copy it for.  one that has ended
    // may be given longer
    ShareLink ToLink(ShareLinkRecord r) => new(
        r.Id,
        r.CategoryId,
        r.CategoryName,
        r.CategoryYear,
        r.CategorySlug,
        r.Label,
        r.State != "off" ? _protector.Unprotect(r.TokenEncrypted) : null,
        r.State,
        r.Created,
        r.CreatedBy,
        r.CreatedByName,
        r.Expires,
        r.LastUsed,
        r.CanJoin,
        r.JoinedCount
    );

    async Task<AccessOutcome> Run(string statement, object param, CancellationToken token) =>
        (AccessOutcome)await ExecuteScalarInTransaction<int>(statement, param, token);

    sealed class ShareLinkRecord
    {
        public Guid Id { get; init; }
        public Guid CategoryId { get; init; }
        public string CategoryName { get; init; } = "";
        public short CategoryYear { get; init; }
        public string CategorySlug { get; init; } = "";
        public string? Label { get; init; }
        public byte[] TokenEncrypted { get; init; } = [];
        public string State { get; init; } = "";
        public Instant Created { get; init; }
        public Guid CreatedBy { get; init; }
        public string CreatedByName { get; init; } = "";
        public Instant? Expires { get; init; }
        public Instant? LastUsed { get; init; }
        public bool CanJoin { get; init; }
        public int JoinedCount { get; init; }
    }
}
