using Dapper;
using Microsoft.Extensions.Logging.Testing;

namespace MawMedia.Services.Tests;

// a renamed category used to be found by its old name until the next night
public class SearchRefresherTests
{
    readonly TestFixture _fixture;

    public SearchRefresherTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    // as the api's own account, which has to be allowed to
    [Fact]
    public async Task ARenamedCategoryIsFoundByItsNewName()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);
        var name = $"renamed{u.Tag}";
        var log = new FakeLogger<SearchRefresher>();
        using var refresher = new SearchRefresher(log, _fixture.DataSource, TimeSpan.Zero);

        var repo = new CategoryRepository(
            new FakeLogger<CategoryRepository>(),
            _fixture.DataSource.CreateConnection(),
            new FakeHybridCache(),
            new AssetPathBuilder(),
            refresher);

        await refresher.StartAsync(token);

        Assert.True(await repo.UpdateCategory(u.Admin, u.Category, name, new(2001, 1, 1), token));

        for (var i = 0; i < 150 && !await IsFound(); i++)
        {
            await Task.Delay(200, token);
        }

        Assert.True(await IsFound(), string.Join('\n', log.Collector.GetSnapshot().Select(r => r.Message)));

        await refresher.StopAsync(token);

        async Task<bool> IsFound() =>
            (await repo.Search(u.Admin, "https://example.test", name, 0, 10, token: token)).Results.Any(c => c.Id == u.Category);
    }

    // one failure must not be the last time it tries
    [Fact]
    public async Task AFailureIsLoggedAndTheNextRequestIsStillServed()
    {
        var token = TestContext.Current.CancellationToken;
        var log = new FakeLogger<SearchRefresher>();
        await using var nowhere = Npgsql.NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Username=nobody;Timeout=1");
        using var refresher = new SearchRefresher(log, nowhere, TimeSpan.Zero);

        await refresher.StartAsync(token);

        for (var expected = 1; expected <= 2; expected++)
        {
            refresher.Request();

            for (var i = 0; i < 100 && log.Collector.Count < expected; i++)
            {
                await Task.Delay(100, token);
            }

            Assert.Equal(expected, log.Collector.Count);
        }

        await refresher.StopAsync(token);
    }
}
