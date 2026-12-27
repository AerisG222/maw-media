using Dapper;
using MawMedia.Models;
using Microsoft.Extensions.Logging.Testing;
using Npgsql;

namespace MawMedia.Services.Tests;

// groups that belong to a person rather than to the site.  nothing in the api makes one
// yet, so these insert their own - what is tested is what a group's *name* may decide.
public class GroupTests
{
    readonly TestFixture _fixture;

    public GroupTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task BeingInSomebodysGroupCalledAdminMakesNobodyAnAdmin()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        var group = await AddGroup(conn, "admin", u.Friend);

        await conn.ExecuteAsync(
            "INSERT INTO media.user_group (user_id, group_id, created, created_by) VALUES (@user, @group, NOW(), @user);",
            new { user = u.Friend, group });

        Assert.False(await conn.ExecuteScalarAsync<bool>("SELECT media.get_is_admin(@user);", new { user = u.Friend }));
        Assert.False(await conn.ExecuteScalarAsync<bool>(
            "SELECT is_admin FROM media.get_user_state(@externalId);",
            new { externalId = u.FriendExternalId }));
        Assert.Null(await Repo().GetGroups(u.Friend, token));
    }

    [Fact]
    public async Task ANameIsUniquePerOwnerAndAmongSiteGroups()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        // the site has one of this name already, and two people can each have one
        await AddGroup(conn, u.FriendGroupName, u.Friend);
        await AddGroup(conn, u.FriendGroupName, u.Both);

        // but neither can have two, however they are typed, and nor can the site
        await Assert.ThrowsAsync<PostgresException>(() => AddGroup(conn, $" {u.FriendGroupName.ToUpperInvariant()} ", u.Friend));
        await Assert.ThrowsAsync<PostgresException>(() => AddGroup(conn, $" {u.FriendGroupName.ToUpperInvariant()} ", null));
    }

    [Fact]
    public async Task AnAdminSeesWhoseGroupEachIs()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        var owned = await AddGroup(conn, u.FriendGroupName, u.Friend);
        var groups = await Repo().GetGroups(u.Admin, token);

        Assert.NotNull(groups);
        Assert.Contains(new Group(owned, u.FriendGroupName, u.Friend), groups);
        Assert.Contains(new Group(u.FriendGroup, u.FriendGroupName, null), groups);
    }

    static async Task<Guid> AddGroup(NpgsqlConnection conn, string name, Guid? owner)
    {
        var id = Guid.CreateVersion7();

        await conn.ExecuteAsync(
            """
            INSERT INTO media.group (id, name, owner_id, created, created_by)
            VALUES (@id, @name, @owner, NOW(), @createdBy);
            """,
            new { id, name, owner, createdBy = Constants.USER_ADMIN });

        return id;
    }

    MediaRepository Repo() =>
        new(new FakeLogger<MediaRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache(), new AssetPathBuilder());
}
