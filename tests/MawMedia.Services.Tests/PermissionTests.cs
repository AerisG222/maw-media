using Dapper;
using MawMedia.Models;
using Microsoft.Extensions.Logging.Testing;
using Npgsql;

namespace MawMedia.Services.Tests;

// who may do what: media.get_is_admin, media.has_permission, and what the api is told.
// subjects come from RestrictionUniverse: Admin holds the admin role, and nobody else
// there holds any.
public class PermissionTests
{
    readonly TestFixture _fixture;

    public PermissionTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task TheCodesInCodeAndInTheDatabaseAreTheSame()
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        Assert.Equal(Permissions.All, await conn.QueryAsync<string>("SELECT code FROM media.permission ORDER BY sort_order;"));
    }

    [Fact]
    public async Task AnAdminHoldsEveryPermission()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Equal(Permissions.All, await GetPermissions(u.Admin));
        Assert.True(await HasPermission(u.Admin, Permissions.UserManage));
    }

    [Fact]
    public async Task ARoleGivesItsOwnPermissionsAndNoOthers()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Empty(await GetPermissions(u.Friend));

        await GiveRole(u.Friend, "contributor");

        Assert.Equal([Permissions.CategoryCreate], await GetPermissions(u.Friend));
        Assert.True(await HasPermission(u.Friend, Permissions.CategoryCreate));
        Assert.False(await HasPermission(u.Friend, Permissions.GpsEdit));
        Assert.False(await IsAdmin(u.Friend));
    }

    // it decides what somebody sees, and until 2026-12-27 decided this too
    [Fact]
    public async Task BeingInTheAdminGroupMakesNobodyAnAdmin()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Setup(
            "INSERT INTO media.user_group (user_id, group_id, created, created_by) VALUES (@user, @group, NOW(), @user);",
            new { user = u.Friend, group = Constants.GROUP_ADMIN });

        Assert.False(await IsAdmin(u.Friend));
        Assert.Empty(await GetPermissions(u.Friend));
    }

    [Fact]
    public async Task ADisabledUserCanDoNothingWhateverTheyHold()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        await GiveRole(u.Friend, "contributor");

        Assert.IsType<ActivatedUser>(await Repo().GetUserState(u.AdminExternalId, token));

        await Setup("UPDATE media.user SET disabled_at = NOW() WHERE id = ANY(@ids);", new { ids = new[] { u.Admin, u.Friend } });

        Assert.False(await IsAdmin(u.Admin));
        Assert.Empty(await GetPermissions(u.Admin));
        Assert.Empty(await GetPermissions(u.Friend));
        Assert.IsType<NonActivatedUser>(await Repo().GetUserState(u.AdminExternalId, token));
        Assert.IsType<NonActivatedUser>(await Repo().GetUserState(u.FriendExternalId, token));

        await Setup("UPDATE media.user SET disabled_at = NULL WHERE id = @id;", new { id = u.Admin });

        var state = Assert.IsType<ActivatedUser>(await Repo().GetUserState(u.AdminExternalId, token));

        Assert.True(state.IsAdmin);
        Assert.Equal(Permissions.All, state.Permissions);
    }

    // it would otherwise work for an admin, who is who tries things
    [Fact]
    public async Task AskingAboutAPermissionThatDoesNotExistFails()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Assert.ThrowsAsync<PostgresException>(() => HasPermission(u.Admin, "gps:edti"));
    }

    // only one, and not one who is locked out.  rolled back, as there is one per database
    [Fact]
    public async Task ThereIsOnePrimaryAdminAndTheyCannotBeDisabled()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Equal("uq_media_user$is_primary_admin", await Refusal("UPDATE media.user SET is_primary_admin = TRUE WHERE id = @other;"));
        Assert.Equal("ck_media_user$is_primary_admin", await Refusal("UPDATE media.user SET disabled_at = NOW() WHERE id = @admin;"));

        async Task<string?> Refusal(string sql)
        {
            await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);
            await using var tran = await conn.BeginTransactionAsync(token);

            await conn.ExecuteAsync("UPDATE media.user SET is_primary_admin = TRUE WHERE id = @admin;", new { admin = u.Admin }, tran);

            return (await Assert.ThrowsAsync<PostgresException>(
                () => conn.ExecuteAsync(sql, new { admin = u.Admin, other = u.Friend }, tran))).ConstraintName;
        }
    }

    // what the api's own database account may write, whatever a bug lets through
    [Theory]
    [InlineData("INSERT INTO media.user_role (user_id, role_id, created, created_by) SELECT u.id, r.id, NOW(), u.id FROM media.user u, media.role r;")]
    [InlineData("INSERT INTO media.role_permission (role_id, permission_code, created) SELECT r.id, p.code, NOW() FROM media.role r, media.permission p;")]
    [InlineData("UPDATE media.audit_event SET action = 'nothing';")]
    [InlineData("DELETE FROM media.audit_event;")]
    public async Task TheApiCannotGiveOutRolesOrRewriteTheAudit(string sql)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => conn.ExecuteAsync(sql));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);
    }

    async Task GiveRole(Guid user, string role) =>
        await Setup(
            "INSERT INTO media.user_role (user_id, role_id, created, created_by) SELECT @user, id, NOW(), @user FROM media.role WHERE name = @role;",
            new { user, role });

    async Task Setup(string sql, object param)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(sql, param);
    }

    async Task<bool> IsAdmin(Guid user) => await Ask<bool>("SELECT media.get_is_admin(@user);", new { user });

    async Task<string[]> GetPermissions(Guid user)
    {
        var permissions = await Ask<string[]>("SELECT media.get_user_permissions(@user);", new { user });

        Assert.NotNull(permissions);

        return permissions;
    }

    async Task<bool> HasPermission(Guid user, string code) => await Ask<bool>("SELECT media.has_permission(@user, @code);", new { user, code });

    async Task<T?> Ask<T>(string sql, object param)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        return await conn.ExecuteScalarAsync<T>(sql, param);
    }

    AuthRepository Repo() =>
        new(new FakeLogger<AuthRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache(), new FakeUserInfoClient(new UserInfo()));
}
