using System.Text.RegularExpressions;
using Dapper;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Npgsql;

namespace MawMedia.Services.Tests;

// who may change what: every function that needs a permission, called as each kind of user.
// see docs/content-management.md, sections 3.1 and 8.
//
// each call is made as the api's own database account, in a transaction that is rolled
// back, so one RestrictionUniverse serves a whole row of the matrix.  its Friend is who
// is given permissions: they see its category and the media in it that are not restricted,
// and have none to begin with.
public class WriteAccessTests
{
    readonly TestFixture _fixture;

    public WriteAccessTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    // Allowed is sql, true when the function did not turn the caller away.  for the ones
    // about places, that is any other answer: they fail for reasons of their own
    //
    // NeedsSight: it changes a category or a media, which the caller has to be able to see.
    // OwnerMay: owning the category and the media is enough
    sealed record Rule(string Permission, string Allowed, bool NeedsSight = true, bool OwnerMay = false);

    static readonly Dictionary<string, Rule> _rules = new()
    {
        ["set_media_gps_override"] = new(Permissions.GpsEdit, "media.set_media_gps_override(@user, @media, uuidv7(), -61.5, -31.5) = 0", OwnerMay: true),
        ["clear_media_gps_override"] = new(Permissions.GpsEdit, "media.clear_media_gps_override(@user, @media) = 0", OwnerMay: true),
        ["bulk_set_media_gps_override"] = new(Permissions.GpsEdit, "media.bulk_set_media_gps_override(@user, ARRAY[@media], uuidv7(), -61.5, -31.5) = 0", OwnerMay: true),
        ["bulk_clear_media_gps_override"] = new(Permissions.GpsEdit, "media.bulk_clear_media_gps_override(@user, ARRAY[@media]) = 0", OwnerMay: true),

        ["set_category_teaser"] = new(Permissions.CategoryEdit, "media.set_category_teaser(@user, @category, @media) = 0", OwnerMay: true),

        ["update_category"] = new(Permissions.CategoryEdit, "media.update_category(@user, @category, 'renamed', '2001-01-02') = 0", OwnerMay: true),
        ["create_category"] = new(Permissions.CategoryCreate, "media.create_category(@user, uuidv7(), 'new', '2001-01-02') = 0", NeedsSight: false),

        ["set_category_groups"] = new(Permissions.CategoryShare, "(SELECT outcome FROM media.set_category_groups(@user, @category, @groups)) = 'applied'", OwnerMay: true),
        ["create_share_link"] = new(Permissions.CategoryShare, "media.create_share_link(@user, uuidv7(), @category, UUID_SEND(uuidv7()), '\\x01', NULL, NULL) = 0", OwnerMay: true),
        // showing them, as its cover would refuse hiding
        ["set_category_hide_locations"] = new(Permissions.CategoryShare, "media.set_category_hide_locations(@user, @category, FALSE) = 0", OwnerMay: true),
        ["get_category_groups"] = new(Permissions.CategoryShare, "(SELECT result FROM media.get_category_groups(@user, @category)) = 0", OwnerMay: true),
        ["set_media_groups"] = new(Permissions.CategoryShare, "(SELECT outcome FROM media.set_media_groups(@user, ARRAY[@media], @groups)) = 'applied'", OwnerMay: true),
        ["get_media_groups"] = new(Permissions.CategoryShare, "(SELECT result FROM media.get_media_groups(@user, @media)) = 0", OwnerMay: true),
        // skips what the caller may not change rather than refusing: see ClearingARestriction below
        ["clear_media_groups"] = new(Permissions.CategoryShare, "media.clear_media_groups(@user, ARRAY[@media]) = 0", NeedsSight: false, OwnerMay: true),
        ["get_groups"] = new(Permissions.CategoryShare, "EXISTS (SELECT 1 FROM media.get_groups(@user))", NeedsSight: false),

        ["set_place_cover"] = new(Permissions.PlaceEdit, "media.set_place_cover(@user, @place, @media, uuidv7()) <> 1", NeedsSight: false),
        ["clear_place_cover"] = new(Permissions.PlaceEdit, "media.clear_place_cover(@user, @place) <> 1", NeedsSight: false),
        ["set_place_parent"] = new(Permissions.PlaceEdit, "media.set_place_parent(@user, @place, NULL) <> 1", NeedsSight: false),
        ["merge_places"] = new(Permissions.PlaceEdit, "(SELECT result FROM media.merge_places(@user, @place, uuidv7())) <> 1", NeedsSight: false),
        ["set_landmark_class_hidden"] = new(Permissions.PlaceEdit, "media.set_landmark_class_hidden(@user, 'Q0', TRUE) <> 1", NeedsSight: false),
    };

    // every other function that writes, and why it is not in the matrix
    static readonly HashSet<string> _others =
    [
        // admins and whoever manages users: AccessTests, SignInTests
        "approve_sign_in", "create_group", "create_role", "create_sign_in_link", "create_user", "delete_group", "delete_role",
        "reject_sign_in", "set_user_disabled", "set_user_groups", "set_user_roles", "update_group", "update_role",

        // people's own groups, and sharing what is theirs: SharingTests
        "add_group_member", "cancel_share_request", "create_own_group", "decide_share_request", "delete_own_group",
        "remove_group_member", "request_category_share", "set_category_person", "update_own_group",

        // for admins, with no permission for it: CategoryOwnershipTests
        "set_category_owner",

        // about the caller themselves, whoever they are, or somebody not yet signed in
        "add_comment", "attach_sign_in", "confirm_sign_in", "create_external_identity", "create_sign_in_code", "remove_sign_in",
        "create_clan", "delete_clan", "set_clan_persons", "update_clan",
        "favorite_category", "favorite_media", "favorite_person",

        // the jobs and maw-media-ai, which act as an admin
        "delete_faces", "delete_persons", "fix_inaccurate_location", "set_landmark_cell_failure", "set_landmark_cell_result",
        "set_landmark_classes", "set_location_metadata", "set_point_of_interest", "sync_faces", "sync_person_statuses", "sync_persons",

        // letting people in: InvitationTests
        "accept_invitation", "create_invitation", "revoke_invitation",

        // by which link rather than which category: ShareLinkTests
        "revoke_share_link", "update_share_link",

        // for whoever has a link that offers it: ShareLinkJoinTests
        "join_share_link",

        // for whoever has a link, and notes only when: SharedRoutesTests
        "open_share_link",

        // adding photos to a category, and approving them: SubmissionTests
        "add_category_media", "approve_category_media", "decline_category_media", "move_category_media", "remove_category_media", "set_category_contribute",

        // files people send, by whose they are, and the api itself once they are here: UploadTests
        "create_upload", "delete_abandoned_uploads", "delete_upload", "finish_upload", "set_upload_progress",

        // by who has a claim on the work, which are programs rather than people: ProcessingTests
        "claim_processing_task", "complete_processing_task", "fail_processing_task", "note_processor", "renew_processing_claim",

        // by the job that makes second copies, which is no person either: UploadArchiverTests
        "set_upload_archived",

        // for admins, with no permission for it: ProcessingTests
        "retry_processing_tasks",

        // called only by other functions
        "assign_location_place", "close_group_invitations", "ensure_category_teaser", "ensure_personal_group", "let_in", "mark_access_changed", "publish_media", "resolve_place", "use_sign_in_token"
    ];

    public static TheoryData<string> Functions => [.. _rules.Keys];

    [Theory]
    [MemberData(nameof(Functions))]
    public async Task OnlyThoseWhoMay(string function)
    {
        var rule = _rules[function];
        var u = await RestrictionUniverse.Create(_fixture);
        string[] permission = [rule.Permission];

        Assert.True(await Allowed(u.Admin), "an admin");
        Assert.True(await Allowed(u.Friend, permission), "somebody with the permission");
        Assert.False(await Allowed(u.Friend), "somebody who can only look");
        Assert.False(await Allowed(u.Friend, [.. Permissions.All.Except(permission)]), "somebody with every other permission");
        Assert.False(await Allowed(u.Friend, permission, "UPDATE media.user SET disabled_at = NOW() WHERE id = @user;"), "somebody disabled");
        Assert.False(await Allowed(Guid.CreateVersion7()), "somebody unknown");
        Assert.Equal(!rule.NeedsSight, await Allowed(u.Outsider, permission));

        // in the group that is shown everything, which is not the role that may do everything
        Assert.False(await Allowed(u.Both), "somebody in a group for admins");

        const string own = "UPDATE media.category SET owner_id = @user WHERE id = @category; UPDATE media.media SET owner_id = @user WHERE id = @media;";
        const string others = "UPDATE media.category SET owner_id = @outsider, created_by = @user WHERE id = @category; UPDATE media.media SET owner_id = @outsider, created_by = @user WHERE id = @media;";

        Assert.Equal(rule.OwnerMay, await Allowed(u.Friend, [], own));
        Assert.False(await Allowed(u.Outsider, [], own), "an owner who cannot see it");
        Assert.False(await Allowed(u.Friend, [], $"{own} UPDATE media.user SET disabled_at = NOW() WHERE id = @user;"), "a disabled owner");

        // what somebody owns is out of reach of a permission, though not of an admin
        Assert.Equal(!rule.NeedsSight, await Allowed(u.Friend, permission, others));
        Assert.True(await Allowed(u.Admin, [], others), "an admin, with what somebody else owns");

        Task<bool> Allowed(Guid user, string[]? permissions = null, string? setup = null) => As(
            user,
            permissions ?? [],
            conn => conn.ExecuteScalarAsync<bool>(
                $"SELECT COALESCE({rule.Allowed}, FALSE);",
                new { user, media = u.Spare.Id, category = u.Category, place = u.Place, groups = new[] { u.AdminGroup, u.FriendGroup } }),
            setup,
            u);
    }

    // so that a new one cannot be forgotten
    [Fact]
    public async Task EveryFunctionThatWritesIsAccountedFor()
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        var functions = await conn.QueryAsync<(string Name, string Source)>(
            "SELECT p.proname, p.prosrc FROM pg_proc p WHERE p.pronamespace = 'media'::regnamespace;");

        var writing = functions
            .Where(f => Regex.IsMatch(f.Source, @"\b(INSERT\s+INTO|UPDATE|DELETE\s+FROM|MERGE\s+INTO)\s+media\.", RegexOptions.IgnoreCase))
            .Select(f => f.Name)
            .ToHashSet();

        Assert.Equal([], writing.Except(_rules.Keys).Except(_others).Order());
        Assert.Equal([], _others.Except(writing).Order());
    }

    // a photo in somebody's category is not thereby theirs to edit, only to take out again
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwningACategoryDoesNotReachThePhotosOfOthers(bool ownsMedia)
    {
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Equal(ownsMedia, await As(
            u.Friend,
            [],
            conn => conn.ExecuteScalarAsync<bool>(
                "SELECT media.set_media_gps_override(@user, @media, uuidv7(), -61.5, -31.5) = 0;",
                new { user = u.Friend, media = u.Spare.Id }),
            ownsMedia
                ? "UPDATE media.media SET owner_id = @user WHERE id = @media;"
                : "UPDATE media.category SET owner_id = @user WHERE id = @category;",
            u));
    }

    [Fact]
    public async Task ABulkGpsChangeSkipsWhatTheCallerCannotSee()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        var changed = await As(u.Friend, [Permissions.GpsEdit], async conn =>
        {
            Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
                "SELECT media.bulk_set_media_gps_override(@user, @media, uuidv7(), -61.5, -31.5);",
                new { user = u.Friend, media = new[] { u.Spare.Id, u.AdminOnly.Id, Guid.CreateVersion7() } }));

            return await WithOverride(conn, u);
        });

        Assert.Equal([u.Spare.Id], changed);
    }

    // rather than changing the rest, and looking as if it had all worked
    [Fact]
    public async Task ABulkGpsChangeIsRefusedWholeForAPhotoTheCallerCanSeeButNotChange()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        var changed = await As(
            u.Friend,
            [],
            async conn =>
            {
                Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
                    "SELECT media.bulk_set_media_gps_override(@user, @media, uuidv7(), -61.5, -31.5);",
                    new { user = u.Friend, media = new[] { u.Spare.Id, u.Open.Id } }));

                return await WithOverride(conn, u);
            },
            // Spare is theirs, and Open is not
            "UPDATE media.media SET owner_id = @user WHERE id = @media;",
            u);

        Assert.Empty(changed);
    }

    [Fact]
    public async Task ClearingARestrictionLeavesThoseTheCallerCannotSee()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Equal(1, await StillRestricted(u.Friend));
        Assert.Equal(0, await StillRestricted(u.Admin));

        Task<int> StillRestricted(Guid user) => As(user, [Permissions.CategoryShare], async conn =>
        {
            await conn.ExecuteAsync("SELECT media.clear_media_groups(@user, ARRAY[@media]);", new { user, media = u.AdminOnly.Id });

            return await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM media.media_group WHERE media_id = @id;", new { id = u.AdminOnly.Id });
        });
    }

    [Fact]
    public async Task OnlyAnAdminIsToldAboutRestrictedPhotosTheyCannotSee()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Equal([u.AdminOnly.Id, u.OutsiderOnly.Id], await Restricted(u.Admin));
        Assert.Equal([u.AdminOnly.Id], await Restricted(u.Both));
        Assert.Empty(await Restricted(u.Friend));

        Task<List<Guid>> Restricted(Guid user) => As(user, [Permissions.CategoryShare], async conn =>
            (await conn.QueryAsync<Guid>(
                "SELECT media_id FROM media.get_restricted_media(@user, @category) ORDER BY media_slug;",
                new { user, category = u.Category })).ToList());
    }

    // nothing would tell an admin that something had gone
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyAnAdminCanHideSomethingFromTheAdmins(bool isAdmin)
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var user = isAdmin ? u.Admin : u.Friend;
        var groups = new[] { isAdmin ? u.AdminGroup : u.FriendGroup };

        var kept = await As(
            user,
            [Permissions.CategoryShare],
            async conn =>
            {
                var param = new { user, media = u.Spare.Id, category = u.Category, groups, admins = Constants.GROUP_ADMIN };

                Assert.Equal("applied", await conn.ExecuteScalarAsync<string>("SELECT outcome FROM media.set_media_groups(@user, ARRAY[@media], @groups);", param));

                var onMedia = await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.media_group WHERE media_id = @media AND group_id = @admins);", param);
                var recorded = await conn.ExecuteScalarAsync<bool>("SELECT detail->'to' @> JSONB_BUILD_ARRAY(JSONB_BUILD_OBJECT('id', @admins)) FROM media.audit_event WHERE subject_id = @media;", param);

                // so that nothing restricted depends on the groups being taken away
                await conn.ExecuteAsync("SELECT media.clear_media_groups(@user, ARRAY[@media]);", param);

                Assert.Equal("applied", await conn.ExecuteScalarAsync<string>("SELECT outcome FROM media.set_category_groups(@user, @category, @groups);", param));

                var onCategory = await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.category_group WHERE category_id = @category AND group_id = @admins);", param);

                return (onMedia, recorded, onCategory);
            },
            """
            INSERT INTO media.category_group (category_id, group_id, created, created_by) VALUES (@category, @admins, NOW(), @user);

            DELETE FROM media.media_group WHERE media_id IN (SELECT media_id FROM media.category_media WHERE category_id = @category);
            """,
            u);

        Assert.Equal((!isAdmin, !isAdmin, !isAdmin), kept);
    }

    // everybody in it would start getting photos its owner did not choose
    [Fact]
    public async Task OnlyAnAdminCanShareWithAGroupSomebodyElseMade()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        const string owned = "UPDATE media.group SET owner_id = @outsider WHERE id = @outsiderGroup;";

        Assert.Equal((true, "applied"), await Share(u.Admin, u.AdminGroup));
        Assert.Equal((false, "unknown_group"), await Share(u.Friend, u.FriendGroup));

        Task<(bool, string?)> Share(Guid user, Guid own) => As(
            user,
            [Permissions.CategoryShare],
            async conn =>
            {
                var param = new { user, category = u.Category, groups = new[] { u.AdminGroup, own, u.OutsiderGroup }, group = u.OutsiderGroup };

                return (
                    await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.get_groups(@user) WHERE id = @group);", param),
                    await conn.ExecuteScalarAsync<string>("SELECT outcome FROM media.set_category_groups(@user, @category, @groups);", param));
            },
            // what is already restricted to a group being removed would be refused first
            $"{owned} DELETE FROM media.media_group WHERE group_id = @friendGroup;",
            u);
    }

    // the file used to be written, then deleted once the database refused - and it is the
    // same file as the cover the place already had
    [Fact]
    public async Task BeingRefusedACoverLeavesTheOneThatIsThere()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);
        var root = Directory.CreateTempSubdirectory("maw-media-cover-refusal-");

        try
        {
            var assets = root.CreateSubdirectory("assets");
            var covers = root.CreateSubdirectory("covers");
            var photo = new FileInfo(Path.Combine(assets.FullName, AssetPathBuilder.ToRelativeFilePath(u.Open.Path)));
            var cover = Path.Combine(covers.FullName, $"{u.Place}{PlaceCoverStore.EXTENSION}");

            photo.Directory!.Create();
            await File.WriteAllTextAsync(photo.FullName, "another", token);
            await File.WriteAllTextAsync(cover, "the cover", token);

            var repo = new PlaceRepository(
                new FakeLogger<PlaceRepository>(),
                _fixture.DataSource.CreateConnection(),
                new AssetPathBuilder(),
                new FakeHybridCache(),
                new PlaceCoverStore(
                    new FakeLogger<PlaceCoverStore>(),
                    Options.Create(new PlaceCoverConfig { RootDirectory = covers.FullName }),
                    Options.Create(new AssetConfig { RootDirectory = assets.FullName })));

            Assert.Equal(PlaceCoverOutcome.NotAllowed, await repo.SetPlaceCover(u.Friend, u.Place, u.Open.Id, token));
            Assert.Equal("the cover", await File.ReadAllTextAsync(cover, token));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    static async Task<List<Guid>> WithOverride(NpgsqlConnection conn, Universe u) =>
        (await conn.QueryAsync<Guid>(
            "SELECT id FROM media.media WHERE id = ANY(@ids) AND location_override_id IS NOT NULL;",
            new { ids = new[] { u.Open.Id, u.Spare.Id, u.AdminOnly.Id } })).ToList();

    // runs something after giving somebody permissions, as the api's own account, and then
    // undoes all of it
    async Task<T> As<T>(Guid user, string[] permissions, Func<NpgsqlConnection, Task<T>> run, string? setup = null, Universe? u = null)
    {
        var token = TestContext.Current.CancellationToken;

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);
        await using var tran = await conn.BeginTransactionAsync(token);

        if (permissions.Length > 0)
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO media.role (id, name, description, created, created_by) VALUES (@role, 'test ' || @role, 'test', NOW(), @by);
                INSERT INTO media.role_permission (role_id, permission_code, created, created_by) SELECT @role, p, NOW(), @by FROM UNNEST(@permissions) p;
                INSERT INTO media.user_role (user_id, role_id, created, created_by) VALUES (@user, @role, NOW(), @by);
                """,
                new { role = Guid.CreateVersion7(), by = Constants.USER_ADMIN, user, permissions });
        }

        if (setup != null)
        {
            await conn.ExecuteAsync(
                setup,
                new
                {
                    user,
                    category = u!.Category,
                    media = u.Spare.Id,
                    friendGroup = u.FriendGroup,
                    outsider = u.Outsider,
                    outsiderGroup = u.OutsiderGroup,
                    admins = Constants.GROUP_ADMIN
                });
        }

        await conn.ExecuteAsync("SET LOCAL ROLE svc_maw_media;");

        return await run(conn);
    }
}
