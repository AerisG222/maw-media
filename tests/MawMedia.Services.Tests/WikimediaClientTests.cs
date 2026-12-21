using System.Net;
using System.Text.Json;
using MawMedia.LandmarkWorker;
using MawMedia.Models;
using Microsoft.Extensions.Options;
using NodaTime;

namespace MawMedia.Services.Tests;

// the wikimedia client against responses recorded from the live apis
// (wikimedia/*.json, trimmed to the claims read) - no live calls in tests.
// the sample is around the pilgrim monument in provincetown: a day-precise
// inception, year-precise ones, and a school that closed.
public class WikimediaClientTests
{
    static readonly LandmarkCell Provincetown = new(42.053m, -70.189m);

    [Fact]
    public async Task NearbyArticlesComeWithTheirItemAndCoordinates()
    {
        var (client, handler) = Build(_ => Replay.File("geosearch-provincetown.json"));

        var articles = await client.SearchNearby(Provincetown, 320, TestContext.Current.CancellationToken);

        Assert.Equal(4, articles.Count);
        Assert.Contains(new NearbyArticle("Pilgrim Monument", "Q886957", 42.052226m, -70.189202m), articles);

        var url = Assert.Single(handler.Requests).AbsoluteUri;
        Assert.StartsWith("https://en.wikipedia.org/w/api.php?", url);
        Assert.Contains("ggscoord=42.053%7C-70.189", url);
        Assert.Contains("ggsradius=320", url);
        Assert.Contains("colimit=max", url);
    }

    [Fact]
    public async Task NothingNearbyIsAnEmptyAnswer()
    {
        var (client, _) = Build(_ => Replay.Json("""{"batchcomplete":true}"""));

        Assert.Empty(await client.SearchNearby(Provincetown, 320, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ArticlesThatCannotBePlacedOrClassifiedAreSkipped()
    {
        var (client, _) = Build(_ => Replay.Json(
            """
            {"query":{"pages":[
                {"title":"No item","coordinates":[{"lat":1,"lon":2}]},
                {"title":"No coordinates","pageprops":{"wikibase_item":"Q1"}},
                {"title":"Not an item","pageprops":{"wikibase_item":"L123"},"coordinates":[{"lat":1,"lon":2}]},
                {"title":"Kept","pageprops":{"wikibase_item":"Q2"},"coordinates":[{"lat":1,"lon":2}]}
            ]}}
            """));

        var article = Assert.Single(await client.SearchNearby(Provincetown, 320, TestContext.Current.CancellationToken));

        Assert.Equal("Kept", article.Title);
    }

    [Fact]
    public async Task ItemsCarryTheirClassesAndDates()
    {
        var (client, handler) = Build(_ => Replay.File("entities-provincetown.json"));

        var items = (await client.GetItems(["Q886957", "Q7252604", "Q7252600", "Q5454034"], withLabels: false, TestContext.Current.CancellationToken))
            .ToDictionary(i => i.RequestedId);

        Assert.Equal(4, items.Count);

        var monument = items["Q886957"];
        Assert.Equal(["Q4989906", "Q12518"], monument.InstanceOf);
        Assert.Equal(new LandmarkDate(new LocalDate(1910, 8, 5), 11), monument.Began);
        Assert.Null(monument.Ended);

        // year-precise: wikidata's zero month and day become the first of january
        Assert.Equal(new LandmarkDate(new LocalDate(1874, 1, 1), 9), items["Q7252604"].Began);

        // a closure is an end
        var school = items["Q7252600"];
        Assert.Null(school.Began);
        Assert.Equal(new LandmarkDate(new LocalDate(2013, 1, 1), 9), school.Ended);

        var url = Assert.Single(handler.Requests).AbsoluteUri;
        Assert.StartsWith("https://www.wikidata.org/w/api.php?action=wbgetentities", url);
        Assert.Contains("props=claims", url);
        Assert.DoesNotContain("labels", url);
    }

    [Fact]
    public async Task ClassesCarryTheirLabelAndParentsButNotDeprecatedOnes()
    {
        var (client, handler) = Build(_ => Replay.File("classes-provincetown.json"));

        var classes = (await client.GetItems(["Q12518", "Q16970", "Q4989906", "Q7075", "Q856584", "Q9826"], withLabels: true, TestContext.Current.CancellationToken))
            .ToDictionary(i => i.RequestedId);

        Assert.Equal("monument", classes["Q4989906"].Label);
        Assert.Equal(["Q811979", "Q838948"], classes["Q4989906"].SubclassOf);

        // library has three deprecated parents alongside its three current ones
        Assert.Equal(["Q3152824", "Q58326331", "Q1030034"], classes["Q7075"].SubclassOf);

        Assert.Contains("props=labels%7Cclaims&languages=en", Assert.Single(handler.Requests).AbsoluteUri);
    }

    [Fact]
    public async Task AMergedItemIsReturnedUnderTheIdAskedFor()
    {
        var (client, _) = Build(_ => Replay.Json(
            """
            {"entities":{
                "Q2":{"id":"Q2","redirects":{"from":"Q1","to":"Q2"},"claims":{}},
                "Q3":{"id":"Q3","missing":""}
            },"success":1}
            """));

        var item = Assert.Single(await client.GetItems(["Q1", "Q3"], withLabels: false, TestContext.Current.CancellationToken));

        Assert.Equal("Q1", item.RequestedId);
    }

    [Fact]
    public async Task NoMoreThanFiftyIdsAreAskedForAtOnce()
    {
        var (client, _) = Build(_ => Replay.Json("{}"));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.GetItems([.. Enumerable.Range(1, 51).Select(i => $"Q{i}")], withLabels: false, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TooManyRequestsIsThrownWithItsRetryAfter()
    {
        var (client, _) = Build(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(30));

            return response;
        });

        var ex = await Assert.ThrowsAsync<WikimediaRateLimitedException>(() =>
            client.SearchNearby(Provincetown, 320, TestContext.Current.CancellationToken));

        Assert.Equal(TimeSpan.FromSeconds(30), ex.RetryAfter);
    }

    [Fact]
    public async Task AServerErrorIsAFailedRequest()
    {
        var (client, _) = Build(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.SearchNearby(Provincetown, 320, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("""{"error":{"code":"badvalue","info":"bad coordinates"}}""")]
    [InlineData("<html>not json</html>")]
    [InlineData("""{"query":{"pages":{"not":"an array"}}}""")]
    public async Task AResponseThatCannotBeUsedIsAResponseFailure(string body)
    {
        var (client, _) = Build(_ => Replay.Json(body));

        await Assert.ThrowsAsync<WikimediaResponseException>(() =>
            client.SearchNearby(Provincetown, 320, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("+1910-08-05T00:00:00Z", 11, "1910-08-05")]
    [InlineData("+1999-12-00T00:00:00Z", 10, "1999-12-01")]
    [InlineData("+1874-00-00T00:00:00Z", 9, "1874-01-01")]
    // a date given to the day but only meant to the year is kept to the year
    [InlineData("+1874-05-17T00:00:00Z", 9, "1874-01-01")]
    [InlineData("+1950-00-00T00:00:00Z", 8, "1950-01-01")]
    // not a postgres date, and too old to matter
    [InlineData("-0500-00-00T00:00:00Z", 9, null)]
    [InlineData("+0000-00-00T00:00:00Z", 9, null)]
    [InlineData("+12000-00-00T00:00:00Z", 9, null)]
    [InlineData("+2001-02-30T00:00:00Z", 11, null)]
    [InlineData("not a time", 11, null)]
    public void WikidataTimesBecomeDates(string time, int precision, string? expected)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { time, precision }));

        var date = WikimediaClient.ParseTime(doc.RootElement);

        Assert.Equal(expected, date?.Date.ToString("uuuu-MM-dd", null));

        if (date != null)
        {
            Assert.Equal(precision, date.Precision);
        }
    }

    static (WikimediaClient, Replay) Build(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new Replay(respond);
        var config = Options.Create(new LandmarkConfig { PerRequestDelayInMillis = 0 });

        return (new WikimediaClient(new HttpClient(handler), config), handler);
    }
}

// answers each request from a function, and remembers what was asked
sealed class Replay(Func<HttpRequestMessage, HttpResponseMessage> respond)
    : HttpMessageHandler
{
    public List<Uri> Requests { get; } = [];

    // a recorded response, from wikimedia/ unless said otherwise
    public static HttpResponseMessage File(string name, string folder = "wikimedia") =>
        Json(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, folder, name)));

    public static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
        };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);

        return Task.FromResult(respond(request));
    }
}
