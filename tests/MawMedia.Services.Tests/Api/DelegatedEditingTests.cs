using System.Net;
using System.Net.Http.Json;
using Dapper;
using MawMedia.Models;

namespace MawMedia.Services.Tests.Api;

// somebody given one permission, through the api: they can do that, and nothing else.
// every rule is proven in WriteAccessTests; this is that the routes ask for the right one.
public class DelegatedEditingTests
    : ApiTestBase
{
    readonly TestFixture _fixture;

    public DelegatedEditingTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    static readonly string[] _gps =
    [
        "PUT media/{media}/gps", "DELETE media/{media}/gps", "POST media/bulk-gps-override", "POST media/bulk-gps-override/clear",
        "GET stats/gps-overrides"
    ];

    static readonly string[] _teaser = ["PUT categories/{category}/teaser"];

    static readonly string[] _share =
    [
        "GET groups", "GET categories/{category}/groups", "GET categories/{category}/restrictions", "GET media/{media}/groups",
        "GET media/restricted", "PUT media/{media}/groups", "DELETE media/{media}/groups"
    ];

    static readonly string[] _place = ["GET landmarks/types", "DELETE places/{place}/cover"];

    static readonly string[] _admin = ["GET stats/admin"];

    [Theory]
    [InlineData(null)]
    [InlineData(Permissions.GpsEdit)]
    [InlineData(Permissions.CategoryEdit)]
    [InlineData(Permissions.CategoryShare)]
    [InlineData(Permissions.PlaceEdit)]
    public async Task OnePermissionOpensItsOwnRoutesAndNoOthers(string? permission)
    {
        var u = await RestrictionUniverse.Create(_fixture);

        if (permission != null)
        {
            await Give(u.Friend, permission);
        }

        var expected = permission switch
        {
            Permissions.GpsEdit => _gps,
            Permissions.CategoryEdit => _teaser,
            Permissions.CategoryShare => _share,
            Permissions.PlaceEdit => _place,
            _ => []
        };

        var allowed = new List<string>();

        foreach (var route in (string[])[.. _gps, .. _teaser, .. _share, .. _place, .. _admin])
        {
            var status = await Send(u, route);

            if (status is HttpStatusCode.OK or HttpStatusCode.NoContent)
            {
                allowed.Add(route);
            }
            else
            {
                Assert.True(status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, $"{route} answered {status}");
            }
        }

        // the place is one with no photos they can see, so it cannot be read back once changed
        Assert.Equal(expected.Except(["DELETE places/{place}/cover"]), allowed);
        Assert.Equal(permission == Permissions.PlaceEdit, await CoverIsGone(u));
    }

    async Task<HttpStatusCode> Send(Universe u, string route)
    {
        var parts = route.Split(' ');
        var path = parts[1]
            .Replace("{media}", u.Spare.Id.ToString(), StringComparison.Ordinal)
            .Replace("{category}", u.Category.ToString(), StringComparison.Ordinal)
            .Replace("{place}", u.Place.ToString(), StringComparison.Ordinal);

        var scope = path.Split('/')[0] switch
        {
            "stats" => ApiScopes.StatsRead,
            "landmarks" or "places" => ApiScopes.LocationWrite,
            _ => ApiScopes.MediaWrite
        };

        object? body = route switch
        {
            "PUT media/{media}/gps" => new { latitude = -62.5, longitude = -32.5 },
            "POST media/bulk-gps-override" => new { mediaIds = new[] { u.Spare.Id }, gpsCoordinate = new { latitude = -62.5, longitude = -32.5 } },
            "POST media/bulk-gps-override/clear" => new { mediaIds = new[] { u.Spare.Id } },
            "PUT categories/{category}/teaser" => new { mediaId = u.Covered.Id },
            "PUT media/{media}/groups" => new { groups = new[] { u.FriendGroup } },
            _ => null
        };

        using var client = Client(u.FriendExternalId, scope);
        using var request = new HttpRequestMessage(new HttpMethod(parts[0]), $"/api/v1/{path}")
        {
            Content = body == null ? null : JsonContent.Create(body, options: JsonOptions)
        };

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        return response.StatusCode;
    }

    async Task<bool> CoverIsGone(Universe u)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        return await conn.ExecuteScalarAsync<bool>("SELECT cover_media_id IS NULL FROM media.place WHERE id = @id;", new { id = u.Place });
    }

    async Task Give(Guid user, string permission)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(
            """
            INSERT INTO media.role (id, name, description, created, created_by) VALUES (@role, 'test ' || @role, 'test', NOW(), @by);
            INSERT INTO media.role_permission (role_id, permission_code, created, created_by) VALUES (@role, @permission, NOW(), @by);
            INSERT INTO media.user_role (user_id, role_id, created, created_by) VALUES (@user, @role, NOW(), @by);
            """,
            new { role = Guid.CreateVersion7(), by = Constants.USER_ADMIN, user, permission });
    }
}
