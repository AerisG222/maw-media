using System.Net;
using System.Net.Http.Json;
using Dapper;
using MawMedia.Models;
using MawMedia.Routes;

namespace MawMedia.Services.Tests.Api;

// an owner sharing a category over http, from making a group to an admin agreeing.  the
// rules are in SharingTests
public class SharingRoutesTests
    : ApiTestBase
{
    readonly TestFixture _fixture;

    public SharingRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AnOwnerMakesAGroupAndSharesWithIt()
    {
        var u = await Setup();
        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        using var reader = Client(u.FriendExternalId, ApiScopes.MediaRead);

        var category = await Post(owner, "categories", new { name = u.Tag, effectiveDate = "2027-07-04" });
        var group = await Post(owner, "groups", new { name = "hiking friends" });

        var both = Assert.Single(await Get<KnownPerson[]>(owner, "groups/people"), p => p.Id == u.Both);
        Assert.Empty(both.GroupIds);

        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Put, $"groups/{group}/members/{u.Both}"));
        Assert.Equal((u.Both, $"{u.Tag}-both@example.test"), (await Get<GroupMember[]>(owner, $"groups/{group}/members")).Select(m => (m.Id, m.Email)).Single());

        Assert.Equal(HttpStatusCode.OK, await Send(owner, HttpMethod.Put, $"categories/{category}/groups", new { groups = new[] { group } }));
        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Put, $"categories/{category}/people/{u.Both}"));

        var sharing = await Get<CategorySharing>(owner, $"categories/{category}/sharing");

        Assert.Equal(new[] { Constants.GROUP_ADMIN, group }.Order(), sharing.Groups.Where(g => g.IsShared).Select(g => g.Id).Order());
        Assert.True(sharing.Groups.Single(g => g.Id == Constants.GROUP_ADMIN).IsAdmin);
        Assert.Equal([u.Both], sharing.People.Select(p => p.Id));

        var mine = Assert.Single(await Get<OwnGroup[]>(reader, "groups/mine"), g => g.Id == group);
        Assert.Equal((u.Friend, 1L, 1L, 0L), (mine.OwnerId!.Value, mine.MemberCount!.Value, mine.CategoryCount!.Value, mine.RestrictedMediaCount!.Value));

        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Delete, $"categories/{category}/people/{u.Both}"));
        Assert.Equal(HttpStatusCode.NoContent, await Send(reader, HttpMethod.Delete, $"groups/{group}/members/{u.Both}"));
        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Put, $"groups/{group}", new { name = "climbers" }));
        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Delete, $"groups/{group}"));
        Assert.Equal(HttpStatusCode.NotFound, await Send(owner, HttpMethod.Delete, $"groups/{group}"));
    }

    [Fact]
    public async Task AnOwnerHidesLocationsAndAMemberIsToldToStartOver()
    {
        var u = await Setup();
        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        using var member = Client(u.AdminExternalId, ApiScopes.MediaRead);
        using var admin = Client(u.AdminExternalId, ApiScopes.MediaWrite);

        var category = await Post(owner, "categories", new { name = u.Tag, effectiveDate = "2027-07-04" });
        Assert.False((await Get<CategorySharing>(owner, $"categories/{category}/sharing")).HideLocations);
        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Put, $"categories/{category}/hide-locations", new { hide = true }));
        Assert.True((await Get<CategorySharing>(owner, $"categories/{category}/sharing")).HideLocations);

        // one of the photos here is a cover
        Assert.Equal(HttpStatusCode.NotFound, await Send(owner, HttpMethod.Put, $"categories/{u.Category}/hide-locations", new { hide = true }));
        Assert.Equal(HttpStatusCode.Conflict, await Send(admin, HttpMethod.Put, $"categories/{u.Category}/hide-locations", new { hide = true }));

        Assert.Null((await Get<UserStatus>(member, "auth/account-status")).AccessChanged);

        var group = await Post(owner, "groups", new { name = "hiking friends" });
        await using (var conn = _fixture.SetupDataSource.CreateConnection())
        {
            await conn.ExecuteAsync("INSERT INTO media.user_group (user_id, group_id, created, created_by) VALUES (@friend, @group, NOW(), @friend);", new { friend = u.Friend, group = u.AdminGroup });
        }
        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Put, $"groups/{group}/members/{u.Admin}"));

        Assert.NotNull((await Get<UserStatus>(member, "auth/account-status")).AccessChanged);
    }

    [Fact]
    public async Task AnAdminGivesACategoryToSomebodyElse()
    {
        var u = await Setup();
        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        using var reader = Client(u.FriendExternalId, ApiScopes.MediaRead);
        using var admin = Client(u.AdminExternalId, ApiScopes.MediaWrite);

        var category = await Post(admin, "categories", new { name = u.Tag, effectiveDate = "2027-07-04", inLibrary = true });
        var path = $"categories/{category}/owner";

        Assert.Equal(HttpStatusCode.Forbidden, await Send(owner, HttpMethod.Put, path, new { ownerId = u.Friend }));

        // only to somebody who could have made it, which those to pick from are
        Assert.Equal(HttpStatusCode.Conflict, await Send(admin, HttpMethod.Put, path, new { ownerId = u.Both }));
        var owners = await Get<SharedPerson[]>(admin, "categories/owners");
        Assert.Contains(owners, p => p.Id == u.Friend);
        Assert.DoesNotContain(owners, p => p.Id == u.Both);
        Assert.Empty(await Get<SharedPerson[]>(owner, "categories/owners"));

        Assert.Equal(HttpStatusCode.NoContent, await Send(admin, HttpMethod.Put, path, new { ownerId = u.Friend }));
        Assert.Equal(u.Friend, (await Get<ManagedCategory>(reader, $"categories/managed/{category}")).OwnerId);

        // and back to the library
        Assert.Equal(HttpStatusCode.NoContent, await Send(admin, HttpMethod.Put, path, new { ownerId = (Guid?)null }));
        Assert.Equal(HttpStatusCode.NotFound, await Send(reader, HttpMethod.Get, $"categories/managed/{category}"));

        // one of the photos here is a cover
        Assert.Equal(HttpStatusCode.Conflict, await Send(admin, HttpMethod.Put, $"categories/{u.Category}/owner", new { ownerId = u.Friend }));
    }

    [Fact]
    public async Task ASiteGroupIsAskedForAndAnAdminDecides()
    {
        var u = await Setup();
        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        using var admin = Client(u.AdminExternalId, ApiScopes.UsersManage);

        var category = await Post(owner, "categories", new { name = u.Tag, effectiveDate = "2027-07-04" });
        var request = $"categories/{category}/share-requests/{u.FriendGroup}";
        var decision = $"access/share-requests/{category}/{u.FriendGroup}";

        Assert.Equal(HttpStatusCode.BadRequest, await Send(owner, HttpMethod.Put, $"categories/{category}/groups", new { groups = new[] { u.FriendGroup } }));
        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Put, request));
        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Delete, request));
        Assert.Equal(HttpStatusCode.NotFound, await Send(admin, HttpMethod.Put, decision, new { approve = true }));
        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Put, request));

        var waiting = Assert.Single(await Get<ShareRequest[]>(admin, "access/share-requests"), r => r.CategoryId == category);

        Assert.Equal((u.FriendGroupName, $"{u.Tag} friend", 2L), (waiting.GroupName, waiting.RequestedByName, waiting.MemberCount));
        Assert.Equal(HttpStatusCode.NoContent, await Send(admin, HttpMethod.Put, decision, new { approve = true }));

        var sharing = await Get<CategorySharing>(owner, $"categories/{category}/sharing");
        Assert.True(sharing.Groups.Single(g => g.Id == u.FriendGroup).IsShared);
    }

    [Fact]
    public async Task SomebodyWithNothingToShareIsTurnedAway()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        using var friend = Client(u.FriendExternalId, ApiScopes.MediaWrite);

        Assert.Equal(HttpStatusCode.Forbidden, await Send(friend, HttpMethod.Post, "groups", new { name = "no" }));
        Assert.Equal(HttpStatusCode.NotFound, await Send(friend, HttpMethod.Get, $"categories/{u.Category}/sharing"));
        Assert.Equal(HttpStatusCode.NotFound, await Send(friend, HttpMethod.Put, $"categories/{u.Category}/people/{u.Both}"));
        Assert.Equal(HttpStatusCode.Forbidden, await Send(friend, HttpMethod.Get, "access/share-requests"));
        Assert.Empty(await Get<KnownPerson[]>(friend, "groups/people"));
    }

    [Fact]
    public async Task AGroupNeedsAName()
    {
        var u = await Setup();
        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);

        foreach (var name in (string[])["", " ", new('a', GroupRoutes.MAX_NAME_LENGTH + 1)])
        {
            Assert.Equal(HttpStatusCode.BadRequest, await Send(owner, HttpMethod.Post, "groups", new { name }));
        }
    }

    async Task<Universe> Setup()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(
            "INSERT INTO media.user_role (user_id, role_id, created, created_by) SELECT @user, id, NOW(), @by FROM media.role WHERE name = 'contributor';",
            new { user = u.Friend, by = Constants.USER_ADMIN });

        return u;
    }

    static async Task<Guid> Post(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync($"/api/v1/{path}", body, JsonOptions, TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<Guid>(JsonOptions, TestContext.Current.CancellationToken);
    }

    static async Task<T> Get<T>(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<T>($"/api/v1/{path}", JsonOptions, TestContext.Current.CancellationToken))!;

    static async Task<HttpStatusCode> Send(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, $"/api/v1/{path}")
        {
            Content = body == null ? null : JsonContent.Create(body, options: JsonOptions)
        };

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        return response.StatusCode;
    }
}
