using System.Net;
using System.Text;
using MawMedia.Processing.Scale;
using MawMedia.Processing.Work;

namespace MawMedia.UploadProcessor.Tests;

public sealed class ProcessingClientTests : IDisposable
{
    const int CHUNK = 1024 * 1024;

    readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("maw-processor-");

    static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _dir.Delete(recursive: true);

    [Fact]
    public async Task ItAsksForItsStages()
    {
        var asked = "";
        using var api = new FakeApi((_, body) =>
        {
            asked = Encoding.UTF8.GetString(body);

            return new HttpResponseMessage(HttpStatusCode.NoContent);
        });

        Assert.Null(await api.Client().Claim(Token));
        Assert.Equal(["POST /api/v1/processing/claims"], api.Requests);
        Assert.Equal($$"""{"processor":"test","stages":["preview","view"],"settingsVersion":{{ScalePlan.SETTINGS_VERSION}}}""", asked);
    }

    [Fact]
    public async Task AnotherVersionIsSaidSo()
    {
        using var api = new FakeApi((_, _) => new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent("at 2") });

        Assert.Contains("at 2", (await Assert.ThrowsAsync<SettingsVersionException>(() => api.Client().Claim(Token))).Message, StringComparison.Ordinal);
    }

    // an answer that was lost, and an api that was away for a moment.  every byte arrives once
    [Fact]
    public async Task AFileArrivesWholeInChunks()
    {
        var content = new byte[(2 * CHUNK) + 100];
        Random.Shared.NextBytes(content);

        var there = new List<byte>();
        var requests = 0;

        using var api = new FakeApi((request, body) =>
        {
            var offset = int.Parse(request.RequestUri!.Query.Split("offset=")[1].Split('&')[0], System.Globalization.CultureInfo.InvariantCulture);

            switch (++requests)
            {
                case 1:
                    return new HttpResponseMessage(HttpStatusCode.BadGateway);
                case 3:
                    there.AddRange(body);
                    throw new HttpRequestException("the line dropped");
            }

            if (offset != there.Count)
            {
                return FakeApi.Received(there.Count, HttpStatusCode.Conflict);
            }

            there.AddRange(body);

            return FakeApi.Received(there.Count);
        });

        var claim = FakeApi.Claim();

        await api.Client().Send(claim, File(content, isPoster: true), Token);

        Assert.Equal(content, there);
        Assert.Equal($"PUT /api/v1/processing/claims/{claim.Id}/files/qvg?offset=0&poster=true", api.Requests[0]);
    }

    [Fact]
    public async Task AFileTheApiHasOtherwiseIsNotSentForEver()
    {
        using var api = new FakeApi((_, _) => FakeApi.Received(3, HttpStatusCode.Conflict));

        await Assert.ThrowsAsync<IOException>(() => api.Client().Send(FakeApi.Claim(), File([1, 2, 3, 4], isPoster: false), Token));
        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task ADownloadCarriesOnWhereItWas()
    {
        byte[] content = [1, 2, 3, 4, 5, 6];
        var requests = 0;

        using var api = new FakeApi((request, _) => ++requests == 1
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new DroppingStream(content[..4])) }
            : FakeApi.Part(content, request.Headers.Range?.Ranges.Single().From ?? 0));

        var file = new FileInfo(Path.Combine(_dir.FullName, "source"));

        await api.Client().Download(FakeApi.Claim(bytes: content.Length), file, Token);

        Assert.Equal(content, await System.IO.File.ReadAllBytesAsync(file.FullName, Token));
        Assert.Equal(2, requests);

        // less than there should be
        await Assert.ThrowsAsync<IOException>(() => api.Client().Download(FakeApi.Claim(bytes: 7), file, Token));
    }

    [Fact]
    public async Task AClaimThatIsOverIsNotTriedAgain()
    {
        using var api = new FakeApi((_, _) => new HttpResponseMessage(HttpStatusCode.Gone));
        var client = api.Client();

        await Assert.ThrowsAsync<ClaimOverException>(() => client.Fail(FakeApi.Claim(), new ProcessingFailure("x"), Token));
        await Assert.ThrowsAsync<ClaimOverException>(() => client.Send(FakeApi.Claim(), File([1], isPoster: false), Token));
        Assert.False(await client.Renew(FakeApi.Claim(), Token));
        Assert.Equal(3, api.Requests.Count);
    }

    // nor what the api will never take, which it says why
    [Fact]
    public async Task WhatIsWrongIsNotTriedAgain()
    {
        using var api = new FakeApi((_, _) => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("qvg can not be 5 x 5") });

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => api.Client().Complete(FakeApi.Claim(), new ProcessingResult(default, 1, 1, null, null, []), Token));

        Assert.Contains("qvg can not be 5 x 5", ex.Message, StringComparison.Ordinal);
        Assert.Single(api.Requests);
    }

    ScaledFile File(byte[] content, bool isPoster)
    {
        var file = new FileInfo(Path.Combine(_dir.FullName, "made.avif"));

        System.IO.File.WriteAllBytes(file.FullName, content);

        return new ScaledFile(ScaleSpec.AllScales.Single(s => s.Code == "qvg" && s.IsPoster == isPoster), file, 1, 1, content.Length);
    }

    sealed class DroppingStream(byte[] content) : MemoryStream
    {
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            destination.Write(content);

            throw new IOException("the line dropped");
        }
    }
}
