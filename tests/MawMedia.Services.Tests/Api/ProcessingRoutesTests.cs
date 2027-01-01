using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using MawMedia.Models;
using MawMedia.Processing;
using MawMedia.Processing.Scale;
using MawMedia.Processing.Work;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace MawMedia.Services.Tests.Api;

// what a program that processes uploads does, through the routes and onto the disk:
// docs/content-management.md, section 5.2.  ProcessingTests has what the database decides.
//
// it makes nothing real here.  the api looks at how files begin, and at their size
[Collection(ProcessingTests.COLLECTION)]
public class ProcessingRoutesTests
    : ApiTestBase
{
    // nobody the database knows
    const string PROCESSOR = "abc123";

    static readonly byte[] _avif = [0, 0, 0, 0x1C, .. "ftypavif"u8, 1, 2, 3, 4];
    static readonly byte[] _mp4 = [0, 0, 0, 0x1C, .. "ftypisom"u8, 1, 2, 3, 4];

    readonly TestFixture _fixture;

    public ProcessingRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnUploadedPhotoShowsAfterTheFirstStageAndIsWholeAfterTheLast()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Processor();
        using var admin = Client(u.AdminExternalId, ApiScopes.MediaRead);
        byte[] original = [1, 2, 3, 4, 5];
        var upload = await Upload(u, "Überraschung (1).JPG", original);

        var preview = await Claim(client, upload);

        Assert.Equal((ProcessingStage.Preview, null, 5L), (preview.Stage, preview.MediaType, preview.SourceBytes));
        Assert.Equal(original, await client.GetByteArrayAsync(Uri($"/{preview.Id}/source"), Token));
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(Uri($"/{preview.Id}/renew"), null, Token)).StatusCode);

        // with a null character in it, as some cameras leave, and one that only looks like it
        var metadata = JsonDocument.Parse("""{ "ExifIFD": { "DateTimeOriginal": { "val": "2026:08:14 16:50:36" }, "OffsetTimeOriginal": { "val": "+02:00" }, "Comment": { "val": "a\u0000\u0000b\\u0000" } } }""").RootElement;

        await Done(client, preview, MediaType.Image, 1000, 750, metadata: metadata);

        var (media, taken, comment) = await QuerySingle<(Guid, Instant, string)>(
            "SELECT m.id, m.created, m.metadata #>> '{ExifIFD,Comment,val}' FROM media.upload up INNER JOIN media.media m ON m.id = up.media_id WHERE up.id = @upload;", new { upload });

        Assert.Equal((Instant.FromUtc(2026, 8, 14, 14, 50, 36), """ab\u0000"""), (taken, comment));

        var path = $"/assets/uploads/{DateFolder.For(media)}/{media}/qvg/berraschung-1.avif";

        Assert.Equal(_avif, await admin.GetByteArrayAsync(new Uri(path, UriKind.Relative), Token));
        Assert.Equal(["nhd", "qqvg", "qqvg-fill", "qvg", "qvg-fill"], await Scales(media));

        // 1000 x 750 fits full-hd, and that is all there is to view
        foreach (var (stage, scales) in new[]
        {
            (ProcessingStage.View, new[] { "full-hd" }),
            (ProcessingStage.Rest, ["full"])
        })
        {
            var claim = await Claim(client, upload);

            Assert.Equal((stage, (MediaType?)MediaType.Image), (claim.Stage, claim.MediaType));

            await Done(client, claim, MediaType.Image, 1000, 750);

            Assert.Superset(scales.ToHashSet(), (await Scales(media)).ToHashSet());
            Assert.True(File.Exists(Path.Combine(ApiFactory.AssetRoot, "uploads", DateFolder.For(media), media.ToString(), scales[0], "berraschung-1.avif")));
        }

        // nothing left behind, and nothing left to do
        Assert.False(Directory.Exists(Incoming(preview.Id)));
        Assert.Equal(0, await QuerySingle<int>("SELECT COUNT(1)::INTEGER FROM media.processing_task WHERE upload_id = @upload AND status <> 'done';", new { upload }));
    }

    // its name leaves nothing for an address, and nothing says when it was taken but the file itself
    [Fact]
    public async Task AVideoShowsByItsPosterFirst()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Processor();
        var upload = await Upload(u, "写真.mov", [1]);

        await Done(client, await Claim(client, upload), MediaType.Video, 640, 360, duration: 3.5f);

        var files = await Files();
        Assert.All(files, f => Assert.EndsWith("/2026-12-24-183000.poster.avif", f, StringComparison.Ordinal));

        var play = await Claim(client, upload);
        Assert.Equal((ProcessingStage.Play, (MediaType?)MediaType.Video), (play.Stage, play.MediaType));
        await Done(client, play, MediaType.Video, 640, 360);

        Assert.Contains(await Files(), f => f.EndsWith("/nhd/2026-12-24-183000.mp4", StringComparison.Ordinal));

        async Task<List<string>> Files()
        {
            await using var conn = _fixture.SetupDataSource.CreateConnection();

            return (await conn.QueryAsync<string>("SELECT f.path FROM media.upload up INNER JOIN media.file f ON f.media_id = up.media_id WHERE up.id = @upload;", new { upload })).ToList();
        }
    }

    [Fact]
    public async Task AFileIsSentInChunks()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Processor();
        var claim = await Claim(client, await Upload(u, "photo.jpg", [1]));

        // one that has not begun begins at 0
        Assert.Equal((HttpStatusCode.Conflict, 0L), await Sent(3, [1]));

        Assert.Equal((HttpStatusCode.OK, 3L), await Sent(0, [1, 2, 3]));
        Assert.Equal((HttpStatusCode.OK, 5L), await Sent(3, [4, 5]));

        // the answer was lost
        Assert.Equal((HttpStatusCode.Conflict, 5L), await Sent(3, [4, 5]));

        // from the start, whatever was there
        Assert.Equal((HttpStatusCode.OK, 2L), await Sent(0, [9, 9]));

        Assert.Equal(HttpStatusCode.BadRequest, (await Put(client, claim.Id, "nhd-fill", false, 0, [1])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(client, claim.Id, "..%2F..%2Fx", false, 0, [1])).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Put(client, claim.Id, "qvg", false, 0, new byte[UploadRepository.CHUNK_BYTES + 1])).StatusCode);

        async Task<(HttpStatusCode, long)> Sent(long offset, byte[] chunk)
        {
            var response = await Put(client, claim.Id, "qvg", false, offset, chunk);

            return (response.StatusCode, (await response.Content.ReadFromJsonAsync<ProcessedFileProgress>(JsonOptions, Token))!.ReceivedBytes);
        }
    }

    [Fact]
    public async Task WhatWasNotDoneRightCanBePutRight()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Processor();
        var claim = await Claim(client, await Upload(u, "photo.jpg", [1]));
        var right = await Send(client, claim, MediaType.Image, 1000, 750);

        async Task Wrong(ProcessingResult result) =>
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(client, claim.Id, "complete", result)).StatusCode);

        await Wrong(right with { Width = 0 });
        await Wrong(right with { Files = [.. right.Files.Skip(1)] });
        await Wrong(right with { Files = [.. right.Files, right.Files[0]] });
        await Wrong(right with { Files = [.. right.Files.Skip(1), right.Files[0] with { Scale = "full" }] });
        await Wrong(right with { Files = [.. right.Files.Skip(1), right.Files[0] with { Width = 5000 }] });
        await Wrong(right with { Files = [.. right.Files.Skip(1), right.Files[0] with { Bytes = 5 }] });
        await Wrong(right with { Files = null! });

        // not what it is said to be
        await Put(client, claim.Id, "qvg", false, 0, _mp4);
        await Wrong(right);
        await Put(client, claim.Id, "qvg", false, 0, Encoding.UTF8.GetBytes("<html><script>!!"));
        await Wrong(right);
        await Put(client, claim.Id, "qvg", false, 0, _avif);

        Assert.Equal(HttpStatusCode.NoContent, (await Post(client, claim.Id, "complete", right)).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await Post(client, claim.Id, "complete", right)).StatusCode);
    }

    [Fact]
    public async Task AFileThatIsRefusedIsDeleted()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Processor();
        using var writer = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        var upload = await Upload(u, "photo.jpg", [1]);
        var claim = await Claim(client, upload);

        await Put(client, claim.Id, "qvg", false, 0, _avif);

        Assert.Equal(HttpStatusCode.NoContent, (await Post(client, claim.Id, "fail", new ProcessingFailure("no such format", Refuse: true))).StatusCode);

        Assert.False(Directory.Exists(Path.Combine(ApiFactory.UploadRoot, u.Admin.ToString(), DateFolder.For(upload), upload.ToString())));
        Assert.False(Directory.Exists(Incoming(claim.Id)));

        // whoever sent it is told
        var told = (await writer.GetFromJsonAsync<Upload>(new Uri($"/api/v1/uploads/{upload}", UriKind.Relative), JsonOptions, Token))!;
        Assert.Equal(("refused", "unreadable"), (told.Status, told.Reason));
    }

    [Fact]
    public async Task AClaimIsWorthNothingOnceItIsOver()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Processor();
        var claim = await Claim(client, await Upload(u, "photo.jpg", [1]));

        await Put(client, claim.Id, "qvg", false, 0, _avif);

        // what it left is kept for as long as it is good
        await Checker.RemoveAbandonedResults(Token);
        Assert.True(Directory.Exists(Incoming(claim.Id)));

        await Execute("UPDATE media.processing_task SET status = 'waiting', available_at = NOW() + INTERVAL '1 day' WHERE claim_id = @id;", new { id = claim.Id });
        await Checker.RemoveAbandonedResults(Token);
        Assert.False(Directory.Exists(Incoming(claim.Id)));

        foreach (var id in new[] { claim.Id, Guid.CreateVersion7() })
        {
            Assert.Equal(HttpStatusCode.Gone, (await client.GetAsync(Uri($"/{id}/source"), Token)).StatusCode);
            Assert.Equal(HttpStatusCode.Gone, (await Put(client, id, "qvg", false, 0, _avif)).StatusCode);
            Assert.Equal(HttpStatusCode.Gone, (await client.PostAsync(Uri($"/{id}/renew"), null, Token)).StatusCode);
            Assert.Equal(HttpStatusCode.Gone, (await Post(client, id, "complete", new ProcessingResult(MediaType.Image, 1, 1, null, null, []))).StatusCode);
            Assert.Equal(HttpStatusCode.Gone, (await Post(client, id, "fail", new ProcessingFailure("x"))).StatusCode);
        }
    }

    [Fact]
    public async Task OnlyProcessorsOfTheSameVersionGetWork()
    {
        using var client = Processor();

        Assert.Equal(HttpStatusCode.Conflict, await Ask(new ProcessingRequest("test", [ProcessingStage.Preview], ScalePlan.SETTINGS_VERSION + 1)));
        Assert.Equal(HttpStatusCode.BadRequest, await Ask(new ProcessingRequest("test", [], ScalePlan.SETTINGS_VERSION)));
        Assert.Equal(HttpStatusCode.BadRequest, await Ask(new ProcessingRequest(" ", [ProcessingStage.Preview], ScalePlan.SETTINGS_VERSION)));
        Assert.Equal(HttpStatusCode.BadRequest, await Ask(new { processor = "test", stages = new[] { "everything" }, settingsVersion = ScalePlan.SETTINGS_VERSION }));

        async Task<HttpStatusCode> Ask(object request) => (await client.PostAsJsonAsync(Uri(""), request, JsonOptions, Token)).StatusCode;
    }

    [Fact]
    public async Task AdminsSeeWhoAskedAndHaveWhatFailedTriedAgain()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var client = Processor();
        using var admin = Client(u.AdminExternalId, $"{ApiScopes.StatsRead} {ApiFactory.QualifiedScope(ApiScopes.MediaWrite)}");
        using var friend = Client(u.FriendExternalId, $"{ApiScopes.StatsRead} {ApiFactory.QualifiedScope(ApiScopes.MediaWrite)}");
        var root = new Uri("/api/v1/processing", UriKind.Relative);
        var retry = new Uri("/api/v1/processing/retry", UriKind.Relative);
        var upload = await Upload(u, "photo.jpg", [1]);
        var name = $"left behind {upload}";

        // given nothing, and all the more to be noticed
        await client.PostAsJsonAsync(Uri(""), new ProcessingRequest(name, [ProcessingStage.Rest], ScalePlan.SETTINGS_VERSION + 1), JsonOptions, Token);
        await Claim(client, upload);

        var task = await QuerySingle<Guid>("UPDATE media.processing_task SET status = 'failed', attempts = 3, error = 'no room', finished = NOW() WHERE upload_id = @upload RETURNING id;", new { upload });
        var status = (await admin.GetFromJsonAsync<ProcessingStatus>(root, JsonOptions, Token))!;

        Assert.Equal(4, status.Stages.Count);
        Assert.Contains(status.Processors, p => p.Name == "test" && p.IsCurrent && !p.IsSilent);
        var behind = Assert.Single(status.Processors, p => p.Name == name);
        Assert.Equal((false, 4), (behind.IsCurrent, Assert.Single(behind.Stages)));
        var failure = Assert.Single(status.Failures, f => f.Id == task);
        Assert.Equal(("photo.jpg", 1, "no room"), (failure.FileName, failure.Stage, failure.Error));

        Assert.True(status.Archive.Waiting >= status.Archive.Failed);

        Assert.Equal(HttpStatusCode.Forbidden, (await friend.GetAsync(root, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await friend.PostAsJsonAsync(retry, new { }, JsonOptions, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(root, Token)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(retry, new { taskIds = new[] { task } }, JsonOptions, Token)).StatusCode);
        Assert.Equal(ProcessingStage.Preview, (await Claim(client, upload)).Stage);
    }

    [Fact]
    public async Task ItTakesTheScopeAndTheScopeGivesNothingElse()
    {
        using var anonymous = Factory.CreateClient();
        using var person = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaWrite);
        using var client = Processor();
        var request = new ProcessingRequest("test", [ProcessingStage.Preview], ScalePlan.SETTINGS_VERSION);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(Uri(""), request, JsonOptions, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await person.PostAsJsonAsync(Uri(""), request, JsonOptions, Token)).StatusCode);

        foreach (var path in new[] { "/api/v1/categories", "/api/v1/uploads", "/api/v1/access/users", Constants.FILE_NATURE_1.Path })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(path, UriKind.Relative), Token)).StatusCode);
        }
    }

    // ------------------------------------------------------------------ helpers

    // signed in as itself, the way auth0 says so
    HttpClient Processor()
    {
        var client = Client($"{PROCESSOR}@clients", ApiScopes.MediaProcess);

        client.DefaultRequestHeaders.Add(TestAuthHandler.HEADER_APP, PROCESSOR);

        return client;
    }

    UploadChecker Checker => Factory.Services.GetRequiredService<UploadChecker>();

    static string Incoming(Guid claim) => Path.Combine(ApiFactory.AssetRoot, "uploads", ".incoming", claim.ToString());

    async Task<Guid> Upload(Universe u, string name, byte[] content)
    {
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);

        var response = await client.PostAsJsonAsync(new Uri("/api/v1/uploads", UriKind.Relative), new { categoryId = u.Category, fileName = name, fileSize = content.Length, fileModified = "2026-12-24T18:30:00Z" }, Token);
        var upload = (await response.Content.ReadFromJsonAsync<Upload>(JsonOptions, Token))!.Id;

        using var body = new ByteArrayContent(content);
        (await client.PutAsync(new Uri($"/api/v1/uploads/{upload}/content?offset=0", UriKind.Relative), body, Token)).EnsureSuccessStatusCode();

        await Checker.CheckAll(Token);

        return upload;
    }

    // tasks other tests left may come first, and are nobody's any more
    async Task<ProcessingClaim> Claim(HttpClient client, Guid upload)
    {
        while (true)
        {
            var response = await client.PostAsJsonAsync(Uri(""), new ProcessingRequest("test", Enum.GetValues<ProcessingStage>(), ScalePlan.SETTINGS_VERSION), JsonOptions, Token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var claim = (await response.Content.ReadFromJsonAsync<ProcessingClaim>(JsonOptions, Token))!;

            if (await QuerySingle<Guid>("SELECT upload_id FROM media.processing_task WHERE claim_id = @id;", new { id = claim.Id }) == upload)
            {
                return claim;
            }
        }
    }

    // everything the stage is for, and what to say about it
    static async Task<ProcessingResult> Send(HttpClient client, ProcessingClaim claim, MediaType type, int width, int height, float? duration = null, JsonElement? metadata = null)
    {
        var files = new List<ProcessedFile>();

        foreach (var scale in ScalePlan.ForStage(claim.Stage, type, width, height))
        {
            var content = type == MediaType.Video && !scale.IsPoster ? _mp4 : _avif;

            Assert.Equal(HttpStatusCode.OK, (await Put(client, claim.Id, scale.Code, scale.IsPoster, 0, content)).StatusCode);

            files.Add(new ProcessedFile(scale.Code, scale.IsPoster, 100, 75, content.Length));
        }

        return new ProcessingResult(type, width, height, duration, metadata, files);
    }

    static async Task Done(HttpClient client, ProcessingClaim claim, MediaType type, int width, int height, float? duration = null, JsonElement? metadata = null)
    {
        var response = await Post(client, claim.Id, "complete", await Send(client, claim, type, width, height, duration, metadata));

        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Token));
    }

    static async Task<HttpResponseMessage> Put(HttpClient client, Guid claim, string scale, bool poster, long offset, byte[] chunk)
    {
        using var content = new ByteArrayContent(chunk);

        return await client.PutAsync(Uri($"/{claim}/files/{scale}?poster={(poster ? "true" : "false")}&offset={offset}"), content, Token);
    }

    static Task<HttpResponseMessage> Post<T>(HttpClient client, Guid claim, string what, T body) =>
        client.PostAsJsonAsync(Uri($"/{claim}/{what}"), body, JsonOptions, Token);

    static Uri Uri(string path) => new($"/api/v1/processing/claims{path}", UriKind.Relative);

    async Task<List<string>> Scales(Guid media)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        return (await conn.QueryAsync<string>("SELECT s.code FROM media.file f INNER JOIN media.scale s ON s.id = f.scale_id WHERE f.media_id = @media ORDER BY s.code;", new { media })).ToList();
    }

    async Task<T> QuerySingle<T>(string sql, object param)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        return await conn.QuerySingleAsync<T>(sql, param);
    }

    async Task Execute(string sql, object param)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(sql, param);
    }
}
