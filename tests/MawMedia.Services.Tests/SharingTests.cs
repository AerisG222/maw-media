using Dapper;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Npgsql;

namespace MawMedia.Services.Tests;

// groups people own, and who they may share with: docs/content-management.md, sections 4.3
// and 4.4.
//
// as the api's own account, in transactions that are rolled back.  the owner is
// RestrictionUniverse's Friend, who can make categories and has made one.  they are in a site
// group with Both, and have nothing to do with Outsider.
public class SharingTests
{
    readonly TestFixture _fixture;

    public SharingTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    // ------------------------------------------------------------------ who may share with what

    [Fact]
    public async Task AnOwnerSharesWithTheirOwnGroupsWithoutAsking() => await Run(async (conn, u, category) =>
    {
        var group = await CreateGroup(conn, u.Friend);
        await Do(conn, "add_group_member", u.Friend, group, u.Both);

        Assert.Equal(["applied"], await Share(conn, u.Friend, category, group));
        Assert.True(await Sees(conn, u.Both, category));
        Assert.False(await Sees(conn, u.Outsider, category));
    });

    [Fact]
    public async Task AnOwnerSharesWithAPersonTheyKnowWithoutAsking() => await Run(async (conn, u, category) =>
    {
        Assert.Equal(AccessOutcome.Applied, await SetPerson(conn, u.Friend, category, u.Both, true));
        Assert.True(await Sees(conn, u.Both, category));
        Assert.Equal([u.Both], await conn.QueryAsync<Guid>("SELECT id FROM media.get_category_people(@user, @category);", new { user = u.Friend, category }));

        // changing its groups does not take it away: they are not shown among them
        Assert.Equal(["applied"], await Share(conn, u.Friend, category));
        Assert.True(await Sees(conn, u.Both, category));

        Assert.Equal(AccessOutcome.Applied, await SetPerson(conn, u.Friend, category, u.Both, false));
        Assert.False(await Sees(conn, u.Both, category));
    });

    [Fact]
    public async Task NobodySharesWithSomebodyTheyDoNotKnow() => await Run(async (conn, u, category) =>
    {
        var group = await CreateGroup(conn, u.Friend);

        Assert.Equal(AccessOutcome.NotFound, await SetPerson(conn, u.Friend, category, u.Outsider, true));
        Assert.Equal(AccessOutcome.NotFound, await Do(conn, "add_group_member", u.Friend, group, u.Outsider));
        Assert.Equal(AccessOutcome.Self, await SetPerson(conn, u.Admin, category, u.Friend, false));
    });

    [Fact]
    public async Task SharingWithASiteGroupWaitsForAnAdmin() => await Run(async (conn, u, category) =>
    {
        var before = await Sharing(conn, u.Friend, category, u.FriendGroup);

        Assert.Equal((false, true, null), before);
        Assert.Equal(["needs_review"], await Share(conn, u.Friend, category, u.FriendGroup));

        Assert.Equal(AccessOutcome.Applied, await Do(conn, "request_category_share", u.Friend, category, u.FriendGroup));
        Assert.Equal((false, true, "waiting"), await Sharing(conn, u.Friend, category, u.FriendGroup));
        Assert.False(await Sees(conn, u.Both, category));

        // for an admin, and nobody else
        Assert.Empty(await Requests(conn, u.Friend, category));
        Assert.Equal([(category, u.FriendGroup)], await Requests(conn, u.Admin, category));
        Assert.Equal(AccessOutcome.NotAllowed, await Decide(conn, u.Friend, category, u.FriendGroup, true));

        Assert.Equal(AccessOutcome.Applied, await Decide(conn, u.Admin, category, u.FriendGroup, false));
        Assert.Equal((false, true, "declined"), await Sharing(conn, u.Friend, category, u.FriendGroup));
        Assert.Equal(AccessOutcome.NotFound, await Decide(conn, u.Admin, category, u.FriendGroup, true));

        Assert.Equal(AccessOutcome.Applied, await Do(conn, "request_category_share", u.Friend, category, u.FriendGroup));
        Assert.Equal(AccessOutcome.Applied, await Decide(conn, u.Admin, category, u.FriendGroup, true));
        Assert.Equal((true, false, null), await Sharing(conn, u.Friend, category, u.FriendGroup));
        Assert.True(await Sees(conn, u.Both, category));

        // it is agreed to now, so other changes leave it be
        Assert.Equal(["applied"], await Share(conn, u.Friend, category, u.FriendGroup, await CreateGroup(conn, u.Friend)));
    });

    [Fact]
    public async Task OnceASiteGroupIsTakenAwayItHasToBeAskedForAgain() => await Run(async (conn, u, category) =>
    {
        await Do(conn, "request_category_share", u.Friend, category, u.FriendGroup);
        await Decide(conn, u.Admin, category, u.FriendGroup, true);

        Assert.Equal(["applied"], await Share(conn, u.Friend, category));
        Assert.False(await Sees(conn, u.Both, category));
        Assert.Equal(["needs_review"], await Share(conn, u.Friend, category, u.FriendGroup));
    });

    [Fact]
    public async Task ARequestCanBeTakenBack() => await Run(async (conn, u, category) =>
    {
        await Do(conn, "request_category_share", u.Friend, category, u.FriendGroup);

        Assert.Equal(AccessOutcome.NotFound, await Do(conn, "cancel_share_request", u.Both, category, u.FriendGroup));
        Assert.Equal(AccessOutcome.Applied, await Do(conn, "cancel_share_request", u.Friend, category, u.FriendGroup));
        Assert.Empty(await Requests(conn, u.Admin, category));
        Assert.Equal(AccessOutcome.NotFound, await Decide(conn, u.Admin, category, u.FriendGroup, true));
    });

    [Fact]
    public async Task WithPublishNobodyNeedsAsking() => await Run(
        async (conn, u, category) =>
        {
            Assert.Equal((false, false, null), await Sharing(conn, u.Friend, category, u.FriendGroup));
            Assert.Equal(["applied"], await Share(conn, u.Friend, category, u.FriendGroup));
            Assert.True(await Sees(conn, u.Both, category));
        },
        Permissions.CategoryPublish);

    // everybody in it would start getting photos its owner did not choose.  nor a site group
    // they are not in, which they are not even told of
    [Fact]
    public async Task SomebodyElsesGroupIsOutOfReach() => await Run(async (conn, u, category) =>
    {
        var theirs = await CreateGroup(conn, u.Admin);
        await Do(conn, "add_group_member", u.Admin, theirs, u.Friend);

        foreach (var group in (Guid[])[theirs, u.OutsiderGroup])
        {
            Assert.Equal(["unknown_group"], await Share(conn, u.Friend, category, group));
            Assert.Equal(AccessOutcome.UnknownGroup, await Do(conn, "request_category_share", u.Friend, category, group));
            Assert.Null(await Sharing(conn, u.Friend, category, group));
        }
    });

    [Fact]
    public async Task APermissionToShareTheLibraryDoesNotReachWhatIsOwned() => await Run(async (conn, u, category) =>
    {
        // Both can see it, so all that stops them is whose it is
        await SetPerson(conn, u.Friend, category, u.Both, true);

        Assert.Equal(["not_found"], await Share(conn, u.Both, category));
        Assert.Null(await Sharing(conn, u.Both, category, u.FriendGroup));
        Assert.Equal(AccessOutcome.NotFound, await SetPerson(conn, u.Both, category, u.Both, false));
        Assert.Equal(AccessOutcome.NotFound, await Do(conn, "request_category_share", u.Both, category, u.FriendGroup));
    });

    // whoever has the link sees it, so it is published, for as long as that works
    [Theory]
    [InlineData("revoked_at = NOW()")]
    [InlineData("expires = NOW()")]
    public async Task ALinkThatWorksMakesItNoDraft(string ending) => await Run(async (conn, u, category) =>
    {
        Assert.True(await IsDraft(conn, category));

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT media.create_share_link(@user, uuidv7(), @category, UUID_SEND(uuidv7()), '\\x01', NULL, NULL);",
            new { user = u.Friend, category }));
        Assert.False(await IsDraft(conn, category));

        await conn.ExecuteAsync($"UPDATE media.share_link SET {ending} WHERE category_id = @category;", new { category });
        Assert.True(await IsDraft(conn, category));
    });

    [Fact]
    public async Task SharingWithNobodyMakesItADraftAgain() => await Run(async (conn, u, category) =>
    {
        await Share(conn, u.Friend, category, await CreateGroup(conn, u.Friend));
        Assert.False(await IsDraft(conn, category));

        Assert.Equal(["applied"], await Share(conn, u.Friend, category));
        Assert.True(await IsDraft(conn, category));
        Assert.True(await Sees(conn, u.Friend, category));

        // the admins are never left out of it
        Assert.Contains(Constants.GROUP_ADMIN, await conn.QueryAsync<Guid>("SELECT group_id FROM media.category_group WHERE category_id = @category;", new { category }));
    });

    // ------------------------------------------------------------------ hiding a photo

    [Fact]
    public async Task AnOwnerHidesAPhotoFromAGroupOrFromEverybody() => await Run(async (conn, u, category) =>
    {
        var group = await CreateGroup(conn, u.Friend);
        var other = await CreateGroup(conn, u.Friend, "other");

        await Do(conn, "add_group_member", u.Friend, group, u.Both);
        await Share(conn, u.Friend, category, group, other);
        await Own(conn, u.Friend, category, u.Spare.Id);

        Assert.True(await SeesPhoto(conn, u.Both, u.Spare.Id));

        Assert.Equal(["applied"], await Restrict(conn, u.Friend, u.Spare.Id, other));
        Assert.False(await SeesPhoto(conn, u.Both, u.Spare.Id));

        Assert.Equal(["applied"], await Restrict(conn, u.Friend, u.Spare.Id, group));
        Assert.True(await SeesPhoto(conn, u.Both, u.Spare.Id));

        // from everybody but themselves and the admins
        Assert.Equal(["applied"], await Restrict(conn, u.Friend, u.Spare.Id));
        Assert.False(await SeesPhoto(conn, u.Both, u.Spare.Id));
        Assert.True(await SeesPhoto(conn, u.Friend, u.Spare.Id));
        Assert.Contains(Constants.GROUP_ADMIN, await conn.QueryAsync<Guid>("SELECT group_id FROM media.media_group WHERE media_id = @id;", new { id = u.Spare.Id }));

        // each is told of what they could change: theirs, or the library's
        Assert.Equal([u.Spare.Id], await Restricted(conn, u.Friend));
        Assert.Equal([u.AdminOnly.Id], await Restricted(conn, u.Both));

        // an admin hiding it from everybody, themselves included, could not tell that they had
        Assert.Equal(["no_groups"], await Restrict(conn, u.Admin, u.Spare.Id));
    });

    // ------------------------------------------------------------------ groups

    [Fact]
    public async Task OnlySomebodyWithSomethingToShareMakesGroups() => await Run(async (conn, u, category) =>
    {
        Assert.Equal(AccessOutcome.NotAllowed, await TryCreateGroup(conn, u.Both, "no"));
        Assert.Empty(await conn.QueryAsync<Guid>("SELECT id FROM media.get_people(@user);", new { user = u.Both }));

        // losing the role does not lose the groups that say who sees what they made
        await conn.ExecuteAsync("RESET ROLE; DELETE FROM media.user_role WHERE user_id = @user; SET LOCAL ROLE svc_maw_media;", new { user = u.Friend });
        Assert.Equal(AccessOutcome.Applied, await TryCreateGroup(conn, u.Friend, "still"));
    });

    [Fact]
    public async Task ANameIsTakenOnlyByTheirOwnGroups() => await Run(async (conn, u, category) =>
    {
        Assert.Equal(AccessOutcome.Applied, await TryCreateGroup(conn, u.Friend, u.FriendGroupName));
        Assert.Equal(AccessOutcome.DuplicateName, await TryCreateGroup(conn, u.Friend, $" {u.FriendGroupName.ToUpperInvariant()} "));

        // the name of a group they have and are never shown
        Assert.Equal(AccessOutcome.Applied, await TryCreateGroup(conn, u.Friend, "personal"));

        var other = await CreateGroup(conn, u.Friend, "other");
        Assert.Equal(AccessOutcome.DuplicateName, await Rename(conn, u.Friend, other, u.FriendGroupName));
        Assert.Equal(AccessOutcome.Applied, await Rename(conn, u.Friend, other, "Other"));
    });

    [Fact]
    public async Task OnlyItsOwnerRunsAGroup() => await Run(async (conn, u, category) =>
    {
        var group = await CreateGroup(conn, u.Friend);
        await Do(conn, "add_group_member", u.Friend, group, u.Both);

        // a site group is nobody's to run here either, not even an admin's
        foreach (var (user, id) in ((Guid, Guid)[])[(u.Both, group), (u.Admin, group), (u.Friend, u.FriendGroup), (u.Admin, u.FriendGroup)])
        {
            Assert.Equal(AccessOutcome.NotFound, await Rename(conn, user, id, "mine now"));
            Assert.Equal(AccessOutcome.NotFound, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.delete_own_group(@user, @id);", new { user, id }));
            Assert.Equal(AccessOutcome.NotFound, await Do(conn, "add_group_member", user, id, u.Admin));
            Assert.Empty(await conn.QueryAsync<Guid>("SELECT id FROM media.get_group_members(@user, @id);", new { user, id }));
        }

        Assert.Equal(AccessOutcome.NotFound, await Do(conn, "remove_group_member", u.Admin, group, u.Both));
        Assert.Equal(AccessOutcome.NotFound, await Do(conn, "remove_group_member", u.Friend, u.FriendGroup, u.Friend));
        Assert.Equal([u.Both], await conn.QueryAsync<Guid>("SELECT id FROM media.get_group_members(@user, @id);", new { user = u.Friend, id = group }));
    });

    [Fact]
    public async Task AMemberIsToldWhoseGroupItIsAndCanLeave() => await Run(async (conn, u, category) =>
    {
        var group = await CreateGroup(conn, u.Friend);
        await Do(conn, "add_group_member", u.Friend, group, u.Both);
        await Share(conn, u.Friend, category, group);

        Assert.Equal((u.Friend, 1L, 1L), await Listed(conn, u.Friend, group));
        Assert.Equal((u.Friend, null, null), await Listed(conn, u.Both, group));

        // the site's groups only for somebody who can ask to share with them
        Assert.NotNull(await Listed(conn, u.Friend, u.FriendGroup));
        Assert.Null(await Listed(conn, u.Both, u.FriendGroup));

        Assert.Equal(AccessOutcome.Applied, await Do(conn, "remove_group_member", u.Both, group, u.Both));
        Assert.False(await Sees(conn, u.Both, category));
        Assert.Null(await Listed(conn, u.Both, group));
    });

    // its members are for its owner to know
    [Fact]
    public async Task TwoPeopleInSomebodysGroupAreNotShownEachOther() => await Run(async (conn, u, category) =>
    {
        var group = await CreateGroup(conn, u.Admin);

        // an admin knows everybody
        await Do(conn, "add_group_member", u.Admin, group, u.Friend);
        await Do(conn, "add_group_member", u.Admin, group, u.Outsider);

        var known = (await conn.QueryAsync<Guid>("SELECT id FROM media.get_people(@user);", new { user = u.Friend })).ToList();

        Assert.Contains(u.Admin, known);
        Assert.Contains(u.Both, known);
        Assert.DoesNotContain(u.Outsider, known);
        Assert.DoesNotContain(u.Friend, known);
    });

    [Fact]
    public async Task DeletingAGroupEndsWhatItShowedButNeverUnhidesAPhoto() => await Run(async (conn, u, category) =>
    {
        var group = await CreateGroup(conn, u.Friend);

        await Do(conn, "add_group_member", u.Friend, group, u.Both);
        await Share(conn, u.Friend, category, group);
        await Own(conn, u.Friend, category, u.Spare.Id);
        await Restrict(conn, u.Friend, u.Spare.Id, group);

        Assert.Equal(AccessOutcome.InUse, await Delete());

        await conn.ExecuteAsync("SELECT media.clear_media_groups(@user, ARRAY[@media]);", new { user = u.Friend, media = u.Spare.Id });

        Assert.Equal(AccessOutcome.Applied, await Delete());
        Assert.False(await Sees(conn, u.Both, category));
        Assert.True(await Sees(conn, u.Friend, category));

        Task<AccessOutcome> Delete() => conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.delete_own_group(@user, @group);", new { user = u.Friend, group });
    });

    [Fact]
    public async Task ASiteGroupSomebodyAskedAboutCanStillBeDeleted() => await Run(async (conn, u, category) =>
    {
        var group = Guid.CreateVersion7();

        await conn.ExecuteAsync(
            "SELECT media.create_group(@admin, @group, @name); INSERT INTO media.user_group (user_id, group_id, created, created_by) VALUES (@friend, @group, NOW(), @admin);",
            new { admin = u.Admin, group, name = $"{u.Tag} doomed", friend = u.Friend });

        Assert.Equal(AccessOutcome.Applied, await Do(conn, "request_category_share", u.Friend, category, group));
        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.delete_group(@admin, @group);", new { admin = u.Admin, group }));
    });

    // everything that changes something, by somebody whose role and content are still there
    [Fact]
    public async Task SomebodyDisabledCanDoNoneOfIt() => await Run(async (conn, u, category) =>
    {
        var group = await CreateGroup(conn, u.Friend);
        await Do(conn, "add_group_member", u.Friend, group, u.Both);
        await Do(conn, "request_category_share", u.Friend, category, u.FriendGroup);

        await conn.ExecuteAsync("RESET ROLE; UPDATE media.user SET disabled_at = NOW() WHERE id = @user; SET LOCAL ROLE svc_maw_media;", new { user = u.Friend });

        AccessOutcome[] outcomes =
        [
            await TryCreateGroup(conn, u.Friend, "no"),
            await Rename(conn, u.Friend, group, "no"),
            await Do(conn, "add_group_member", u.Friend, group, u.Admin),
            await Do(conn, "remove_group_member", u.Friend, group, u.Both),
            await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.delete_own_group(@user, @group);", new { user = u.Friend, group }),
            await SetPerson(conn, u.Friend, category, u.Both, true),
            await Do(conn, "cancel_share_request", u.Friend, category, u.FriendGroup),
            await Do(conn, "request_category_share", u.Friend, category, u.FriendGroup)
        ];

        Assert.DoesNotContain(AccessOutcome.Applied, outcomes);
        Assert.Equal(["not_admin"], await Share(conn, u.Friend, category, group));
        Assert.Null(await Listed(conn, u.Friend, group));
        Assert.Empty(await conn.QueryAsync<Guid>("SELECT id FROM media.get_people(@user);", new { user = u.Friend }));
    });

    // ------------------------------------------------------------------ telling clients that sync

    // joining a group brings categories older than their last sync, and leaving takes some away
    [Fact]
    public async Task JoiningOrLeavingAGroupTellsTheMemberToStartOver() => await Run(async (conn, u, _) =>
    {
        var group = await CreateGroup(conn, u.Friend);
        Assert.Equal([], await Told(conn, u));

        await Do(conn, "add_group_member", u.Friend, group, u.Both);
        Assert.Equal([u.Both], await Told(conn, u));

        // nothing changed, so nothing is said
        await Do(conn, "add_group_member", u.Friend, group, u.Both);
        Assert.Equal([], await Told(conn, u));

        await Do(conn, "remove_group_member", u.Friend, group, u.Both);
        Assert.Equal([u.Both], await Told(conn, u));

        await Do(conn, "add_group_member", u.Friend, group, u.Both);
        await Told(conn, u);
        await conn.ExecuteScalarAsync<int>("SELECT media.delete_own_group(@user, @group);", new { user = u.Friend, group });
        Assert.Equal([u.Both], await Told(conn, u));

        await conn.ExecuteAsync("SELECT media.set_user_groups(@admin, @user, ARRAY[@group]);", new { admin = u.Admin, user = u.Outsider, group = u.FriendGroup });
        Assert.Equal([u.Outsider], await Told(conn, u));
    });

    // gaining one is told by its modified
    [Fact]
    public async Task OnlyThoseWhoLoseACategoryAreToldToStartOver() => await Run(async (conn, u, category) =>
    {
        var one = await CreateGroup(conn, u.Friend, "one");
        var two = await CreateGroup(conn, u.Friend, "two");
        await Do(conn, "add_group_member", u.Friend, one, u.Both);
        await Do(conn, "add_group_member", u.Friend, two, u.Both);
        await Told(conn, u);

        await Share(conn, u.Friend, category, one);
        Assert.Equal([], await Told(conn, u));

        // still seen, through the other
        await Share(conn, u.Friend, category, two);
        Assert.Equal([], await Told(conn, u));

        await Share(conn, u.Friend, category);
        Assert.Equal([u.Both], await Told(conn, u));

        await SetPerson(conn, u.Friend, category, u.Both, true);
        Assert.Equal([], await Told(conn, u));

        await SetPerson(conn, u.Friend, category, u.Both, false);
        Assert.Equal([u.Both], await Told(conn, u));
    });

    // ------------------------------------------------------------------ helpers

    // who has been told to start over since this was last asked
    static async Task<List<Guid>> Told(NpgsqlConnection conn, Universe u) =>
        (await conn.QueryAsync<Guid>(
            """
            WITH told AS (SELECT id FROM media.user WHERE id = ANY(@users) AND access_changed IS NOT NULL)
            UPDATE media.user x SET access_changed = NULL FROM told WHERE told.id = x.id RETURNING x.id;
            """,
            new { users = (Guid[])[u.Admin, u.Friend, u.Both, u.Outsider] })).ToList();

    // the functions that take two ids after the caller's
    static Task<AccessOutcome> Do(NpgsqlConnection conn, string function, Guid user, Guid first, Guid second) =>
        conn.ExecuteScalarAsync<AccessOutcome>($"SELECT media.{function}(@user, @first, @second);", new { user, first, second });

    static Task<AccessOutcome> SetPerson(NpgsqlConnection conn, Guid user, Guid category, Guid person, bool shared) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.set_category_person(@user, @category, @person, @shared);", new { user, category, person, shared });

    static Task<AccessOutcome> Decide(NpgsqlConnection conn, Guid user, Guid category, Guid group, bool approve) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.decide_share_request(@user, @category, @group, @approve);", new { user, category, group, approve });

    static Task<AccessOutcome> TryCreateGroup(NpgsqlConnection conn, Guid user, string name) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.create_own_group(@user, uuidv7(), @name);", new { user, name });

    static Task<AccessOutcome> Rename(NpgsqlConnection conn, Guid user, Guid group, string name) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.update_own_group(@user, @group, @name);", new { user, group, name });

    static async Task<Guid> CreateGroup(NpgsqlConnection conn, Guid user, string name = "hiking friends")
    {
        var id = Guid.CreateVersion7();

        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.create_own_group(@user, @id, @name);", new { user, id, name }));

        return id;
    }

    static async Task<List<string>> Share(NpgsqlConnection conn, Guid user, Guid category, params Guid[] groups) =>
        (await conn.QueryAsync<string>("SELECT DISTINCT outcome FROM media.set_category_groups(@user, @category, @groups);", new { user, category, groups })).ToList();

    static async Task<List<string>> Restrict(NpgsqlConnection conn, Guid user, Guid media, params Guid[] groups) =>
        (await conn.QueryAsync<string>("SELECT DISTINCT outcome FROM media.set_media_groups(@user, ARRAY[@media], @groups);", new { user, media, groups })).ToList();

    static async Task<List<Guid>> Restricted(NpgsqlConnection conn, Guid user) =>
        (await conn.QueryAsync<Guid>("SELECT media_id FROM media.get_restricted_media(@user);", new { user })).ToList();

    static async Task<(bool, bool, string?)?> Sharing(NpgsqlConnection conn, Guid user, Guid category, Guid group) =>
        await conn.QuerySingleOrDefaultAsync<(bool, bool, string?)?>(
            "SELECT is_shared, needs_review, request FROM media.get_category_sharing(@user, @category) WHERE id = @group;",
            new { user, category, group });

    static async Task<(Guid?, long?, long?)?> Listed(NpgsqlConnection conn, Guid user, Guid group) =>
        await conn.QuerySingleOrDefaultAsync<(Guid?, long?, long?)?>(
            "SELECT owner_id, member_count, category_count FROM media.get_own_groups(@user) WHERE id = @group;",
            new { user, group });

    // for one category, as an admin is told of what other tests ask for meanwhile
    static async Task<List<(Guid, Guid)>> Requests(NpgsqlConnection conn, Guid user, Guid category) =>
        (await conn.QueryAsync<(Guid, Guid)>("SELECT category_id, group_id FROM media.get_share_requests(@user) WHERE category_id = @category;", new { user, category })).ToList();

    static Task<bool> Sees(NpgsqlConnection conn, Guid user, Guid category) =>
        conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.user_category WHERE user_id = @user AND category_id = @category);", new { user, category });

    static Task<bool> SeesPhoto(NpgsqlConnection conn, Guid user, Guid media) =>
        conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.user_media WHERE user_id = @user AND media_id = @media);", new { user, media });

    static Task<bool> IsDraft(NpgsqlConnection conn, Guid category) =>
        conn.ExecuteScalarAsync<bool>("SELECT media.get_is_draft(@category);", new { category });

    static Task<int> Own(NpgsqlConnection conn, Guid user, Guid category, Guid media) =>
        conn.ExecuteAsync(
            "UPDATE media.media SET owner_id = @user WHERE id = @media; UPDATE media.category_media SET category_id = @category WHERE media_id = @media;",
            new { user, category, media });

    async Task Run(Func<NpgsqlConnection, Universe, Guid, Task> run, params string[] more)
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);
        var category = Guid.CreateVersion7();

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);
        await using var tran = await conn.BeginTransactionAsync(token);

        // Both holds category:share, to show that it does not reach what somebody owns
        await conn.ExecuteAsync(
            """
            INSERT INTO media.role (id, name, description, created, created_by) VALUES
                (@role,  'test ' || @role,  'test', NOW(), @by),
                (@other, 'test ' || @other, 'test', NOW(), @by);
            INSERT INTO media.role_permission (role_id, permission_code, created, created_by) SELECT @role, p, NOW(), @by FROM UNNEST(@permissions) p;
            INSERT INTO media.role_permission (role_id, permission_code, created, created_by) VALUES (@other, 'category:share', NOW(), @by);
            INSERT INTO media.user_role (user_id, role_id, created, created_by) VALUES (@friend, @role, NOW(), @by), (@both, @other, NOW(), @by);

            SET LOCAL ROLE svc_maw_media;

            SELECT media.create_category(@friend, @category, 'Presidential Traverse', '2027-07-04');
            """,
            new
            {
                role = Guid.CreateVersion7(),
                other = Guid.CreateVersion7(),
                by = Constants.USER_ADMIN,
                permissions = (string[])[Permissions.CategoryCreate, .. more],
                friend = u.Friend,
                both = u.Both,
                category
            });

        await run(conn, u, category);
    }
}
