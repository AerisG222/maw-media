using System.Net;
using System.Net.Http.Json;
using MawMedia;
using MawMedia.Models.FaceRecognition;
using MawMedia.Routes;
using MawMedia.Services;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace MawMedia.Services.Tests.Api;

public class FaceRoutesTests
    : ApiTestBase
{
    static readonly byte[] AVIF_HEADER =
        [0x00, 0x00, 0x00, 0x1C, 0x66, 0x74, 0x79, 0x70, 0x61, 0x76, 0x69, 0x66];

    const string ROUTE_SYNC = "/api/v1/faces/sync";
    const string ROUTE_DELETIONS = "/api/v1/faces/deletions";

    public FaceRoutesTests(TestFixture fixture)
        : base(fixture)
    {

    }

    [Fact]
    public async Task SyncRequiresTheFaceRecognitionPublishScope()
    {
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaRead);

        var response = await client.PostAsJsonAsync(
            ROUTE_SYNC, new[] { NewFace() }, JsonOptions, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task SyncAppliesABatch()
    {
        using var client = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = Guid.CreateVersion7();

        var response = await client.PostAsJsonAsync(
            ROUTE_SYNC, new[] { NewFace(faceId) }, JsonOptions, token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = Assert.Single((await Results(response, token))!);

        Assert.Equal("face", result.Entity);
        Assert.Equal(faceId, result.EntityId);
        Assert.Equal("applied", result.Outcome);
    }

    [Fact]
    public async Task SyncReportsAnUnresolvedPathAsASuccessfulResponse()
    {
        using var client = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = Guid.CreateVersion7();
        const string missingPath = "/media/api-no-such-file.jpg";

        var response = await client.PostAsJsonAsync(
            ROUTE_SYNC, new[] { NewFace(faceId, missingPath) }, JsonOptions, token);

        // a per item problem is not a failed request - the publisher needs the
        // rest of the batch to have landed, and the detail to act on
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = Assert.Single((await Results(response, token))!);

        Assert.Equal("unresolved_path", result.Outcome);
        Assert.Equal(missingPath, result.Detail);
    }

    [Fact]
    public async Task SyncRejectsABatchOverTheLimit()
    {
        using var client = Publisher();

        var tooMany = Enumerable
            .Range(0, FaceRoutes.MAX_FACES + 1)
            .Select(_ => NewFace())
            .ToArray();

        var response = await client.PostAsJsonAsync(
            ROUTE_SYNC, tooMany, JsonOptions, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task DeletionsRemoveAPublishedFace()
    {
        using var client = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = Guid.CreateVersion7();

        await client.PostAsJsonAsync(ROUTE_SYNC, new[] { NewFace(faceId) }, JsonOptions, token);

        var response = await client.PostAsJsonAsync(
            ROUTE_DELETIONS, new[] { faceId }, JsonOptions, token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = Assert.Single((await Results(response, token))!);

        Assert.Equal("deleted", result.Outcome);
    }

    [Fact]
    public async Task DeletionsRemoveTheImageToo()
    {
        using var client = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = await PublishFace(client, token);
        var kept = await PublishFace(client, token);
        var store = Factory.Services.GetRequiredService<IFaceImageStore>();

        (await client.PutAsync(ImageRoute(faceId), Avif(), token)).EnsureSuccessStatusCode();
        (await client.PutAsync(ImageRoute(kept), Avif(), token)).EnsureSuccessStatusCode();
        Assert.True(HasImage(store, faceId));

        (await client.PostAsJsonAsync(ROUTE_DELETIONS, new[] { faceId }, JsonOptions, token)).EnsureSuccessStatusCode();

        Assert.False(HasImage(store, faceId));
        Assert.True(HasImage(store, kept));
    }

    // the row went but the crop did not: sending the deletion again finishes it
    [Fact]
    public async Task DeletingAFaceAlreadyGoneRemovesAnImageLeftBehind()
    {
        using var client = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = Guid.CreateVersion7();
        var store = Factory.Services.GetRequiredService<IFaceImageStore>();

        await store.Save(faceId, new MemoryStream(AVIF_HEADER), token);

        (await client.PostAsJsonAsync(ROUTE_DELETIONS, new[] { faceId }, JsonOptions, token)).EnsureSuccessStatusCode();

        Assert.False(HasImage(store, faceId));
    }

    [Fact]
    public async Task ARefusedDeletionKeepsTheImage()
    {
        using var client = Publisher();
        using var notAdmin = Client(Constants.EXTERNAL_ID_JOHNDOE, ApiScopes.FaceRecognitionPublish);
        var token = TestContext.Current.CancellationToken;
        var faceId = await PublishFace(client, token);
        var store = Factory.Services.GetRequiredService<IFaceImageStore>();

        (await client.PutAsync(ImageRoute(faceId), Avif(), token)).EnsureSuccessStatusCode();

        var response = await notAdmin.PostAsJsonAsync(ROUTE_DELETIONS, new[] { faceId }, JsonOptions, token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(HasImage(store, faceId));
    }

    [Fact]
    public async Task PutImageRequiresTheFaceRecognitionPublishScope()
    {
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaRead);

        var response = await client.PutAsync(
            ImageRoute(Guid.CreateVersion7()), Avif(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PutImageIsNotFoundForAFaceThatWasNeverPublished()
    {
        using var client = Publisher();

        var response = await client.PutAsync(
            ImageRoute(Guid.CreateVersion7()), Avif(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PutImageRejectsAnUnexpectedContentType()
    {
        using var client = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = await PublishFace(client, token);

        var content = new ByteArrayContent([1, 2, 3]);
        content.Headers.ContentType = new("image/jpeg");

        var response = await client.PutAsync(ImageRoute(faceId), content, token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PutImageRejectsAnOversizeBody()
    {
        using var client = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = await PublishFace(client, token);

        var response = await client.PutAsync(
            ImageRoute(faceId), Avif(FaceRoutes.MAX_IMAGE_BYTES + 1), token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PutImageStoresBytesThatCanBeReadBack()
    {
        using var client = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = await PublishFace(client, token);
        var bytes = (byte[])[.. AVIF_HEADER, 1, 2, 3, 4];

        var put = await client.PutAsync(ImageRoute(faceId), Avif(bytes), token);

        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        // read back with the read scope rather than the publish one
        using var reader = Reader();

        var get = await reader.GetAsync(ImageAssetRoute(faceId), token);

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(FaceImageStore.CONTENT_TYPE, get.Content.Headers.ContentType?.MediaType);
        Assert.Equal(bytes, await get.Content.ReadAsByteArrayAsync(token));

        // republishing replaces rather than appends
        var replacement = (byte[])[.. AVIF_HEADER, 9, 9];

        await client.PutAsync(ImageRoute(faceId), Avif(replacement), token);

        var again = await reader.GetAsync(ImageAssetRoute(faceId), token);

        Assert.Equal(replacement, await again.Content.ReadAsByteArrayAsync(token));

        // the face sits on a nature photo, which GROUP_FRIEND cannot reach.  404
        // rather than 403: answering "forbidden" would confirm the face exists.
        using var friend = Client(Constants.EXTERNAL_ID_JOHNDOE, ApiScopes.FaceRecognitionRead);

        var denied = await friend.GetAsync(ImageAssetRoute(faceId), token);

        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }

    [Fact]
    public async Task AssetCookieLoadsAFaceUnderTheSameRules()
    {
        using var client = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = await PublishFace(client, token);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await client.PutAsync(ImageRoute(faceId), Avif(), token)).StatusCode);

        var route = new Uri(ImageAssetRoute(faceId), UriKind.Relative);

        var allowed = await SendWithCookie(
            HttpMethod.Get,
            route,
            await AssetCookie(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.FaceRecognitionRead));

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        // the face scope, not media:read
        var wrongScope = await SendWithCookie(
            HttpMethod.Get,
            route,
            await AssetCookie(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaRead));

        Assert.Equal(HttpStatusCode.Forbidden, wrongScope.StatusCode);

        // a face on a photo this caller can not reach is still a 404
        var hidden = await SendWithCookie(
            HttpMethod.Get,
            route,
            await AssetCookie(Constants.EXTERNAL_ID_JOHNDOE, ApiScopes.FaceRecognitionRead));

        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Fact]
    public async Task GetImageRequiresTheFaceRecognitionReadScope()
    {
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaRead);

        var response = await client.GetAsync(
            ImageAssetRoute(Guid.CreateVersion7()), TestContext.Current.CancellationToken);

        // 403 rather than 404: the scope says nothing about whether this face
        // exists, so there is nothing to hide by answering plainly
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetImageRequiresAuthentication()
    {
        using var client = Factory.CreateClient();

        var response = await client.GetAsync(
            ImageAssetRoute(Guid.CreateVersion7()), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/assets/faces/not-a-guid.avif")]
    [InlineData("/assets/faces/nested/00000000-0000-0000-0000-000000000000.avif")]
    [InlineData("/assets/faces/00000000-0000-0000-0000-000000000000.jpg")]
    [InlineData("/assets/faces/00000000-0000-0000-0000-000000000000")]
    public async Task GetImageRejectsAPathThatIsNotAFaceCrop(string path)
    {
        using var reader = Reader();

        var response = await reader.GetAsync(path, TestContext.Current.CancellationToken);

        // refused before the file provider sees it, so a traversal or a stray
        // extension cannot be used to probe the faces directory
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetImageServesAConditionalRequestAsNotModified()
    {
        using var publisher = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = await PublishFace(publisher, token);

        await publisher.PutAsync(ImageRoute(faceId), Avif(), token);

        using var reader = Reader();

        var first = await reader.GetAsync(ImageAssetRoute(faceId), token);

        // the whole reason these moved out of the api: the picker asks for
        // hundreds of these at once, and an etag turns the repeat visits into
        // 304s instead of resending every body
        Assert.NotNull(first.Headers.ETag);

        using var conditional = new HttpRequestMessage(HttpMethod.Get, ImageAssetRoute(faceId));
        conditional.Headers.IfNoneMatch.Add(first.Headers.ETag);

        var second = await reader.SendAsync(conditional, token);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
    }

    [Fact]
    public async Task GetImageIsNotFoundWhenNothingWasPublished()
    {
        using var publisher = Publisher();
        var token = TestContext.Current.CancellationToken;
        var faceId = await PublishFace(publisher, token);

        using var reader = Reader();

        var response = await reader.GetAsync(ImageAssetRoute(faceId), token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // publishing stays an api call; reading is a static asset, so the two no
    // longer share a url
    static bool HasImage(IFaceImageStore store, Guid faceId)
    {
        using var image = store.Open(faceId);

        return image != null;
    }

    static string ImageRoute(Guid faceId) => $"/api/v1/faces/{faceId}/image";

    static string ImageAssetRoute(Guid faceId) =>
        $"{MawMedia.Services.Abstractions.Constants.FaceAssetBaseUrl}/{faceId}{FaceImageStore.EXTENSION}";

    static ByteArrayContent Avif(int size) => Avif(new byte[size]);

    // the bytes are never decoded by the api, so these only need to be
    // recognisable in a failure message - this is an avif ftyp box header
    static ByteArrayContent Avif(byte[]? bytes = null)
    {
        var content = new ByteArrayContent(bytes ?? AVIF_HEADER);

        content.Headers.ContentType = new(FaceImageStore.CONTENT_TYPE);

        return content;
    }

    async Task<Guid> PublishFace(HttpClient client, CancellationToken token)
    {
        var faceId = Guid.CreateVersion7();

        var response = await client.PostAsJsonAsync(ROUTE_SYNC, new[] { NewFace(faceId) }, JsonOptions, token);

        response.EnsureSuccessStatusCode();

        return faceId;
    }

    HttpClient Publisher() =>
        Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.FaceRecognitionPublish);

    HttpClient Reader() =>
        Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.FaceRecognitionRead);

    static async Task<FaceSyncResult[]?> Results(HttpResponseMessage response, CancellationToken token) =>
        await response.Content.ReadFromJsonAsync<FaceSyncResult[]>(JsonOptions, token);

    static FaceSync NewFace(Guid? id = null, string? path = null) =>
        new(
            id ?? Guid.CreateVersion7(),
            path ?? Constants.FILE_NATURE_1.Path,
            null,
            0.1m,
            0.2m,
            0.3m,
            0.4m,
            0.9f,
            1
        );
}
