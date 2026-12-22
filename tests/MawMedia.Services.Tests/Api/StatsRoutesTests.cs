using System.Net;
using System.Net.Http.Json;
using MawMedia.Models;

namespace MawMedia.Services.Tests.Api;

// who may read the admin summary.  what it counts is proven in StatRepositoryTests
public class StatsRoutesTests
    : ApiTestBase
{
    const string ROUTE = "/api/v1/stats/admin";

    public StatsRoutesTests(TestFixture fixture)
        : base(fixture)
    {

    }

    [Fact]
    public async Task AnAdminReadsTheSummary()
    {
        using var client = Client(Constants.EXTERNAL_ID_USERADMIN, ApiScopes.StatsRead);

        var summary = await client.GetFromJsonAsync<AdminSummary>(ROUTE, JsonOptions, TestContext.Current.CancellationToken);

        Assert.True(summary!.Library.Media > 0);
        Assert.NotNull(summary.Locations.LastGeocoded);
    }

    public static TheoryData<string, string> Refused => new()
    {
        // not an admin
        { Constants.EXTERNAL_ID_JOHNDOE,   ApiScopes.StatsRead },
        // an admin whose token was not granted stats
        { Constants.EXTERNAL_ID_USERADMIN, ApiScopes.MediaRead }
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task AnyoneElseIsRefused(string externalId, string scope)
    {
        using var client = Client(externalId, scope);

        var response = await client.GetAsync(ROUTE, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
