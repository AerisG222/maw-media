using System.Net;

namespace MawMedia.Services.Tests;

// the page summary client against a response recorded from the live api
// (wikimedia/summary-pilgrim-monument.json)
public class WikipediaSummaryClientTests
{
    [Fact]
    public async Task ASummaryCarriesItsTextThumbnailAndArticle()
    {
        var handler = new Replay(_ => Replay.File("summary-pilgrim-monument.json"));
        var client = new WikipediaSummaryClient(new HttpClient(handler));

        var summary = await client.GetSummary("Pilgrim Monument", TestContext.Current.CancellationToken);

        Assert.NotNull(summary);
        Assert.Equal("Pilgrim Monument", summary.Title);
        Assert.Equal("Monument in Provincetown, Massachusetts, USA", summary.Description);
        Assert.StartsWith("The Pilgrim Monument in Provincetown", summary.Extract);
        Assert.StartsWith("https://thumb.wikimedia.org/", summary.ThumbnailUrl);
        Assert.Equal("https://en.wikipedia.org/wiki/Pilgrim_Monument", summary.ArticleUrl);

        Assert.Equal(
            "https://en.wikipedia.org/api/rest_v1/page/summary/Pilgrim_Monument",
            Assert.Single(handler.Requests).AbsoluteUri);
    }

    [Fact]
    public async Task ATitleIsEscapedIntoThePath()
    {
        var handler = new Replay(_ => Replay.Json("{}"));
        var client = new WikipediaSummaryClient(new HttpClient(handler));

        var summary = await client.GetSummary("Jane's Carousel/Test?x", TestContext.Current.CancellationToken);

        Assert.Equal(
            "https://en.wikipedia.org/api/rest_v1/page/summary/Jane%27s_Carousel%2FTest%3Fx",
            Assert.Single(handler.Requests).AbsoluteUri);

        // with nothing in the answer, the title and article fall back to the request
        Assert.Equal("Jane's Carousel/Test?x", summary!.Title);
        Assert.Equal("https://en.wikipedia.org/wiki/Jane%27s_Carousel%2FTest%3Fx", summary.ArticleUrl);
    }

    [Fact]
    public async Task AnArticleWikipediaDoesNotHaveIsNull()
    {
        var client = new WikipediaSummaryClient(new HttpClient(new Replay(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));

        Assert.Null(await client.GetSummary("Nothing", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AServerErrorIsThrown()
    {
        var client = new WikipediaSummaryClient(new HttpClient(new Replay(_ => new HttpResponseMessage(HttpStatusCode.BadGateway))));

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetSummary("Anything", TestContext.Current.CancellationToken));
    }
}
