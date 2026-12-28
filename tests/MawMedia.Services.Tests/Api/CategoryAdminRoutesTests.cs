using System.Net;
using System.Net.Http.Json;
using Dapper;
using MawMedia.Models;
using MawMedia.Routes;

namespace MawMedia.Services.Tests.Api;

// making and changing categories over http.  the rules are in CategoryOwnershipTests
public class CategoryAdminRoutesTests
    : ApiTestBase
{
    readonly TestFixture _fixture;

    public CategoryAdminRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ACategoryCanBeMadeFoundAndChanged()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        using var client = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        using var reader = Client(u.FriendExternalId, ApiScopes.MediaRead);

        Assert.Equal(HttpStatusCode.Forbidden, (await Create(client, u.Tag)).StatusCode);

        await Give(u.Friend, Permissions.CategoryCreate);

        Assert.Equal(HttpStatusCode.Forbidden, (await Create(client, u.Tag, inLibrary: true)).StatusCode);

        var created = await Create(client, u.Tag);
        var id = await created.Content.ReadFromJsonAsync<Guid>(JsonOptions, token);

        using var changed = await Update(client, id, $"{u.Tag} renamed");

        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        var mine = Assert.Single((await reader.GetFromJsonAsync<ManagedCategory[]>("/api/v1/categories/managed", JsonOptions, token))!);

        Assert.Equal((id, $"{u.Tag} renamed", $"{u.Tag}-renamed", (short)2002, true), (mine.Id, mine.Name, mine.Slug, mine.Year, mine.IsDraft));
        Assert.Equal((u.Friend, $"{u.Tag} friend"), (mine.OwnerId!.Value, mine.OwnerName));

        // in the library, which takes category:edit
        Assert.Equal(HttpStatusCode.NotFound, (await Update(client, u.Category, "no")).StatusCode);

        // by itself: hers for her and an admin, draft or not, and the library's for an admin
        using var admin = Client(u.AdminExternalId, ApiScopes.MediaRead);

        await Share(id, u.FriendGroup);

        Assert.DoesNotContain((await admin.GetFromJsonAsync<ManagedCategory[]>("/api/v1/categories/managed", JsonOptions, token))!, c => c.Id == id);
        Assert.Equal((id, false), await One(reader, id));
        Assert.Equal((id, false), await One(admin, id));
        Assert.Equal((u.Category, false), await One(admin, u.Category));
        Assert.Null(await One(reader, u.Category));
    }

    [Fact]
    public async Task ANameIsNeededAndMayNotBeTooLong()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        using var client = Client(u.AdminExternalId, ApiScopes.MediaWrite);

        foreach (var name in (string[])["", " ", new('a', CategoryRoutes.MAX_NAME_LENGTH + 1)])
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Create(client, name)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Update(client, u.Category, name)).StatusCode);
        }
    }

    static async Task<(Guid, bool)?> One(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync(new Uri($"/api/v1/categories/managed/{id}", UriKind.Relative), TestContext.Current.CancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        var category = (await response.Content.ReadFromJsonAsync<ManagedCategory>(JsonOptions, TestContext.Current.CancellationToken))!;

        return (category.Id, category.IsDraft);
    }

    async Task Share(Guid category, Guid group)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(
            "INSERT INTO media.category_group (category_id, group_id, created, created_by) VALUES (@category, @group, NOW(), @by);",
            new { category, group, by = Constants.USER_ADMIN });
    }

    static Task<HttpResponseMessage> Create(HttpClient client, string name, bool inLibrary = false) =>
        client.PostAsJsonAsync("/api/v1/categories", new { name, effectiveDate = "2002-03-04", inLibrary }, JsonOptions, TestContext.Current.CancellationToken);

    static Task<HttpResponseMessage> Update(HttpClient client, Guid id, string name) =>
        client.PutAsJsonAsync($"/api/v1/categories/{id}", new { name, effectiveDate = "2002-03-05" }, JsonOptions, TestContext.Current.CancellationToken);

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
