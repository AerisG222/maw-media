using System.Net;
using System.Net.Http.Json;
using Dapper;
using MawMedia;
using MawMedia.Models;

namespace MawMedia.Services.Tests.Api;

// the http contract over managing users: who gets in at all, and how refusals answer.
// the rules themselves are AccessTests'
public class AccessRoutesTests
    : ApiTestBase
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    readonly TestFixture _fixture;

    public AccessRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("users")]
    [InlineData("pending")]
    [InlineData("groups")]
    [InlineData("roles")]
    [InlineData("permissions")]
    [InlineData("audit")]
    public async Task ReadingTakesTheScopeAndThePermission(string path)
    {
        var u = await RestrictionUniverse.Create(_fixture);

        using var admin = Client(u.AdminExternalId, ApiScopes.UsersManage);
        using var wrongScope = Client(u.AdminExternalId, ApiScopes.MediaWrite);
        using var friend = Client(u.FriendExternalId, ApiScopes.UsersManage);

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(Access(path), Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrongScope.GetAsync(Access(path), Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await friend.GetAsync(Access(path), Token)).StatusCode);
    }

    // their state is cached, and is in the cache by the time they are disabled
    [Fact]
    public async Task DisablingSomebodyCountsFromTheirNextRequest()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        using var admin = Client(u.AdminExternalId, ApiScopes.UsersManage);
        using var friend = Client(u.FriendExternalId, ApiScopes.MediaRead);

        Assert.Equal("active", await Status(friend));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(Access($"users/{u.Friend}/disable"), null, Token)).StatusCode);
        Assert.Equal("inactive", await Status(friend));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync(Access($"users/{u.Friend}/enable"), null, Token)).StatusCode);
        Assert.Equal("active", await Status(friend));
    }

    [Fact]
    public async Task SomebodyWaitingGetsInOnceApproved()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var externalId = $"google-oauth2|{Guid.CreateVersion7():N}";

        await using (var conn = _fixture.SetupDataSource.CreateConnection())
        {
            await conn.ExecuteAsync(
                "INSERT INTO media.external_identity (external_id, created, modified, name, email) VALUES (@externalId, NOW(), NOW(), 'New', @email);",
                new { externalId, email = $"{externalId[14..]}@example.test" });
        }

        using var admin = Client(u.AdminExternalId, ApiScopes.UsersManage);
        using var them = Client(externalId, ApiScopes.MediaRead);

        Assert.Equal("inactive", await Status(them));

        var response = await admin.PostAsJsonAsync(Access("pending/approve"), new { externalId, groups = new[] { u.FriendGroup } }, JsonOptions, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var id = await response.Content.ReadFromJsonAsync<Guid>(JsonOptions, Token);
        var users = await admin.GetFromJsonAsync<AccessUser[]>(Access("users"), JsonOptions, Token);

        Assert.Equal([u.FriendGroup], Assert.Single(users!, x => x.Id == id).GroupIds);
        Assert.Equal("active", await Status(them));
    }

    [Fact]
    public async Task ARefusalSaysWhy()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        using var admin = Client(u.AdminExternalId, ApiScopes.UsersManage);

        await Check(await admin.PostAsync(Access($"users/{u.Admin}/disable"), null, Token), HttpStatusCode.Forbidden, "your own access");
        await Check(await admin.PostAsync(Access($"users/{Guid.CreateVersion7()}/disable"), null, Token), HttpStatusCode.NotFound, "no longer exists");
        await Check(await admin.DeleteAsync(Access($"groups/{u.FriendGroup}"), Token), HttpStatusCode.Conflict, "still in use");
        await Check(await admin.PostAsJsonAsync(Access("groups"), new { name = " " }, JsonOptions, Token), HttpStatusCode.BadRequest, "name is needed");
        await Check(await admin.PostAsJsonAsync(Access("groups"), new { name = u.FriendGroupName }, JsonOptions, Token), HttpStatusCode.Conflict, "already taken");
        // which must not be read as "no groups"
        await Check(await admin.PutAsJsonAsync(Access($"users/{u.Friend}/groups"), new { }, JsonOptions, Token), HttpStatusCode.BadRequest, "are needed");
        await Check(await admin.PutAsJsonAsync(Access($"users/{u.Friend}/roles"), new { }, JsonOptions, Token), HttpStatusCode.BadRequest, "are needed");
        await Check(await admin.GetAsync(Access("audit?o=-1"), Token), HttpStatusCode.BadRequest, "negative");
    }

    static async Task Check(HttpResponseMessage response, HttpStatusCode status, string says)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Contains(says, await response.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }

    static async Task<string> Status(HttpClient client) =>
        (await client.GetFromJsonAsync<UserStatus>("/api/v1/auth/account-status", JsonOptions, Token))!.Status;

    static Uri Access(string path) => new($"/api/v1/access/{path}", UriKind.Relative);
}
