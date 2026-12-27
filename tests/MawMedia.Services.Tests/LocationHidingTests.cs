using System.Text.Json;
using Dapper;
using MawMedia.Services.Abstractions;
using Npgsql;

namespace MawMedia.Services.Tests;

// categories that hide where their photos were taken, and which photos may be the cover of a
// place: docs/content-management.md, section 4.6.
//
// on the seeded Travel, which John Doe sees and has photos in New York and Boston, in
// transactions that are rolled back.
public class LocationHidingTests
{
    static readonly Guid _john = Constants.USER_JOHNDOE;
    static readonly Guid _admin = Constants.USER_ADMIN;
    static readonly Guid _category = Constants.CATEGORY_TRAVEL.Id;
    static readonly Guid _photo = Constants.MEDIA_PLACE_MA.Id;

    const string PLACE = "(SELECT l.place_id FROM media.location l WHERE l.id = @boston)";

    // everything that gives a location away, as whether it does so for one photo
    static readonly Dictionary<string, string> _readers = new()
    {
        ["coordinates"] = "SELECT EXISTS (SELECT 1 FROM media.get_media_gps(@user, @photo))",
        ["coordinates of the category"] = "SELECT EXISTS (SELECT 1 FROM media.get_media_gps(@user, NULL, @category))",
        ["places"] = "SELECT EXISTS (SELECT 1 FROM media.get_places(@user, _place_id => " + PLACE + "))",
        ["photos of a place"] = "SELECT EXISTS (SELECT 1 FROM media.get_place_media(@user, " + PLACE + ", 0, 1000) WHERE media_id = @photo)",
        ["categories of a place"] = "SELECT EXISTS (SELECT 1 FROM media.get_place_categories(@user, " + PLACE + ", 0, 1000) WHERE id = @category)",
        ["landmarks"] = "SELECT EXISTS (SELECT 1 FROM media.get_media_landmarks(@user, @photo))",
        ["name of a landmark"] = "SELECT media.get_landmark_title(@user, 'Q990000000001') IS NOT NULL",
        ["metadata"] = "SELECT metadata::TEXT ~ '42.3555|Boston' FROM media.get_metadata(@user, @photo)",
        ["search by city"] = "SELECT EXISTS (SELECT 1 FROM media.search_categories(@user, 'boston') WHERE id = @category)",
        ["search by city and name"] = "SELECT EXISTS (SELECT 1 FROM media.search_categories(@user, 'travel boston') WHERE id = @category)"
    };

    readonly TestFixture _fixture;

    public LocationHidingTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task HidesThemEverywhereFromThoseItIsSharedWith() => await Run(async conn =>
    {
        var all = _readers.Keys.ToList();

        Assert.Equal(all, await Tells(conn, _john));

        Assert.Equal(AccessOutcome.Applied, await Hide(conn, _admin, true));
        Assert.Equal([], await Tells(conn, _john));
        Assert.Equal(all, await Tells(conn, _admin));

        Assert.Equal(AccessOutcome.Applied, await Hide(conn, _admin, false));
        Assert.Equal(all, await Tells(conn, _john));
    });

    [Fact]
    public async Task NotFromItsOwner() => await Run(async conn =>
    {
        await Setup(conn, "UPDATE media.category SET owner_id = @john, hide_locations = TRUE WHERE id = @category;");

        Assert.Equal(_readers.Keys, await Tells(conn, _john));
    });

    // the rest of it stays: the photos, what the camera wrote, and finding it by name
    [Fact]
    public async Task HidesNothingElse() => await Run(async conn =>
    {
        await Hide(conn, _admin, true);

        Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.user_media WHERE user_id = @_john AND media_id = @_photo);", new { _john, _photo }));
        Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.search_categories(@_john, 'travel') WHERE id = @_category);", new { _john, _category }));

        var metadata = JsonSerializer.Deserialize<JsonElement>((await conn.ExecuteScalarAsync<string>("SELECT metadata FROM media.get_metadata(@_john, @_photo);", new { _john, _photo }))!);

        Assert.Equal(["Composite", "EXIF", "MakerNotes", "QuickTime"], metadata.EnumerateObject().Select(b => b.Name).Order());
        Assert.Equal(["Make"], metadata.GetProperty("EXIF").EnumerateObject().Select(f => f.Name));
        Assert.Equal(["ShutterSpeed"], metadata.GetProperty("Composite").EnumerateObject().Select(f => f.Name));
    });

    // each category answers for those it is shared with
    [Fact]
    public async Task APhotoAlsoInACategoryThatShowsThemIsLocated() => await Run(async conn =>
    {
        await Hide(conn, _admin, true);
        await Setup(
            conn,
            """
            INSERT INTO media.category (id, name, slug, effective_date, created, created_by, modified, modified_by)
            VALUES (@other, 'Hiding Other', 'hiding-other', '1903-01-01', NOW(), @admin, NOW(), @admin);
            INSERT INTO media.category_group (category_id, group_id, created, created_by) VALUES (@other, @friends, NOW(), @admin);
            INSERT INTO media.category_media (category_id, media_id, slug, is_teaser, created, created_by, modified, modified_by)
            VALUES (@other, @photo, 'photo', FALSE, NOW(), @admin, NOW(), @admin);
            """);

        Assert.Contains("coordinates", await Tells(conn, _john));
        Assert.Contains("metadata", await Tells(conn, _john));
        Assert.DoesNotContain("search by city", await Tells(conn, _john));
    });

    // it would look as if it had none, and be given one
    [Fact]
    public async Task SomebodyWhoEditsLocationsCannotChangeOnesHiddenFromThem() => await Run(async conn =>
    {
        await Setup(
            conn,
            """
            INSERT INTO media.role (id, name, description, created, created_by) VALUES (@other, 'hiding ' || @other, 'test', NOW(), @admin);
            INSERT INTO media.role_permission (role_id, permission_code, created, created_by) VALUES (@other, 'gps:edit', NOW(), @admin);
            INSERT INTO media.user_role (user_id, role_id, created, created_by) VALUES (@john, @other, NOW(), @admin);
            """);

        Task<int> Changeable() => conn.ExecuteScalarAsync<int>("SELECT CARDINALITY(media.get_changeable_media(@_john, ARRAY[@_photo], 'gps:edit'));", new { _john, _photo });

        Assert.Equal(1, await Changeable());
        await Hide(conn, _admin, true);
        Assert.Equal(0, await Changeable());
    });

    [Fact]
    public async Task ThoseItIsSharedWithCannotSayWhetherItDoes() => await Run(async conn =>
        Assert.Equal(AccessOutcome.NotFound, await Hide(conn, _john, true)));

    [Fact]
    public async Task SayingSoIsRecordedAndReachesThoseWhoSync() => await Run(async conn =>
    {
        const string modified = "SELECT modified = NOW() FROM media.category WHERE id = @_category;";

        Assert.Equal(AccessOutcome.Applied, await Hide(conn, _admin, false));
        Assert.False(await conn.ExecuteScalarAsync<bool>(modified, new { _category }));

        await Hide(conn, _admin, true);
        await Hide(conn, _admin, true);

        Assert.True(await conn.ExecuteScalarAsync<bool>(modified, new { _category }));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(1) FROM media.audit_event WHERE subject_id = @_category AND action = 'category.hide_locations' AND detail = '{\"hide\": true}';", new { _category }));
    });

    // ------------------------------------------------------------------ covers

    [Fact]
    public async Task ACoverComesFromTheLibrary() => await Run(async conn =>
    {
        Assert.Equal((false, 0), await Cover(conn));

        await Setup(conn, "UPDATE media.media SET owner_id = @john WHERE id = @photo;");
        Assert.Equal((true, 4), await Cover(conn));
    });

    [Fact]
    public async Task ACoverIsNotFromACategoryThatHidesLocations() => await Run(async conn =>
    {
        await Hide(conn, _admin, true);
        Assert.Equal((true, 4), await Cover(conn));
    });

    [Fact]
    public async Task ACategoryWithACoverCannotHideThem() => await Run(async conn =>
    {
        Assert.Equal((false, 0), await Cover(conn));
        Assert.Equal(AccessOutcome.InUse, await Hide(conn, _admin, true));
        Assert.Equal(_readers.Keys, await Tells(conn, _john));
        Assert.Equal(AccessOutcome.Applied, await Hide(conn, _admin, false));
    });

    // ------------------------------------------------------------------ helpers

    static async Task<List<string>> Tells(NpgsqlConnection conn, Guid user)
    {
        List<string> tells = [];

        foreach (var (name, sql) in _readers)
        {
            if (await conn.ExecuteScalarAsync<bool>(sql, Params(user)))
            {
                tells.Add(name);
            }
        }

        return tells;
    }

    static Task<AccessOutcome> Hide(NpgsqlConnection conn, Guid user, bool hide) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.set_category_hide_locations(@user, @_category, @hide);", new { user, _category, hide });

    // what is said before publishing the file, and after
    static async Task<(bool, int)> Cover(NpgsqlConnection conn)
    {
        var (file, isRestricted) = await conn.QuerySingleAsync<(Guid, bool)>(
            "SELECT file_id, is_restricted FROM media.get_place_cover_candidate(@_admin, @_photo, 'qvg-fill');", new { _admin, _photo });

        return (isRestricted, await conn.ExecuteScalarAsync<int>(
            "SELECT media.set_place_cover(@user, " + PLACE + ", @photo, @file);",
            new { user = _admin, boston = Constants.LOCATION_MA.Id, photo = _photo, file }));
    }

    static object Params(Guid user) => new
    {
        user,
        category = _category,
        photo = _photo,
        boston = Constants.LOCATION_MA.Id,
        john = _john,
        admin = _admin,
        friends = Constants.GROUP_FRIEND,
        other = Guid.CreateVersion7()
    };

    // what only the owner of the database may do
    static async Task Setup(NpgsqlConnection conn, string sql)
    {
        await conn.ExecuteAsync("RESET ROLE;");
        await conn.ExecuteAsync(sql, Params(_admin));
        await conn.ExecuteAsync("SET LOCAL ROLE svc_maw_media;");
    }

    async Task Run(Func<NpgsqlConnection, Task> run)
    {
        var token = TestContext.Current.CancellationToken;

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);
        await using var tran = await conn.BeginTransactionAsync(token);

        // a landmark beside it, and the kinds of block a location has been seen in
        await Setup(
            conn,
            """
            INSERT INTO media.landmark_cell (cell_latitude, cell_longitude, attempts)
            SELECT ROUND(latitude, 3), ROUND(longitude, 3), 1 FROM media.location WHERE id = @boston
            ON CONFLICT DO NOTHING;
            INSERT INTO media.landmark (wikidata_id, title, latitude, longitude, updated)
            SELECT 'Q990000000001', 'Hiding Test', latitude, longitude, NOW() FROM media.location WHERE id = @boston;
            INSERT INTO media.landmark_cell_landmark (cell_latitude, cell_longitude, landmark_id)
            SELECT ROUND(latitude, 3), ROUND(longitude, 3), 'Q990000000001' FROM media.location WHERE id = @boston;

            UPDATE media.media SET metadata = '{
                "SourceFile": "/boston/photo.jpg",
                "EXIF": {"Make": "Test", "GPSLatitude": {"num": 42.3555}},
                "Composite": {"ShutterSpeed": "1/100", "GPSPosition": "42.3555 -71.0565"},
                "MakerNotes": {"TimeZoneCity": "Boston"},
                "QuickTime": {"GPSCoordinates": "42.3555", "LocationInformation": "Boston"},
                "IPTC": {"City": "Boston", "Caption-Abstract": "Boston at night"}
            }' WHERE id = @photo;
            """);

        await run(conn);
    }
}
