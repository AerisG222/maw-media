using System.Net;
using System.Text;
using MawMedia.Processing.Work;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace MawMedia.UploadProcessor.Tests;

// what becomes of a task that does not work out.  Api/UploadProcessorTests, in the api's tests, has those that do
public sealed class TaskRunnerTests : IDisposable
{
    static readonly byte[] _text = Encoding.UTF8.GetBytes("this is not a photo at all");

    readonly DirectoryInfo _scratch = Directory.CreateTempSubdirectory("maw-processor-");

    static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _scratch.Delete(recursive: true);

    [Theory]
    [InlineData(ProcessingStage.Preview, true)]
    // it was a photo before, so this is something else
    [InlineData(ProcessingStage.View, false)]
    public async Task WhatIsNoPhotoIsRefusedOnlyAtFirst(ProcessingStage stage, bool refused)
    {
        var failure = "";
        using var api = Api(fail: body => failure = body);

        Assert.Equal(refused, await Runner(api).Run(FakeApi.Claim(stage, _text.Length), Token));
        Assert.Contains($"\"refuse\":{(refused ? "true" : "false")}", failure, StringComparison.Ordinal);
        Assert.Empty(_scratch.EnumerateFileSystemInfos());
    }

    // down to the api or the line, and so never the end of somebody's file
    [Fact]
    public async Task WhatCouldNotBeFetchedIsNotRefused()
    {
        var failure = "";
        using var api = Api(source: () => new HttpResponseMessage(HttpStatusCode.InternalServerError), fail: body => failure = body);

        Assert.False(await Runner(api).Run(FakeApi.Claim(bytes: _text.Length), Token));
        Assert.Contains("\"refuse\":false", failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ItStopsWhenItsClaimIsOver()
    {
        using var api = Api(source: () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StuckStream()) }, renew: HttpStatusCode.Gone);

        Assert.True(await Runner(api).Run(FakeApi.Claim(bytes: 1, lease: 4), Token).WaitAsync(TimeSpan.FromSeconds(20), Token));
        Assert.DoesNotContain(api.Requests, r => r.EndsWith("/fail", StringComparison.Ordinal));
    }

    // so that nobody has to wait for the claim to run out
    [Fact]
    public async Task ItGivesBackItsTaskWhenStopped()
    {
        var failure = "";
        using var api = Api(source: () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StuckStream()) }, fail: body => failure = body);
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        Assert.False(await Runner(api).Run(FakeApi.Claim(bytes: 1), stop.Token).WaitAsync(TimeSpan.FromSeconds(20), Token));
        Assert.Contains("stopped", failure, StringComparison.Ordinal);
        Assert.Contains("\"refuse\":false", failure, StringComparison.Ordinal);
        Assert.Empty(_scratch.EnumerateFileSystemInfos());
    }

    [Fact]
    public void OnlyWhatClaimsLeftIsClearedAway()
    {
        using var api = Api();
        _scratch.CreateSubdirectory(Guid.CreateVersion7().ToString()).CreateSubdirectory("made");
        _scratch.CreateSubdirectory("photos");
        File.WriteAllText(Path.Combine(_scratch.FullName, "magick-abc"), "");
        File.WriteAllText(Path.Combine(_scratch.FullName, "photo.jpg"), "");

        Runner(api).CleanScratch();

        Assert.Equal(["photo.jpg", "photos"], _scratch.EnumerateFileSystemInfos().Select(d => d.Name).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 10)]
    [InlineData(4, 40)]
    [InlineData(1000, 300)]
    public void EachFailureInARowTakesALongerPause(int failures, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), ProcessorService.GetPause(failures));

    [Theory]
    [InlineData("rw+", "rw+", null)]
    [InlineData("rw+", "r--", "AVIF")]
    [InlineData("---", "rw+", "HEIC")]
    public void AMagickThatWouldTakePhotosForUnreadableIsNoticed(string heic, string avif, string? missing) =>
        Assert.Equal(missing, Tools.FindMissingFormat($"""
               Format  Module    Mode  Description
                 AVIF  HEIC      {avif}   AV1 Image File Format (1.21.2)
                 HEIC  HEIC      {heic}   High Efficiency Image Format (1.21.2)
                 JPEG* JPEG      rw-   Joint Photographic Experts Group JFIF format
                  PNG* PNG       rw-   Portable Network Graphics (libpng 1.6.59)
                     See http://www.libpng.org/ for details about the PNG format.
                 WEBP* WEBP      rw+   WebP Image Format
            """));

    TaskRunner Runner(FakeApi api) =>
        new(
            api.Client(),
            new SourceInspector(NullLogger<SourceInspector>.Instance),
            Options.Create(new UploadProcessorConfig { ScratchDirectory = _scratch.FullName }),
            NullLogger<TaskRunner>.Instance);

    static FakeApi Api(Func<HttpResponseMessage>? source = null, HttpStatusCode renew = HttpStatusCode.NoContent, Action<string>? fail = null) =>
        new((request, body) =>
        {
            switch (request.RequestUri!.Segments[^1])
            {
                case "source":
                    return source?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(_text) };
                case "renew":
                    return new HttpResponseMessage(renew);
                case "fail":
                    fail?.Invoke(Encoding.UTF8.GetString(body));
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                default:
                    throw new InvalidOperationException($"Nobody should ask for {request.RequestUri}");
            }
        });

    // nothing comes, and it does not end either
    sealed class StuckStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);

            return 0;
        }

        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
            Task.Delay(Timeout.Infinite, cancellationToken);
    }
}
