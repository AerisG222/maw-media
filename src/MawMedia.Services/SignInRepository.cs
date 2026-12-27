using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MawMedia.Services;

public sealed class SignInRepository
    : BaseRepository, ISignInRepository
{
    readonly HybridCache _cache;

    public SignInRepository(
        ILogger<SignInRepository> log,
        NpgsqlConnection conn,
        HybridCache cache
    ) : base(log, conn)
    {
        ArgumentNullException.ThrowIfNull(cache);

        _cache = cache;
    }

    public async Task<IReadOnlyList<OwnSignIn>> GetSignIns(string externalId, CancellationToken token = default) =>
        (await Query<OwnSignIn>("SELECT * FROM media.get_own_sign_ins(@externalId);", new { externalId }, token)).ToList();

    public async Task<(string? Code, AccessOutcome Outcome)> CreateCode(string externalId, CancellationToken token = default)
    {
        var code = SignInToken.Create();

        var outcome = await Run(
            "SELECT media.create_sign_in_code(@externalId, @id, @hash);",
            new { externalId, id = Guid.CreateVersion7(), hash = SignInToken.Hash(code) },
            token
        );

        return (outcome == AccessOutcome.Applied ? code : null, outcome);
    }

    public async Task<string?> GetUserName(string signInToken, SignInTokenKind kind, CancellationToken token = default) =>
        await QuerySingle<string>(
            "SELECT user_name FROM media.get_sign_in_token(@hash, @kind);",
            new { hash = SignInToken.Hash(signInToken), kind = Describe(kind) },
            token
        );

    public async Task<AccessOutcome> UseToken(string externalId, string signInToken, SignInTokenKind kind, CancellationToken token = default) =>
        await Forget(
            externalId,
            await Run(
                "SELECT media.use_sign_in_token(@externalId, @hash, @kind);",
                new { externalId, hash = SignInToken.Hash(signInToken), kind = Describe(kind) },
                token
            )
        );

    // it could already be signed in with, so there is nothing to forget
    public async Task<AccessOutcome> Confirm(string externalId, string targetExternalId, CancellationToken token = default) =>
        await Run("SELECT media.confirm_sign_in(@externalId, @targetExternalId);", new { externalId, targetExternalId }, token);

    public async Task<AccessOutcome> Remove(string externalId, string targetExternalId, CancellationToken token = default) =>
        await Forget(
            targetExternalId,
            await Run("SELECT media.remove_own_sign_in(@externalId, @targetExternalId);", new { externalId, targetExternalId }, token)
        );

    static string Describe(SignInTokenKind kind) => kind == SignInTokenKind.Link ? "link" : "code";

    async Task<AccessOutcome> Run(string statement, object param, CancellationToken token) =>
        (AccessOutcome)await ExecuteScalarInTransaction<int>(statement, param, token);

    // so it counts from the next request, and is not cancelled with this one, for the reasons
    // AccessRepository.ForgetUserState gives
    async Task<AccessOutcome> Forget(string externalId, AccessOutcome outcome)
    {
        if (outcome == AccessOutcome.Applied)
        {
            await _cache.RemoveAsync(CacheKeyBuilder.UserState(externalId), CancellationToken.None);
        }

        return outcome;
    }
}
