using Dapper;
using MawMedia.Models;
using Npgsql;

namespace MawMedia.Services.Tests;

// categories that belong to somebody: who sees a draft, and that nobody can take it from
// its owner.  see docs/content-management.md, sections 4.1 and 4.2.
//
// all of it as the api's own account, in transactions that are rolled back.  the owner is
// RestrictionUniverse's Friend, given category:create.
public class CategoryOwnershipTests
{
    readonly TestFixture _fixture;

    public CategoryOwnershipTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task ADraftIsSeenByItsOwnerAndTheAdminsOnly()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Run(u, async conn =>
        {
            var id = await Create(conn, u.Friend, "Mine");

            var seenBy = await conn.QueryAsync<Guid>("SELECT user_id FROM media.user_category WHERE category_id = @id;", new { id });
            var admins = await conn.QueryAsync<Guid>("SELECT user_id FROM media.user_group WHERE group_id = @id;", new { id = Constants.GROUP_ADMIN });

            Assert.Equal(admins.Append(u.Friend).Order(), seenBy.Order());

            var mine = Assert.Single(await Managed(conn, u.Friend));

            Assert.Equal((id, u.Friend, true, 0L), (mine.Id, mine.Owner!.Value, mine.IsDraft, mine.Count));
            Assert.Contains(id, (await Managed(conn, u.Admin)).Select(c => c.Id));
            Assert.Empty(await Managed(conn, u.Both));
        });
    }

    [Fact]
    public async Task AnAdminCanMakeOneInTheLibrary()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Run(u, async conn =>
        {
            var id = await Create(conn, u.Admin, "Everybody's", inLibrary: true);

            Assert.Equal([Constants.GROUP_ADMIN], await Groups(conn, id));
            Assert.Null(await conn.ExecuteScalarAsync<Guid?>("SELECT owner_id FROM media.category WHERE id = @id;", new { id }));

            Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
                "SELECT media.create_category(@user, uuidv7(), 'Not theirs to add to', '2002-01-01', TRUE);",
                new { user = u.Friend }));
        });
    }

    [Fact]
    public async Task APersonHasOnePersonalGroupHoweverMuchTheyOwn()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Run(u, async conn =>
        {
            await Create(conn, u.Friend, "One");
            await Create(conn, u.Friend, "Two");

            Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM media.group WHERE owner_id = @id;", new { id = u.Friend }));
        });
    }

    // it would have been a group nobody knew about, in every list there is
    [Fact]
    public async Task APersonalGroupIsShownToNobody()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Run(u, async conn =>
        {
            var id = await Create(conn, u.Friend, "Mine");
            var personal = await Personal(conn, u.Friend);

            Assert.DoesNotContain(personal, await conn.QueryAsync<Guid>("SELECT id FROM media.get_groups(@user);", new { user = u.Admin }));
            Assert.Equal([Constants.GROUP_ADMIN], await GroupIds(conn, "SELECT group_ids FROM media.get_category_groups(@user, @id);", new { user = u.Admin, id }));
            Assert.Equal([u.FriendGroup], await GroupIds(conn, "SELECT group_ids FROM media.get_users(@user) WHERE id = @friend;", new { user = u.Admin, friend = u.Friend }));

            // nor can one be chosen by somebody who has found out its id
            Assert.Equal("unknown_group", await conn.ExecuteScalarAsync<string>(
                "SELECT outcome FROM media.set_category_groups(@user, @category, ARRAY[@personal, @admins]);",
                new { user = u.Admin, category = u.Category, personal, admins = Constants.GROUP_ADMIN }));
        });
    }

    [Fact]
    public async Task SharingACategoryLeavesItWithItsOwner()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Run(u, async conn =>
        {
            var id = await Create(conn, u.Friend, "Mine");
            var personal = await Personal(conn, u.Friend);

            // the admin is not in the outsiders' group, and would hide it from themselves without the first
            Assert.Equal("applied", await conn.ExecuteScalarAsync<string>(
                "SELECT outcome FROM media.set_category_groups(@user, @id, ARRAY[@own, @outsiders]);",
                new { user = u.Admin, id, own = u.AdminGroup, outsiders = u.OutsiderGroup }));

            Assert.Equal(new[] { personal, u.AdminGroup, u.OutsiderGroup }.Order(), (await Groups(conn, id)).Order());
            Assert.False(Assert.Single(await Managed(conn, u.Friend)).IsDraft);
        });
    }

    [Fact]
    public async Task RestrictingAPhotoNeverHidesItFromItsOwner()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Run(u, async conn =>
        {
            var id = await Create(conn, u.Friend, "Mine");
            var param = new { user = u.Admin, id, media = u.Spare.Id, owner = u.Friend, admins = Constants.GROUP_ADMIN };

            await conn.ExecuteAsync(
                """
                UPDATE media.media SET owner_id = @owner WHERE id = @media;
                UPDATE media.category_media SET category_id = @id WHERE media_id = @media;
                """,
                param);

            Assert.Equal("applied", await conn.ExecuteScalarAsync<string>("SELECT outcome FROM media.set_media_groups(@user, ARRAY[@media], ARRAY[@admins]);", param));

            Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.user_media WHERE user_id = @owner AND media_id = @media);", param));
            Assert.Equal([Constants.GROUP_ADMIN], await GroupIds(conn, "SELECT group_ids FROM media.get_media_groups(@user, @media);", param));
            Assert.Equal([Constants.GROUP_ADMIN], await GroupIds(conn, "SELECT group_ids FROM media.get_restricted_media(@user, @id);", param));
        });
    }

    [Fact]
    public async Task ASlugThatIsTakenGetsANumber()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Run(u, async conn =>
        {
            var name = $"St. {u.Tag}'s Day!";

            Assert.Equal($"st-{u.Tag}s-day", await Slug(conn, await Create(conn, u.Friend, name)));
            Assert.Equal($"st-{u.Tag}s-day-2", await Slug(conn, await Create(conn, u.Friend, name)));
            Assert.Equal($"st-{u.Tag}s-day-3", await Slug(conn, await Create(conn, u.Friend, name)));

            // another year is another address
            Assert.Equal($"st-{u.Tag}s-day", await Slug(conn, await Create(conn, u.Friend, name, "2003-01-01")));
        });
    }

    // others have links to it by then
    [Fact]
    public async Task RenamingChangesTheSlugOnlyWhileItIsADraft()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Run(u, async conn =>
        {
            var id = await Create(conn, u.Friend, $"{u.Tag} first");

            Assert.Equal(0, await Update(conn, u.Friend, id, $"{u.Tag} second", "2002-01-01"));
            Assert.Equal($"{u.Tag}-second", await Slug(conn, id));

            // only the date: it must not find its own slug taken
            Assert.Equal(0, await Update(conn, u.Friend, id, $"{u.Tag} second", "2002-05-01"));
            Assert.Equal($"{u.Tag}-second", await Slug(conn, id));

            await conn.ExecuteAsync(
                "INSERT INTO media.category_group (category_id, group_id, created, created_by) VALUES (@id, @group, NOW(), @user);",
                new { id, group = u.OutsiderGroup, user = u.Admin });

            Assert.Equal(0, await Update(conn, u.Friend, id, $"{u.Tag} third", "2002-05-01"));
            Assert.Equal($"{u.Tag}-second", await Slug(conn, id));
        });
    }

    [Fact]
    public async Task MovingToAYearWithTheSameSlugGivesItAnother()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Run(u, async conn =>
        {
            await Create(conn, u.Friend, $"{u.Tag} trip", "2003-01-01");
            var id = await Create(conn, u.Friend, $"{u.Tag} trip");

            Assert.Equal(0, await Update(conn, u.Friend, id, $"{u.Tag} trip", "2003-02-01"));
            Assert.Equal($"{u.Tag}-trip-2", await Slug(conn, id));
        });
    }

    [Fact]
    public async Task MakingAndChangingOneIsRecorded()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Run(u, async conn =>
        {
            var id = await Create(conn, u.Friend, "First");

            await Update(conn, u.Friend, id, "Second", "2002-01-01");
            await Update(conn, u.Friend, id, "Second", "2002-01-01");

            Assert.Equal(
                ["category.create", "category.update"],
                await conn.QueryAsync<string>("SELECT action FROM media.audit_event WHERE subject_id = @id ORDER BY id;", new { id }));
        });
    }

    sealed record ManagedRow(Guid Id, Guid? Owner, bool IsDraft, long Count);

    static async Task<Guid> Create(NpgsqlConnection conn, Guid user, string name, string date = "2002-01-01", bool inLibrary = false)
    {
        var id = Guid.CreateVersion7();

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT media.create_category(@user, @id, @name, @date::DATE, @inLibrary);",
            new { user, id, name, date, inLibrary }));

        return id;
    }

    static Task<int> Update(NpgsqlConnection conn, Guid user, Guid id, string name, string date) =>
        conn.ExecuteScalarAsync<int>("SELECT media.update_category(@user, @id, @name, @date::DATE);", new { user, id, name, date });

    static async Task<List<ManagedRow>> Managed(NpgsqlConnection conn, Guid user) =>
        (await conn.QueryAsync<ManagedRow>(
            "SELECT id, owner_id AS owner, is_draft, media_count AS count FROM media.get_managed_categories(@user);",
            new { user })).ToList();

    static Task<string?> Slug(NpgsqlConnection conn, Guid id) =>
        conn.ExecuteScalarAsync<string>("SELECT slug FROM media.category WHERE id = @id;", new { id });

    static async Task<List<Guid>> Groups(NpgsqlConnection conn, Guid id) =>
        (await conn.QueryAsync<Guid>("SELECT group_id FROM media.category_group WHERE category_id = @id;", new { id })).ToList();

    static async Task<Guid[]> GroupIds(NpgsqlConnection conn, string sql, object param) =>
        await conn.ExecuteScalarAsync<Guid[]>(sql, param) ?? [];

    static Task<Guid> Personal(NpgsqlConnection conn, Guid user) =>
        conn.ExecuteScalarAsync<Guid>("SELECT id FROM media.group WHERE owner_id = @user AND kind = 'personal';", new { user });

    async Task Run(Universe u, Func<NpgsqlConnection, Task> run)
    {
        var token = TestContext.Current.CancellationToken;

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);
        await using var tran = await conn.BeginTransactionAsync(token);

        await conn.ExecuteAsync(
            """
            INSERT INTO media.role (id, name, description, created, created_by) VALUES (@role, 'test ' || @role, 'test', NOW(), @by);
            INSERT INTO media.role_permission (role_id, permission_code, created, created_by) VALUES (@role, @permission, NOW(), @by);
            INSERT INTO media.user_role (user_id, role_id, created, created_by) VALUES (@user, @role, NOW(), @by);

            SET LOCAL ROLE svc_maw_media;
            """,
            new { role = Guid.CreateVersion7(), by = Constants.USER_ADMIN, user = u.Friend, permission = Permissions.CategoryCreate });

        await run(conn);
    }
}
