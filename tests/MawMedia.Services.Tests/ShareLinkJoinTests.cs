using Dapper;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Npgsql;

namespace MawMedia.Services.Tests;

// keeping access to what a view only link shows, by signing in, and that it gives no more than
// that: docs/content-management.md, section 4.9.
//
// as the api's own account, in transactions that are rolled back.  RestrictionUniverse's Friend
// owns its category, and Outsider is here already but does not see it
public class ShareLinkJoinTests
{
    readonly TestFixture _fixture;

    public ShareLinkJoinTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task AStrangerGetsTheCategoryAndNothingElse() => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u.Friend, u.Category);
        var stranger = await Stranger(conn);

        Assert.Equal(AccessOutcome.Applied, await Join(conn, stranger, link));

        var user = (await UserOf(conn, stranger))!.Value;

        Assert.Equal([u.Category], await conn.QueryAsync<Guid>("SELECT category_id FROM media.user_category WHERE user_id = @user;", new { user }));
        Assert.Empty(await conn.QueryAsync<string>("SELECT UNNEST(media.get_user_permissions(@user));", new { user }));
        Assert.Equal(["personal"], await conn.QueryAsync<string>("SELECT g.kind FROM media.user_group ug INNER JOIN media.group g ON g.id = ug.group_id WHERE ug.user_id = @user;", new { user }));

        // as much as the link showed, so nothing restricted
        Assert.Equal(
            (await conn.QueryAsync<Guid>("SELECT media_id FROM media.link_media WHERE link_id = @link;", new { link })).Order(),
            (await conn.QueryAsync<Guid>("SELECT DISTINCT media_id FROM media.user_media WHERE user_id = @user;", new { user })).Order());

        // its owner knows who it was, and can add them to groups.  others are not told
        Assert.Equal([user], await People(conn, u.Friend, link));
        Assert.Contains(user, await conn.QueryAsync<Guid>("SELECT id FROM media.get_people(@friend);", new { friend = u.Friend }));
        Assert.Empty(await People(conn, u.Both, link));
        Assert.Empty(await People(conn, user, link));
        Assert.Equal(u.Friend, await conn.ExecuteScalarAsync<Guid>("SELECT invited_by FROM media.get_inviters(@admin) WHERE user_id = @user;", new { admin = u.Admin, user }));

        // they own nothing, so cannot pass it on
        Assert.Equal(AccessOutcome.NotFound, (await TryMake(conn, user, u.Category)).Outcome);

        // and asking twice is no harm
        Assert.Equal(AccessOutcome.Applied, await Join(conn, stranger, link));
        Assert.Single(await People(conn, u.Friend, link));
    });

    // unlike an invitation
    [Fact]
    public async Task ManyCanJoinByOneLink() => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u.Friend, u.Category);

        Assert.Equal(AccessOutcome.Applied, await Join(conn, await Stranger(conn), link));
        Assert.Equal(AccessOutcome.Applied, await Join(conn, await Stranger(conn), link));
        Assert.Equal(AccessOutcome.Applied, await Join(conn, await SignInOf(conn, u.Outsider), link));

        Assert.Equal(3, await conn.ExecuteScalarAsync<int>("SELECT joined_count FROM media.get_share_links(@friend) WHERE id = @link;", new { friend = u.Friend, link }));
        Assert.Contains(u.Outsider, await People(conn, u.Friend, link));

        // here already, so nobody let them in
        Assert.Empty(await conn.QueryAsync<Guid>("SELECT user_id FROM media.get_inviters(@admin) WHERE user_id = @outsider;", new { admin = u.Admin, outsider = u.Outsider }));
    });

    [Fact]
    public async Task SomebodyWhoSeesItAlreadyHasNothingToKeep() => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u.Friend, u.Category);

        foreach (var externalId in new[] { u.FriendExternalId, u.AdminExternalId, await SignInOf(conn, u.Both) })
        {
            Assert.Equal(AccessOutcome.Applied, await Join(conn, externalId, link));
        }

        Assert.Empty(await conn.QueryAsync<Guid>("SELECT user_id FROM media.share_link_join WHERE link_id = @link;", new { link }));
    });

    [Theory]
    [InlineData("SELECT media.update_share_link(@friend, @link, NULL, NULL, FALSE);")]
    [InlineData("SELECT media.revoke_share_link(@friend, @link);")]
    [InlineData("UPDATE media.share_link SET expires = NOW() WHERE id = @link;")]
    [InlineData("UPDATE media.user SET disabled_at = NOW() WHERE id = @friend;")]
    public async Task ItStopsNewOnesAndLeavesThoseWhoJoined(string because) => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u.Friend, u.Category);
        var first = await Stranger(conn);
        var second = await Stranger(conn);

        Assert.Equal(AccessOutcome.Applied, await Join(conn, first, link));

        await Setup(conn, because, new { friend = u.Friend, link });

        Assert.False(await conn.ExecuteScalarAsync<bool>("SELECT COALESCE((SELECT can_join FROM media.get_link_category(@link)), FALSE);", new { link }));
        Assert.Equal(AccessOutcome.InvalidToken, await Join(conn, second, link));
        Assert.Null(await UserOf(conn, second));
        Assert.True(await Sees(conn, (await UserOf(conn, first))!.Value, u.Category));
    });

    [Fact]
    public async Task ItDoesNotOverruleAnybody() => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u.Friend, u.Category);

        var rejected = await Stranger(conn);
        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.reject_sign_in(@admin, @rejected);", new { admin = u.Admin, rejected }));
        Assert.Equal(AccessOutcome.SignInTaken, await Join(conn, rejected, link));

        // a matching address never makes them that user
        var sameAddress = await Stranger(conn, $"{u.Tag}-ADMIN@example.test");
        Assert.Equal(AccessOutcome.EmailInUse, await Join(conn, sameAddress, link));
        Assert.Null(await UserOf(conn, sameAddress));

        var disabled = await SignInOf(conn, u.Outsider);
        await Setup(conn, "UPDATE media.user SET disabled_at = NOW() WHERE id = @outsider;", new { outsider = u.Outsider });
        Assert.Equal(AccessOutcome.UserDisabled, await Join(conn, disabled, link));

        Assert.Empty(await People(conn, u.Friend, link));
    });

    [Fact]
    public async Task SomebodyRemovedCannotComeBackByTheSameLink() => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u.Friend, u.Category);
        var stranger = await Stranger(conn);

        await Join(conn, stranger, link);

        var user = (await UserOf(conn, stranger))!.Value;

        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.set_category_person(@friend, @category, @user, FALSE);", new { friend = u.Friend, category = u.Category, user }));
        Assert.False(await Sees(conn, user, u.Category));
        Assert.Empty(await People(conn, u.Friend, link));
        Assert.Equal(AccessOutcome.RemovedBefore, await Join(conn, stranger, link));
        Assert.False(await Sees(conn, user, u.Category));

        // its owner can still change their mind
        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.set_category_person(@friend, @category, @user, TRUE);", new { friend = u.Friend, category = u.Category, user }));
        Assert.True(await Sees(conn, user, u.Category));
    });

    [Fact]
    public async Task TurningItOffCanRemoveThoseWhoJoined() => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u.Friend, u.Category);
        var another = await Make(conn, u.Friend, u.Category);
        var stranger = await Stranger(conn);
        var elsewhere = await Stranger(conn);
        var newOwner = await SignInOf(conn, u.Outsider);

        await Join(conn, stranger, link);
        await Join(conn, newOwner, link);
        await Join(conn, elsewhere, another);

        // one of them has since been given the category, so is no longer somebody to remove
        await conn.ExecuteAsync(
            "INSERT INTO media.user_role (user_id, role_id, created, created_by) SELECT @outsider, rp.role_id, NOW(), @admin FROM media.role_permission rp WHERE rp.permission_code = 'category:create' LIMIT 1;",
            new { outsider = u.Outsider, admin = u.Admin });
        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.set_category_owner(@admin, @category, @outsider);", new { admin = u.Admin, category = u.Category, outsider = u.Outsider }));
        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.revoke_share_link(@outsider, @link, TRUE);", new { outsider = u.Outsider, link }));

        Assert.False(await Sees(conn, (await UserOf(conn, stranger))!.Value, u.Category));
        Assert.True(await Sees(conn, u.Outsider, u.Category));
        Assert.True(await Sees(conn, (await UserOf(conn, elsewhere))!.Value, u.Category));
    });

    // sharing the library is with groups, and with one person only by an admin
    [Fact]
    public async Task SharingTheLibraryIsNotEnoughToLetPeopleIn() => await Run(async (conn, u) =>
    {
        await Setup(
            conn,
            """
            UPDATE media.category SET owner_id = NULL WHERE id = @category;
            INSERT INTO media.role (id, name, description, created, created_by) VALUES (@role, 'test ' || @role, 'test', NOW(), @by);
            INSERT INTO media.role_permission (role_id, permission_code, created, created_by) VALUES (@role, @permission, NOW(), @by);
            INSERT INTO media.user_role (user_id, role_id, created, created_by) VALUES (@both, @role, NOW(), @by);
            """,
            new { category = u.Category, role = Guid.CreateVersion7(), permission = Permissions.CategoryShare, both = u.Both, by = Constants.USER_ADMIN });

        Assert.Equal(AccessOutcome.NotAllowed, (await TryMake(conn, u.Both, u.Category)).Outcome);

        var (plain, outcome) = await TryMake(conn, u.Both, u.Category, canJoin: false);

        Assert.Equal(AccessOutcome.Applied, outcome);
        Assert.Equal(AccessOutcome.NotAllowed, await Update(conn, u.Both, plain, true));

        // once an admin has, they can still rename it, and stop it, but not remove anybody
        Assert.Equal(AccessOutcome.Applied, await Update(conn, u.Admin, plain, true));
        Assert.Equal(AccessOutcome.Applied, await Update(conn, u.Both, plain, true));

        var stranger = await Stranger(conn);

        Assert.Equal(AccessOutcome.Applied, await Join(conn, stranger, plain));
        Assert.Equal(AccessOutcome.NotAllowed, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.revoke_share_link(@both, @plain, TRUE);", new { both = u.Both, plain }));
        Assert.Equal("working", await conn.ExecuteScalarAsync<string>("SELECT media.get_share_link_state(@plain);", new { plain }));
        Assert.True(await Sees(conn, (await UserOf(conn, stranger))!.Value, u.Category));
        Assert.Equal(AccessOutcome.Applied, await Update(conn, u.Both, plain, false));
    });

    // ------------------------------------------------------------------ helpers

    // its id stands in for its token as well
    static async Task<(Guid Id, AccessOutcome Outcome)> TryMake(NpgsqlConnection conn, Guid user, Guid category, bool canJoin = true)
    {
        var id = Guid.CreateVersion7();

        return (id, await conn.ExecuteScalarAsync<AccessOutcome>(
            "SELECT media.create_share_link(@user, @id, @category, @token, @token, NULL, NULL, @canJoin);",
            new { user, id, category, token = id.ToByteArray(), canJoin }));
    }

    static async Task<Guid> Make(NpgsqlConnection conn, Guid user, Guid category)
    {
        var (id, outcome) = await TryMake(conn, user, category);

        Assert.Equal(AccessOutcome.Applied, outcome);

        return id;
    }

    static Task<AccessOutcome> Update(NpgsqlConnection conn, Guid user, Guid link, bool canJoin) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.update_share_link(@user, @link, 'renamed', NULL, @canJoin);", new { user, link, canJoin });

    static Task<AccessOutcome> Join(NpgsqlConnection conn, string externalId, Guid link) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.join_share_link(@externalId, @hash, @id);", new { externalId, hash = link.ToByteArray(), id = Guid.CreateVersion7() });

    static async Task<List<Guid>> People(NpgsqlConnection conn, Guid user, Guid link) =>
        (await conn.QueryAsync<Guid>("SELECT id FROM media.get_share_link_people(@user, @link);", new { user, link })).ToList();

    static Task<Guid?> UserOf(NpgsqlConnection conn, string externalId) =>
        conn.ExecuteScalarAsync<Guid?>("SELECT user_id FROM media.external_identity WHERE external_id = @externalId;", new { externalId });

    static Task<bool> Sees(NpgsqlConnection conn, Guid user, Guid category) =>
        conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.user_category WHERE user_id = @user AND category_id = @category);", new { user, category });

    static async Task<string> Stranger(NpgsqlConnection conn, string? email = null)
    {
        var externalId = $"google-oauth2|{Guid.CreateVersion7():N}";

        await conn.ExecuteAsync(
            "SELECT 1 FROM media.create_external_identity(@externalId, 'Stranger', @email, TRUE, NULL, NULL, NULL);",
            new { externalId, email = email ?? $"{externalId}@example.test" });

        return externalId;
    }

    // a sign-in for somebody who is a user already
    static async Task<string> SignInOf(NpgsqlConnection conn, Guid user)
    {
        var externalId = $"google-oauth2|{Guid.CreateVersion7():N}";

        await Setup(
            conn,
            "INSERT INTO media.external_identity (external_id, user_id, created, modified, name, email, email_verified) VALUES (@externalId, @user, NOW(), NOW(), 'here', @externalId || '@example.test', TRUE);",
            new { externalId, user });

        return externalId;
    }

    // what is not the api's to do
    static async Task Setup(NpgsqlConnection conn, string sql, object param)
    {
        await conn.ExecuteAsync("RESET ROLE;");
        await conn.ExecuteAsync(sql, param);
        await conn.ExecuteAsync("SET LOCAL ROLE svc_maw_media;");
    }

    async Task Run(Func<NpgsqlConnection, Universe, Task> run)
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);
        await using var tran = await conn.BeginTransactionAsync(token);

        await Setup(conn, "UPDATE media.category SET owner_id = @friend WHERE id = @category;", new { friend = u.Friend, category = u.Category });

        await run(conn, u);
    }
}
