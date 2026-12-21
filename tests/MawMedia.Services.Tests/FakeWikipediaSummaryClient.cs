using MawMedia.Models;
using MawMedia.Services.Abstractions;

namespace MawMedia.Services.Tests;

// stands in for wikipedia in the api tests, so no test calls the live site.
// answers any title, except two that act out the other outcomes
public sealed class FakeWikipediaSummaryClient
    : IWikipediaSummaryClient
{
    public const string MISSING = "Missing article";
    public const string BROKEN = "Broken article";

    public Task<LandmarkSummary?> GetSummary(string title, CancellationToken token = default) =>
        title switch
        {
            MISSING => Task.FromResult<LandmarkSummary?>(null),
            BROKEN => throw new HttpRequestException("wikipedia is down"),
            _ => Task.FromResult<LandmarkSummary?>(new(title, "a description", "an extract", null, $"https://en.wikipedia.org/wiki/{title}"))
        };
}
