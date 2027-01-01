using System.Text.Json;
using Dapper;
using Npgsql;

namespace MawMedia.Services.Tests;

// who gets which work, and what comes of it, as far as the database decides: docs/content-management.md,
// section 5.2.  Api/ProcessingRoutesTests has the files.
//
// as the api's own account, in transactions that are rolled back.  tasks of other tests are out of the
// way in here, as a claim takes whichever is next, which is also why no test that leaves some runs meanwhile
[Collection(COLLECTION)]
public class ProcessingTests
{
    public const string COLLECTION = "processing";

    static readonly short[] _all = [1, 2, 3, 4];

    readonly TestFixture _fixture;

    public ProcessingTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task ThumbnailsComeBeforeAnythingElse() => await Run(async (conn, u) =>
    {
        var first = await Received(conn, u.Admin, u.Category);

        // done with its thumbnails, and has more to come
        Assert.True(await Complete(conn, (await Claim(conn, 1))!.Value, [2, 4]));

        var second = await Received(conn, u.Admin, u.Category);

        Assert.Equal((second, 1), await Next(conn, _all));
        Assert.Equal((first, 2), await Next(conn, _all));
        Assert.Equal((first, 4), await Next(conn, _all));
        Assert.Null(await Claim(conn, _all));
    });

    [Fact]
    public async Task OnlyTheStagesAskedForAreHandedOut() => await Run(async (conn, u) =>
    {
        await Received(conn, u.Admin, u.Category);

        Assert.Null(await Claim(conn, 4));
        Assert.True(await Complete(conn, (await Claim(conn, _all))!.Value, [4]));
        Assert.Null(await Claim(conn, 1, 2, 3));
        Assert.NotNull(await Claim(conn, 4));
    });

    // so that somebody adding many does not hold up somebody adding one
    [Fact]
    public async Task PeopleTakeTurns() => await Run(async (conn, u) =>
    {
        var many = new List<Guid>();

        for (var i = 0; i < 3; i++)
        {
            many.Add(await Received(conn, u.Admin, u.Category));
        }

        var few = await Received(conn, u.Friend, u.Category);

        Assert.Equal([many[0], few, many[1], many[2]], [.. await Uploads(4)]);

        async Task<List<Guid>> Uploads(int count)
        {
            var uploads = new List<Guid>();

            for (var i = 0; i < count; i++)
            {
                uploads.Add((await Next(conn, _all))!.Value.Upload);
            }

            return uploads;
        }
    });

    [Fact]
    public async Task AClaimThatRanOutGoesToSomebodyElse() => await Run(async (conn, u) =>
    {
        var upload = await Received(conn, u.Admin, u.Category);
        var first = (await Claim(conn, _all))!.Value;

        Assert.Null(await Claim(conn, _all));

        // slow, but still the only one: nothing is lost by letting it finish
        await RunOut(conn, first);
        Assert.True(await Renew(conn, first));
        Assert.Null(await Claim(conn, _all));

        await RunOut(conn, first);
        var second = (await Claim(conn, _all))!.Value;

        Assert.Equal(upload, await Upload(conn, second));

        // what the first one says no longer counts
        Assert.Null(await Upload(conn, first));
        Assert.False(await Renew(conn, first));
        Assert.False(await Complete(conn, first));
        Assert.Null(await Fail(conn, first));

        Assert.True(await Complete(conn, second));
        Assert.False(await Complete(conn, second), "twice");
    });

    [Fact]
    public async Task OneThatKeepsFailingIsGivenUpOn() => await Run(async (conn, u) =>
    {
        await Received(conn, u.Admin, u.Category);

        Assert.Equal("waiting", await Fail(conn, (await Claim(conn, _all))!.Value));

        // not at once, or all its attempts would be over before what is wrong is
        Assert.Null(await Claim(conn, _all));

        await RunOut(conn);
        Assert.Equal("waiting", await Fail(conn, (await Claim(conn, _all))!.Value));

        await RunOut(conn);
        Assert.Equal("failed", await Fail(conn, (await Claim(conn, _all))!.Value));

        await RunOut(conn);
        Assert.Null(await Claim(conn, _all));

        // the same for one that takes down whoever tries it, who then says nothing
        var crashes = await Received(conn, u.Admin, u.Category);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(crashes, (await Next(conn, _all))!.Value.Upload);
            await RunOut(conn);
        }

        Assert.Null(await Claim(conn, _all));
        Assert.Equal(("failed", "never finished"), await conn.QuerySingleAsync<(string, string)>("SELECT status, error FROM media.processing_task WHERE upload_id = @crashes;", new { crashes }));
    });

    [Fact]
    public async Task WhatCanNotBeShownIsRefused() => await Run(async (conn, u) =>
    {
        var upload = await Received(conn, u.Admin, u.Category);

        Assert.Equal("refused", await Fail(conn, (await Claim(conn, _all))!.Value, refuse: true));
        Assert.Equal(("refused", "unreadable"), await conn.QuerySingleAsync<(string, string)>("SELECT status, reason FROM media.get_uploads(@admin, @upload);", new { admin = u.Admin, upload }));
        await RunOut(conn);
        Assert.Null(await Claim(conn, _all));

        // too late for one that shows already
        await Received(conn, u.Admin, u.Category);
        await Complete(conn, (await Claim(conn, _all))!.Value, [4]);
        Assert.Equal("waiting", await Fail(conn, (await Claim(conn, _all))!.Value, refuse: true));
    });

    [Fact]
    public async Task TheFirstStagePutsItInItsCategory() => await Run(async (conn, u) =>
    {
        // the library's, and one of somebody's own
        foreach (var owned in new[] { false, true })
        {
            if (owned)
            {
                await conn.ExecuteAsync("UPDATE media.category SET owner_id = @friend WHERE id = @category;", new { friend = u.Friend, category = u.Category });
            }

            var user = owned ? u.Friend : u.Admin;
            var upload = await Received(conn, user, u.Category);
            var media = Guid.CreateVersion7();
            var duration = owned ? 12.5f : (float?)null;

            Assert.True(await Complete(conn, (await Claim(conn, 1))!.Value, [], media, owned ? "video" : "photo", duration));

            // called the same as the one before, which has the first
            Assert.Equal(
                (user, owned ? user : (Guid?)null, owned ? "video" : "photo", duration, owned ? "img-1-2" : "img-1", 1),
                await conn.QuerySingleAsync<(Guid, Guid?, string, float?, string, int)>(
                    """
                    SELECT m.created_by, m.owner_id, t.code, m.duration, cm.slug,
                        (SELECT COUNT(1)::INTEGER FROM media.file f INNER JOIN media.type ft ON ft.id = f.type_id WHERE f.media_id = m.id AND ft.code = CASE WHEN t.code = 'video' THEN 'video-poster' ELSE 'photo' END)
                    FROM media.media m
                    INNER JOIN media.type t ON t.id = m.type_id
                    INNER JOIN media.category_media cm ON cm.media_id = m.id AND cm.category_id = @category
                    WHERE m.id = @media;
                    """,
                    new { media, category = u.Category }));

            // it is a photo now, so no longer among what is to come, nor to be thrown away as one
            Assert.DoesNotContain(upload, await conn.QueryAsync<Guid>("SELECT id FROM media.get_uploads(@user);", new { user }));
            Assert.False(await conn.ExecuteScalarAsync<bool>("SELECT media.delete_upload(@user, @upload);", new { user, upload }));
        }
    });

    [Fact]
    public async Task LaterStagesAddToIt() => await Run(async (conn, u) =>
    {
        await Received(conn, u.Admin, u.Category);
        var media = Guid.CreateVersion7();
        await Complete(conn, (await Claim(conn, _all))!.Value, [2], media);

        await conn.ExecuteAsync("UPDATE media.category SET modified = '2020-01-01' WHERE id = @category;", new { category = u.Category });

        var claim = (await Claim(conn, _all))!.Value;

        // of another photo than the task is for
        await Assert.ThrowsAsync<PostgresException>(() => Attempt(conn, () => Complete(conn, claim, [], Guid.CreateVersion7(), scale: "full-hd")));

        Assert.True(await Complete(conn, claim, [], media, scale: "full-hd"));
        Assert.Equal(["full-hd", "qvg"], await conn.QueryAsync<string>("SELECT s.code FROM media.file f INNER JOIN media.scale s ON s.id = f.scale_id WHERE f.media_id = @media ORDER BY s.code;", new { media }));

        // for clients that sync
        Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT modified > '2026-01-01' FROM media.category WHERE id = @category;", new { category = u.Category }));
    });

    [Fact]
    public async Task OneThatTakesApprovalWaitsForIt() => await Run(async (conn, u) =>
    {
        await conn.ExecuteAsync("UPDATE media.category SET owner_id = @admin WHERE id = @category; UPDATE media.category_group SET can_contribute = TRUE WHERE category_id = @category AND group_id = @group;", new { admin = u.Admin, category = u.Category, group = u.FriendGroup });

        await Received(conn, u.Friend, u.Category);
        var media = Guid.CreateVersion7();
        Assert.True(await Complete(conn, (await Claim(conn, 1))!.Value, [], media));

        Assert.Equal(u.Friend, await conn.ExecuteScalarAsync<Guid?>("SELECT submitted_by FROM media.category_submission WHERE media_id = @media AND category_id = @category;", new { media, category = u.Category }));
        Assert.False(await InCategory(conn, media));
    });

    // rather than being lost, as it was accepted when it was sent
    [Fact]
    public async Task OneTheCategoryNoLongerTakesIsStillTheirs() => await Run(async (conn, u) =>
    {
        await Received(conn, u.Friend, u.Category);
        var media = Guid.CreateVersion7();
        Assert.True(await Complete(conn, (await Claim(conn, 1))!.Value, [], media));

        Assert.False(await InCategory(conn, media));
        Assert.Contains(media, await conn.QueryAsync<Guid>("SELECT media_id FROM media.get_unfiled_media(@friend);", new { friend = u.Friend }));
    });

    [Fact]
    public async Task ThrowingAnUploadAwayEndsTheWorkOnIt() => await Run(async (conn, u) =>
    {
        var upload = await Received(conn, u.Admin, u.Category);
        var claim = (await Claim(conn, _all))!.Value;

        Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT media.delete_upload(@admin, @upload);", new { admin = u.Admin, upload }));

        Assert.False(await Renew(conn, claim));
        Assert.False(await Complete(conn, claim));
        Assert.Null(await Fail(conn, claim));
    });

    [Fact]
    public async Task AdminsSeeHowItIsGoing() => await Run(async (conn, u) =>
    {
        // what else this database has, which is not this test's
        await conn.ExecuteAsync("UPDATE media.processing_task SET status = 'done'; DELETE FROM media.processor;");

        Assert.Equal("[]", (await Status()).GetProperty("failures").GetRawText());

        // one waits, one is being done, and one failed for good
        var failing = await Received(conn, u.Admin, u.Category);

        for (var i = 0; i < 3; i++)
        {
            await Fail(conn, (await Claim(conn, 1))!.Value);
            await RunOut(conn);
        }

        await Received(conn, u.Admin, u.Category);
        var claim = (await Claim(conn, 1))!.Value;
        await Received(conn, u.Admin, u.Category);

        await Note(conn, "test", 7);
        await Note(conn, "left behind", 6);

        var status = await Status();
        var stages = status.GetProperty("stages").EnumerateArray().ToList();

        Assert.Equal([1, 2, 3, 4], stages.Select(s => s.GetProperty("stage").GetInt32()));
        Assert.Equal((1, 0, 1, 1), (Count("waiting"), Count("retrying"), Count("claimed"), Count("failed")));
        Assert.Equal(JsonValueKind.String, stages[0].GetProperty("oldest").ValueKind);
        Assert.Equal(JsonValueKind.Null, stages[1].GetProperty("oldest").ValueKind);

        var failure = Assert.Single(status.GetProperty("failures").EnumerateArray());

        Assert.Equal(("IMG_1.jpg", "went wrong", "test"), (failure.GetProperty("file_name").GetString(), failure.GetProperty("error").GetString(), failure.GetProperty("claimed_by").GetString()));
        Assert.Equal(JsonValueKind.Null, failure.GetProperty("media_id").ValueKind);

        Assert.Equal(
            [("left behind", false, "[]"), ("test", true, "[1]")],
            status.GetProperty("processors").EnumerateArray().Select(p => (p.GetProperty("name").GetString()!, p.GetProperty("is_current").GetBoolean(), p.GetProperty("working_on").GetRawText())));

        // whoever sent it is told as well
        Assert.Equal("failed", await conn.ExecuteScalarAsync<string>("SELECT processing FROM media.get_uploads(@admin) WHERE id = @failing;", new { admin = u.Admin, failing }));

        // and nobody else about any of it
        Assert.Null(await conn.ExecuteScalarAsync<string?>("SELECT media.get_processing_status(@friend, 7);", new { friend = u.Friend }));

        // one at a long video does not ask, and is not gone
        await conn.ExecuteAsync("UPDATE media.processor SET last_seen = NOW() - INTERVAL '1 hour';");
        Assert.All((await Status()).GetProperty("processors").EnumerateArray(), p => Assert.True(p.GetProperty("is_silent").GetBoolean()));
        Assert.True(await Renew(conn, claim));
        Assert.Equal(["test"], await conn.QueryAsync<string>("SELECT name FROM media.processor WHERE last_seen = NOW();"));

        // one not seen for long is forgotten when another asks
        await conn.ExecuteAsync("UPDATE media.processor SET last_seen = NOW() - INTERVAL '31 days';");
        await Note(conn, "test", 7);
        Assert.Equal(["test"], await conn.QueryAsync<string>("SELECT name FROM media.processor;"));

        int Count(string what) => stages[0].GetProperty(what).GetInt32();

        async Task<JsonElement> Status() => JsonSerializer.Deserialize<JsonElement>(
            (await conn.ExecuteScalarAsync<string>("SELECT media.get_processing_status(@admin, 7);", new { admin = u.Admin }))!);

        static Task Note(NpgsqlConnection conn, string name, int version) =>
            conn.ExecuteAsync("SELECT media.note_processor(@name, ARRAY[1, 2]::SMALLINT[], @version);", new { name, version });
    });

    [Fact]
    public async Task AdminsCanHaveWhatFailedTriedAgain() => await Run(async (conn, u) =>
    {
        await conn.ExecuteAsync("UPDATE media.processing_task SET status = 'done';");

        var tasks = new List<Guid>();

        for (var i = 0; i < 2; i++)
        {
            var upload = await Received(conn, u.Admin, u.Category);
            tasks.Add(await conn.ExecuteScalarAsync<Guid>("UPDATE media.processing_task SET status = 'failed', attempts = 3, finished = NOW() WHERE upload_id = @upload RETURNING id;", new { upload }));
        }

        Assert.Equal(1, await Retry(u.Friend, null));
        Assert.Null(await Claim(conn, _all));

        // the one asked for, and as often as if it were new
        Assert.Equal(0, await Retry(u.Admin, [tasks[1]]));
        Assert.Equal("waiting", await Fail(conn, (await Claim(conn, _all))!.Value));
        await RunOut(conn);
        Assert.NotNull(await Claim(conn, _all));
        Assert.Null(await Claim(conn, _all));

        // the rest, and not the one somebody is at
        Assert.Equal(0, await Retry(u.Admin, null));
        Assert.NotNull(await Claim(conn, _all));
        Assert.Null(await Claim(conn, _all));

        Task<int> Retry(Guid user, Guid[]? ids) =>
            conn.ExecuteScalarAsync<int>("SELECT media.retry_processing_tasks(@user, @ids);", new { user, ids });
    });

    // ------------------------------------------------------------------ helpers

    // as if it had been sent.  only admins can for now, and these are about what comes after
    static async Task<Guid> Received(NpgsqlConnection conn, Guid user, Guid category)
    {
        var id = Guid.CreateVersion7();

        await conn.ExecuteAsync(
            """
            INSERT INTO media.upload (id, user_id, category_id, status, file_name, file_size, received_bytes, created, modified)
            VALUES (@id, @user, @category, 'checking', 'IMG_1.jpg', 10, 10, NOW(), NOW());
            """,
            new { id, user, category });

        Assert.Equal("received", await conn.ExecuteScalarAsync<string>("SELECT media.finish_upload(@id, @hash);", new { id, hash = id.ToByteArray() }));

        return id;
    }

    static async Task<Guid?> Claim(NpgsqlConnection conn, params short[] stages)
    {
        var claim = Guid.CreateVersion7();

        return await conn.ExecuteScalarAsync<bool>("SELECT media.claim_processing_task(@claim, 'test', @stages, INTERVAL '5 minutes', 3);", new { claim, stages })
            ? claim
            : null;
    }

    static async Task<(Guid Upload, int Stage)?> Next(NpgsqlConnection conn, params short[] stages) =>
        await Claim(conn, stages) is { } claim
            ? await conn.QuerySingleAsync<(Guid, int)>("SELECT upload_id, stage::INTEGER FROM media.get_processing_claim(@claim);", new { claim })
            : null;

    static Task<Guid?> Upload(NpgsqlConnection conn, Guid claim) =>
        conn.ExecuteScalarAsync<Guid?>("SELECT upload_id FROM media.get_processing_claim(@claim);", new { claim });

    static Task<bool> Renew(NpgsqlConnection conn, Guid claim) =>
        conn.ExecuteScalarAsync<bool>("SELECT media.renew_processing_claim(@claim, INTERVAL '5 minutes');", new { claim });

    static Task<string?> Fail(NpgsqlConnection conn, Guid claim, bool refuse = false) =>
        conn.ExecuteScalarAsync<string?>("SELECT media.fail_processing_task(@claim, 'went wrong', @refuse, 3);", new { claim, refuse });

    static Task<bool> Complete(NpgsqlConnection conn, Guid claim, short[]? next = null, Guid? media = null, string type = "photo", float? duration = null, string scale = "qvg")
    {
        var id = media ?? Guid.CreateVersion7();
        var files = new[] { new { scale, path = $"/assets/uploads/{id}/{scale}/img-1.avif", isPoster = type == "video", width = 320, height = 240, bytes = 100 } };

        return conn.ExecuteScalarAsync<bool>(
            "SELECT media.complete_processing_task(@claim, @id, @type, '2026-07-04T12:00:00Z', @duration, '{}'::JSONB, @files::JSONB, @next);",
            new { claim, id, type, duration, files = JsonSerializer.Serialize(files), next = next ?? [] });
    }

    static Task<bool> InCategory(NpgsqlConnection conn, Guid media) =>
        conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.category_media WHERE media_id = @media);", new { media });

    // time passes: for one claim, or for whatever is not to be tried yet
    static Task RunOut(NpgsqlConnection conn, Guid? claim = null) =>
        conn.ExecuteAsync("UPDATE media.processing_task SET available_at = NOW() WHERE @claim IS NULL OR claim_id = @claim;", new { claim });

    // what fails would otherwise end the transaction
    static async Task Attempt(NpgsqlConnection conn, Func<Task> what)
    {
        await conn.ExecuteAsync("SAVEPOINT attempt;");

        try
        {
            await what();
        }
        catch
        {
            await conn.ExecuteAsync("ROLLBACK TO SAVEPOINT attempt;");
            throw;
        }
    }

    async Task Run(Func<NpgsqlConnection, Universe, Task> test)
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var tran = await conn.BeginTransactionAsync(TestContext.Current.CancellationToken);

        await conn.ExecuteAsync("SET LOCAL ROLE svc_maw_media; UPDATE media.processing_task SET status = 'done' WHERE status IN ('waiting', 'claimed');");

        await test(conn, u);
    }
}
