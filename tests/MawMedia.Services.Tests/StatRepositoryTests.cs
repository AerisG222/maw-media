using System.Data;
using System.Text.Json;
using Dapper;
using MawMedia.Models;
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
        { Guid.CreateVersion7(),  0 },
        { Constants.USER_JOHNDOE, 1 }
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

    // for the reason CategoryRepositoryTests.AnAdminGetsEveryYearAndCategory gives
    [Fact]
    public async Task AnAdminGetsStatsForEveryYear()
    {
        var result = await GetRepo().GetStats(Constants.USER_ADMIN, TestContext.Current.CancellationToken);

        Assert.All(
            [Constants.CATEGORY_NATURE, Constants.CATEGORY_TRAVEL],
            s => Assert.Single(result, r => r.Year == s.EffectiveDate.Year));
    }

    public static TheoryData<Guid, short, string[]> GetStatsForYearData => new()
    {
        { Guid.CreateVersion7(),  2022, [] },
        { Constants.USER_ADMIN,   2022, [Constants.CATEGORY_NATURE.Name] },
        { Constants.USER_JOHNDOE, 2022, [] },
        { Constants.USER_JOHNDOE, 2023, [Constants.CATEGORY_TRAVEL.Name] }
    };

    [Theory]
    [MemberData(nameof(GetStatsForYearData))]
    public async Task GetStatsForYear(Guid userId, short year, string[] expectedCategories)
    {
        var repo = GetRepo();

        var result = await repo.GetStatsForYear(userId, year, TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(expectedCategories, result.Select(r => r.CategoryName));
    }

    // a photo restricted to others is not in the count of a category that is seen
    [Fact]
    public async Task CountsOnlyWhatTheCallerSees()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        async Task<(long Media, decimal Bytes)> ForYear(Guid userId)
        {
            var row = Assert.Single(await GetRepo().GetStatsForYear(userId, 2001, token));

            var photos = Assert.Single(row.MediaTypeStats);

            Assert.Equal((u.Category, "photo"), (row.CategoryId!.Value, photos.MediaType));

            return (photos.MediaCount, photos.FileSize);
        }

        Assert.Equal((4, 4m), await ForYear(u.Admin));
        Assert.Equal((3, 3m), await ForYear(u.Friend));
        Assert.Empty(await GetRepo().GetStatsForYear(u.Outsider, 2001, token));

        var total = Assert.Single(await GetRepo().GetStats(u.Friend, token));

        Assert.Equal((2001, 1L, 3L), ((int)total.Year, total.CategoryCount, Assert.Single(total.MediaTypeStats).MediaCount));
        Assert.Empty(await GetRepo().GetStats(u.Outsider, token));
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
        Assert.Contains(result.Database.Tables, t => t.Name == "category_search");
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

    [Fact]
    public async Task GetGpsOverrideReviewIsForAdmins()
    {
        var token = TestContext.Current.CancellationToken;

        Assert.NotNull(await GetRepo().GetGpsOverrideReview(Constants.USER_ADMIN, token));
        Assert.Null(await GetRepo().GetGpsOverrideReview(Constants.USER_JOHNDOE, token));
        Assert.Null(await GetRepo().GetGpsOverrideReview(Guid.CreateVersion7(), token));
    }

    // one category holding every kind of media there is to tell apart, and one the
    // admin has no group in.  rolled back, so no other class sees either
    [Fact]
    public async Task GpsOverrideReviewCountsOnlyWhatAnOverrideMoved()
    {
        var token = TestContext.Current.CancellationToken;
        var category = Guid.CreateVersion7();
        var hidden = Guid.CreateVersion7();

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);
        await using var tran = await conn.BeginTransactionAsync(token);

        await conn.ExecuteAsync(
            """
            INSERT INTO media.category (id, name, slug, effective_date, created, created_by, modified, modified_by) VALUES
                (@category, 'Gps Review', 'gps-review', '1902-01-01', NOW(), @admin, NOW(), @admin),
                (@hidden, 'Gps Review Hidden', 'gps-review-hidden', '1902-01-01', NOW(), @admin, NOW(), @admin);

            INSERT INTO media.category_group (category_id, group_id, created, created_by)
            SELECT @category, ur.group_id, NOW(), @admin FROM media.user_group ur WHERE ur.user_id = @admin;

            -- a degree of latitude is about 111,195m
            INSERT INTO media.location (id, latitude, longitude) VALUES
                (@spot,  -50.000000, 20.000000),
                (@near,  -50.001000, 20.000000),
                (@far,   -50.010000, 20.000000);

            INSERT INTO media.location (id, latitude, longitude)
            SELECT uuidv7(), 0, 0
            WHERE NOT EXISTS (SELECT 1 FROM media.location WHERE latitude = 0 AND longitude = 0);

            CREATE TEMP TABLE review_media ON COMMIT DROP AS
            SELECT uuidv7() AS id, x.*
            FROM (VALUES
                ('near',        @near::UUID, @spot::UUID, @category::UUID),
                ('far',         @far,        @spot,       @category),
                ('far-again',   @far,        @spot,       @category),
                ('not-moved',   @near,       NULL,        @category),
                ('no-gps',      NULL,        @spot,       @category),
                ('no-fix',      (SELECT id FROM media.location WHERE latitude = 0 AND longitude = 0), @spot, @category),
                ('hidden',      @far,        @spot,       @hidden)
            ) AS x (slug, recorded, override, category);

            INSERT INTO media.media (id, type_id, location_id, location_override_id, created, created_by, modified, modified_by)
            SELECT id, @type, recorded, override, NOW(), @admin, NOW(), @admin FROM review_media;

            INSERT INTO media.category_media (category_id, media_id, slug, is_teaser, created, created_by, modified, modified_by)
            SELECT category, id, slug, false, NOW(), @admin, NOW(), @admin FROM review_media;
            """,
            new
            {
                category,
                hidden,
                spot = Guid.CreateVersion7(),
                near = Guid.CreateVersion7(),
                far = Guid.CreateVersion7(),
                type = Constants.TYPE_PHOTO,
                admin = Constants.USER_ADMIN
            },
            tran
        );

        var review = (await conn.QueryAsync<GpsOverrideReview>(
            "SELECT * FROM media.get_gps_override_review(@admin);",
            new { admin = Constants.USER_ADMIN },
            tran
        )).ToList();

        Assert.DoesNotContain(review, r => r.CategoryId == hidden);

        var row = Assert.Single(review, r => r.CategoryId == category);

        Assert.Equal("gps-review", row.CategorySlug);
        Assert.Equal(1902, row.CategoryYear);
        Assert.Equal(6, row.MediaCount);
        Assert.Equal(4, row.WithRecorded);
        Assert.Equal(3, row.Overridden);
        Assert.Equal(2, row.MovedFar);
        Assert.Equal(2, row.SpotsBefore);
        Assert.Equal(1, row.SpotsAfter);
        Assert.Equal(1112, row.MedianMeters, 1.0);
        Assert.Equal(1112, row.MaxMeters, 1.0);
    }

    StatRepository GetRepo()
    {
        return new StatRepository(
            new FakeLogger<StatRepository>(),
            _fixture.DataSource.CreateConnection()
        );
    }
}
