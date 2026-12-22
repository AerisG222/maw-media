using Dapper;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;

namespace MawMedia.Services.Tests;

public class LocationRepositoryTests
{
    readonly TestFixture _fixture;

    public LocationRepositoryTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    public static TheoryData<Guid, bool> LocationsWithoutMetadataData => new()
    {
        { Guid.CreateVersion7(),  false },
        { Constants.USER_JOHNDOE, false },
        { Constants.USER_ADMIN,   true },
    };

    [Theory]
    [MemberData(nameof(LocationsWithoutMetadataData))]
    public async Task GetLocationsWithoutMetadata(Guid userId, bool isAdmin)
    {
        var repo = GetRepo();

        var result = await repo.GetLocationsWithoutMetadata(userId, TestContext.Current.CancellationToken);

        Assert.NotNull(result);

        if (!isAdmin)
        {
            Assert.Empty(result);

            return;
        }

        // asserted by identity rather than by count: test classes run in parallel and
        // media.set_media_gps_override inserts a location with no lookup_date, so the
        // number of un-geocoded locations is not stable across a run.
        Assert.Contains(result, l => l.Id == Constants.LOCATION_UNK.Id);
        Assert.DoesNotContain(result, l => l.Id == Constants.LOCATION_MA.Id);
        Assert.DoesNotContain(result, l => l.Id == Constants.LOCATION_NY.Id);
    }

    [Fact]
    public async Task SetLocation()
    {
        var newId = Guid.CreateVersion7();
        using var conn = _fixture.DataSource.CreateConnection();
        var repo = GetRepo();

        await conn.ExecuteAsync(
            """
            INSERT INTO media.location (id, latitude, longitude)
            VALUES (@newId, @latitude, @longitude);
            """,
            new
            {
                newId,
                latitude = 1m,
                longitude = 1m
            }
        );

        var result = await repo.SetLocationMetadata(Constants.USER_ADMIN, new(
            newId,
            Instant.FromDateTimeUtc(DateTime.UtcNow),
            "FormattedAddress",
            "AdministrativeAreaLevel1",
            "AdministrativeAreaLevel2",
            "AdministrativeAreaLevel3",
            "Country",
            "Locality",
            "Neighborhood",
            "SubLocalityLevel1",
            "SubLocalityLevel2",
            "PostalCode",
            "PostalCodeSuffix",
            "Premise",
            "Route",
            "StreetNumber",
            "SubPremise",
            [
                new("typeA", "nameA"),
                new("typeB", "nameB"),
            ]
        ), TestContext.Current.CancellationToken);

        Assert.True(result);
    }

    // google can name two places of one type at a location - shibuya crossing and the
    // hachiko statue are both tourist attractions - and media.point_of_interest keeps
    // one per type, so the second is an UPDATE.  maw_media was granted no UPDATE on
    // the table, the whole save rolled back, and the location went back to be looked
    // up (and paid for) again every night.
    [Fact]
    public async Task SetLocationWithTwoPointsOfInterestOfOneType()
    {
        var newId = Guid.CreateVersion7();
        using var conn = _fixture.DataSource.CreateConnection();
        var repo = GetRepo();

        await conn.ExecuteAsync(
            """
            INSERT INTO media.location (id, latitude, longitude)
            VALUES (@newId, @latitude, @longitude);
            """,
            new
            {
                newId,
                latitude = 35.6595m,
                longitude = 139.7005m
            }
        );

        var result = await repo.SetLocationMetadata(Constants.USER_ADMIN, new(
            newId,
            Instant.FromDateTimeUtc(DateTime.UtcNow),
            "FormattedAddress",
            null, null, null, "Country", null, null, null, null, null, null, null, null, null, null,
            [
                new("Tourist Attraction", "Shibuya Crossing"),
                new("Tourist Attraction", "Hachiko Statue"),
            ]
        ), TestContext.Current.CancellationToken);

        Assert.True(result);

        var names = await conn.QueryAsync<string>(
            "SELECT name FROM media.point_of_interest WHERE location_id = @newId;",
            new { newId }
        );

        Assert.Equal("Hachiko Statue", Assert.Single(names));
    }

    LocationRepository GetRepo()
    {
        return new LocationRepository(
            new FakeLogger<LocationRepository>(),
            _fixture.DataSource.CreateConnection()
        );
    }
}
