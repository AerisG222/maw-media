using System.Net;
using System.Net.Http.Json;
using MawMedia;

namespace MawMedia.Services.Tests.Api;

// what the write routes refuse outright, and that they refuse it as the caller's
// mistake - a 4xx naming the problem - rather than storing it or failing with a
// 500.
public class InputLimitTests
    : ApiTestBase
{
    public InputLimitTests(TestFixture fixture)
        : base(fixture)
    {

    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AnEmptyCommentIsRefused(string body)
    {
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.CommentsWrite);

        var response = await client.PostAsJsonAsync(Comments(), new { body }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AnOversizedCommentIsRefused()
    {
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.CommentsWrite);

        var response = await client.PostAsJsonAsync(Comments(), new { body = new string('x', 4_001) }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UploadingANameAlreadyTakenIsAConflict()
    {
        var token = TestContext.Current.CancellationToken;
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaWrite);
        var name = $"dupe-{Guid.CreateVersion7():N}.jpg";

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(Upload(), Form(name, [1, 2, 3]), token)).StatusCode);

        var again = await client.PostAsync(Upload(), Form(name, [4, 5, 6]), token);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        // and the first upload is untouched
        Assert.Equal([1, 2, 3], await client.GetByteArrayAsync($"{Upload()}/{name}", token));
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("bad;name.jpg")]
    public async Task AnUnacceptableUploadNameIsRefused(string name)
    {
        var token = TestContext.Current.CancellationToken;
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaWrite);

        var response = await client.PostAsync(Upload(), Form(name, [1]), token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task DownloadingAnUnacceptableNameIsNotFound()
    {
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaWrite);

        var response = await client.GetAsync($"{Upload()}/bad;name.jpg", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // valid json, so only the route can refuse it.  an empty body used to be read
    // as 0, 0 and saved
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"latitude":10}""")]
    [InlineData("""{"longitude":10}""")]
    [InlineData("""{"latitude":90.1,"longitude":10}""")]
    [InlineData("""{"latitude":-500,"longitude":10}""")]
    [InlineData("""{"latitude":10,"longitude":180.1}""")]
    public async Task AnUnusableCoordinateIsRefused(string coordinate)
    {
        var token = TestContext.Current.CancellationToken;
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaWrite);
        var id = Constants.MEDIA_NATURE_1.Id;

        var one = await client.PutAsync($"/api/v1/media/{id}/gps", Json(coordinate), token);
        var many = await client.PostAsync(BULK_GPS, Json($$"""{"mediaIds":["{{id}}"],"gpsCoordinate":{{coordinate}}}"""), token);

        Assert.Equal(HttpStatusCode.BadRequest, one.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, many.StatusCode);
    }

    [Theory]
    [InlineData(BULK_GPS, """{"gpsCoordinate":{"latitude":1,"longitude":1}}""")]
    [InlineData(BULK_GPS, """{"mediaIds":[],"gpsCoordinate":{"latitude":1,"longitude":1}}""")]
    [InlineData(BULK_GPS, """{"mediaIds":["0199b3a0-0000-7000-8000-000000000000"]}""")]
    [InlineData(BULK_GPS + "/clear", "{}")]
    [InlineData(BULK_GPS + "/clear", """{"mediaIds":[]}""")]
    public async Task AnIncompleteBulkGpsRequestIsRefused(string route, string body)
    {
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaWrite);

        var response = await client.PostAsync(route, Json(body), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ANegativeSearchOffsetIsRefused()
    {
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaRead);

        var response = await client.GetAsync("/api/v1/categories/search?s=nature&o=-1", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    const string BULK_GPS = "/api/v1/media/bulk-gps-override";

    static StringContent Json(string body) => new(body, System.Text.Encoding.UTF8, "application/json");

    static string Comments() => $"/api/v1/media/{Constants.MEDIA_NATURE_1.Id}/comments";

    static string Upload() => "/api/v1/upload";

    static MultipartFormDataContent Form(string name, byte[] bytes)
    {
        var form = new MultipartFormDataContent();

        // the filename set raw: HttpClient would otherwise quote and encode it, and
        // the point is to send exactly this name
        var file = new ByteArrayContent(bytes);
        file.Headers.Add("Content-Disposition", $"form-data; name=\"file\"; filename=\"{name}\"");
        form.Add(file);

        return form;
    }
}
