using System.Data;
using Dapper;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Npgsql;

namespace MawMedia.Services.Tests;

// adding photos to a category, and approving what others add: docs/content-management.md,
// section 4.10.
//
// as the api's own account, in transactions that are rolled back.  Friend owns a category, and
// shares it with a group of theirs that Both and Outsider are in and may add photos to.  so
// Outsider is the guest here, and Both is everybody else who sees it.
public class SubmissionTests
{
    readonly TestFixture _fixture;

    public SubmissionTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    // ------------------------------------------------------------------ waiting

    // every function that reads something for a user, asked before and after.  a new one is
    // asked too, and has to be given what it needs below
    [Fact]
    public async Task AnUnapprovedPhotoIsInNoReadByAnybodyElse() => await Run(async (conn, u, category, group) =>
    {
        var photo = await Photo(conn, u.Outsider, person: u.Person);
        var functions = await ReadFunctions(conn);

        Assert.Contains(functions, f => f.Name == "get_category_media");

        var before = await ReadAll();

        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Outsider, category, photo));
        Assert.Equal([], Changed(before, await ReadAll()));

        // still not, once declined
        await Decline(conn, u.Friend, category, photo);
        Assert.Equal([], Changed(before, await ReadAll()));

        // and this would have noticed
        Assert.Equal(AccessOutcome.Applied, await Approve(conn, u.Friend, category, null, photo));

        var changed = Changed(before, await ReadAll());

        Assert.Superset(
            new HashSet<string> { "get_category_media", "get_media", "get_media_file", "get_categories", "get_stats", "get_media_gps", "get_metadata", "get_media_faces", "get_person_media" },
            changed.ToHashSet());

        async Task<Dictionary<string, string>> ReadAll()
        {
            var results = new Dictionary<string, string>();

            foreach (var (name, required, optional) in functions)
            {
                // these two insist on being told which
                string[][] calls = name is "get_media_file" or "get_media_gps"
                    ? [[.. required, .. optional]]
                    : [required, [.. required, .. optional]];

                foreach (var args in calls)
                {
                    results[$"{name}({string.Join(',', args)})"] = await conn.ExecuteScalarAsync<string>(
                        $"SELECT COALESCE(STRING_AGG(r::TEXT, E'\\n' ORDER BY r::TEXT), '') FROM media.{name}({string.Join(", ", args.Select(a => $"{a} => {Argument(a)}"))}) r;",
                        new { user = u.Both, category, media = photo, person = u.Person, place = u.Place, face = u.OpenFace, group }) ?? "";
                }
            }

            return results;
        }

        List<string> Changed(Dictionary<string, string> was, Dictionary<string, string> now) =>
            now
                .Where(r => r.Key.StartsWith("get_random_media", StringComparison.Ordinal)
                    ? r.Value.Contains(photo.ToString(), StringComparison.Ordinal)
                    : r.Value != was[r.Key])
                .Select(r => r.Key[..r.Key.IndexOf('(', StringComparison.Ordinal)])
                .Distinct()
                .ToList();
    });

    [Fact]
    public async Task AWaitingPhotoIsSeenByItsOwnerAndWhoeverDecides() => await Run(async (conn, u, category, _) =>
    {
        var photo = await Photo(conn, u.Outsider);
        await Add(conn, u.Outsider, category, photo);

        Assert.True(await SeesFile(conn, u.Outsider, photo));
        Assert.True(await SeesFile(conn, u.Friend, photo));
        Assert.True(await SeesFile(conn, u.Admin, photo));
        Assert.False(await SeesFile(conn, u.Both, photo));

        // (can decide, is theirs)
        Assert.Equal([(photo, false, true)], await Submissions(conn, u.Outsider));
        Assert.Equal([(photo, true, false)], await Submissions(conn, u.Friend));
        Assert.Contains((photo, true, false), await Submissions(conn, u.Admin));
        Assert.Empty(await Submissions(conn, u.Both));

        Assert.Equal(category, await conn.ExecuteScalarAsync<Guid>("SELECT DISTINCT category_id FROM media.get_media(@user, @photo);", new { user = u.Friend, photo }));

        // asking twice is asking once
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Outsider, category, photo));
        Assert.Single(await Submissions(conn, u.Outsider));
    });

    [Fact]
    public async Task WhoeverRunsItCanHavePhotosWaitWhileTheySortThem() => await Run(async (conn, u, category, _) =>
    {
        var photo = await Photo(conn, u.Friend);

        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.add_category_media(@user, @category, @ids, TRUE);", new { user = u.Friend, category, ids = new[] { photo } }));
        Assert.False(await SeesPhoto(conn, u.Both, photo));

        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Friend, category, photo));
        Assert.True(await SeesPhoto(conn, u.Both, photo));
        Assert.Empty(await Submissions(conn, u.Friend));
    });

    // ------------------------------------------------------------------ who may add

    [Fact]
    public async Task OnlyThoseTheOwnerLetsAddDo() => await Run(async (conn, u, category, group) =>
    {
        var theirs = await Photo(conn, u.Outsider);
        var owners = await Photo(conn, u.Friend);

        Assert.Equal("publish", await Mode(conn, u.Friend, category));
        Assert.Equal("publish", await Mode(conn, u.Admin, category));
        Assert.Equal("submit", await Mode(conn, u.Outsider, category));

        Assert.Equal(AccessOutcome.Applied, await SetContribute(conn, u.Friend, category, group, false));
        Assert.Null(await Mode(conn, u.Outsider, category));
        Assert.Equal(AccessOutcome.NotAllowed, await Add(conn, u.Outsider, category, theirs));

        // what an admin hands out is for the library, not for what somebody owns
        await Permit(conn, u.Outsider, Permissions.CategoryContribute, Permissions.CategoryEdit, Permissions.CategoryShare);
        Assert.Equal(AccessOutcome.NotAllowed, await Add(conn, u.Outsider, category, theirs));

        // which they cannot see, so are not told of
        Assert.Equal(AccessOutcome.NotFound, await Add(conn, u.Outsider, u.Category, theirs));

        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Friend, category, owners));
        Assert.True(await SeesPhoto(conn, u.Both, owners));
    });

    [Fact]
    public async Task AddingToTheLibraryTakesPermissionAndAnAdminApproves() => await Run(async (conn, u, _, _) =>
    {
        var photo = await Photo(conn, u.Both);

        Assert.Equal(AccessOutcome.NotAllowed, await Add(conn, u.Both, u.Category, photo));

        await Permit(conn, u.Both, Permissions.CategoryContribute);
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Both, u.Category, photo));
        Assert.False(await SeesPhoto(conn, u.Friend, photo));

        // correcting what is there is not deciding what others see
        await Permit(conn, u.Friend, Permissions.CategoryEdit, Permissions.CategoryShare);
        Assert.Equal(AccessOutcome.NotFound, await Approve(conn, u.Friend, u.Category, null, photo));
        Assert.Equal(AccessOutcome.NotFound, await Approve(conn, u.Both, u.Category, null, photo));

        Assert.Equal(AccessOutcome.Applied, await Approve(conn, u.Admin, u.Category, null, photo));
        Assert.True(await SeesPhoto(conn, u.Friend, photo));
    });

    // or a friend's photo could be carried off to people the friend did not choose
    [Fact]
    public async Task NobodyAddsAPhotoThatIsNotTheirs() => await Run(async (conn, u, category, _) =>
    {
        var guests = await Photo(conn, u.Outsider);
        var own = await Photo(conn, u.Friend);
        await Add(conn, u.Outsider, category, guests);
        await Approve(conn, u.Friend, category, null, guests);

        var second = Guid.CreateVersion7();
        await conn.ExecuteAsync("SELECT media.create_category(@user, @second, 'another', '2027-07-04');", new { user = u.Friend, second });
        await Permit(conn, u.Friend, Permissions.CategoryEdit, Permissions.CategoryShare);

        Assert.Equal(AccessOutcome.NotFound, await Add(conn, u.Friend, second, guests));
        Assert.Equal(AccessOutcome.NotFound, await Add(conn, u.Friend, second, u.Spare.Id));
        Assert.Equal(AccessOutcome.NotFound, await Add(conn, u.Friend, second, own, Guid.CreateVersion7()));

        // all or nothing
        Assert.False(await SeesPhoto(conn, u.Friend, own));

        // an admin may, were it not in a category already
        await Unfile(conn, u.Spare.Id);
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Admin, second, u.Spare.Id));
    });

    [Fact]
    public async Task OnlySoManyCanWait() => await Run(async (conn, u, category, _) =>
    {
        var photos = await Photos(conn, u.Outsider, 1001);

        Assert.Equal(AccessOutcome.TooManySubmissions, await Add(conn, u.Outsider, category, photos));
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Outsider, category, photos[1..]));
        Assert.Equal(AccessOutcome.TooManySubmissions, await Add(conn, u.Outsider, category, photos[0]));

        // one that was looked at no longer counts
        await Decline(conn, u.Friend, category, photos[1]);
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Outsider, category, photos[0]));
    });

    // or they would be refused once all of them were sent
    [Fact]
    public async Task WhatIsUploadedForApprovalHasItsPlaceFromTheStart() => await Run(async (conn, u, category, _) =>
    {
        var own = Guid.CreateVersion7();
        await conn.ExecuteAsync("SELECT media.create_category(@user, @own, 'own', '2027-07-04');", new { user = u.Admin, own });
        await Permit(conn, u.Outsider, Permissions.CategoryCreate);
        await conn.ExecuteAsync("SELECT media.set_category_owner(@admin, @own, @user);", new { admin = u.Admin, own, user = u.Outsider });
        Assert.Equal("publish", await conn.ExecuteScalarAsync<string>("SELECT media.get_add_media_mode(@user, @own);", new { user = u.Outsider, own }));

        await Uploads(own, "received", 5);
        await Uploads(category, "refused", 5);
        await Uploads(category, "duplicate", 5);
        Assert.Equal(1000, await Room());

        await Uploads(category, "uploading", 400);
        await Uploads(category, "checking", 300);
        await Uploads(category, "received", 299);
        Assert.Equal(1, await Room());

        var (first, second) = (await Photo(conn, u.Outsider, "a"), await Photo(conn, u.Outsider, "b"));
        Assert.Equal(AccessOutcome.TooManySubmissions, await Add(conn, u.Outsider, category, first, second));
        // as far as being let in, which only admins are for now
        Assert.Equal(AccessOutcome.NotAllowed, await Upload(category));
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Outsider, category, first));
        Assert.Equal(AccessOutcome.TooManySubmissions, await Upload(category));

        // where nobody has to approve it
        Assert.Equal(AccessOutcome.NotAllowed, await Upload(own));
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Outsider, own, await Photo(conn, u.Outsider, "c")));

        // one that is made into a photo has the same place, so it is never turned away
        await conn.ExecuteAsync(
            "UPDATE media.upload SET media_id = @second WHERE id = (SELECT id FROM media.upload WHERE category_id = @category AND status = 'received' LIMIT 1);",
            new { second, category });
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Outsider, category, second));
        Assert.Equal(0, await Room());

        await Approve(conn, u.Friend, category, null, second);
        Assert.Equal(1, await Room());

        Task<int> Room() => conn.ExecuteScalarAsync<int>("SELECT media.get_approval_room(@user);", new { user = u.Outsider });

        Task<AccessOutcome> Upload(Guid to) =>
            conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.create_upload(@user, uuidv7(), @to, 'a.jpg', 10, NULL, 1000000);", new { user = u.Outsider, to });

        Task Uploads(Guid to, string status, int count) =>
            conn.ExecuteAsync(
                """
                INSERT INTO media.upload (id, user_id, category_id, status, file_name, file_size, sha256, created, modified)
                SELECT uuidv7(), @user, @to, @status, 'a.jpg', 10, UUID_SEND(uuidv7()), NOW(), NOW()
                FROM GENERATE_SERIES(1, @count);
                """,
                new { user = u.Outsider, to, status, count });
    });

    [Fact]
    public async Task AGroupHasToBeSharedWithBeforeItsPeopleAdd() => await Run(async (conn, u, category, group) =>
    {
        Assert.Equal(AccessOutcome.UnknownGroup, await SetContribute(conn, u.Friend, category, u.FriendGroup, true));
        Assert.Equal(AccessOutcome.UnknownGroup, await SetContribute(conn, u.Friend, category, Constants.GROUP_ADMIN, true));
        Assert.Equal(AccessOutcome.NotFound, await SetContribute(conn, u.Outsider, category, group, true));

        // there category:contribute decides
        Assert.Equal(AccessOutcome.NotFound, await SetContribute(conn, u.Admin, u.Category, u.FriendGroup, true));

        // changing the others leaves it, and sharing again starts over
        await Share(conn, u.Friend, category, group);
        Assert.Equal("submit", await Mode(conn, u.Outsider, category));

        await Share(conn, u.Friend, category);
        await Share(conn, u.Friend, category, group);
        Assert.Null(await Mode(conn, u.Outsider, category));
    });

    // ------------------------------------------------------------------ deciding

    [Fact]
    public async Task ApprovingShowsItToEverybodyWhoSeesTheCategory() => await Run(async (conn, u, category, _) =>
    {
        // named alike, as two cameras do
        var first = await Photo(conn, u.Friend, "IMG_0001");
        var second = await Photo(conn, u.Outsider, "IMG_0001");

        await Add(conn, u.Friend, category, first);
        await Add(conn, u.Outsider, category, second);
        await conn.ExecuteAsync("UPDATE media.category SET modified = '2020-01-01' WHERE id = @category;", new { category });

        Assert.Equal(AccessOutcome.NotFound, await Approve(conn, u.Outsider, category, null, second));
        Assert.Equal(AccessOutcome.NotFound, await Approve(conn, u.Both, category, null, second));
        Assert.Equal(AccessOutcome.Applied, await Approve(conn, u.Friend, category, null, second));

        Assert.True(await SeesPhoto(conn, u.Both, second));
        Assert.Equal([(first, "img-0001", true), (second, "img-0001-2", false)], await InCategory(conn, category));
        Assert.Empty(await Submissions(conn, u.Friend));
        Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT modified > '2020-01-01' FROM media.category WHERE id = @category;", new { category }));

        // somebody else got there first
        Assert.Equal(AccessOutcome.NotFound, await Approve(conn, u.Admin, category, null, second));

        Assert.Equal(
            ["category.add_media", "category.submit_media", "category.approve_media"],
            await conn.QueryAsync<string>("SELECT action FROM media.audit_event WHERE subject_id = @category AND action LIKE '%\\_media' ORDER BY id;", new { category }));
    });

    [Fact]
    public async Task APhotoCanBeRestrictedAsItIsApproved() => await Run(async (conn, u, category, group) =>
    {
        var other = await Group(conn, u.Friend, "other", u.Admin);
        await Share(conn, u.Friend, category, group, other);
        var photo = await Photo(conn, u.Outsider);
        await Add(conn, u.Outsider, category, photo);

        // could be meant either way
        Assert.Equal(AccessOutcome.UnknownGroup, await Approve(conn, u.Friend, category, [], photo));
        Assert.Equal(AccessOutcome.UnknownGroup, await Approve(conn, u.Friend, category, [u.FriendGroup], photo));

        Assert.Equal(AccessOutcome.Applied, await Approve(conn, u.Friend, category, [other], photo));

        Assert.False(await SeesPhoto(conn, u.Both, photo));
        Assert.True(await SeesPhoto(conn, u.Friend, photo));
        Assert.True(await SeesPhoto(conn, u.Admin, photo));

        // it is theirs, whoever else it is hidden from
        Assert.True(await SeesFile(conn, u.Outsider, photo));

        // a tile is shown to everybody
        Assert.Equal([(photo, false)], (await InCategory(conn, category)).Select(m => (m.Id, m.IsTeaser)));

        // and the category's owner can undo it
        Assert.Contains(photo, await conn.QueryAsync<Guid>("SELECT media_id FROM media.get_restricted_media(@user);", new { user = u.Friend }));
        await conn.ExecuteAsync("SELECT media.clear_media_groups(@user, ARRAY[@photo]);", new { user = u.Friend, photo });
        Assert.True(await SeesPhoto(conn, u.Both, photo));
    });

    // ------------------------------------------------------------------ one category each

    [Fact]
    public async Task APhotoIsInOneCategoryOrWaitingForOne() => await Run(async (conn, u, category, _) =>
    {
        var second = await Category(conn, u.Friend, "second");
        var filed = await Photo(conn, u.Friend, "a");
        var waiting = await Photo(conn, u.Outsider, "b");
        var free = await Photo(conn, u.Friend, "c");
        await Add(conn, u.Friend, category, filed);
        await Add(conn, u.Outsider, category, waiting);

        Assert.Equal(AccessOutcome.InAnotherCategory, await Add(conn, u.Friend, second, filed));
        Assert.Equal(AccessOutcome.InAnotherCategory, await Add(conn, u.Admin, second, waiting));
        Assert.Equal(AccessOutcome.InAnotherCategory, await Add(conn, u.Admin, category, u.Spare.Id));

        // all or nothing
        Assert.Equal(AccessOutcome.InAnotherCategory, await Add(conn, u.Friend, second, free, filed));
        Assert.Empty(await InCategory(conn, second));

        // where it is already is no other
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Friend, category, filed));

        // out of the first, it can go to the second
        await Remove(conn, u.Friend, category, filed);
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Friend, second, filed));
    });

    [Fact]
    public async Task ADeclinedPhotoCanGoElsewhereAndIsThenNotApprovedAfterAll() => await Run(async (conn, u, category, _) =>
    {
        await Permit(conn, u.Outsider, Permissions.CategoryCreate);
        var theirs = await Category(conn, u.Outsider, "theirs");
        var photo = await Photo(conn, u.Outsider);

        await Add(conn, u.Outsider, category, photo);
        Assert.Empty(await Unfiled(conn, u.Outsider));

        await Decline(conn, u.Friend, category, photo);
        Assert.Equal([photo], await Unfiled(conn, u.Outsider));

        // waiting there, and then in it
        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.add_category_media(@user, @theirs, @ids, TRUE);", new { user = u.Outsider, theirs, ids = new[] { photo } }));
        Assert.Equal(AccessOutcome.InAnotherCategory, await Approve(conn, u.Friend, category, null, photo));

        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Outsider, theirs, photo));
        Assert.Equal(AccessOutcome.InAnotherCategory, await Approve(conn, u.Friend, category, null, photo));

        Assert.Empty(await InCategory(conn, category));
        Assert.Empty(await Unfiled(conn, u.Outsider));
    });

    // whatever writes to the tables without asking the functions, as the publisher does
    [Theory]
    [InlineData("INSERT INTO media.category_media (category_id, media_id, slug, is_teaser, created, created_by, modified, modified_by) VALUES (@category, @photo, 'x', FALSE, NOW(), @user, NOW(), @user);", "uq_media_category_media$media_id")]
    [InlineData("INSERT INTO media.category_submission (category_id, media_id, submitted_by, created) VALUES (@category, @photo, @user, NOW());", "uq_media_category_submission$media_id$waiting")]
    public async Task TheTablesHoldToItAsWell(string insert, string index) => await Run(async (conn, u, category, _) =>
    {
        var photo = await Photo(conn, u.Friend);

        await conn.ExecuteAsync(insert, new { category, photo, user = u.Friend });

        var ex = await Assert.ThrowsAsync<PostgresException>(() => conn.ExecuteAsync(insert, new { category = u.Category, photo, user = u.Friend }));
        Assert.Equal(index, ex.ConstraintName);
    });

    // one waits while the other has it, and may not
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddedToTwoAtOnceItGoesIntoOne(bool wait)
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);
        var second = Guid.CreateVersion7();
        Guid photo;

        // committed, as each connection has to see them.  not with media.create_category, which
        // would show the second to the admins of other tests
        await using (var setup = await _fixture.SetupDataSource.OpenConnectionAsync(token))
        await using (var made = await setup.BeginTransactionAsync(token))
        {
            photo = await Photo(setup, u.Admin);

            await setup.ExecuteAsync(
                """
                RESET ROLE;

                INSERT INTO media.category (id, name, slug, effective_date, created, created_by, modified, modified_by)
                VALUES (@second, 'second ' || @second, 'second-' || @second, '2001-01-01', NOW(), @admin, NOW(), @admin);

                INSERT INTO media.category_group (category_id, group_id, created, created_by) VALUES (@second, @group, NOW(), @admin);
                """,
                new { second, admin = u.Admin, group = u.AdminGroup });

            await made.CommitAsync(token);
        }

        const string add = "SELECT media.add_category_media(@user, @category, ARRAY[@photo], @wait);";

        await using var one = await _fixture.DataSource.OpenConnectionAsync(token);
        await using var two = await _fixture.DataSource.OpenConnectionAsync(token);
        await using var tran = await one.BeginTransactionAsync(token);

        Assert.Equal(AccessOutcome.Applied, await one.ExecuteScalarAsync<AccessOutcome>(add, new { user = u.Admin, category = u.Category, photo, wait }));

        // to the other table, where no index would notice
        var other = two.ExecuteScalarAsync<AccessOutcome>(add, new { user = u.Admin, category = second, photo, wait = !wait });

        await using var watch = await _fixture.SetupDataSource.OpenConnectionAsync(token);

        while (!other.IsCompleted && !await watch.ExecuteScalarAsync<bool>("SELECT CARDINALITY(pg_blocking_pids(@pid)) > 0;", new { pid = two.ProcessID }))
        {
            await Task.Delay(10, token);
        }

        Assert.False(other.IsCompleted);
        await tran.CommitAsync(token);

        Assert.Equal(AccessOutcome.InAnotherCategory, await other);
    }

    // ------------------------------------------------------------------ moving

    [Fact]
    public async Task AMovedPhotoKeepsEverythingAboutIt() => await Run(async (conn, u, category, group) =>
    {
        var second = await Category(conn, u.Friend, "second");
        await Share(conn, u.Friend, second, group);
        var first = await Photo(conn, u.Friend, "photo", u.Person);
        var stays = await Photo(conn, u.Friend, "stays");
        await Add(conn, u.Friend, category, first, stays);
        await Add(conn, u.Friend, second, await Photo(conn, u.Friend));
        await conn.ExecuteAsync("SELECT media.favorite_media(@user, @first, TRUE);", new { user = u.Both, first });

        Assert.Equal(first, (await InCategory(conn, category)).Single(m => m.IsTeaser).Id);
        Assert.Equal(AccessOutcome.Applied, await Move(conn, u.Friend, category, second, first));

        // the next one stands for the category it left, and its name was taken where it went
        Assert.Equal([(stays, "stays", true)], await InCategory(conn, category));
        Assert.Contains((first, "photo-2", false), await InCategory(conn, second));
        Assert.Equal(2, (await InCategory(conn, second)).Count);

        Assert.True(await SeesPhoto(conn, u.Both, first));
        Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.favorite WHERE media_id = @first AND created_by = @user);", new { first, user = u.Both }));
        Assert.Equal(u.Friend, await conn.ExecuteScalarAsync<Guid>("SELECT owner_id FROM media.media WHERE id = @first;", new { first }));
        Assert.Equal(u.Person, await conn.ExecuteScalarAsync<Guid>("SELECT person_id FROM media.face WHERE media_id = @first;", new { first }));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM media.audit_event WHERE subject_id = @category AND action = 'category.move_media' AND detail->'to'->>'categoryId' = @second::TEXT;", new { category, second }));
    });

    [Fact]
    public async Task MovingTakesDecidingAboutBothAndAPhotoOfYourOwn() => await Run(async (conn, u, category, group) =>
    {
        var second = await Category(conn, u.Friend, "second");
        await Permit(conn, u.Outsider, Permissions.CategoryCreate);
        var theirs = await Category(conn, u.Outsider, "theirs");
        await Share(conn, u.Friend, second, group);

        var own = await Photo(conn, u.Friend);
        var guests = await Photo(conn, u.Outsider);
        var waiting = await Photo(conn, u.Outsider);
        await Add(conn, u.Friend, category, own);
        await Add(conn, u.Outsider, category, guests, waiting);
        await Approve(conn, u.Friend, category, null, guests);

        // somebody who sees both, and the photo's own owner
        Assert.Equal(AccessOutcome.NotFound, await Move(conn, u.Both, category, second, own));
        Assert.Equal(AccessOutcome.NotFound, await Move(conn, u.Outsider, category, theirs, guests));

        // not where they only may add, nor where they do not know of
        await Permit(conn, u.Both, Permissions.CategoryCreate);
        var boths = await Category(conn, u.Both, "both's");
        var mine = await Photo(conn, u.Both);
        await Add(conn, u.Both, boths, mine);
        Assert.Equal(AccessOutcome.NotAllowed, await Move(conn, u.Both, boths, category, mine));
        Assert.Equal(AccessOutcome.NotFound, await Move(conn, u.Both, boths, theirs, mine));

        // the category's owner may take the guest's out, and not show it to others
        Assert.Equal(AccessOutcome.NotFound, await Move(conn, u.Friend, category, second, guests));
        Assert.Equal(AccessOutcome.NotFound, await Move(conn, u.Friend, category, second, own, guests));
        Assert.Equal(AccessOutcome.NotFound, await Move(conn, u.Friend, category, second, waiting));
        Assert.Equal(2, (await InCategory(conn, category)).Count);
        Assert.Empty(await InCategory(conn, second));

        // an admin may, and it stays the guest's
        Assert.Equal(AccessOutcome.NotFound, await Move(conn, u.Admin, category, second, waiting));
        Assert.Equal(AccessOutcome.Applied, await Move(conn, u.Admin, category, second, own, guests));
        Assert.Equal(u.Outsider, await conn.ExecuteScalarAsync<Guid>("SELECT owner_id FROM media.media WHERE id = @guests;", new { guests }));
    });

    [Fact]
    public async Task ARestrictedPhotoStaysRestrictedWhereItGoes() => await Run(async (conn, u, category, group) =>
    {
        var few = await Group(conn, u.Friend, "few", u.Both);
        await Share(conn, u.Friend, category, group, few);
        var second = await Category(conn, u.Friend, "second");
        await Share(conn, u.Friend, second, group);
        // the earlier one stands for the category, and that one can not be restricted
        var open = await Photo(conn, u.Friend);
        var photo = await Photo(conn, u.Friend);
        await Add(conn, u.Friend, category, open, photo);

        Assert.Equal("applied", await Restrict(few));

        // nobody in it would see the photo any more
        Assert.Equal(AccessOutcome.UnknownGroup, await Move(conn, u.Friend, category, second, open, photo));
        Assert.Empty(await InCategory(conn, second));

        await Share(conn, u.Friend, second, group, few);
        Assert.Equal(AccessOutcome.Applied, await Move(conn, u.Friend, category, second, photo));
        Assert.Equal((true, true, true, false), (await SeesPhoto(conn, u.Friend, photo), await SeesPhoto(conn, u.Both, photo), await SeesPhoto(conn, u.Admin, photo), await SeesPhoto(conn, u.Outsider, photo)));

        // it stands for no category
        Assert.Equal([(photo, false)], (await InCategory(conn, second)).Select(m => (m.Id, m.IsTeaser)));

        // for nobody but its owner, in a category of somebody else's: that one sees it then too
        await conn.ExecuteAsync("SELECT media.set_media_groups(@user, ARRAY[@photo], ARRAY[]::UUID[]);", new { user = u.Friend, photo });
        Assert.False(await SeesPhoto(conn, u.Both, photo));

        await Permit(conn, u.Both, Permissions.CategoryCreate);
        var boths = await Category(conn, u.Both, "both's");
        var shared = await Group(conn, u.Both, "shared", u.Friend, u.Outsider);
        await Share(conn, u.Both, boths, shared);

        Assert.Equal(AccessOutcome.Applied, await Move(conn, u.Admin, second, boths, photo));
        Assert.Equal((true, true, false), (await SeesPhoto(conn, u.Both, photo), await SeesPhoto(conn, u.Admin, photo), await SeesPhoto(conn, u.Outsider, photo)));

        Task<string?> Restrict(Guid to) =>
            conn.ExecuteScalarAsync<string?>("SELECT outcome FROM media.set_media_groups(@user, ARRAY[@photo], ARRAY[@to]);", new { user = u.Friend, photo, to });
    });

    [Fact]
    public async Task ThePhotoOfAPlaceIsNotMovedToWhereLocationsAreHidden() => await Run(async (conn, u, category, _) =>
    {
        await conn.ExecuteAsync("UPDATE media.category SET hide_locations = TRUE WHERE id = @category;", new { category });

        Assert.Equal(AccessOutcome.InUse, await Move(conn, u.Admin, u.Category, category, u.Covered.Id));
        Assert.Empty(await InCategory(conn, category));
        Assert.Equal(AccessOutcome.Applied, await Move(conn, u.Admin, u.Category, category, u.Spare.Id));
    });

    [Fact]
    public async Task TheFileFollowsThePhotoAndACopyIsInTheWay() => await Run(async (conn, u, category, _) =>
    {
        var second = await Category(conn, u.Friend, "second");
        byte[] hash = [1, 2, 3];
        var photo = await Photo(conn, u.Friend);
        var copy = await Photo(conn, u.Friend);
        await Add(conn, u.Friend, category, photo);
        await Add(conn, u.Friend, second, copy);
        var upload = await Uploaded(conn, u.Friend, category, photo, hash);
        var copied = await Uploaded(conn, u.Friend, second, copy, hash);

        Assert.Equal(AccessOutcome.CopyIsThere, await Move(conn, u.Friend, category, second, photo));
        Assert.Equal([photo], (await InCategory(conn, category)).Select(m => m.Id));

        // taken out, the copy can go somewhere else, and then it is not in the way any more
        await Remove(conn, u.Friend, second, copy);
        Assert.Equal(AccessOutcome.CopyIsThere, await Add(conn, u.Friend, category, copy));
        var third = await Category(conn, u.Friend, "third");
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Friend, third, copy));

        Assert.Equal(AccessOutcome.Applied, await Move(conn, u.Friend, category, second, photo));
        Assert.Equal([(upload, second), (copied, third)], await conn.QueryAsync<(Guid, Guid)>("SELECT id, category_id FROM media.upload WHERE id IN (@upload, @copied) ORDER BY id = @copied;", new { upload, copied }));
    });

    // see media.get_uploads for why not once it is approved
    [Fact]
    public async Task TheOriginalIsForTheUploaderAndWhoeverIsDeciding() => await Run(async (conn, u, category, _) =>
    {
        var photo = await Photo(conn, u.Outsider);
        var upload = await Uploaded(conn, u.Outsider, u.Category, photo, [1]);

        Assert.Equal((true, false, true, false), await Originals());

        await Add(conn, u.Outsider, category, photo);
        Assert.Equal(category, await conn.ExecuteScalarAsync<Guid>("SELECT category_id FROM media.upload WHERE id = @upload;", new { upload }));
        Assert.Equal((true, true, true, false), await Originals());
        Assert.Equal((upload, upload, upload), await Offered());

        await Decline(conn, u.Friend, category, photo);
        Assert.Equal((true, false, true, false), await Originals());
        Assert.Equal((upload, null, upload), await Offered());

        await Approve(conn, u.Friend, category, null, photo);
        Assert.Equal((true, false, true, false), await Originals());

        async Task<(bool, bool, bool, bool)> Originals() => (await Has(u.Outsider), await Has(u.Friend), await Has(u.Admin), await Has(u.Both));

        Task<bool> Has(Guid user) =>
            conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.get_uploads(@user, @upload));", new { user, upload });

        async Task<(Guid?, Guid?, Guid?)> Offered() => (await Offer(u.Outsider), await Offer(u.Friend), await Offer(u.Admin));

        Task<Guid?> Offer(Guid user) =>
            conn.QuerySingleAsync<Guid?>("SELECT upload_id FROM media.get_submissions(@user, @category);", new { user, category });
    });

    // ------------------------------------------------------------------ declining

    [Fact]
    public async Task ADeclinedPhotoStaysTheirsAndIsNotSimplyAddedAgain() => await Run(async (conn, u, category, _) =>
    {
        var photo = await Photo(conn, u.Outsider);
        await Add(conn, u.Outsider, category, photo);

        Assert.Equal(AccessOutcome.NotFound, await Decline(conn, u.Both, category, photo));
        Assert.Equal(AccessOutcome.NotFound, await Decline(conn, u.Outsider, category, photo));
        Assert.Equal(AccessOutcome.Applied, await Decline(conn, u.Friend, category, photo));
        Assert.Equal(AccessOutcome.NotFound, await Decline(conn, u.Friend, category, photo));

        Assert.Equal("blurred", await conn.ExecuteScalarAsync<string>("SELECT DISTINCT reason FROM media.get_submissions(@user);", new { user = u.Outsider }));
        Assert.True(await SeesFile(conn, u.Outsider, photo));

        // nor by withdrawing it first
        Assert.Equal(AccessOutcome.DeclinedBefore, await Add(conn, u.Outsider, category, photo));
        Assert.Equal(AccessOutcome.NotFound, await Remove(conn, u.Outsider, category, photo));

        Assert.Equal(AccessOutcome.Applied, await Approve(conn, u.Friend, category, null, photo));
        Assert.True(await SeesPhoto(conn, u.Both, photo));
    });

    // ------------------------------------------------------------------ taking out

    [Fact]
    public async Task WhoeverAddedAPhotoCanWithdrawItAtAnyTime() => await Run(async (conn, u, category, group) =>
    {
        var approved = await Photo(conn, u.Outsider, "a");
        var waiting = await Photo(conn, u.Outsider, "b");
        var owners = await Photo(conn, u.Friend, "c");

        await Add(conn, u.Outsider, category, approved);
        await Approve(conn, u.Friend, category, null, approved);
        await Add(conn, u.Friend, category, owners);
        await Add(conn, u.Outsider, category, waiting);

        Assert.True((await InCategory(conn, category)).Single(m => m.Id == approved).IsTeaser);
        Assert.Equal(AccessOutcome.NotFound, await Remove(conn, u.Both, category, approved));
        Assert.Equal(AccessOutcome.NotFound, await Remove(conn, u.Outsider, category, owners));

        // even once they cannot see it any more
        await conn.ExecuteAsync("SELECT media.remove_group_member(@friend, @group, @guest);", new { friend = u.Friend, group, guest = u.Outsider });
        Assert.True(await SeesFile(conn, u.Outsider, approved));
        Assert.Equal(AccessOutcome.Applied, await Remove(conn, u.Outsider, category, approved, waiting));

        // another takes its place, or the category would be in no listing
        Assert.Equal([(owners, "c", true)], await InCategory(conn, category));
        Assert.Empty(await Submissions(conn, u.Friend));
        Assert.Equal(new[] { approved, waiting }.Order(), (await Unfiled(conn, u.Outsider)).Order());
        Assert.Empty(await Unfiled(conn, u.Friend));
        Assert.False(await SeesFile(conn, u.Friend, approved));
    });

    [Fact]
    public async Task WhoeverRunsACategoryCanTakeAnyPhotoOut() => await Run(async (conn, u, category, _) =>
    {
        var guests = await Photo(conn, u.Outsider);
        var own = await Photo(conn, u.Friend);
        await Add(conn, u.Outsider, category, guests);

        // one that is waiting they decline, so that whoever added it is told
        Assert.Equal(AccessOutcome.NotFound, await Remove(conn, u.Friend, category, guests));

        await Approve(conn, u.Friend, category, null, guests);
        await Add(conn, u.Friend, category, own);

        Assert.Equal(AccessOutcome.Applied, await Remove(conn, u.Friend, category, guests, own));
        Assert.Empty(await InCategory(conn, category));

        Assert.Equal([(guests, false, true)], await Submissions(conn, u.Outsider));
        Assert.Equal(AccessOutcome.DeclinedBefore, await Add(conn, u.Outsider, category, guests));
        Assert.Equal([own], await Unfiled(conn, u.Friend));

        // nobody has the library's among their own, so it would be lost
        Assert.Equal(AccessOutcome.InUse, await Remove(conn, u.Admin, u.Category, u.Spare.Id));
    });

    // ------------------------------------------------------------------ the rest

    [Fact]
    public async Task ThePhotoOfAPlaceDoesNotGoWhereLocationsAreHidden() => await Run(async (conn, u, category, _) =>
    {
        await conn.ExecuteAsync("SELECT media.set_category_hide_locations(@user, @category, TRUE);", new { user = u.Friend, category });

        await Unfile(conn, u.Covered.Id, u.Spare.Id);
        Assert.Equal(AccessOutcome.InUse, await Add(conn, u.Admin, category, u.Covered.Id));
        Assert.Empty(await InCategory(conn, category));
        Assert.Equal(AccessOutcome.Applied, await Add(conn, u.Admin, category, u.Spare.Id));
    });

    [Fact]
    public async Task SomebodyDisabledCanDoNoneOfIt() => await Run(async (conn, u, category, group) =>
    {
        var own = await Photo(conn, u.Friend);
        var guests = await Photo(conn, u.Outsider);
        var waiting = await Photo(conn, u.Outsider);
        await Add(conn, u.Friend, category, own);
        await Add(conn, u.Outsider, category, waiting);
        var second = await Category(conn, u.Friend, "second");

        await conn.ExecuteAsync("RESET ROLE; UPDATE media.user SET disabled_at = NOW() WHERE id = ANY(@users); SET LOCAL ROLE svc_maw_media;", new { users = new[] { u.Friend, u.Outsider } });

        AccessOutcome[] outcomes =
        [
            await Add(conn, u.Outsider, category, guests),
            await Remove(conn, u.Outsider, category, waiting),
            await Approve(conn, u.Friend, category, null, waiting),
            await Decline(conn, u.Friend, category, waiting),
            await Remove(conn, u.Friend, category, own),
            await Move(conn, u.Friend, category, second, own),
            await SetContribute(conn, u.Friend, category, group, false)
        ];

        Assert.DoesNotContain(AccessOutcome.Applied, outcomes);
        Assert.Empty(await Submissions(conn, u.Friend));
        Assert.Empty(await Unfiled(conn, u.Outsider));
        Assert.False(await SeesFile(conn, u.Outsider, waiting));
        Assert.False(await SeesFile(conn, u.Friend, waiting));
    });

    // ------------------------------------------------------------------ helpers

    static async Task<List<(string Name, string[] Required, string[] Optional)>> ReadFunctions(NpgsqlConnection conn)
    {
        var functions = await conn.QueryAsync<(string Name, string[] Args, int Defaults)>(
            """
            SELECT p.proname, p.proargnames[1:p.pronargs], p.pronargdefaults::INTEGER
            FROM pg_proc p
            WHERE p.pronamespace = 'media'::regnamespace
                AND p.proname ~ '^(get|search)_'
                AND p.proargnames[1] = '_user_id'
            ORDER BY p.proname;
            """);

        // what may be left out, and is worth asking with as well
        string[] narrowing = ["_category_id", "_media_id", "_person_id", "_place_id", "_path"];

        return functions
            .Select(f => (f.Name, f.Args[..^f.Defaults], f.Args[^f.Defaults..].Intersect(narrowing).ToArray()))
            .ToList();
    }

    static string Argument(string name) => name switch
    {
        "_user_id" => "@user",
        "_category_id" => "@category",
        "_media_id" => "@media",
        "_media_ids" => "ARRAY[@media]",
        "_person_id" => "@person",
        "_person_ids" => "ARRAY[@person]",
        "_place_id" => "@place",
        "_face_id" => "@face",
        "_group_id" => "@group",
        "_clan_id" => "NULL",
        "_landmark_id" => "'Q0'",
        "_link_id" => "NULL",
        "_comment_id" => "NULL",
        "_permission" => "'category:share'",
        "_path" => "(SELECT path FROM media.file WHERE media_id = @media)",
        "_scale" => "'qvg-fill'",
        "_search_term" => "'presidential'",
        "_year" => "2027::SMALLINT",
        "_limit" => "1000",
        "_offset" => "0",
        "_refresh_after" => "INTERVAL '1 day'",
        "_kind" => "'country'",
        "_settings_version" => "1",
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "say above what to ask with")
    };

    static Task<AccessOutcome> Add(NpgsqlConnection conn, Guid user, Guid category, params Guid[] ids) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.add_category_media(@user, @category, @ids);", new { user, category, ids });

    static async Task<Guid> Category(NpgsqlConnection conn, Guid user, string name)
    {
        var id = Guid.CreateVersion7();

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT media.create_category(@user, @id, @name, '2027-07-04');", new { user, id, name = $"{name} {id:N}" }));

        return id;
    }

    // as nothing in the app would leave one of the library's
    static Task Unfile(NpgsqlConnection conn, params Guid[] ids) =>
        conn.ExecuteAsync("DELETE FROM media.category_media WHERE media_id = ANY(@ids);", new { ids });

    static Task<AccessOutcome> Remove(NpgsqlConnection conn, Guid user, Guid category, params Guid[] ids) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.remove_category_media(@user, @category, @ids);", new { user, category, ids });

    static Task<AccessOutcome> Move(NpgsqlConnection conn, Guid user, Guid from, Guid to, params Guid[] ids) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.move_category_media(@user, @from, @ids, @to);", new { user, from, ids, to });

    // the file a photo was made from
    static async Task<Guid> Uploaded(NpgsqlConnection conn, Guid user, Guid category, Guid photo, byte[] hash)
    {
        var id = Guid.CreateVersion7();

        await conn.ExecuteAsync(
            """
            INSERT INTO media.upload (id, user_id, category_id, status, file_name, file_size, received_bytes, sha256, media_id, created, modified)
            VALUES (@id, @user, @category, 'received', 'IMG_1.jpg', 3, 3, @hash, @photo, NOW(), NOW());
            """,
            new { id, user, category, photo, hash });

        return id;
    }

    static Task<AccessOutcome> Approve(NpgsqlConnection conn, Guid user, Guid category, Guid[]? groups, params Guid[] ids) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.approve_category_media(@user, @category, @ids, @groups);", new { user, category, ids, groups });

    static Task<AccessOutcome> Decline(NpgsqlConnection conn, Guid user, Guid category, params Guid[] ids) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.decline_category_media(@user, @category, @ids, ' blurred ');", new { user, category, ids });

    static Task<AccessOutcome> SetContribute(NpgsqlConnection conn, Guid user, Guid category, Guid group, bool can) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.set_category_contribute(@user, @category, @group, @can);", new { user, category, group, can });

    static Task<string?> Mode(NpgsqlConnection conn, Guid user, Guid category) =>
        conn.ExecuteScalarAsync<string?>("SELECT media.get_add_media_mode(@user, @category);", new { user, category });

    static async Task Share(NpgsqlConnection conn, Guid user, Guid category, params Guid[] groups) =>
        Assert.Equal("applied", await conn.ExecuteScalarAsync<string>("SELECT outcome FROM media.set_category_groups(@user, @category, @groups);", new { user, category, groups }));

    static async Task<List<(Guid, bool, bool)>> Submissions(NpgsqlConnection conn, Guid user) =>
        (await conn.QueryAsync<(Guid, bool, bool)>("SELECT media_id, can_decide, is_yours FROM media.get_submissions(@user);", new { user })).ToList();

    static async Task<List<Guid>> Unfiled(NpgsqlConnection conn, Guid user) =>
        (await conn.QueryAsync<Guid>("SELECT media_id FROM media.get_unfiled_media(@user);", new { user })).ToList();

    static async Task<List<(Guid Id, string Slug, bool IsTeaser)>> InCategory(NpgsqlConnection conn, Guid category) =>
        (await conn.QueryAsync<(Guid, string, bool)>("SELECT media_id, slug, is_teaser FROM media.category_media WHERE category_id = @category ORDER BY slug;", new { category })).ToList();

    static Task<bool> SeesPhoto(NpgsqlConnection conn, Guid user, Guid media) =>
        conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.user_media WHERE user_id = @user AND media_id = @media);", new { user, media });

    // what /assets asks
    static Task<bool> SeesFile(NpgsqlConnection conn, Guid user, Guid media) =>
        conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM media.file f CROSS JOIN LATERAL media.get_media_file(@user, NULL, f.path, TRUE) g WHERE f.media_id = @media);",
            new { user, media });

    static async Task<Guid> Photo(NpgsqlConnection conn, Guid owner, string name = "photo", Guid? person = null)
    {
        var id = (await Photos(conn, owner, 1, name))[0];

        if (person != null)
        {
            await conn.ExecuteAsync(
                "RESET ROLE; INSERT INTO media.face (id, media_id, person_id, box_x, box_y, box_width, box_height, detection_score, source_revision, published) VALUES (uuidv7(), @id, @person, 0.1, 0.1, 0.2, 0.2, 0.99, 1, NOW()); SET LOCAL ROLE svc_maw_media;",
                new { id, person });
        }

        return id;
    }

    // uploaded, and in no category yet
    static async Task<Guid[]> Photos(NpgsqlConnection conn, Guid owner, int count, string name = "photo")
    {
        var ids = Enumerable.Range(0, count).Select(_ => Guid.CreateVersion7()).ToArray();

        await conn.ExecuteAsync(
            """
            RESET ROLE;

            INSERT INTO media.media (id, type_id, location_id, created, created_by, modified, modified_by, owner_id, metadata)
            SELECT id, @photo, @location, CLOCK_TIMESTAMP(), @owner, NOW(), @owner, @owner, '{"EXIF": {"Model": "a camera"}}' FROM UNNEST(@ids) id;

            INSERT INTO media.file (id, media_id, type_id, scale_id, width, height, bytes, path)
            SELECT uuidv7(), id, @photo, @scale, 320, 240, 1, '/assets/uploads/' || id || '/qvg-fill/' || @name || '.avif' FROM UNNEST(@ids) id;

            SET LOCAL ROLE svc_maw_media;
            """,
            new { ids, owner, name, photo = Constants.TYPE_PHOTO, scale = Constants.SCALE_QVG_FILL, location = Constants.LOCATION_MA.Id });

        return ids;
    }

    static async Task Permit(NpgsqlConnection conn, Guid user, params string[] permissions) =>
        await conn.ExecuteAsync(
            """
            RESET ROLE;
            INSERT INTO media.role (id, name, description, created, created_by) VALUES (@role, 'test ' || @role, 'test', NOW(), @by);
            INSERT INTO media.role_permission (role_id, permission_code, created, created_by) SELECT @role, p, NOW(), @by FROM UNNEST(@permissions) p;
            INSERT INTO media.user_role (user_id, role_id, created, created_by) VALUES (@user, @role, NOW(), @by);
            SET LOCAL ROLE svc_maw_media;
            """,
            new { role = Guid.CreateVersion7(), by = Constants.USER_ADMIN, user, permissions });

    static async Task<Guid> Group(NpgsqlConnection conn, Guid owner, string name, params Guid[] members)
    {
        var id = Guid.CreateVersion7();

        await conn.ExecuteAsync(
            """
            SELECT media.create_own_group(@owner, @id, @name);
            INSERT INTO media.user_group (user_id, group_id, created, created_by) SELECT m, @id, NOW(), @owner FROM UNNEST(@members) m;
            """,
            new { owner, id, name, members });

        return id;
    }

    async Task Run(Func<NpgsqlConnection, Universe, Guid, Guid, Task> run)
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);
        var category = Guid.CreateVersion7();

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);

        // so that what the other tests are doing meanwhile is not mistaken for a change here
        await using var tran = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);

        await Permit(conn, u.Friend, Permissions.CategoryCreate);
        await conn.ExecuteAsync("SELECT media.create_category(@friend, @category, 'Presidential Traverse', '2027-07-04');", new { friend = u.Friend, category });

        var group = await Group(conn, u.Friend, "hiking friends", u.Both, u.Outsider);

        await Share(conn, u.Friend, category, group);

        // the site's own admin group is not one this admin is in, and an admin sees through it
        await conn.ExecuteAsync("INSERT INTO media.user_group (user_id, group_id, created, created_by) VALUES (@admin, @admins, NOW(), @admin);", new { admin = u.Admin, admins = Constants.GROUP_ADMIN });

        Assert.Equal(AccessOutcome.Applied, await SetContribute(conn, u.Friend, category, group, true));

        await run(conn, u, category, group);
    }
}
