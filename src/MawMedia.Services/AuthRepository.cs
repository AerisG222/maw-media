using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Models;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using NodaTime;
using Npgsql;

namespace MawMedia.Services;

public sealed class AuthRepository
    : BaseRepository, IAuthRepository
{
    readonly HybridCache _cache;
    readonly IUserInfoClient _client;

    public AuthRepository(
        ILogger<AuthRepository> log,
        NpgsqlConnection conn,
        HybridCache cache,
        IUserInfoClient client
    ) : base(log, conn)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(client);

        _cache = cache;
        _client = client;
    }

    public async Task<IUserState> GetUserState(string externalId, CancellationToken token = default) =>
        await _cache.GetOrCreateAsync(
            CacheKeyBuilder.UserState(externalId),
            async cancel => await InternalGetUserState(externalId, cancel),
            cancellationToken: token
        );

    public async Task<bool> GetIsAdmin(Guid userId, CancellationToken token = default) =>
        await ExecuteScalar<bool>(
            "SELECT * FROM media.get_is_admin(@userId);",
            new
            {
                userId
            },
            token
        );

    public async Task<IUserState> OnboardExternalIdentity(CancellationToken token = default)
    {
        UserInfo? userInfo = null;

        try
        {
            userInfo = await _client.QueryUserInfo(token);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Error obtaining user profile from auth0: {ERROR}", ex.Message);
        }

        if (userInfo == null)
        {
            return new NonExistentUser();
        }

        var userState = await CreateExternalUser(userInfo, token);

        if (userInfo.Sub != null)
        {
            await _cache.SetAsync(CacheKeyBuilder.UserState(userInfo.Sub), userState, cancellationToken: token);
        }

        return userState;
    }

    async Task<IUserState> CreateExternalUser(UserInfo userInfo, CancellationToken token = default)
    {
        var userStateRecord = await ExecuteQueryInTransaction<UserStateRecord>(
            """
            SELECT s.*, media.get_user_permissions(s.user_id) AS permissions
            FROM media.create_external_identity
            (
                @externalId,
                @name,
                @email,
                @emailVerified,
                @givenName,
                @surname,
                @picture
            ) s;
            """,
            new
            {
                externalId = userInfo.Sub,
                name = userInfo.Name,
                email = userInfo.Email,
                emailVerified = userInfo.EmailVerified,
                givenName = userInfo.GivenName,
                surname = userInfo.FamilyName,
                picture = userInfo.Picture
            },
            token
        );

        return BuildUserState(userStateRecord?.SingleOrDefault());
    }

    async Task<IUserState> InternalGetUserState(string externalId, CancellationToken token = default)
    {
        var userStateRecord = await QuerySingle<UserStateRecord>(
            """
            SELECT s.*, media.get_user_permissions(s.user_id) AS permissions
            FROM media.get_user_state(@external_id) s;
            """,
            new
            {
                external_id = externalId
            },
            token
        );

        return BuildUserState(userStateRecord);
    }

    public async Task<Instant?> GetAccessChanged(Guid userId, CancellationToken token = default) =>
        await ExecuteScalar<Instant?>("SELECT access_changed FROM media.user WHERE id = @userId;", new { userId }, token);

    static IUserState BuildUserState(UserStateRecord? userStateRecord)
    {
        if (userStateRecord == null)
        {
            return new NonExistentUser();
        }

        if (userStateRecord.UserId == null)
        {
            return new NonActivatedUser(userStateRecord.ExternalId, userStateRecord.ExternalProfileLastUpdated ?? Instant.MinValue);
        }

        return new ActivatedUser(
            userStateRecord.ExternalId,
            userStateRecord.ExternalProfileLastUpdated ?? Instant.MinValue,
            userStateRecord.UserId.Value,
            userStateRecord.UserLastUpdated ?? Instant.MinValue,
            userStateRecord.IsAdmin,
            userStateRecord.Permissions
        );
    }
}
