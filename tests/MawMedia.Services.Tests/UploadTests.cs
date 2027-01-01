using System.Text.Json;
using Dapper;
using MawMedia.Services.Abstractions;
using Npgsql;

namespace MawMedia.Services.Tests;

// files people send, as far as the database decides about them: docs/content-management.md, section
// 5.1.  Api/UploadRoutesTests has the files themselves.
//
// as the api's own account, in transactions that are rolled back.  only admins can upload for now, so
// Admin is who does here.
public class UploadTests
{
    const long GB = 1_000_000_000;

    static readonly byte[] _hash = [.. Enumerable.Repeat((byte)1, 32)];
    static readonly byte[] _otherHash = [.. Enumerable.Repeat((byte)2, 32)];

    readonly TestFixture _fixture;

    public UploadTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task OnlyAdminsUploadForNow() => await Run(async (conn, u) =>
    {
        Assert.Equal(AccessOutcome.Applied, (await Create(conn, u.Admin, u.Category)).Outcome);

        // sees it, and may not add to it
        Assert.Equal(AccessOutcome.NotAllowed, (await Create(conn, u.Friend, u.Category)).Outcome);
        Assert.Equal(AccessOutcome.NotFound, (await Create(conn, u.Outsider, u.Category)).Outcome);
        Assert.Equal(AccessOutcome.NotFound, (await Create(conn, Guid.CreateVersion7(), u.Category)).Outcome);
        Assert.Equal(AccessOutcome.NotFound, (await Create(conn, u.Admin, Guid.CreateVersion7())).Outcome);

        // may add to their own, and would be let in by that alone
        await conn.ExecuteAsync("UPDATE media.category SET owner_id = @friend WHERE id = @category;", new { friend = u.Friend, category = u.Category });
        Assert.Equal("publish", await conn.ExecuteScalarAsync<string>("SELECT media.get_add_media_mode(@friend, @category);", new { friend = u.Friend, category = u.Category }));
        Assert.Equal(AccessOutcome.NotAllowed, (await Create(conn, u.Friend, u.Category)).Outcome);
    });

    [Fact]
    public async Task EverythingKeptOrArrivingCountsTowardsTheAllowance() => await Run(async (conn, u) =>
    {
        await Received(conn, u.Admin, u.Category, _hash, size: 10);
        await Create(conn, u.Admin, u.Category, size: 5);

        // one that was not kept does not
        Assert.Equal("duplicate", await Finish(conn, await Whole(conn, u.Admin, u.Category, size: 10), _hash));

        Assert.Equal((15L, null), await Allowance(conn, u.Admin));

        // for everybody else there is an end to it, and one of their own if they were given one
        Assert.Equal((0L, 50 * GB), await Allowance(conn, u.Friend));

        await AsPostgres(conn, "UPDATE media.user SET upload_allowance_bytes = 7 WHERE id = @friend;", new { friend = u.Friend });
        Assert.Equal((0L, 7L), await Allowance(conn, u.Friend));
    });

    [Fact]
    public async Task TheSameFileIsKeptOnceInEachCategory() => await Run(async (conn, u) =>
    {
        var other = await Category(conn, u.Admin);

        // both on their way at once, under different names
        var first = await Whole(conn, u.Admin, u.Category, "IMG_1.jpg");
        var second = await Whole(conn, u.Admin, u.Category, "IMG_1 (1).jpg");
        var elsewhere = await Whole(conn, u.Admin, other, "IMG_1.jpg");
        var different = await Whole(conn, u.Admin, u.Category, "IMG_1.jpg");

        Assert.Equal("received", await Finish(conn, first, _hash));
        Assert.Equal("duplicate", await Finish(conn, second, _hash));
        Assert.Equal("received", await Finish(conn, elsewhere, _hash));
        Assert.Equal("received", await Finish(conn, different, _otherHash));

        // it was not all there
        Assert.Equal("refused", await Finish(conn, await Whole(conn, u.Admin, u.Category), null));

        // decided once
        Assert.Null(await Finish(conn, second, _otherHash));

        // thrown away, the same file can come again
        Assert.True(await Delete(conn, u.Admin, first));
        Assert.Equal("received", await Finish(conn, await Whole(conn, u.Admin, u.Category), _hash));
    });

    [Fact]
    public async Task SaysWhatToDoWithEachFile() => await Run(async (conn, u) =>
    {
        var other = await Category(conn, u.Admin);
        var here = await Received(conn, u.Admin, u.Category, _hash, "here.jpg", 10);
        var elsewhere = await Received(conn, u.Admin, other, _otherHash, "elsewhere.jpg", 20);
        var (_, partial) = await Create(conn, u.Admin, u.Category, "partial.mov", 30);
        var checking = await Whole(conn, u.Admin, u.Category, "checking.mov", 40);

        object[] files =
        [
            new { name = "renamed.jpg", size = 10, sha256 = Convert.ToHexString(_hash) },
            new { name = "renamed.jpg", size = 20, sha256 = Convert.ToHexString(_otherHash) },
            new { name = "partial.mov", size = 30 },
            new { name = "checking.mov", size = 40 },
            new { name = "elsewhere.jpg", size = 20 },
            // cameras start again at the same names
            new { name = "elsewhere.jpg", size = 21 },
            new { name = "here.jpg", size = 10, sha256 = new string('0', 64) },
            // changed since the first part of it was sent
            new { name = "partial.mov", size = 30, modified = "2026-12-01T00:00:00Z" },
        ];

        Assert.Equal(
            [
                ("here", here, u.Category),
                ("elsewhere", elsewhere, other),
                ("resume", partial, u.Category),
                ("here", checking, u.Category),
                ("maybe", elsewhere, other),
                ("send", null, null),
                ("send", null, null),
                ("send", null, null)
            ],
            await Find(conn, u.Admin, u.Category, files));

        // nobody is told what somebody else has
        Assert.All(await Find(conn, u.Friend, u.Category, files), f => Assert.Equal(("send", null, null), f));
    });

    [Fact]
    public async Task SaysWhetherAPhotoCanBeMovedHereOrIsInNoCategory() => await Run(async (conn, u) =>
    {
        var other = await Category(conn, u.Admin);
        var upload = await Received(conn, u.Admin, u.Category, _hash);

        Assert.Equal(("elsewhere", null, false), await FindOne(other));

        // as what an admin uploads to the library becomes the library's
        await conn.ExecuteAsync("UPDATE media.upload SET media_id = @media WHERE id = @upload;", new { media = u.Spare.Id, upload });

        Assert.Equal(("elsewhere", u.Spare.Id, true), await FindOne(other));
        Assert.Equal(("here", u.Spare.Id, false), await FindOne(u.Category));

        // not by somebody who decides about neither
        await conn.ExecuteAsync("UPDATE media.upload SET user_id = @friend WHERE id = @upload;", new { friend = u.Friend, upload });
        Assert.Equal(("elsewhere", u.Spare.Id, false), await FindOne(other, u.Friend));

        await AsPostgres(conn, "UPDATE media.media SET owner_id = @friend WHERE id = @media; DELETE FROM media.category_media WHERE media_id = @media;", new { friend = u.Friend, media = u.Spare.Id });
        Assert.Equal(("unfiled", u.Spare.Id, false), await FindOne(other, u.Friend));
        Assert.Equal(("unfiled", u.Spare.Id, false), await FindOne(u.Category, u.Friend));

        Task<(string, Guid?, bool)> FindOne(Guid category, Guid? user = null) =>
            conn.QuerySingleAsync<(string, Guid?, bool)>(
                "SELECT answer, media_id, can_move FROM media.find_uploads(@user, @category, @files::JSONB);",
                new { user = user ?? u.Admin, category, files = JsonSerializer.Serialize(new[] { new { name = "any.jpg", size = 1, sha256 = Convert.ToHexString(_hash) } }) });
    });

    [Fact]
    public async Task NobodyElseCanTouchAnUpload() => await Run(async (conn, u) =>
    {
        var (_, id) = await Create(conn, u.Admin, u.Category, size: 10);

        Assert.Null(await Progress(conn, u.Friend, id, 5));
        Assert.False(await Delete(conn, u.Friend, id));
        Assert.Empty(await Uploads(conn, u.Friend, id));
        Assert.Empty(await Uploads(conn, u.Friend, null));

        Assert.Equal("uploading", await Progress(conn, u.Admin, id, 5));
        Assert.Equal("checking", await Progress(conn, u.Admin, id, 10));
        Assert.Null(await Progress(conn, u.Admin, id, 10));

        // an admin can look at anybody's, and it is not among their own
        await conn.ExecuteAsync("UPDATE media.upload SET user_id = @friend WHERE id = @id;", new { friend = u.Friend, id });
        Assert.Equal([id], await Uploads(conn, u.Admin, id));
        Assert.DoesNotContain(id, await Uploads(conn, u.Admin, null));
        Assert.False(await Delete(conn, u.Admin, id));
    });

    [Fact]
    public async Task OneThatBecameAPhotoIsLeftAlone() => await Run(async (conn, u) =>
    {
        var id = await Received(conn, u.Admin, u.Category, _hash);

        await conn.ExecuteAsync("UPDATE media.upload SET media_id = @media WHERE id = @id;", new { media = u.Open.Id, id });

        Assert.False(await Delete(conn, u.Admin, id));
        Assert.Empty(await Uploads(conn, u.Admin, null));
        Assert.Equal([id], await Uploads(conn, u.Admin, id));
    });

    [Fact]
    public async Task WhatWasNeverFinishedIsForgotten() => await Run(async (conn, u) =>
    {
        var (_, old) = await Create(conn, u.Admin, u.Category);
        var (_, recent) = await Create(conn, u.Admin, u.Category);
        var whole = await Received(conn, u.Admin, u.Category, _hash);

        await conn.ExecuteAsync("UPDATE media.upload SET modified = NOW() - INTERVAL '8 days' WHERE id = ANY(@ids);", new { ids = new[] { old, whole } });

        var removed = (await conn.QueryAsync<Guid>("SELECT id FROM media.delete_abandoned_uploads(NOW() - INTERVAL '7 days');")).ToList();

        Assert.Contains(old, removed);
        Assert.DoesNotContain(recent, removed);
        Assert.DoesNotContain(whole, removed);
    });

    // ------------------------------------------------------------------ helpers

    static async Task<(AccessOutcome Outcome, Guid Id)> Create(NpgsqlConnection conn, Guid user, Guid category, string name = "photo.jpg", long size = 10)
    {
        var id = Guid.CreateVersion7();

        return (
            await conn.ExecuteScalarAsync<AccessOutcome>(
                "SELECT media.create_upload(@user, @id, @category, @name, @size, NULL, @allowance);",
                new { user, id, category, name, size, allowance = 50 * GB }),
            id);
    }

    // all of it is here, and not hashed yet
    static async Task<Guid> Whole(NpgsqlConnection conn, Guid user, Guid category, string name = "photo.jpg", long size = 10)
    {
        var (outcome, id) = await Create(conn, user, category, name, size);

        Assert.Equal(AccessOutcome.Applied, outcome);
        Assert.Equal("checking", await Progress(conn, user, id, size));

        return id;
    }

    static async Task<Guid> Received(NpgsqlConnection conn, Guid user, Guid category, byte[] hash, string name = "photo.jpg", long size = 10)
    {
        var id = await Whole(conn, user, category, name, size);

        Assert.Equal("received", await Finish(conn, id, hash));

        return id;
    }

    static Task<string?> Progress(NpgsqlConnection conn, Guid user, Guid id, long received) =>
        conn.ExecuteScalarAsync<string?>("SELECT media.set_upload_progress(@user, @id, @received);", new { user, id, received });

    static Task<string?> Finish(NpgsqlConnection conn, Guid id, byte[]? hash) =>
        conn.ExecuteScalarAsync<string?>("SELECT media.finish_upload(@id, @hash);", new { id, hash });

    static Task<bool> Delete(NpgsqlConnection conn, Guid user, Guid id) =>
        conn.ExecuteScalarAsync<bool>("SELECT media.delete_upload(@user, @id);", new { user, id });

    static async Task<List<Guid>> Uploads(NpgsqlConnection conn, Guid user, Guid? id) =>
        (await conn.QueryAsync<Guid>("SELECT id FROM media.get_uploads(@user, @id);", new { user, id })).ToList();

    static Task<(long, long?)> Allowance(NpgsqlConnection conn, Guid user) =>
        conn.QuerySingleAsync<(long, long?)>("SELECT * FROM media.get_upload_allowance(@user, @allowance);", new { user, allowance = 50 * GB });

    static async Task<List<(string, Guid?, Guid?)>> Find(NpgsqlConnection conn, Guid user, Guid category, object[] files) =>
        (await conn.QueryAsync<(string, Guid?, Guid?)>(
            "SELECT answer, upload_id, category_id FROM media.find_uploads(@user, @category, @files::JSONB) ORDER BY file_index;",
            new { user, category, files = JsonSerializer.Serialize(files) })).ToList();

    static async Task<Guid> Category(NpgsqlConnection conn, Guid user)
    {
        var id = Guid.CreateVersion7();

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT media.create_category(@user, @id, @name, '2027-07-04');", new { user, id, name = $"uploads {id:N}" }));

        return id;
    }

    static Task AsPostgres(NpgsqlConnection conn, string sql, object param) =>
        conn.ExecuteAsync($"RESET ROLE; {sql} SET LOCAL ROLE svc_maw_media;", param);

    async Task Run(Func<NpgsqlConnection, Universe, Task> test)
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var tran = await conn.BeginTransactionAsync(TestContext.Current.CancellationToken);

        await conn.ExecuteAsync("SET LOCAL ROLE svc_maw_media;");

        await test(conn, u);
    }
}
