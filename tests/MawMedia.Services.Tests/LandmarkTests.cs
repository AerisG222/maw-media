using Dapper;
using MawMedia.Models;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;

namespace MawMedia.Services.Tests;

// the landmark schema (docs/landmarks.md): the worker's batch, what it records,
// and which landmarks are worth showing.  called straight through the service
// account, as the worker will, so a missing grant fails here.
//
// only this class touches the landmark tables, so each test starts from empty
// ones.  the cells themselves come from the seeded media, which other classes
// also read and sometimes add to - so batch assertions are about the seeded
// cells' presence and relative order, never the whole list.
// shares a collection with LandmarkRoutesTests, the only other class that
// touches these tables, so Reset never empties them under it
[Collection(nameof(LandmarkCollection))]
public class LandmarkTests
{
    static readonly TimeSpan Year = TimeSpan.FromDays(365);

    readonly TestFixture _fixture;

    public LandmarkTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    sealed record Cell(decimal CellLatitude, decimal CellLongitude);

    static (decimal Lat, decimal Lon) CellOf(DbLocationCoordinates location) =>
        (Math.Round(location.Latitude, 3, MidpointRounding.AwayFromZero),
         Math.Round(location.Longitude, 3, MidpointRounding.AwayFromZero));

    sealed record DbLocationCoordinates(decimal Latitude, decimal Longitude);

    // dapper binds by property name, which a tuple's element names are not at run time
    static object CellArgs(DbLocationCoordinates location)
    {
        var (lat, lon) = CellOf(location);

        return new { Lat = lat, Lon = lon };
    }

    static readonly DbLocationCoordinates MA = new(Constants.LOCATION_MA.Latitude, Constants.LOCATION_MA.Longitude);
    static readonly DbLocationCoordinates NY = new(Constants.LOCATION_NY.Latitude, Constants.LOCATION_NY.Longitude);
    static readonly DbLocationCoordinates UK = new(Constants.LOCATION_UK.Latitude, Constants.LOCATION_UK.Longitude);

    // -------------------------------------------------------------- geometry

    [Fact]
    public async Task DistanceIsMetersOnTheEarthsSurface()
    {
        // a degree of latitude on a sphere of the earth's mean radius
        var degree = await Scalar<double>("SELECT media.distance_meters(0, 0, 1, 0);");
        Assert.Equal(111_195, degree, 0);

        // and a degree of longitude shrinks with the cosine of the latitude
        var east = await Scalar<double>("SELECT media.distance_meters(60, 0, 60, 1);");
        Assert.Equal(degree / 2, east, tolerance: 1);

        Assert.Equal(0, await Scalar<double>("SELECT media.distance_meters(42.3555, -71.0565, 42.3555, -71.0565);"));
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 90)]
    [InlineData(-1, 0, 180)]
    [InlineData(0, -1, 270)]
    public async Task BearingIsDegreesFromNorth(int toLatitude, int toLongitude, double expected)
    {
        var bearing = await Scalar<double>(
            "SELECT media.bearing_degrees(0, 0, @toLatitude, @toLongitude);",
            new { toLatitude, toLongitude });

        Assert.Equal(expected, bearing, 6);
    }

    // -------------------------------------------------------------- when it stood

    public static TheoryData<string?, int?, string?, int?, string, bool> ExistedData => new()
    {
        // nothing known is the common case, and means it stood
        { null,         null, null,         null, "2023-06-01", true },

        // known to the year: the whole year counts, before it does not
        { "1998-01-01", 9,    null,         null, "1997-12-31", false },
        { "1998-01-01", 9,    null,         null, "1998-01-01", true },
        { "1998-01-01", 9,    null,         null, "1998-06-15", true },

        // to the month, and to the day
        { "1999-12-01", 10,   null,         null, "1999-11-30", false },
        { "1999-12-01", 10,   null,         null, "1999-12-01", true },
        { "1999-12-31", 11,   null,         null, "1999-12-30", false },
        { "1999-12-31", 11,   null,         null, "1999-12-31", true },

        // coarser than a year is too loose to rule anything out
        { "1950-01-01", 8,    null,         null, "1901-01-01", true },

        // ended: the latest it could have ended is what counts
        { null,         null, "2015-01-01", 9,    "2015-12-31", true },
        { null,         null, "2015-01-01", 9,    "2016-01-01", false },
        { null,         null, "2015-02-01", 10,   "2015-02-28", true },
        { null,         null, "2015-02-01", 10,   "2015-03-01", false },
        { null,         null, "2015-02-10", 11,   "2015-02-11", false },
        { null,         null, "1952-01-01", 7,    "2023-06-01", true },

        // both
        { "1951-01-01", 9,    "1952-01-01", 9,    "1951-07-01", true },
        { "1951-01-01", 9,    "1952-01-01", 9,    "2023-06-01", false }
    };

    [Theory]
    [MemberData(nameof(ExistedData))]
    public async Task LandmarkExistedOnlyRulesOutWhatIsCertain(
        string? began, int? beganPrecision, string? ended, int? endedPrecision, string at, bool expected)
    {
        var existed = await Scalar<bool>(
            """
            SELECT media.landmark_existed(
                @began::DATE, @beganPrecision::SMALLINT, @ended::DATE, @endedPrecision::SMALLINT, @at::DATE);
            """,
            new { began, beganPrecision, ended, endedPrecision, at });

        Assert.Equal(expected, existed);
    }

    // -------------------------------------------------------------- the batch

    [Fact]
    public async Task TheBatchStartsWithEveryCellNeverTried()
    {
        await Reset();

        var batch = await Batch();

        Assert.Contains(batch, c => Is(c, MA));
        Assert.Contains(batch, c => Is(c, NY));
        Assert.Contains(batch, c => Is(c, UK));

        // a cell, not a location: each appears once however much was taken there
        Assert.Equal(batch.Count, batch.Distinct().Count());
    }

    [Fact]
    public async Task TheBatchRespectsItsLimit()
    {
        await Reset();

        Assert.Single(await Batch(limit: 1));
    }

    [Fact]
    public async Task ALookedUpCellLeavesTheBatchUntilItIsDueForRefresh()
    {
        await Reset();

        await Record(MA, "[]");

        Assert.DoesNotContain(await Batch(), c => Is(c, MA));

        // a year on, it is due again - but behind everything never tried
        await Setup(
            "UPDATE media.landmark_cell SET looked_up = NOW() - INTERVAL '400 days' WHERE cell_latitude = @Lat AND cell_longitude = @Lon;",
            CellArgs(MA));

        var batch = await Batch();

        Assert.Contains(batch, c => Is(c, MA));
        Assert.True(Position(batch, MA) > Position(batch, NY));
        Assert.True(Position(batch, MA) > Position(batch, UK));
    }

    [Fact]
    public async Task AFailedCellWaitsOutItsBackoffThenComesBeforeRefreshes()
    {
        await Reset();

        await Fail(NY, "429 too many requests");

        // an hour's wait after the first failure
        Assert.DoesNotContain(await Batch(), c => Is(c, NY));

        var wait = await Scalar<double>(
            "SELECT EXTRACT(EPOCH FROM next_attempt - NOW()) FROM media.landmark_cell WHERE cell_latitude = @Lat AND cell_longitude = @Lon;",
            CellArgs(NY));
        Assert.InRange(wait, 3500, 3600);

        // once it has passed, the cell is back - after what was never tried, and
        // before a stale cell due for refresh
        await Record(MA, "[]");
        await Setup(
            "UPDATE media.landmark_cell SET looked_up = NOW() - INTERVAL '400 days' WHERE cell_latitude = @Lat AND cell_longitude = @Lon;",
            CellArgs(MA));
        await Setup(
            "UPDATE media.landmark_cell SET next_attempt = NOW() - INTERVAL '1 minute' WHERE cell_latitude = @Lat AND cell_longitude = @Lon;",
            CellArgs(NY));

        var batch = await Batch();

        Assert.True(Position(batch, NY) > Position(batch, UK));
        Assert.True(Position(batch, NY) < Position(batch, MA));
    }

    [Fact]
    public async Task BackoffDoublesAndIsCappedAtAWeek()
    {
        await Reset();

        var waits = new List<double>();

        for (var i = 0; i < 10; i++)
        {
            await Fail(UK, "boom");

            waits.Add(await Scalar<double>(
                "SELECT EXTRACT(EPOCH FROM next_attempt - NOW()) / 3600 FROM media.landmark_cell WHERE cell_latitude = @Lat AND cell_longitude = @Lon;",
                CellArgs(UK)));
        }

        Assert.Equal([1, 2, 4, 8, 16, 32, 64, 128, 168, 168], waits.Select(w => Math.Round(w)));
        Assert.Equal(10, await Scalar<int>(
            "SELECT attempts FROM media.landmark_cell WHERE cell_latitude = @Lat AND cell_longitude = @Lon;", CellArgs(UK)));
    }

    [Fact]
    public async Task OnlyAnAdminGetsABatch()
    {
        await Reset();

        await using var conn = _fixture.DataSource.CreateConnection();

        var batch = await conn.QueryAsync<Cell>(
            "SELECT * FROM media.get_landmark_cells_to_lookup(@user, 100, '365 days');",
            new { user = Constants.USER_JOHNDOE });

        Assert.Empty(batch);
    }

    // -------------------------------------------------------------- recording a lookup

    const string PilgrimMonument = """
        { "id": "Q886957", "title": "Pilgrim Monument", "latitude": 42.0526, "longitude": -70.1888,
          "began": "1910-08-05", "began_precision": 11, "classes": ["Q900000001", "Q900000002"] }
        """;

    const string Library = """
        { "id": "Q900000100", "title": "Provincetown Public Library (old)", "latitude": 42.0510, "longitude": -70.1870,
          "classes": ["Q900000003"] }
        """;

    [Fact]
    public async Task AResultRecordsTheCellItsLandmarksAndTheirClasses()
    {
        await Reset();

        Assert.Equal(0, await Record(MA, $"[{PilgrimMonument}, {Library}]"));

        Assert.Equal(["Q886957", "Q900000100"], await CellLandmarks(MA));
        Assert.Equal(["Q900000001", "Q900000002"], await Classes("Q886957"));

        var monument = await Single<(string Title, LocalDate Began, short BeganPrecision)>(
            "SELECT title, began, began_precision FROM media.landmark WHERE wikidata_id = 'Q886957';");
        Assert.Equal(("Pilgrim Monument", new LocalDate(1910, 8, 5), (short)11), monument);

        // the classes exist, unfetched, for the worker to come back for
        Assert.Equal(3, await Scalar<int>("SELECT COUNT(*) FROM media.landmark_class WHERE fetched IS NULL;"));
    }

    [Fact]
    public async Task ALaterResultReplacesTheCellsLandmarksAndTheirClasses()
    {
        await Reset();

        await Record(MA, $"[{PilgrimMonument}, {Library}]");

        // the library's article lost its coordinates; the monument gained a class
        var again = PilgrimMonument.Replace("\"Q900000002\"", "\"Q900000004\"", StringComparison.Ordinal);
        await Record(MA, $"[{again}]");

        Assert.Equal(["Q886957"], await CellLandmarks(MA));
        Assert.Equal(["Q900000001", "Q900000004"], await Classes("Q886957"));
    }

    [Fact]
    public async Task ALandmarkNearTwoCellsIsOneRow()
    {
        await Reset();

        await Record(MA, $"[{PilgrimMonument}]");
        await Record(NY, $"[{PilgrimMonument}]");

        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM media.landmark WHERE wikidata_id = 'Q886957';"));
        Assert.Equal(["Q886957"], await CellLandmarks(NY));
    }

    [Fact]
    public async Task ASuccessClearsEarlierFailures()
    {
        await Reset();

        await Fail(UK, "boom");
        await Fail(UK, "boom");
        await Record(UK, "[]");

        var cell = await Single<(int Attempts, Instant? NextAttempt, string? Error, Instant? LookedUp)>(
            "SELECT attempts, next_attempt, error, looked_up FROM media.landmark_cell WHERE cell_latitude = @Lat AND cell_longitude = @Lon;",
            CellArgs(UK));

        Assert.Equal(0, cell.Attempts);
        Assert.Null(cell.NextAttempt);
        Assert.Null(cell.Error);
        Assert.NotNull(cell.LookedUp);
    }

    [Fact]
    public async Task AFailedRefreshKeepsWhatWasFound()
    {
        await Reset();

        await Record(MA, $"[{PilgrimMonument}]");
        await Fail(MA, "503");

        Assert.Equal(["Q886957"], await CellLandmarks(MA));
        Assert.NotNull(await Scalar<Instant?>(
            "SELECT looked_up FROM media.landmark_cell WHERE cell_latitude = @Lat AND cell_longitude = @Lon;", CellArgs(MA)));
    }

    [Fact]
    public async Task RecordingRefusesNonAdminsAndAnythingButAnArray()
    {
        await Reset();

        await using var conn = _fixture.DataSource.CreateConnection();
        var (lat, lon) = CellOf(MA);

        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
            "SELECT media.set_landmark_cell_result(@user, @lat, @lon, '[]'::JSONB);",
            new { user = Constants.USER_JOHNDOE, lat, lon }));
        Assert.Equal(2, await conn.ExecuteScalarAsync<int>(
            "SELECT media.set_landmark_cell_result(@user, @lat, @lon, '{}'::JSONB);",
            new { user = Constants.USER_ADMIN, lat, lon }));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
            "SELECT media.set_landmark_cell_failure(@user, @lat, @lon, 'x');",
            new { user = Constants.USER_JOHNDOE, lat, lon }));

        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM media.landmark_cell;"));
    }

    // -------------------------------------------------------------- classes and what is shown

    [Fact]
    public async Task ClassesAreFetchedTwoLevelsDeepAndNoFurther()
    {
        await Reset();

        await Record(MA, $"[{PilgrimMonument}]");

        // first the landmark's own classes
        Assert.Equal(["Q900000001", "Q900000002"], await ClassesToFetch());

        await SetClasses("""
            [{ "id": "Q900000001", "label": "monument", "parents": ["Q900000010"] },
             { "id": "Q900000002", "label": "tower", "parents": ["Q900000011"] }]
            """);

        // then their parents
        Assert.Equal(["Q900000010", "Q900000011"], await ClassesToFetch());

        await SetClasses("""
            [{ "id": "Q900000010", "label": "built structure", "parents": ["Q900000020"] },
             { "id": "Q900000011", "label": "building", "parents": [] }]
            """);

        // and never the grandparents - their ids in the parents' rows are all
        // the rule needs
        Assert.Empty(await ClassesToFetch());
    }

    [Fact]
    public async Task ALandmarkIsHiddenOnlyWhenEveryClassIsHidden()
    {
        await Reset();

        // a restaurant, two levels below the seeded 'business'
        await Record(MA, """
            [{ "id": "Q900000200", "title": "Lobster Pot", "latitude": 42.05, "longitude": -70.18, "classes": ["Q900000030"] },
             { "id": "Q900000201", "title": "Criterion Theatre", "latitude": 42.05, "longitude": -70.18, "classes": ["Q900000030", "Q900000031"] },
             { "id": "Q900000202", "title": "Unclassified", "latitude": 42.05, "longitude": -70.18 }]
            """);
        await SetClasses("""
            [{ "id": "Q900000030", "label": "restaurant", "parents": ["Q900000040"] },
             { "id": "Q900000031", "label": "theatre building", "parents": [] },
             { "id": "Q900000040", "label": "shop", "parents": ["Q4830453"] }]
            """);

        Assert.True(await Hidden("Q900000030"));
        Assert.False(await Hidden("Q900000031"));

        // the restaurant goes; the theatre is a business *and* a building, and
        // stays; a landmark with no classes at all is shown
        Assert.Equal(["Q900000201", "Q900000202"], await Shown());
    }

    [Fact]
    public async Task TheRuleStopsAtGrandparents()
    {
        await Reset();

        await Record(MA, """
            [{ "id": "Q900000300", "title": "Deep", "latitude": 42.05, "longitude": -70.18, "classes": ["Q900000050"] }]
            """);
        // business is a great-grandparent here - beyond what the rule looks at
        await SetClasses("""
            [{ "id": "Q900000050", "label": "a", "parents": ["Q900000051"] },
             { "id": "Q900000051", "label": "b", "parents": ["Q900000052"] },
             { "id": "Q900000052", "label": "c", "parents": ["Q4830453"] }]
            """);

        Assert.False(await Hidden("Q900000050"));
        Assert.Equal(["Q900000300"], await Shown());
    }

    [Fact]
    public async Task AnAdminsDecisionBeatsTheRuleAndSurvivesARefetch()
    {
        await Reset();

        await Record(MA, """
            [{ "id": "Q900000400", "title": "Hotel", "latitude": 42.05, "longitude": -70.18, "classes": ["Q27686"] },
             { "id": "Q900000401", "title": "Carousel", "latitude": 42.05, "longitude": -70.18, "classes": ["Q900000060"] }]
            """);
        await SetClasses("""[{ "id": "Q900000060", "label": "carousel", "parents": [] }]""");

        Assert.Equal(["Q900000401"], await Shown());

        // flip both
        Assert.Equal(0, await SetHidden("Q27686", false));
        Assert.Equal(0, await SetHidden("Q900000060", true));

        Assert.Equal(["Q900000400"], await Shown());

        // fetching the class again must not undo the decision
        await SetClasses("""[{ "id": "Q900000060", "label": "carousel", "parents": [] }]""");
        Assert.True(await Hidden("Q900000060"));

        // null hands it back to the rule
        Assert.Equal(0, await SetHidden("Q900000060", null));
        Assert.False(await Hidden("Q900000060"));
        Assert.Null(await Scalar<Guid?>("SELECT override_by FROM media.landmark_class WHERE wikidata_id = 'Q900000060';"));

        Assert.Equal(2, await SetHidden("Q999999999", true));
    }

    [Fact]
    public async Task AGoneClassOutvotesEveryOtherClass()
    {
        await Reset();

        // a theatre that is also a destroyed building, and a former theatre two
        // levels below 'former building or structure'
        await Record(MA, """
            [{ "id": "Q900000500", "title": "Alhambra", "latitude": 42.05, "longitude": -70.18, "classes": ["Q900000031", "Q19860854"] },
             { "id": "Q900000501", "title": "Old theatre", "latitude": 42.05, "longitude": -70.18, "classes": ["Q900000070"] },
             { "id": "Q900000502", "title": "Standing theatre", "latitude": 42.05, "longitude": -70.18, "classes": ["Q900000031"] }]
            """);
        await SetClasses("""
            [{ "id": "Q900000031", "label": "theatre building", "parents": [] },
             { "id": "Q900000070", "label": "former theater", "parents": ["Q900000071"] },
             { "id": "Q900000071", "label": "former building", "parents": ["Q96084375"] }]
            """);

        Assert.Equal(["Q900000502"], await Shown());
    }

    [Fact]
    public async Task AGoneClassDefersToARealEndDate()
    {
        await Reset();

        // the twin towers: destroyed, but dated - a photograph from before 2001
        // must still name them, which media.landmark_existed decides
        await Record(MA, """
            [{ "id": "Q900000510", "title": "Tower", "latitude": 42.05, "longitude": -70.18,
               "ended": "2001-09-11", "ended_precision": 11, "classes": ["Q19860854"] }]
            """);

        Assert.Equal(["Q900000510"], await Shown());
    }

    [Fact]
    public async Task TheTypeReviewListsWhatLandmarksCarryWithWhatIsDecided()
    {
        await Reset();

        await Record(MA, """
            [{ "id": "Q900000600", "title": "Hotel A", "latitude": 42.05, "longitude": -70.18, "classes": ["Q27686"] },
             { "id": "Q900000601", "title": "Hotel B", "latitude": 42.05, "longitude": -70.18, "classes": ["Q27686", "Q900000080"] },
             { "id": "Q900000602", "title": "Ruin", "latitude": 42.05, "longitude": -70.18, "classes": ["Q19860854"] }]
            """);
        await SetClasses("""[{ "id": "Q900000080", "label": "pub", "parents": ["Q900000081"] }]""");

        var repo = Repo();
        var token = TestContext.Current.CancellationToken;

        Assert.Equal(0, await repo.SetLandmarkTypeHidden(Constants.USER_ADMIN, "Q900000080", true, token));

        var list = await repo.GetLandmarkTypes(Constants.USER_ADMIN, token);
        var types = list.ToDictionary(t => t.Id);

        // only the classes landmarks carry - not the pub's parent - most common
        // first, then by label with the unlabelled (not fetched yet) last
        Assert.Equal(["Q27686", "Q900000080", "Q19860854"], list.Select(t => t.Id));

        Assert.Equal(new LandmarkType("Q27686", null, 2, true, true, null, false), types["Q27686"]);
        Assert.Equal(new LandmarkType("Q900000080", "pub", 1, true, false, true, false), types["Q900000080"]);
        Assert.True(types["Q19860854"].Gone);

        // an override of the rule shows as such
        Assert.Equal(0, await repo.SetLandmarkTypeHidden(Constants.USER_ADMIN, "Q27686", false, token));
        var hotel = (await repo.GetLandmarkTypes(Constants.USER_ADMIN, token)).Single(t => t.Id == "Q27686");
        Assert.Equal((false, true, (bool?)false), (hotel.Hidden, hotel.HiddenByRule, hotel.HiddenOverride));
    }

    [Fact]
    public async Task TheTypeReviewIsAdminOnly()
    {
        await Reset();

        await Record(MA, """[{ "id": "Q900000700", "title": "Hotel", "latitude": 42.05, "longitude": -70.18, "classes": ["Q27686"] }]""");

        var repo = Repo();
        var token = TestContext.Current.CancellationToken;

        Assert.Empty(await repo.GetLandmarkTypes(Constants.USER_JOHNDOE, token));
        Assert.Equal(1, await repo.SetLandmarkTypeHidden(Constants.USER_JOHNDOE, "Q27686", false, token));
        Assert.Equal(2, await repo.SetLandmarkTypeHidden(Constants.USER_ADMIN, "Q999999999", false, token));
    }

    // -------------------------------------------------------------- the worker's repository

    [Fact]
    public async Task TheRepositoryReadsTheBatchAsCells()
    {
        await Reset();

        var cells = await Repo().GetCellsToLookup(Constants.USER_ADMIN, 10_000, 365, TestContext.Current.CancellationToken);
        var (lat, lon) = CellOf(MA);

        Assert.Contains(new LandmarkCell(lat, lon), cells);
    }

    [Fact]
    public async Task TheRepositoryRecordsWhatTheWorkerFound()
    {
        await Reset();

        var repo = Repo();
        var token = TestContext.Current.CancellationToken;
        var (lat, lon) = CellOf(MA);
        var cell = new LandmarkCell(lat, lon);

        Assert.Equal(0, await repo.SetCellResult(Constants.USER_ADMIN, cell,
        [
            new("Q100", "Old State House", 42.358654m, -71.057444m,
                new(new LocalDate(1713, 1, 1), 9), null, ["Q200"]),
            new("Q101", "Gone", 42.3556m, -71.0566m,
                new(new LocalDate(1951, 5, 1), 10), new(new LocalDate(1952, 3, 15), 11), [])
        ], token));

        Assert.Equal(["Q100", "Q101"], await CellLandmarks(MA));
        Assert.DoesNotContain(await repo.GetCellsToLookup(Constants.USER_ADMIN, 10_000, 365, token), c => c == cell);

        var gone = await Single<StoredLandmark>(
            "SELECT title, began, began_precision, ended, ended_precision FROM media.landmark WHERE wikidata_id = 'Q101';");
        Assert.Equal(new StoredLandmark("Gone", new LocalDate(1951, 5, 1), 10, new LocalDate(1952, 3, 15), 11), gone);

        // the class it named is now wanted, then fetched, then its parent is wanted
        Assert.Equal(["Q200"], await repo.GetClassesToFetch(Constants.USER_ADMIN, 50, token));
        Assert.Equal(0, await repo.SetClasses(Constants.USER_ADMIN, [new("Q200", "building", ["Q300"])], token));
        Assert.Equal(["Q300"], await repo.GetClassesToFetch(Constants.USER_ADMIN, 50, token));
        Assert.Equal("building", await Scalar<string>("SELECT label FROM media.landmark_class WHERE wikidata_id = 'Q200';"));
    }

    [Fact]
    public async Task TheRepositoryRecordsAFailure()
    {
        await Reset();

        var (lat, lon) = CellOf(NY);

        Assert.Equal(0, await Repo().SetCellFailure(Constants.USER_ADMIN, new(lat, lon), "boom", TestContext.Current.CancellationToken));
        Assert.Equal("boom", await Scalar<string>(
            "SELECT error FROM media.landmark_cell WHERE cell_latitude = @Lat AND cell_longitude = @Lon;", CellArgs(NY)));
    }

    sealed record StoredLandmark(string Title, LocalDate? Began, short? BeganPrecision, LocalDate? Ended, short? EndedPrecision);

    LandmarkRepository Repo() =>
        new(new FakeLogger<LandmarkRepository>(), _fixture.DataSource.CreateConnection());

    // -------------------------------------------------------------- what a reader sees

    // around the seeded MA location (42.3555, -71.0565), which MEDIA_PLACE_MA is
    // recorded at and MEDIA_PLACE_OVERRIDE is corrected to
    internal static string ReaderLandmarks(int nextYear) => $$"""
        [
          { "id": "Q910000001", "title": "North", "latitude": 42.356, "longitude": -71.0565, "classes": [] },
          { "id": "Q910000002", "title": "East", "latitude": 42.3555, "longitude": -71.056, "classes": [] },
          { "id": "Q910000003", "title": "Too far", "latitude": 42.358, "longitude": -71.0565, "classes": [] },
          { "id": "Q910000004", "title": "A restaurant", "latitude": 42.3556, "longitude": -71.0565, "classes": ["Q11707"] },
          { "id": "Q910000005", "title": "Not built yet", "latitude": 42.3554, "longitude": -71.0565,
            "began": "{{nextYear}}-01-01", "began_precision": 9, "classes": [] },
          { "id": "Q910000006", "title": "Long gone", "latitude": 42.3556, "longitude": -71.0566,
            "ended": "2000-01-01", "ended_precision": 9, "classes": [] }
        ]
        """;

    internal const string UkLandmark = """
        [{ "id": "Q910000010", "title": "London thing", "latitude": 51.5075, "longitude": -0.1278, "classes": [] }]
        """;

    [Fact]
    public async Task AMediaListsWhatStoodNearItNearestFirst()
    {
        await Reset();
        await Record(MA, ReaderLandmarks(DateTime.UtcNow.Year + 1));

        var landmarks = await Repo().GetMediaLandmarks(Constants.USER_ADMIN, Constants.MEDIA_PLACE_MA.Id, TestContext.Current.CancellationToken);

        // too far, hidden by type, not yet built and long gone are all left out
        Assert.Equal(["Q910000002", "Q910000001"], landmarks.Select(l => l.Id));

        var east = landmarks[0];
        Assert.Equal("East", east.Title);
        Assert.Equal(41, east.DistanceMeters, 0);
        Assert.Equal(90, east.BearingDegrees, 0);
        Assert.Equal(0, landmarks[1].BearingDegrees, 0);
    }

    [Fact]
    public async Task AnOverriddenMediaListsWhatIsNearWhereItWasCorrectedTo()
    {
        await Reset();
        await Record(MA, ReaderLandmarks(DateTime.UtcNow.Year + 1));

        var landmarks = await Repo().GetMediaLandmarks(Constants.USER_JOHNDOE, Constants.MEDIA_PLACE_OVERRIDE.Id, TestContext.Current.CancellationToken);

        Assert.Equal(["Q910000002", "Q910000001"], landmarks.Select(l => l.Id));
    }

    [Fact]
    public async Task AMediaTheCallerCannotSeeListsNothing()
    {
        await Reset();
        await Record(UK, UkLandmark);

        var repo = Repo();
        var token = TestContext.Current.CancellationToken;

        Assert.Single(await repo.GetMediaLandmarks(Constants.USER_ADMIN, Constants.MEDIA_PLACE_UK.Id, token));
        Assert.Empty(await repo.GetMediaLandmarks(Constants.USER_JOHNDOE, Constants.MEDIA_PLACE_UK.Id, token));
    }

    [Fact]
    public async Task ATitleIsOnlyGivenForALandmarkListedOnAMediaTheCallerCanSee()
    {
        await Reset();
        await Record(MA, ReaderLandmarks(DateTime.UtcNow.Year + 1));
        await Record(UK, UkLandmark);

        var repo = Repo();
        var token = TestContext.Current.CancellationToken;

        Assert.Equal("North", await repo.GetLandmarkTitle(Constants.USER_JOHNDOE, "Q910000001", token));
        Assert.Equal("London thing", await repo.GetLandmarkTitle(Constants.USER_ADMIN, "Q910000010", token));

        Assert.Null(await repo.GetLandmarkTitle(Constants.USER_JOHNDOE, "Q910000010", token));     // admin-only media
        Assert.Null(await repo.GetLandmarkTitle(Constants.USER_ADMIN, "Q910000003", token));       // too far
        Assert.Null(await repo.GetLandmarkTitle(Constants.USER_ADMIN, "Q910000004", token));       // hidden type
        Assert.Null(await repo.GetLandmarkTitle(Constants.USER_ADMIN, "Q999999999", token));       // unknown
    }

    // -------------------------------------------------------------- helpers

    static bool Is(Cell cell, DbLocationCoordinates location)
    {
        var (lat, lon) = CellOf(location);

        return cell.CellLatitude == lat && cell.CellLongitude == lon;
    }

    static int Position(List<Cell> batch, DbLocationCoordinates location) =>
        batch.FindIndex(c => Is(c, location));

    async Task<List<Cell>> Batch(int limit = 10_000)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        return (await conn.QueryAsync<Cell>(
            "SELECT * FROM media.get_landmark_cells_to_lookup(@user, @limit, '365 days');",
            new { user = Constants.USER_ADMIN, limit })).ToList();
    }

    async Task<int> Record(DbLocationCoordinates location, string landmarks)
    {
        await using var conn = _fixture.DataSource.CreateConnection();
        var (lat, lon) = CellOf(location);

        return await conn.ExecuteScalarAsync<int>(
            "SELECT media.set_landmark_cell_result(@user, @lat, @lon, @landmarks::JSONB);",
            new { user = Constants.USER_ADMIN, lat, lon, landmarks });
    }

    async Task Fail(DbLocationCoordinates location, string error)
    {
        await using var conn = _fixture.DataSource.CreateConnection();
        var (lat, lon) = CellOf(location);

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT media.set_landmark_cell_failure(@user, @lat, @lon, @error);",
            new { user = Constants.USER_ADMIN, lat, lon, error }));
    }

    async Task SetClasses(string classes)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT media.set_landmark_classes(@user, @classes::JSONB);",
            new { user = Constants.USER_ADMIN, classes }));
    }

    async Task<int> SetHidden(string classId, bool? hidden)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        return await conn.ExecuteScalarAsync<int>(
            "SELECT media.set_landmark_class_hidden(@user, @classId, @hidden);",
            new { user = Constants.USER_ADMIN, classId, hidden });
    }

    async Task<List<string>> ClassesToFetch()
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        return (await conn.QueryAsync<string>(
            "SELECT * FROM media.get_landmark_classes_to_fetch(@user, 100);",
            new { user = Constants.USER_ADMIN })).ToList();
    }

    async Task<List<string>> CellLandmarks(DbLocationCoordinates location) =>
        await List<string>(
            "SELECT landmark_id FROM media.landmark_cell_landmark WHERE cell_latitude = @Lat AND cell_longitude = @Lon ORDER BY 1;",
            CellArgs(location));

    async Task<List<string>> Classes(string landmarkId) =>
        await List<string>(
            "SELECT class_id FROM media.landmark_landmark_class WHERE landmark_id = @landmarkId ORDER BY 1;",
            new { landmarkId });

    async Task<bool> Hidden(string classId) =>
        await Scalar<bool>("SELECT hidden FROM media.landmark_class_hidden WHERE class_id = @classId;", new { classId });

    async Task<List<string>> Shown() =>
        await List<string>("SELECT landmark_id FROM media.landmark_shown ORDER BY 1;");

    async Task<T> Scalar<T>(string sql, object? args = null)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        return (await conn.ExecuteScalarAsync<T>(sql, args))!;
    }

    async Task<T> Single<T>(string sql, object? args = null)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        return await conn.QuerySingleAsync<T>(sql, args);
    }

    async Task<List<T>> List<T>(string sql, object? args = null)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        return (await conn.QueryAsync<T>(sql, args)).ToList();
    }

    async Task Setup(string sql, object? args = null)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(sql, args);
    }

    // the service account may not delete most of these - nothing in the app ever
    // should - so the reset runs as the setup account
    Task Reset() => Setup(
        """
        DELETE FROM media.landmark_cell_landmark;
        DELETE FROM media.landmark_landmark_class;
        DELETE FROM media.landmark;
        DELETE FROM media.landmark_class;
        DELETE FROM media.landmark_cell;
        """);
}

[CollectionDefinition(nameof(LandmarkCollection))]
public sealed class LandmarkCollection;
