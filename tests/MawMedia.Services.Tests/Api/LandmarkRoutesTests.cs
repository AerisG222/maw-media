using System.Net;
using System.Net.Http.Json;
using Dapper;
using MawMedia.Models;

namespace MawMedia.Services.Tests.Api;

// the http contract over the landmark reads: scope, access and the summary
// route's refusals.  the rules for which landmarks a media shows are proven in
// LandmarkTests; wikipedia is FakeWikipediaSummaryClient.
[Collection(nameof(LandmarkCollection))]
public class LandmarkRoutesTests
    : ApiTestBase
{
    readonly TestFixture _fixture;

    public LandmarkRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AMediasLandmarksAreListed()
    {
        await Seed();

        using var client = Client(Constants.EXTERNAL_ID_JOHNDOE, ApiScopes.MediaRead);

        var landmarks = await client.GetFromJsonAsync<List<MediaLandmark>>(
            $"/api/v1/media/{Constants.MEDIA_PLACE_MA.Id}/landmarks", JsonOptions, TestContext.Current.CancellationToken);

        // the two fake-wikipedia landmarks lie 8m either side of the media, so they
        // lead; which way round depends on the last bits of two equal distances
        var ids = landmarks!.Select(l => l.Id).ToList();
        Assert.Equal(["Q910000020", "Q910000021"], ids.Take(2).Order());
        Assert.Equal(["Q910000002", "Q910000001"], ids.Skip(2));
    }

    [Fact]
    public async Task AMediaTheCallerCannotSeeListsNothing()
    {
        await Seed();

        using var client = Client(Constants.EXTERNAL_ID_JOHNDOE, ApiScopes.MediaRead);

        var landmarks = await client.GetFromJsonAsync<List<MediaLandmark>>(
            $"/api/v1/media/{Constants.MEDIA_PLACE_UK.Id}/landmarks", JsonOptions, TestContext.Current.CancellationToken);

        Assert.Empty(landmarks!);
    }

    [Theory]
    [InlineData("/api/v1/media/{0}/landmarks")]
    [InlineData("/api/v1/landmarks/Q910000001/summary")]
    public async Task ReadingRequiresTheMediaReadScope(string route)
    {
        await Seed();

        using var client = Client(Constants.EXTERNAL_ID_JOHNDOE, ApiScopes.LocationRead);

        var response = await client.GetAsync(string.Format(null, route, Constants.MEDIA_PLACE_MA.Id), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ASummaryIsFetchedByTheTitleOnRecord()
    {
        await Seed();

        using var client = Client(Constants.EXTERNAL_ID_JOHNDOE, ApiScopes.MediaRead);

        var summary = await client.GetFromJsonAsync<LandmarkSummary>(
            "/api/v1/landmarks/Q910000001/summary", JsonOptions, TestContext.Current.CancellationToken);

        Assert.Equal("North", summary!.Title);
        Assert.Equal("https://en.wikipedia.org/wiki/North", summary.ArticleUrl);
    }

    [Theory]
    // on an admin-only media
    [InlineData("Q910000010")]
    // hidden by its type
    [InlineData("Q910000004")]
    // unknown, and not an id at all
    [InlineData("Q999999999")]
    [InlineData("Pilgrim_Monument")]
    // wikipedia has no such article
    [InlineData("Q910000020")]
    public async Task ASummaryIsNotFoundUnlessItCanBeShown(string id)
    {
        await Seed();

        using var client = Client(Constants.EXTERNAL_ID_JOHNDOE, ApiScopes.MediaRead);

        var response = await client.GetAsync($"/api/v1/landmarks/{id}/summary", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AWikipediaFailureIsABadGateway()
    {
        await Seed();

        using var client = Client(Constants.EXTERNAL_ID_JOHNDOE, ApiScopes.MediaRead);

        var response = await client.GetAsync("/api/v1/landmarks/Q910000021/summary", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    // the landmarks LandmarkTests reads with, plus two whose titles make the fake
    // wikipedia act out a missing article and an outage
    async Task Seed()
    {
        await using (var setup = _fixture.SetupDataSource.CreateConnection())
        {
            await setup.ExecuteAsync(
                """
                DELETE FROM media.landmark_cell_landmark;
                DELETE FROM media.landmark_landmark_class;
                DELETE FROM media.landmark;
                DELETE FROM media.landmark_class;
                DELETE FROM media.landmark_cell;
                """);
        }

        var ma = LandmarkTests.ReaderLandmarks(DateTime.UtcNow.Year + 1).TrimEnd().TrimEnd(']') +
            $$"""
            , { "id": "Q910000020", "title": "{{FakeWikipediaSummaryClient.MISSING}}", "latitude": 42.3555, "longitude": -71.0566, "classes": [] }
            , { "id": "Q910000021", "title": "{{FakeWikipediaSummaryClient.BROKEN}}", "latitude": 42.3555, "longitude": -71.0564, "classes": [] }
            ]
            """;

        await Record(Constants.LOCATION_MA.Latitude, Constants.LOCATION_MA.Longitude, ma);
        await Record(Constants.LOCATION_UK.Latitude, Constants.LOCATION_UK.Longitude, LandmarkTests.UkLandmark);
    }

    async Task Record(decimal latitude, decimal longitude, string landmarks)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT media.set_landmark_cell_result(@user, @lat, @lon, @landmarks::JSONB);",
            new
            {
                user = Constants.USER_ADMIN,
                lat = Math.Round(latitude, 3, MidpointRounding.AwayFromZero),
                lon = Math.Round(longitude, 3, MidpointRounding.AwayFromZero),
                landmarks
            }));
    }
}
