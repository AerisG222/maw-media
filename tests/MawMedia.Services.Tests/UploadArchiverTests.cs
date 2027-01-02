using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using MawMedia.Jobs.ArchiveUploads;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using NodaTime;
using Npgsql;

namespace MawMedia.Services.Tests;

// second copies of what people upload: which files get one, and what a pass does about them.
// S3ArchiveStoreTests has what is said to aws.
public sealed class UploadArchiverTests
    : IDisposable
{
    readonly TestFixture _fixture;
    readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("maw-media-archive-");

    static CancellationToken Token => TestContext.Current.CancellationToken;

    public UploadArchiverTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    public void Dispose() => _dir.Delete(true);

    // ------------------------------------------------------------------ which

    [Fact]
    public async Task OnlyWhatIsPublishedIsToBeCopied() => await Run(async (conn, u) =>
    {
        var upload = await Received(conn, u.Friend, u.Category, u.Open.Id);
        await Received(conn, u.Friend, u.Category, null);

        // a category of the library is no draft, whoever sees it
        Assert.Equal([upload], await Waiting(conn, u));
        await conn.ExecuteAsync("DELETE FROM media.category_group WHERE category_id = @category;", new { category = u.Category });
        Assert.Equal([upload], await Waiting(conn, u));

        // somebody's own is one, until it is shared with more than themselves and the admins
        await conn.ExecuteAsync("UPDATE media.category SET owner_id = @friend WHERE id = @category;", new { category = u.Category, friend = u.Friend });
        Assert.Empty(await Waiting(conn, u));

        await conn.ExecuteAsync(
            """
            INSERT INTO media.group (id, name, kind, owner_id, created, created_by) VALUES (@personal, @personal::TEXT, 'personal', @friend, NOW(), @friend);
            INSERT INTO media.category_group (category_id, group_id, created, created_by) VALUES (@category, @personal, NOW(), @friend), (@category, media.get_admin_group_id(), NOW(), @friend);
            """,
            new { category = u.Category, friend = u.Friend, personal = Guid.CreateVersion7() });
        Assert.Empty(await Waiting(conn, u));

        // a link anyone can open shows it too
        await Link(conn, u);
        Assert.Equal([upload], await Waiting(conn, u));
        await conn.ExecuteAsync("UPDATE media.share_link SET revoked_at = NOW() WHERE category_id = @category;", new { category = u.Category });
        Assert.Empty(await Waiting(conn, u));

        await Share(conn, u);
        Assert.Equal([upload], await Waiting(conn, u));

        // in no category: removed, or never approved
        await conn.ExecuteAsync("DELETE FROM media.category_media WHERE media_id = @media;", new { media = u.Open.Id });
        Assert.Empty(await Waiting(conn, u));
    });

    [Fact]
    public async Task ACopyIsMadeOnceAndStaysNoted() => await Run(async (conn, u) =>
    {
        var first = await Received(conn, u.Friend, u.Category, u.Open.Id);
        var second = await Received(conn, u.Friend, u.Category, u.Spare.Id);

        // what went wrong waits for the others
        Assert.True(await Set(first, "no answer"));
        Assert.Equal([second, first], await Waiting(conn, u));

        Assert.True(await Set(first, null));
        Assert.Equal([second], await Waiting(conn, u));
        Assert.Null(await conn.ExecuteScalarAsync<string?>("SELECT archive_error FROM media.upload WHERE id = @first;", new { first }));

        // and nothing takes that back
        Assert.False(await Set(first, "too late"));
        Assert.False(await Set(Guid.CreateVersion7(), null));
        Assert.Equal([second], await Waiting(conn, u));

        Task<bool> Set(Guid id, string? error) =>
            conn.ExecuteScalarAsync<bool>("SELECT media.set_upload_archived(@id, @error);", new { id, error });
    });

    [Fact]
    public async Task AdminsSeeWhatHasNoCopyYet() => await Run(async (conn, u) =>
    {
        // those of other tests
        await conn.ExecuteAsync("UPDATE media.upload SET archived = NOW() - INTERVAL '1 year';");
        Assert.Equal((0, 0, false), await Status());

        var upload = await Received(conn, u.Friend, u.Category, u.Open.Id);
        Assert.Equal((1, 0, false), await Status());

        // put there long ago, and shared just now: nothing is late
        await conn.ExecuteAsync(
            """
            UPDATE media.category SET owner_id = @friend WHERE id = @category;
            UPDATE media.category_media SET created = NOW() - INTERVAL '40 days' WHERE category_id = @category;
            """,
            new { category = u.Category, friend = u.Friend });
        Assert.Equal((1, 0, false), await Status());

        // which the api itself never changes, and may not
        await conn.ExecuteAsync(
            """
            RESET ROLE;
            UPDATE media.category_group SET created = NOW() - INTERVAL '2 days' WHERE category_id = @category;
            SET LOCAL ROLE svc_maw_media;
            """,
            new { category = u.Category });
        await conn.ExecuteAsync("SELECT media.set_upload_archived(@upload, 'no answer');", new { upload });
        Assert.Equal((1, 1, true), await Status());

        // nor is anything when a link made just now is all that shows it
        await conn.ExecuteAsync("DELETE FROM media.category_group WHERE category_id = @category;", new { category = u.Category });
        Assert.Equal((0, 0, false), await Status());
        await Link(conn, u);
        Assert.Equal((1, 1, false), await Status());

        async Task<(int, int, bool)> Status()
        {
            var archive = JsonSerializer.Deserialize<JsonElement>(
                (await conn.ExecuteScalarAsync<string>("SELECT media.get_processing_status(@admin, 7);", new { admin = u.Admin }))!).GetProperty("archive");

            return (archive.GetProperty("waiting").GetInt32(), archive.GetProperty("failed").GetInt32(), archive.GetProperty("is_late").GetBoolean());
        }
    });

    // as the job reads and writes it
    [Fact]
    public async Task TheRepositoryReadsAndNotesThem()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        Guid id;

        await using (var conn = await _fixture.SetupDataSource.OpenConnectionAsync(Token))
        {
            id = await Received(conn, u.Friend, u.Category, u.Open.Id);
        }

        await using var own = _fixture.DataSource.CreateConnection();
        var repository = new UploadArchiveRepository(new FakeLogger<UploadArchiveRepository>(), own);

        var upload = Assert.Single(await repository.GetWaiting(Token), w => w.Id == id);
        Assert.Equal((u.Friend, u.Open.Id, u.Category, "Überraschung.jpg", (short)2001), (upload.UserId, upload.MediaId, upload.CategoryId, upload.FileName, upload.CategoryYear));
        Assert.Equal(id.ToByteArray(), upload.Sha256);

        Assert.True(await repository.SetFailed(id, "no answer", Token));
        Assert.True(await repository.SetArchived(id, Token));
        Assert.DoesNotContain(await repository.GetWaiting(Token), w => w.Id == id);
    }

    // ------------------------------------------------------------------ a pass

    [Fact]
    public async Task EachIsKeptUnderItsOwnNameWithWhatItIs()
    {
        var upload = await OnDisk("Überraschung.jpg", [1, 2, 3]);
        var (archive, repository) = (new FakeArchive(), new FakeRepository([upload]));

        Assert.Equal(new ArchivePass(1, 1, 3, 0, null), await Archiver(archive, repository).RunAsync(Token));

        var folder = $"uploads/{upload.UserId}/{DateFolder.For(upload.Id)}/{upload.Id}";
        Assert.Equal([$"{folder}/Überraschung.jpg", $"{folder}/upload.json"], archive.Added.Keys);
        Assert.Equal([1, 2, 3], archive.Added[$"{folder}/Überraschung.jpg"]);

        var text = System.Text.Encoding.UTF8.GetString(archive.Added[$"{folder}/upload.json"]);
        var details = JsonSerializer.Deserialize<JsonElement>(text);

        // for people to read
        Assert.Contains("Überraschung.jpg", text, StringComparison.Ordinal);
        Assert.Equal("Ann", details.GetProperty("uploadedBy").GetProperty("name").GetString());
        Assert.Equal("Hike", details.GetProperty("category").GetProperty("name").GetString());
        Assert.Equal("2027-07-04T12:00:00Z", details.GetProperty("uploaded").GetString());
        Assert.Equal(Convert.ToHexStringLower(upload.Sha256), details.GetProperty("sha256").GetString());
        Assert.Equal([(upload.Id, null)], repository.Noted);
    }

    // what is no longer as it was sent is not to be kept as if it were
    [Fact]
    public async Task AFileThatIsGoneOrBrokenDoesNotHoldUpTheOthers()
    {
        var gone = await OnDisk("gone.jpg", [1]);
        var broken = await OnDisk("broken.jpg", [2]);
        var fine = await OnDisk("fine.jpg", [3]);

        File.Delete(PathOf(gone));
        await File.WriteAllBytesAsync(PathOf(broken), [9], Token);

        var (archive, repository) = (new FakeArchive(), new FakeRepository([gone, broken, fine]));
        var pass = await Archiver(archive, repository).RunAsync(Token);

        Assert.Equal((1, 2, null), (pass.Archived, pass.Failed, pass.StoppedBecause));
        Assert.All(archive.Added.Keys, key => Assert.Contains(fine.Id.ToString(), key, StringComparison.Ordinal));
        Assert.Equal(
            [(gone.Id, "The file is not on the server any more."), (broken.Id, "The file is not what was uploaded any more."), (fine.Id, null)],
            repository.Noted);
    }

    [Fact]
    public async Task APassEndsWhenTheArchiveTakesNothing()
    {
        var (archive, repository) = (new FakeArchive { Refusal = "Access Denied" }, new FakeRepository([await OnDisk("a.jpg", [1]), await OnDisk("b.jpg", [2])]));
        var pass = await Archiver(archive, repository).RunAsync(Token);

        Assert.Equal(new ArchivePass(2, 0, 0, 1, "Access Denied"), pass);
        Assert.Equal("Access Denied", Assert.Single(repository.Noted).Error);
    }

    // ------------------------------------------------------------------ helpers

    UploadStore Store() => new(Options.Create(new UploadConfig { RootDirectory = _dir.FullName }));

    UploadArchiver Archiver(FakeArchive archive, FakeRepository repository) =>
        new(new FakeLogger<UploadArchiver>(), repository, Store(), archive, Options.Create(new ArchiveConfig()));

    string PathOf(UploadToArchive upload) => Store().GetOriginalPath(upload.UserId, upload.Id)!;

    async Task<UploadToArchive> OnDisk(string name, byte[] content)
    {
        var store = Store();
        var upload = new UploadToArchive
        {
            Id = Guid.CreateVersion7(),
            UserId = Guid.CreateVersion7(),
            UserName = "Ann",
            CategoryName = "Hike",
            CategoryYear = 2027,
            FileName = name,
            FileSize = content.Length,
            Sha256 = SHA256.HashData(content),
            Created = Instant.FromUtc(2027, 7, 4, 12, 0)
        };

        store.Create(upload.UserId, upload.Id);

        using var stream = new MemoryStream(content);
        await store.Append(upload.UserId, upload.Id, 0, content.Length, content.Length, stream, Token);
        Assert.Equal(upload.Sha256, await store.Finish(upload.UserId, upload.Id, content.Length, Token));

        return upload;
    }

    static async Task<Guid> Received(NpgsqlConnection conn, Guid user, Guid category, Guid? media)
    {
        var id = Guid.CreateVersion7();

        await conn.ExecuteAsync(
            """
            INSERT INTO media.upload (id, user_id, category_id, status, file_name, file_size, received_bytes, sha256, media_id, created, modified)
            VALUES (@id, @user, @category, 'received', 'Überraschung.jpg', 10, 10, @hash, @media, NOW(), NOW());
            """,
            new { id, user, category, media, hash = id.ToByteArray() });

        return id;
    }

    static Task Link(NpgsqlConnection conn, Universe u) =>
        conn.ExecuteAsync(
            "INSERT INTO media.share_link (id, category_id, token_hash, token_encrypted, created, created_by) VALUES (uuidv7(), @category, UUID_SEND(uuidv7()), '\\x01', NOW(), @friend);",
            new { category = u.Category, friend = u.Friend });

    static Task Share(NpgsqlConnection conn, Universe u) =>
        conn.ExecuteAsync(
            "INSERT INTO media.category_group (category_id, group_id, created, created_by) VALUES (@category, @group, NOW(), @friend);",
            new { category = u.Category, group = u.OutsiderGroup, friend = u.Friend });

    static async Task<IReadOnlyList<Guid>> Waiting(NpgsqlConnection conn, Universe u) =>
        [.. await conn.QueryAsync<Guid>("SELECT id FROM media.get_uploads_to_archive() WHERE category_id = @category;", new { category = u.Category })];

    async Task Run(Func<NpgsqlConnection, Universe, Task> test)
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(Token);
        await using var tran = await conn.BeginTransactionAsync(Token);

        await conn.ExecuteAsync("SET LOCAL ROLE svc_maw_media;");

        await test(conn, u);
    }

    sealed class FakeRepository(IReadOnlyList<UploadToArchive> waiting)
        : IUploadArchiveRepository
    {
        public List<(Guid Id, string? Error)> Noted { get; } = [];

        public Task<IReadOnlyList<UploadToArchive>> GetWaiting(CancellationToken token = default) => Task.FromResult(waiting);

        public Task<bool> SetArchived(Guid uploadId, CancellationToken token = default) => Note(uploadId, null);

        public Task<bool> SetFailed(Guid uploadId, string error, CancellationToken token = default) => Note(uploadId, error);

        Task<bool> Note(Guid id, string? error)
        {
            Noted.Add((id, error));
            return Task.FromResult(true);
        }
    }

    sealed class FakeArchive
        : IArchiveStore
    {
        public OrderedDictionary<string, byte[]> Added { get; } = [];
        public string? Refusal { get; init; }

        public async Task Add(string key, FileInfo file, byte[] sha256, CancellationToken token) =>
            await Add(key, await File.ReadAllBytesAsync(file.FullName, token), token);

        public Task Add(string key, byte[] content, CancellationToken token)
        {
            if (Refusal != null)
            {
                throw new InvalidOperationException(Refusal);
            }

            Added.Add(key, content);
            return Task.CompletedTask;
        }
    }
}
