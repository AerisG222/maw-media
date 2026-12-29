using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging;
using NodaTime;
using Npgsql;

namespace MawMedia.Services;

public sealed class ShareLinkRepository
    : BaseRepository, IShareLinkRepository
{
    readonly IShareLinkProtector _protector;

    public ShareLinkRepository(
        ILogger<ShareLinkRepository> log,
        NpgsqlConnection conn,
        IShareLinkProtector protector
    ) : base(log, conn)
    {
        ArgumentNullException.ThrowIfNull(protector);

        _protector = protector;
    }

    public async Task<IReadOnlyList<ShareLink>> GetLinks(Guid userId, Guid? categoryId = null, CancellationToken token = default) =>
        (await Query<ShareLinkRecord>("SELECT * FROM media.get_share_links(@userId, @categoryId);", new { userId, categoryId }, token))
            .Select(ToLink)
            .ToList();

    public async Task<(ShareLink? Link, AccessOutcome Outcome)> Create(Guid userId, Guid categoryId, string? label, Instant? expires, CancellationToken token = default)
    {
        var id = Guid.CreateVersion7();
        var link = SignInToken.Create();

        var outcome = await Run(
            "SELECT media.create_share_link(@userId, @id, @categoryId, @hash, @encrypted, @label, @expires);",
            new { userId, id, categoryId, hash = SignInToken.Hash(link), encrypted = _protector.Protect(link), label, expires },
            token
        );

        return outcome == AccessOutcome.Applied
            ? ((await GetLinks(userId, categoryId, token)).Single(l => l.Id == id), outcome)
            : (null, outcome);
    }

    public async Task<AccessOutcome> Update(Guid userId, Guid id, string? label, Instant? expires, CancellationToken token = default) =>
        await Run("SELECT media.update_share_link(@userId, @id, @label, @expires);", new { userId, id, label, expires }, token);

    public async Task<AccessOutcome> Revoke(Guid userId, Guid id, CancellationToken token = default) =>
        await Run("SELECT media.revoke_share_link(@userId, @id);", new { userId, id }, token);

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
        r.LastUsed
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
    }
}
