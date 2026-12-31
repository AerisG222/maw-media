using System.Net;
using System.Net.Http.Json;
using Dapper;
using MawMedia.Models;

namespace MawMedia.Services.Tests.Api;

// docs/content-management.md, section 4.7: somebody shares photos with friends the primary
// admin has never met, who approved nothing.  over http, as four different people, with photos
// already in the database in place of uploads.
//
// the rules each step rests on have tests of their own; this is that they add up to the story.
// not in it yet: Anna removing a comment, and her view only link
public class ContentStoryTests
    : ApiTestBase
{
    // of the photos Anna uploads
    const int HIDDEN = 2;

    static CancellationToken Token => TestContext.Current.CancellationToken;

    readonly TestFixture _fixture;

    public ContentStoryTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AnnaSharesATripWithFriendsNobodyElseKnows()
    {
        var s = await Setup();
        using var admin = Client(s.U.AdminExternalId, ApiScopes.UsersManage);
        using var adminReads = Client(s.U.AdminExternalId, ApiScopes.MediaRead);
        using var anna = Client(s.U.FriendExternalId, ApiScopes.MediaWrite);
        using var annaReads = Client(s.U.FriendExternalId, ApiScopes.MediaRead);
        using var familyReads = Client(s.FamilyExternalId, ApiScopes.MediaRead);
        using var hiker = Client(s.HikerExternalId, ApiScopes.MediaWrite);
        using var hikerReads = Client(s.HikerExternalId, ApiScopes.MediaRead);
        using var hikerComments = Client(s.HikerExternalId, ApiScopes.CommentsWrite);
        using var hikerStats = Client(s.HikerExternalId, ApiScopes.StatsRead);
        using var nobody = Factory.CreateClient();

        // 1. the one thing the primary admin does
        Assert.Equal(HttpStatusCode.Forbidden, await Send(anna, HttpMethod.Post, "categories", new { name = s.U.Tag, effectiveDate = "2027-07-04" }));

        var contributor = (await Get<Role[]>(admin, "access/roles")).Single(r => r.Name == "contributor").Id;

        Assert.Equal(HttpStatusCode.NoContent, await Send(admin, HttpMethod.Put, $"access/users/{s.U.Friend}/roles", new { roles = new[] { contributor } }));

        // 2. a category nobody else sees, but the primary admin
        var trip = await Created(anna, "categories", new { name = $"Presidential Traverse {s.U.Tag}", effectiveDate = "2027-07-04" });

        Assert.Equal(HttpStatusCode.NoContent, await Send(anna, HttpMethod.Post, $"categories/{trip}/media", new { mediaIds = s.Photos }));
        Assert.True((await Get<ManagedCategory>(annaReads, $"categories/managed/{trip}")).IsDraft);
        Assert.Equal(s.Photos.Order(), await MediaIn(annaReads, trip));
        Assert.Equal(s.Photos.Order(), await MediaIn(adminReads, trip));
        Assert.Empty(await MediaIn(familyReads, trip));

        // 3. a group, and links to it.  one is never opened
        var hikers = await Created(anna, "groups", new { name = "hiking friends" });
        var link = await Invite(anna, hikers);
        await Invite(anna, hikers);

        Assert.Equal("hiking friends", (await Answer<InvitationPreview>(await Post(nobody, "invitations/preview", new { token = link }))).GroupName);
        Assert.Equal(HttpStatusCode.NoContent, await Send(hikerReads, HttpMethod.Post, "invitations/accept", new { token = link }));

        var hikerId = Assert.Single(await Get<GroupMember[]>(anna, $"groups/{hikers}/members")).Id;

        Assert.Equal(hikerId, (await Get<UserStatus>(hikerReads, "auth/account-status")).Id);
        Assert.Empty(await Get<Category[]>(hikerReads, "categories"));

        // 4. they see the trip, and nothing of the family's
        var sharedWith = await SharedGroups(anna, trip);

        Assert.Equal(HttpStatusCode.OK, await Send(anna, HttpMethod.Put, $"categories/{trip}/groups", new { groups = sharedWith.Append(hikers) }));
        Assert.Equal([trip], (await Get<Category[]>(hikerReads, "categories")).Select(c => c.Id));
        Assert.Equal(s.Photos.Order(), await MediaIn(hikerReads, trip));
        Assert.NotEmpty(await MediaIn(familyReads, s.U.Category));
        Assert.Empty(await MediaIn(hikerReads, s.U.Category));
        Assert.Empty(await MediaIn(familyReads, trip));
        Assert.Equal(HttpStatusCode.NotFound, await Send(hikerReads, HttpMethod.Get, $"categories/{s.U.Category}"));
        Assert.Equal(HttpStatusCode.NotFound, await Send(hikerReads, HttpMethod.Get, $"media/{s.U.Open.Id}"));
        Assert.All(await Get<Media[]>(hikerReads, "media/random/50"), m => Assert.Contains(m.Id, s.Photos));

        var year = Assert.Single(await Get<YearStat[]>(hikerStats, "stats"));

        Assert.Equal(((short)2027, 1L, (long)s.Photos.Length), (year.Year, year.CategoryCount, year.MediaTypeStats.Sum(t => t.MediaCount)));

        // 5. not the one on the category's tile, which everybody sees
        var teaser = (await Get<Category>(annaReads, $"categories/{trip}")).Teaser.Id;
        var hidden = s.Photos.Where(p => p != teaser).Take(HIDDEN).ToArray();

        Assert.Equal(HttpStatusCode.OK, await Send(anna, HttpMethod.Post, "media/bulk-groups", new { mediaIds = hidden, groups = await AdminGroup(anna, trip) }));
        Assert.Equal(s.Photos.Except(hidden).Order(), await MediaIn(hikerReads, trip));
        Assert.Equal(HttpStatusCode.NotFound, await Send(hikerReads, HttpMethod.Get, $"media/{hidden[0]}"));
        Assert.Equal(s.Photos.Order(), await MediaIn(annaReads, trip));
        Assert.Equal(s.Photos.Order(), await MediaIn(adminReads, trip));

        // 6. a friend can say something, and not pass it on
        Assert.True((await Post(hikerComments, $"media/{teaser}/comments", new { body = "what a view" })).IsSuccessStatusCode);

        using (var annaComments = Client(s.U.FriendExternalId, ApiScopes.CommentsRead))
        {
            Assert.Equal("what a view", Assert.Single(await Get<Comment[]>(annaComments, $"media/{teaser}/comments")).Body);
        }

        foreach (var (method, path, body) in (IEnumerable<(HttpMethod, string, object?)>)
        [
            (HttpMethod.Post, "categories", new { name = "mine", effectiveDate = "2027-07-04" }),
            (HttpMethod.Post, "groups", new { name = "mine" }),
            (HttpMethod.Post, "invitations", new { }),
            (HttpMethod.Post, $"categories/{trip}/media", new { mediaIds = s.Photos }),
            (HttpMethod.Put, $"categories/{trip}/groups", new { groups = new[] { s.U.FriendGroup } }),
            (HttpMethod.Put, $"categories/{trip}", new { name = "mine", effectiveDate = "2027-07-04" }),
            (HttpMethod.Get, $"categories/{trip}/sharing", null),
            (HttpMethod.Post, "media/bulk-groups/clear", new { mediaIds = hidden })
        ])
        {
            Assert.True(await Send(hiker, method, path, body) is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, path);
        }

        // 7. one friend fewer.  they can still sign in, to nothing
        Assert.Equal(HttpStatusCode.NoContent, await Send(annaReads, HttpMethod.Delete, $"groups/{hikers}/members/{hikerId}"));
        Assert.Empty(await Get<Category[]>(hikerReads, "categories"));
        Assert.Empty(await MediaIn(hikerReads, trip));
        Assert.Equal(HttpStatusCode.NotFound, await Send(hikerReads, HttpMethod.Get, $"media/{teaser}"));

        // 8. the family is not hers to share with, so she asks
        sharedWith = await SharedGroups(anna, trip);

        Assert.Equal(HttpStatusCode.BadRequest, await Send(anna, HttpMethod.Put, $"categories/{trip}/groups", new { groups = sharedWith.Append(s.U.FriendGroup) }));
        Assert.Equal(HttpStatusCode.NoContent, await Send(anna, HttpMethod.Put, $"categories/{trip}/share-requests/{s.U.FriendGroup}"));
        Assert.Empty(await MediaIn(familyReads, trip));

        var request = (await Get<ShareRequest[]>(admin, "access/share-requests")).Single(r => r.CategoryId == trip);

        Assert.Equal((s.U.FriendGroup, s.U.Friend), (request.GroupId, request.RequestedBy));
        Assert.Equal(HttpStatusCode.NoContent, await Send(admin, HttpMethod.Put, $"access/share-requests/{trip}/{s.U.FriendGroup}", new { approve = true }));
        Assert.Equal(s.Photos.Except(hidden).Order(), await MediaIn(familyReads, trip));
    }

    sealed record Scene(Universe U, string FamilyExternalId, string HikerExternalId, Guid[] Photos);

    // Friend is Anna, who starts with no role.  her site group is the family's, and Both is
    // somebody else in it.  the hiker has signed in once, and was not let in
    async Task<Scene> Setup()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var s = new Scene(u, $"family-{u.Tag}", $"hiker-{u.Tag}", [.. Enumerable.Range(0, HIDDEN + 2).Select(_ => Guid.CreateVersion7())]);

        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(
            """
            INSERT INTO media.user_group (user_id, group_id, created, created_by) VALUES (@admin, media.get_admin_group_id(), NOW(), @by);

            INSERT INTO media.external_identity (external_id, user_id, created, modified, name, email, email_verified)
            VALUES
                (@familyExternalId, @family, NOW(), NOW(), 'family', @tag || '-both@example.test', TRUE),
                (@hikerExternalId, NULL, NOW(), NOW(), 'hiker', @tag || '-hiker@example.test', TRUE);

            INSERT INTO media.media (id, type_id, created, created_by, modified, modified_by, owner_id)
            SELECT id, @photo, NOW(), @anna, NOW(), @anna, @anna FROM UNNEST(@photos) id;
            INSERT INTO media.file (id, media_id, type_id, scale_id, width, height, bytes, path)
            SELECT uuidv7(), id, @photo, @scale, 320, 240, 1, '/assets/uploads/' || id || '/qvg-fill/photo.avif' FROM UNNEST(@photos) id;
            """,
            new
            {
                by = Constants.USER_ADMIN,
                tag = u.Tag,
                admin = u.Admin,
                anna = u.Friend,
                family = u.Both,
                familyExternalId = s.FamilyExternalId,
                hikerExternalId = s.HikerExternalId,
                photos = s.Photos,
                photo = Constants.TYPE_PHOTO,
                scale = Constants.SCALE_QVG_FILL
            });

        return s;
    }

    static async Task<string> Invite(HttpClient client, Guid group) =>
        (await Answer<InvitationLink>(await Post(client, "invitations", new { groupId = group }))).Token;

    static async Task<Guid[]> SharedGroups(HttpClient client, Guid category) =>
        [.. (await Get<CategorySharing>(client, $"categories/{category}/sharing")).Groups.Where(g => g.IsShared).Select(g => g.Id)];

    static async Task<Guid[]> AdminGroup(HttpClient client, Guid category) =>
        [.. (await Get<CategorySharing>(client, $"categories/{category}/sharing")).Groups.Where(g => g.IsAdmin).Select(g => g.Id)];

    static async Task<IEnumerable<Guid>> MediaIn(HttpClient client, Guid category) =>
        (await Get<Media[]>(client, $"categories/{category}/media")).Select(m => m.Id).Order();

    static async Task<Guid> Created(HttpClient client, string path, object body) => await Answer<Guid>(await Post(client, path, body));

    static async Task<HttpResponseMessage> Post(HttpClient client, string path, object body) =>
        await client.PostAsJsonAsync($"/api/v1/{path}", body, JsonOptions, Token);

    static async Task<T> Answer<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Token))!;
    }

    static async Task<T> Get<T>(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<T>($"/api/v1/{path}", JsonOptions, Token))!;

    static async Task<HttpStatusCode> Send(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, $"/api/v1/{path}")
        {
            Content = body == null ? null : JsonContent.Create(body, options: JsonOptions)
        };

        using var response = await client.SendAsync(request, Token);

        return response.StatusCode;
    }
}
