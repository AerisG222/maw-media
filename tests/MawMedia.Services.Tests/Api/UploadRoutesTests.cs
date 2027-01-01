using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Dapper;
using MawMedia.Models;
using Microsoft.Extensions.DependencyInjection;

namespace MawMedia.Services.Tests.Api;

// sending files in chunks, through the routes and onto the disk: docs/content-management.md, section
// 5.1.  UploadTests has what the database decides.
//
// nothing runs in the background here, so Checked does what the api would do by itself
[Collection(ProcessingTests.COLLECTION)]
public class UploadRoutesTests
    : ApiTestBase
{
    readonly TestFixture _fixture;

    public UploadRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AFileSentInChunksIsKeptUnderItsName()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        var content = RandomNumberGenerator.GetBytes(1_000);
        const string name = "Überraschung – 写真 (1).JPG";

        // a path some browsers put in front
        var upload = await Create(client, u.Category, $@"C:\fakepath\{name}", content.Length);

        Assert.Equal((name, "uploading", 0), (upload.FileName, upload.Status, upload.ReceivedBytes));

        Assert.Equal(new UploadProgress(600, "uploading"), await Added(client, upload.Id, 0, content[..600]));
        Assert.Equal(600, (await Get(client, upload.Id)).ReceivedBytes);
        Assert.Equal(new UploadProgress(1_000, "checking"), await Added(client, upload.Id, 600, content[600..]));

        Assert.Equal("received", await Checked(client, upload.Id));

        var original = await client.GetAsync(Uri($"/{upload.Id}/original"), Token);

        Assert.Equal(content, await original.Content.ReadAsByteArrayAsync(Token));
        Assert.Equal("attachment", original.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(name, original.Content.Headers.ContentDisposition?.FileNameStar);

        // by ids alone
        Assert.True(File.Exists(Path.Combine(ApiFactory.UploadRoot, u.Admin.ToString(), DateFolder.For(upload.Id), upload.Id.ToString(), "original")));

        Assert.Equal(1_000, (await Overview(client)).UsedBytes);
    }

    [Fact]
    public async Task AChunkGoesWhereTheFileEndsOrNowhere()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        var upload = await Create(client, u.Category, "clip.mov", 10);

        await Added(client, upload.Id, 0, [1, 2, 3, 4]);

        // the same again, as the answer was lost, and one too far on
        foreach (var offset in new[] { 0, 6 })
        {
            var response = await Put(client, upload.Id, offset, [1, 2, 3, 4]);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(new UploadProgress(4, "uploading"), await response.Content.ReadFromJsonAsync<UploadProgress>(JsonOptions, Token));
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await Put(client, upload.Id, 4, new byte[7])).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Put(client, upload.Id, 4, new byte[UploadRepository.CHUNK_BYTES + 1])).StatusCode);

        await Added(client, upload.Id, 4, [5, 6, 7, 8, 9, 10]);

        // the last one again
        var last = await Put(client, upload.Id, 4, [5, 6, 7, 8, 9, 10]);

        Assert.Equal(HttpStatusCode.Conflict, last.StatusCode);
        Assert.Equal(10, (await last.Content.ReadFromJsonAsync<UploadProgress>(JsonOptions, Token))!.ReceivedBytes);

        Assert.Equal("received", await Checked(client, upload.Id));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], await client.GetByteArrayAsync(Uri($"/{upload.Id}/original"), Token));
    }

    // the api stopped after writing the last of it, and before noting that
    [Fact]
    public async Task OneThatIsWholeWithoutThatBeingNotedCanBeFinished()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        var upload = await Create(client, u.Category, "clip.mov", 3);

        await File.WriteAllBytesAsync(Path.Combine(ApiFactory.UploadRoot, u.Admin.ToString(), DateFolder.For(upload.Id), upload.Id.ToString(), "part"), [1, 2, 3], Token);

        Assert.Equal(3, (await Get(client, upload.Id)).ReceivedBytes);
        Assert.Equal(new UploadProgress(3, "checking"), await Added(client, upload.Id, 3, []));
        Assert.Equal("received", await Checked(client, upload.Id));
    }

    [Fact]
    public async Task TheSameFileTwiceIsKeptOnceAndTheOtherDeleted()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        var content = RandomNumberGenerator.GetBytes(50);

        var first = await Send(client, u.Category, "one.jpg", content);

        Assert.Equal(["here"], await Find(client, u.Category, new UploadCandidate("two.jpg", 50, null, Convert.ToHexStringLower(SHA256.HashData(content)))));

        // sent all the same
        var second = await Create(client, u.Category, "two.jpg", content.Length);
        await Added(client, second.Id, 0, content);

        Assert.Equal("duplicate", await Checked(client, second.Id));
        Assert.False(Directory.Exists(Path.Combine(ApiFactory.UploadRoot, u.Admin.ToString(), DateFolder.For(second.Id), second.Id.ToString())));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Uri($"/{second.Id}/original"), Token)).StatusCode);
        Assert.Equal(content, await client.GetByteArrayAsync(Uri($"/{first}/original"), Token));

        // put away
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Uri($"/{second.Id}"), Token)).StatusCode);
        Assert.Equal([first], (await Overview(client)).Uploads.Select(x => x.Id));
    }

    [Fact]
    public async Task ACopyOutlivesWhatItWasMadeFrom()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        var content = RandomNumberGenerator.GetBytes(50);
        var other = Guid.CreateVersion7();

        await using (var conn = _fixture.SetupDataSource.CreateConnection())
        {
            await conn.ExecuteAsync("SELECT media.create_category(@user, @other, @name, '2001-01-02');", new { user = u.Admin, other, name = $"{u.Tag} other" });
        }

        var first = await Send(client, u.Category, "one.jpg", content);

        Assert.Equal(["elsewhere"], await Find(client, other, new UploadCandidate("one.jpg", 50, null, Convert.ToHexString(SHA256.HashData(content)))));

        var response = await client.PostAsJsonAsync(Uri($"/{first}/copy"), new { categoryId = other }, JsonOptions, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var copy = (await response.Content.ReadFromJsonAsync<Upload>(JsonOptions, Token))!;

        Assert.Equal((other, "one.jpg"), (copy.CategoryId, copy.FileName));
        Assert.Equal("received", await Checked(client, copy.Id));

        // counts again, though it takes no more room
        Assert.Equal(100, (await Overview(client)).UsedBytes);

        await client.DeleteAsync(Uri($"/{first}"), Token);

        Assert.Equal(content, await client.GetByteArrayAsync(Uri($"/{copy.Id}/original"), Token));
    }

    [Fact]
    public async Task WhatCanNotBeTakenIsRefusedBeforeItIsSent()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);

        Assert.Equal(HttpStatusCode.BadRequest, await Try(null, 1));
        Assert.Equal(HttpStatusCode.BadRequest, await Try("folder/", 1));
        Assert.Equal(HttpStatusCode.BadRequest, await Try("line\nbreak.jpg", 1));
        Assert.Equal(HttpStatusCode.BadRequest, await Try(new string('x', 252) + ".jpg", 1));
        Assert.Equal(HttpStatusCode.BadRequest, await Try("photo.exe", 1));
        Assert.Equal(HttpStatusCode.BadRequest, await Try("photo.jpg", 0));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await Try("clip.mp4", 20_000_000_001));

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Uri("/find"), new { categoryId = u.Category, files = new[] { new { name = "a.jpg", size = 1, sha256 = "nonsense" } } }, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Uri("/find"), new { categoryId = u.Category }, Token)).StatusCode);

        Assert.Empty((await Overview(client)).Uploads);

        async Task<HttpStatusCode> Try(string? fileName, long fileSize) =>
            (await client.PostAsJsonAsync(Uri(""), new { categoryId = u.Category, fileName, fileSize }, Token)).StatusCode;
    }

    [Fact]
    public async Task SomebodyElseHasNothingToDoWithIt()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        using var friend = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        using var reader = Client(u.AdminExternalId, ApiScopes.MediaRead);

        var whole = await Send(client, u.Category, "one.jpg", [1, 2, 3]);
        var partial = await Create(client, u.Category, "two.jpg", 3);

        Assert.Equal(HttpStatusCode.NotFound, (await friend.GetAsync(Uri($"/{whole}"), Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await friend.GetAsync(Uri($"/{whole}/original"), Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await friend.DeleteAsync(Uri($"/{whole}"), Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await friend.PostAsJsonAsync(Uri($"/{whole}/copy"), new { categoryId = u.Category }, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(friend, partial.Id, 0, [1, 2, 3])).StatusCode);

        // only admins for now
        Assert.Equal(HttpStatusCode.Forbidden, (await friend.PostAsJsonAsync(Uri(""), new { categoryId = u.Category, fileName = "a.jpg", fileSize = 1 }, Token)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(Uri(""), Token)).StatusCode);

        Assert.Equal([1, 2, 3], await client.GetByteArrayAsync(Uri($"/{whole}/original"), Token));
        Assert.Equal(0, (await Get(client, partial.Id)).ReceivedBytes);
    }

    // the file is somebody else's, in their folder
    [Fact]
    public async Task WhoeverDecidesAboutAPhotoCanLookAtItsOriginal()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        using var friend = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        var photo = Guid.CreateVersion7();
        var category = Guid.CreateVersion7();
        var upload = await Send(client, u.Category, "IMG_1 (1).jpg", [1, 2, 3]);

        await using (var conn = _fixture.SetupDataSource.CreateConnection())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO media.media (id, type_id, created, created_by, modified, modified_by, owner_id) VALUES (@photo, @type, NOW(), @admin, NOW(), @admin, @admin);
                INSERT INTO media.file (id, media_id, type_id, scale_id, width, height, bytes, path)
                VALUES (uuidv7(), @photo, @type, @scale, 320, 240, 1, '/assets/uploads/' || @photo || '/qvg-fill/photo.avif');
                INSERT INTO media.category (id, name, slug, effective_date, created, created_by, modified, modified_by, owner_id)
                VALUES (@category, @category, @category, '2001-01-01', NOW(), @friend, NOW(), @friend, @friend);
                INSERT INTO media.category_group (category_id, group_id, created, created_by) VALUES (@category, media.ensure_personal_group(@friend), NOW(), @friend);
                INSERT INTO media.category_submission (category_id, media_id, submitted_by, created) VALUES (@category, @photo, @admin, NOW());
                UPDATE media.upload SET media_id = @photo, category_id = @category WHERE id = @upload;
                """,
                new { photo, type = Constants.TYPE_PHOTO, scale = Constants.SCALE_QVG_FILL, admin = u.Admin, friend = u.Friend, category, upload });
        }

        using var reads = Client(u.FriendExternalId, ApiScopes.MediaRead);
        var waiting = await reads.GetFromJsonAsync<Submission[]>(new Uri("/api/v1/submissions", UriKind.Relative), JsonOptions, Token);

        Assert.Equal(new OriginalFile(upload, "IMG_1 (1).jpg"), Assert.Single(waiting!).Original);

        var original = await friend.GetAsync(Uri($"/{upload}/original"), Token);

        Assert.Equal([1, 2, 3], await original.Content.ReadAsByteArrayAsync(Token));
        Assert.Equal("IMG_1 (1).jpg", original.Content.Headers.ContentDisposition?.FileNameStar ?? original.Content.Headers.ContentDisposition?.FileName?.Trim('"'));

        // to look at, and no more
        Assert.Equal(HttpStatusCode.NotFound, (await friend.PostAsJsonAsync(Uri($"/{upload}/copy"), new { categoryId = category }, Token)).StatusCode);
    }

    [Fact]
    public async Task WhatWasNeverFinishedIsDeleted()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        var upload = await Create(client, u.Category, "clip.mov", 10);
        var dir = Path.Combine(ApiFactory.UploadRoot, u.Admin.ToString(), DateFolder.For(upload.Id), upload.Id.ToString());

        await Added(client, upload.Id, 0, [1, 2, 3]);
        await Checker.RemoveAbandoned(Token);

        Assert.True(Directory.Exists(dir));

        await using (var conn = _fixture.SetupDataSource.CreateConnection())
        {
            await conn.ExecuteAsync("UPDATE media.upload SET modified = NOW() - INTERVAL '8 days' WHERE id = @id;", new { id = upload.Id });
        }

        await Checker.RemoveAbandoned(Token);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Uri($"/{upload.Id}"), Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(client, upload.Id, 3, [4])).StatusCode);
    }

    // ------------------------------------------------------------------ helpers

    UploadChecker Checker => Factory.Services.GetRequiredService<UploadChecker>();

    // looks after the files of every test, as the real one does for everybody, so another test may be
    // half way through this one
    async Task<string> Checked(HttpClient client, Guid id)
    {
        for (var i = 0; i < 100; i++)
        {
            await Checker.CheckAll(Token);

            if ((await Get(client, id)).Status is var status and not "checking")
            {
                return status;
            }

            await Task.Delay(50, Token);
        }

        throw new TimeoutException($"upload {id} was never checked");
    }

    async Task<Guid> Send(HttpClient client, Guid category, string name, byte[] content)
    {
        var upload = await Create(client, category, name, content.Length);

        await Added(client, upload.Id, 0, content);

        Assert.Equal("received", await Checked(client, upload.Id));

        return upload.Id;
    }

    static async Task<Upload> Create(HttpClient client, Guid categoryId, string fileName, long fileSize)
    {
        var response = await client.PostAsJsonAsync(Uri(""), new { categoryId, fileName, fileSize, fileModified = "2026-12-24T18:30:00.123Z" }, Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var upload = (await response.Content.ReadFromJsonAsync<Upload>(JsonOptions, Token))!;

        Assert.EndsWith($"/uploads/{upload.Id}", response.Headers.Location?.ToString(), StringComparison.Ordinal);

        return upload;
    }

    static async Task<Upload> Get(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<Upload>(Uri($"/{id}"), JsonOptions, Token))!;

    static async Task<UploadOverview> Overview(HttpClient client) =>
        (await client.GetFromJsonAsync<UploadOverview>(Uri(""), JsonOptions, Token))!;

    static async Task<List<string>> Find(HttpClient client, Guid categoryId, params UploadCandidate[] files)
    {
        var response = await client.PostAsJsonAsync(Uri("/find"), new { categoryId, files }, JsonOptions, Token);

        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<List<UploadMatch>>(JsonOptions, Token))!.Select(m => m.Answer).ToList();
    }

    static async Task<UploadProgress> Added(HttpClient client, Guid id, long offset, byte[] chunk)
    {
        var response = await Put(client, id, offset, chunk);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<UploadProgress>(JsonOptions, Token))!;
    }

    static async Task<HttpResponseMessage> Put(HttpClient client, Guid id, long offset, byte[] chunk)
    {
        using var content = new ByteArrayContent(chunk);

        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        return await client.PutAsync(Uri($"/{id}/content?offset={offset}"), content, Token);
    }

    static Uri Uri(string path) => new($"/api/v1/uploads{path}", UriKind.Relative);
}
