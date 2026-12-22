using System.Data;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.Logging.Testing;

namespace MawMedia.Services.Tests;

public class StatRepositoryTests
{
    readonly TestFixture _fixture;

    public StatRepositoryTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    public static TheoryData<Guid, int> GetStatsData => new()
    {
        { Guid.CreateVersion7(),  2 },
        { Constants.USER_ADMIN,   2 },
        { Constants.USER_JOHNDOE, 2 }
    };

    [Theory]
    [MemberData(nameof(GetStatsData))]
    public async Task GetStats(Guid userId, int expectedCount)
    {
        var repo = GetRepo();

        var result = await repo.GetStats(userId, TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(expectedCount, result.Count());
    }

    public static TheoryData<Guid, short, int, string> GetStatsForYearData => new()
    {
        { Guid.CreateVersion7(),  2022, 1, "Other" },
        { Constants.USER_ADMIN,   2022, 1, Constants.CATEGORY_NATURE.Name },
        { Constants.USER_JOHNDOE, 2022, 1, "Other" }
    };

    [Theory]
    [MemberData(nameof(GetStatsForYearData))]
    public async Task GetStatsForYear(Guid userId, short year, int expectedCount, string expectedCategoryName)
    {
        var repo = GetRepo();

        var result = await repo.GetStatsForYear(userId, year, TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(expectedCount, result.Count());
        Assert.Equal(result.First().CategoryName, expectedCategoryName);
    }

    // through the service account, so a table or view it cannot read fails here, and
    // through the model, so a key the function and AdminSummary disagree on does too
    [Fact]
    public async Task GetAdminSummary()
    {
        var result = await GetRepo().GetAdminSummary(Constants.USER_ADMIN, TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.True(result.Library.Categories > 0);
        Assert.Equal(result.Library.Media, result.Library.Types.Sum(t => t.Media));
        Assert.Equal(result.Files.Files, result.Files.Scales.Sum(s => s.Files));
        Assert.Equal(result.Files.Bytes, result.Files.Scales.Sum(s => s.Bytes));
        Assert.NotNull(result.Locations.LastGeocoded);
        Assert.Equal(
            result.LandmarkAreas.Total,
            result.LandmarkAreas.LookedUp + result.LandmarkAreas.Failed + result.LandmarkAreas.NeverTried
        );
        Assert.True(result.Database.Bytes > 0);
        Assert.Contains(result.Database.Tables, t => t.Name == "media" && t.Bytes > 0);
        Assert.Contains(result.Database.Tables, t => t.Name == "category_stats");
    }

    [Fact]
    public async Task GetAdminSummaryIsForAdmins()
    {
        var token = TestContext.Current.CancellationToken;

        Assert.Null(await GetRepo().GetAdminSummary(Constants.USER_JOHNDOE, token));
        Assert.Null(await GetRepo().GetAdminSummary(Guid.CreateVersion7(), token));
    }

    // what each backlog counts, by what a few known rows add to it.  other classes
    // write to the same tables meanwhile, so both readings come from one repeatable
    // read snapshot, and nothing is left behind
    [Fact]
    public async Task AdminSummaryCountsWhatIsWaiting()
    {
        var token = TestContext.Current.CancellationToken;

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);
        await using var tran = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);

        async Task<JsonElement> Read() => JsonSerializer.Deserialize<JsonElement>(
            (await conn.ExecuteScalarAsync<string>(
                "SELECT media.get_admin_summary(@admin);",
                new { admin = Constants.USER_ADMIN },
                tran
            ))!
        );

        var before = await Read();

        // an unused location; a geocoded one with no place, in an area never tried;
        // one not geocoded, in an area that failed and is backing off; and a media
        // whose gps has not been mapped to a location yet
        await conn.ExecuteAsync(
            """
            INSERT INTO media.location (id, latitude, longitude, lookup_date) VALUES
                (@unused,   -71.111111, 11.111111, NULL),
                (@geocoded, -72.222222, 12.222222, NOW()),
                (@failed,   -73.333333, 13.333333, NULL);

            INSERT INTO media.landmark_cell (cell_latitude, cell_longitude, attempts, next_attempt, error)
            VALUES (-73.333, 13.333, 1, NOW() + INTERVAL '1 day', 'test');

            INSERT INTO media.media (id, type_id, location_id, created, created_by, modified, modified_by, metadata) VALUES
                (@m1, @type, @geocoded, NOW(), @admin, NOW(), @admin, NULL),
                (@m2, @type, @failed,   NOW(), @admin, NOW(), @admin, NULL),
                (@m3, @type, NULL,      NOW(), @admin, NOW(), @admin,
                    '{"EXIF": {"GPSLatitude": {"num": 14.5}, "GPSLongitude": {"num": 15.5}}}');

            INSERT INTO media.category (id, name, slug, effective_date, created, created_by, modified, modified_by)
            VALUES (@category, 'Admin Summary', 'admin-summary', '1901-01-01', NOW(), @admin, NOW(), @admin);

            INSERT INTO media.category_favorite (category_id, created_by, created) VALUES
                (@category, @admin,   NOW()),
                (@category, @johndoe, NOW());
            """,
            new
            {
                unused = Guid.CreateVersion7(),
                geocoded = Guid.CreateVersion7(),
                failed = Guid.CreateVersion7(),
                m1 = Guid.CreateVersion7(),
                m2 = Guid.CreateVersion7(),
                m3 = Guid.CreateVersion7(),
                category = Guid.CreateVersion7(),
                type = Constants.TYPE_PHOTO,
                admin = Constants.USER_ADMIN,
                johndoe = Constants.USER_JOHNDOE
            },
            tran
        );

        var after = await Read();

        void Added(long expected, string section, string key) => Assert.True(
            expected == after.GetProperty(section).GetProperty(key).GetInt64()
                - before.GetProperty(section).GetProperty(key).GetInt64(),
            $"{section}.{key}: {before.GetProperty(section).GetProperty(key)} -> {after.GetProperty(section).GetProperty(key)}, expected +{expected}"
        );

        Added(1, "library", "categories");
        Added(3, "library", "media");
        Added(3, "library", "media_without_category");
        Added(1, "library", "media_without_location");

        Added(3, "locations", "total");
        Added(1, "locations", "unused");
        Added(2, "locations", "awaiting_geocode");
        Added(1, "locations", "geocoded_without_place");
        Added(1, "locations", "media_awaiting_correction");

        Added(2, "landmark_areas", "total");
        Added(0, "landmark_areas", "looked_up");
        Added(1, "landmark_areas", "failed");
        Added(1, "landmark_areas", "never_tried");
        Added(1, "landmark_areas", "due_now");
        Added(1, "landmark_areas", "media_waiting");

        // one for each person who made it a favorite
        Added(2, "activity", "favorite_categories");
    }

    StatRepository GetRepo()
    {
        return new StatRepository(
            new FakeLogger<StatRepository>(),
            _fixture.DataSource.CreateConnection()
        );
    }
}
