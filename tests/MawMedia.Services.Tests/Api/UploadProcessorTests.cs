// it has a Program of its own, as the api does
extern alias UploadProcessor;

using System.Globalization;
using System.Net.Http.Json;
using CliWrap;
using CliWrap.Buffered;
using Dapper;
using MawMedia.Models;
using MawMedia.Processing.Work;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UploadProcessor::MawMedia.UploadProcessor;

namespace MawMedia.Services.Tests.Api;

// the real program against the real api, with photos and videos made here.  skipped where there is no magick,
// ffmpeg or exiftool that can, as in ci
[Collection(ProcessingTests.COLLECTION)]
public sealed class UploadProcessorTests
    : ApiTestBase
{
    readonly TestFixture _fixture;
    readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("maw-processor-");

    public UploadProcessorTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    static CancellationToken Token => TestContext.Current.CancellationToken;

    // red | green
    // -----------  as it should show: 1200 x 1600.  a phone stores it on its side
    // blue | yellow
    [Theory]
    [InlineData("jpg", "", 1)]
    [InlineData("jpg", "-rotate -90", 6)]
    [InlineData("jpg", "-rotate 90", 8)]
    [InlineData("png", "")]
    [InlineData("webp", "")]
    [InlineData("heic", "-rotate -90 -orient RightTop")]
    [InlineData("avif", "")]
    // two pictures, of which the first is shown
    [InlineData("webp", "( +clone -negate )")]
    public async Task APhotoShowsTheRightWayUp(string extension, string how, int? orientation = null)
    {
        await NeedTools();

        var source = Path.Combine(_dir.FullName, $"photo.{extension}");

        await Run("magick", $"( xc:red xc:lime +append ) ( xc:blue xc:yellow +append ) -append -filter point -resize 1200x1600! {how} {source}");

        // magick only does so for a heic
        if (orientation != null)
        {
            await Run("exiftool", $"-q -overwrite_original -n -Orientation={orientation} {source}");
        }

        var media = await Process(source, ProcessingStage.Preview, ProcessingStage.View, ProcessingStage.Rest);

        var files = await Files(media);

        // 1600 is too tall for qhd's 1440, and fits 4k
        Assert.Equal(
            ["4k 1200x1600", "full 1200x1600", "full-hd 810x1080", "nhd 360x480", "qhd 1080x1440", "qqvg 90x120", "qqvg-fill 160x120", "qvg 180x240", "qvg-fill 320x240"],
            files.Select(f => $"{f.Scale} {f.Width}x{f.Height}").Order(StringComparer.Ordinal));

        foreach (var file in files)
        {
            var path = Path.Combine(ApiFactory.AssetRoot, file.Path["/assets/".Length..]);
            var corners = await Run("magick", $"{path} -format %[pixel:p{{5,5}}]|%[pixel:p{{%[fx:w-6],5}}]|%[pixel:p{{5,%[fx:h-6]}}] info:");

            Assert.Equal(["red", "green", "blue"], corners.Split('|').Select(GetColor));
        }
    }

    [Fact]
    public async Task AVideoShowsByItsPosterAndPlaysSmall()
    {
        await NeedTools();

        var source = Path.Combine(_dir.FullName, "clip.mp4");

        await Run("ffmpeg", $"-v error -f lavfi -i testsrc2=size=1280x720:rate=30:duration=3 -f lavfi -i sine=duration=3 -c:v libsvtav1 -preset 12 -c:a aac {source}");

        var media = await Process(source, ProcessingStage.Preview, ProcessingStage.View, ProcessingStage.Play);

        Assert.Equal(
            ["full-hd 1280x720 poster", "nhd 640x360 poster", "nhd 640x360", "qqvg 160x90 poster", "qqvg 160x90", "qqvg-fill 160x120 poster", "qqvg-fill 160x120", "qvg 320x180 poster", "qvg 320x180", "qvg-fill 320x240 poster", "qvg-fill 320x240"],
            (await Files(media)).Select(f => $"{f.Scale} {f.Width}x{f.Height}{(f.IsPoster ? " poster" : "")}"));

        await using var conn = _fixture.SetupDataSource.CreateConnection();
        Assert.Equal(3, await conn.QuerySingleAsync<double>("SELECT duration FROM media.media WHERE id = @media;", new { media }), 0.2);
    }

    // said to be photos, and refused, so that whoever sent them is told
    [Theory]
    [InlineData("just some text, and none of it a photo")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><image href=\"/etc/passwd\"/></svg>")]
    // begins like one
    [InlineData("\u00ff\u00d8\u00ff and then nothing that makes sense")]
    [InlineData("....ftypisom and then nothing that makes sense")]
    public async Task WhatCanNotBeShownIsRefused(string content)
    {
        await NeedTools();

        var source = Path.Combine(_dir.FullName, "photo.jpg");

        await File.WriteAllBytesAsync(source, System.Text.Encoding.Latin1.GetBytes(content), Token);

        var u = await RestrictionUniverse.Create(_fixture);
        var upload = await Upload(u, source);
        using var http = Http();

        await RunNext(http, upload, ProcessingStage.Preview);

        await using var conn = _fixture.SetupDataSource.CreateConnection();
        Assert.Equal(("refused", "unreadable"), await conn.QuerySingleAsync<(string, string)>("SELECT status, reason FROM media.upload WHERE id = @upload;", new { upload }));
    }

    // ------------------------------------------------------------------ helpers

    async Task NeedTools()
    {
        try
        {
            await Tools.Check(Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Assert.Skip($"needs magick, ffmpeg and exiftool: {ex.Message}");
        }
    }

    static string GetColor(string pixel)
    {
        var rgb = pixel.Split('(')[1].TrimEnd(')', '\n').Split(',').Select(c => float.Parse(c.TrimEnd('%'), CultureInfo.InvariantCulture)).ToArray();

        return (rgb[0] > 128, rgb[1] > 128, rgb[2] > 128) switch
        {
            (true, false, false) => "red",
            (false, true, false) => "green",
            (false, false, true) => "blue",
            _ => pixel
        };
    }

    static async Task<string> Run(string tool, string args)
    {
        using var cmd = Cli.Wrap(tool).WithArguments(args.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ExecuteBufferedAsync(Token);

        return (await cmd).StandardOutput;
    }

    // all these stages, and then the media it became
    async Task<Guid> Process(string source, params ProcessingStage[] stages)
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var upload = await Upload(u, source);
        using var http = Http();

        foreach (var stage in stages)
        {
            await RunNext(http, upload, stage);
        }

        await using var conn = _fixture.SetupDataSource.CreateConnection();

        Assert.Empty(await conn.QueryAsync<string>("SELECT error FROM media.processing_task WHERE upload_id = @upload AND error IS NOT NULL;", new { upload }));

        // nothing of where it was while it was looked at
        Assert.DoesNotContain(_dir.Name, await conn.QuerySingleAsync<string>("SELECT m.metadata::TEXT FROM media.upload up INNER JOIN media.media m ON m.id = up.media_id WHERE up.id = @upload;", new { upload }), StringComparison.Ordinal);

        return await conn.QuerySingleAsync<Guid>("SELECT media_id FROM media.upload WHERE id = @upload;", new { upload });
    }

    async Task RunNext(HttpClient http, Guid upload, ProcessingStage stage)
    {
        var config = Options.Create(new UploadProcessorConfig
        {
            Name = "test",
            ApiUrl = new Uri(http.BaseAddress!, "/api/v1/"),
            Stages = stage.ToString(),
            ScratchDirectory = Path.Combine(_dir.FullName, "scratch")
        });
        var client = new ProcessingClient(http, config, NullLogger<ProcessingClient>.Instance);
        var runner = new TaskRunner(client, new SourceInspector(NullLogger<SourceInspector>.Instance), config, NullLogger<TaskRunner>.Instance);

        await using var conn = _fixture.SetupDataSource.CreateConnection();

        // tasks other tests left may come first, and are nobody's any more
        while (true)
        {
            var claim = await client.Claim(Token);

            Assert.NotNull(claim);

            if (await conn.QuerySingleAsync<Guid>("SELECT upload_id FROM media.processing_task WHERE claim_id = @id;", new { id = claim.Id }) == upload)
            {
                Assert.True(await runner.Run(claim, Token));

                return;
            }
        }
    }

    HttpClient Http()
    {
        var client = Client("abc123@clients", ApiScopes.MediaProcess);

        client.DefaultRequestHeaders.Add(TestAuthHandler.HEADER_APP, "abc123");

        return client;
    }

    async Task<Guid> Upload(Universe u, string source)
    {
        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        var content = await File.ReadAllBytesAsync(source, Token);

        var response = await client.PostAsJsonAsync(new Uri("/api/v1/uploads", UriKind.Relative), new { categoryId = u.Category, fileName = Path.GetFileName(source), fileSize = content.Length, fileModified = "2026-12-24T18:30:00Z" }, Token);
        var upload = (await response.Content.ReadFromJsonAsync<Upload>(JsonOptions, Token))!.Id;

        using var body = new ByteArrayContent(content);
        (await client.PutAsync(new Uri($"/api/v1/uploads/{upload}/content?offset=0", UriKind.Relative), body, Token)).EnsureSuccessStatusCode();

        await Factory.Services.GetRequiredService<UploadChecker>().CheckAll(Token);

        return upload;
    }

    async Task<List<MadeFile>> Files(Guid media)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        return (await conn.QueryAsync<MadeFile>(
            "SELECT s.code AS scale, f.width::INTEGER AS width, f.height::INTEGER AS height, f.path, t.code LIKE '%poster' AS is_poster FROM media.file f INNER JOIN media.scale s ON s.id = f.scale_id INNER JOIN media.type t ON t.id = f.type_id WHERE f.media_id = @media ORDER BY s.code, is_poster DESC;",
            new { media })).ToList();
    }

    sealed record MadeFile(string Scale, int Width, int Height, string Path, bool IsPoster);
}
