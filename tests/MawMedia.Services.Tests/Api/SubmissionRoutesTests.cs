using System.Net;
using System.Net.Http.Json;
using Dapper;
using MawMedia.Models;
using MawMedia.Routes;

namespace MawMedia.Services.Tests.Api;

// a guest adding photos to somebody's category over http.  the rules are in SubmissionTests
public class SubmissionRoutesTests
    : ApiTestBase
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    readonly TestFixture _fixture;

    public SubmissionRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AGuestAddsPhotosAndTheOwnerDecides()
    {
        var s = await Setup();
        using var owner = Client(s.U.FriendExternalId, ApiScopes.MediaWrite);
        using var guest = Client(s.GuestExternalId, ApiScopes.MediaWrite);
        using var ownerReads = Client(s.U.FriendExternalId, ApiScopes.MediaRead);
        using var guestReads = Client(s.GuestExternalId, ApiScopes.MediaRead);
        var category = $"categories/{s.Category}";

        Assert.False((await Get<CategorySubmissions>(guestReads, $"{category}/submissions")).CanAdd);
        Assert.Equal(HttpStatusCode.Forbidden, await Send(guest, HttpMethod.Post, $"{category}/media", new { mediaIds = s.Photos }));

        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Put, $"{category}/groups/{s.Group}/can-contribute", new { canContribute = true }));
        Assert.True((await Get<CategorySharing>(owner, $"{category}/sharing")).Groups.Single(g => g.Id == s.Group).CanContribute);
        Assert.Equal(3, (await Get<UnfiledMedia[]>(guestReads, "submissions/unfiled")).Length);
        Assert.Equal(HttpStatusCode.NoContent, await Send(guest, HttpMethod.Post, $"{category}/media", new { mediaIds = s.Photos }));
        Assert.Empty(await Get<UnfiledMedia[]>(guestReads, "submissions/unfiled"));

        var mine = await Get<CategorySubmissions>(guestReads, $"{category}/submissions");
        var theirs = await Get<Submission[]>(ownerReads, "submissions");

        Assert.Equal((true, true, false), (mine.CanAdd, mine.NeedsApproval, mine.CanDecide));
        Assert.Equal(3, mine.Submissions.Count);
        Assert.All(theirs, x => Assert.Equal((true, false, s.U.Outsider, s.U.Friend), (x.CanDecide, x.IsYours, x.SubmittedBy, x.CategoryOwnerId!.Value)));
        Assert.Equal(s.Photos.Order(), theirs.Select(x => x.Media.Id).Order());
        Assert.EndsWith(".avif", theirs[0].Media.Files.Single().Path, StringComparison.Ordinal);

        // the page of one photo works for it as well
        Assert.Equal(s.Category, (await Get<Media>(ownerReads, $"media/{s.Photos[0]}")).CategoryId);

        // two people deciding at once: one of them is too late
        var decisions = await Task.WhenAll(
            Send(owner, HttpMethod.Post, $"{category}/submissions/approve", new { mediaIds = new[] { s.Photos[0] } }),
            Send(owner, HttpMethod.Post, $"{category}/submissions/approve", new { mediaIds = new[] { s.Photos[0] } }));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], decisions.Order());

        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Post, $"{category}/submissions/decline", new { mediaIds = new[] { s.Photos[1] }, reason = "blurred" }));
        Assert.Equal(HttpStatusCode.Conflict, await Send(guest, HttpMethod.Post, $"{category}/media", new { mediaIds = new[] { s.Photos[1] } }));

        var left = (await Get<Submission[]>(guestReads, "submissions")).ToDictionary(x => x.Media.Id);

        Assert.Equal(2, left.Count);
        Assert.Equal("blurred", left[s.Photos[1]].Reason);
        Assert.Null(left[s.Photos[2]].DeclinedAt);

        Assert.Equal([s.Photos[0]], (await Get<Media[]>(guestReads, $"{category}/media")).Select(m => m.Id));
        Assert.Equal(HttpStatusCode.NoContent, await Send(guest, HttpMethod.Post, $"{category}/media/remove", new { mediaIds = new[] { s.Photos[0], s.Photos[2] } }));
        Assert.Empty(await Get<Media[]>(ownerReads, $"{category}/media"));
    }

    [Fact]
    public async Task ChangesNeedTheWriteScopeAndSomethingToChange()
    {
        var s = await Setup();
        using var owner = Client(s.U.FriendExternalId, ApiScopes.MediaWrite);
        using var reader = Client(s.U.FriendExternalId, ApiScopes.MediaRead);
        // signed in, and not let in yet
        using var stranger = Client(s.PendingExternalId, ApiScopes.MediaWrite);

        foreach (var path in (string[])["media", "media/remove", "media/move", "submissions/approve", "submissions/decline"])
        {
            var full = $"categories/{s.Category}/{path}";

            Assert.Equal(HttpStatusCode.Forbidden, await Send(reader, HttpMethod.Post, full, new { mediaIds = s.Photos }));
            Assert.Equal(HttpStatusCode.NotFound, await Send(stranger, HttpMethod.Post, full, new { mediaIds = s.Photos }));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(owner, HttpMethod.Post, full, new { }));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(owner, HttpMethod.Post, full, new { mediaIds = new Guid[SubmissionRoutes.MAX_MEDIA + 1] }));
            Assert.Equal(HttpStatusCode.NotFound, await Send(owner, HttpMethod.Post, full, new { mediaIds = s.Photos }));
        }

        Assert.Equal(HttpStatusCode.BadRequest, await Send(owner, HttpMethod.Post, $"categories/{s.Category}/submissions/decline", new { mediaIds = s.Photos, reason = new string('a', SubmissionRoutes.MAX_REASON_LENGTH + 1) }));
        Assert.Equal(HttpStatusCode.BadRequest, await Send(owner, HttpMethod.Put, $"categories/{s.Category}/groups/{s.U.FriendGroup}/can-contribute", new { canContribute = true }));
        Assert.Equal(HttpStatusCode.NotFound, await Send(reader, HttpMethod.Get, $"categories/{Guid.CreateVersion7()}/submissions"));
    }

    [Fact]
    public async Task AnOwnerMovesTheirPhotosToAnotherCategory()
    {
        var s = await Setup();
        using var owner = Client(s.U.FriendExternalId, ApiScopes.MediaWrite);
        using var reads = Client(s.U.FriendExternalId, ApiScopes.MediaRead);
        var second = Guid.CreateVersion7();

        await using (var conn = _fixture.SetupDataSource.CreateConnection())
        {
            await conn.ExecuteAsync(
                "SELECT media.create_category(@friend, @second, @tag || ' second', '2027-07-04'); UPDATE media.media SET owner_id = @friend WHERE id = ANY(@photos);",
                new { friend = s.U.Friend, second, tag = s.U.Tag, photos = s.Photos });
        }

        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Post, $"categories/{s.Category}/media", new { mediaIds = s.Photos }));

        var move = $"categories/{s.Category}/media/move";

        Assert.Equal(HttpStatusCode.BadRequest, await Send(owner, HttpMethod.Post, move, new { mediaIds = s.Photos, categoryId = s.Category }));
        Assert.Equal(HttpStatusCode.NotFound, await Send(owner, HttpMethod.Post, move, new { mediaIds = s.Photos, categoryId = Guid.CreateVersion7() }));

        // only for the group the first one is shared with
        Assert.Equal(HttpStatusCode.NoContent, await Send(owner, HttpMethod.Post, move, new { mediaIds = new[] { s.Photos[0] }, categoryId = second }));

        await using (var conn = _fixture.SetupDataSource.CreateConnection())
        {
            await conn.ExecuteAsync("INSERT INTO media.media_group (media_id, group_id, created, created_by) VALUES (@photo, @group, NOW(), @friend);", new { photo = s.Photos[1], group = s.Group, friend = s.U.Friend });
        }

        Assert.Equal(HttpStatusCode.Conflict, await Send(owner, HttpMethod.Post, move, new { mediaIds = new[] { s.Photos[1] }, categoryId = second }));
        Assert.Equal([s.Photos[0]], (await Get<Media[]>(reads, $"categories/{second}/media")).Select(m => m.Id));
    }

    sealed record Scene(Universe U, string GuestExternalId, string PendingExternalId, Guid Category, Guid Group, Guid[] Photos);

    // Friend has shared a category with a group that Outsider, the guest, is in.  the guest has
    // three photos that are in no category
    async Task<Scene> Setup()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var s = new Scene(u, $"guest-{u.Tag}", $"pending-{u.Tag}", Guid.CreateVersion7(), Guid.CreateVersion7(), [Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7()]);

        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(
            """
            INSERT INTO media.user_role (user_id, role_id, created, created_by) SELECT @friend, id, NOW(), @by FROM media.role WHERE name = 'contributor';
            INSERT INTO media.external_identity (external_id, user_id, created, modified, name, email, email_verified)
            VALUES
                (@guestExternalId, @guest, NOW(), NOW(), 'guest', @tag || '-outsider@example.test', TRUE),
                (@pendingExternalId, NULL, NOW(), NOW(), 'pending', @tag || '-pending@example.test', TRUE);

            SELECT media.create_category(@friend, @category, @tag, '2027-07-04');
            SELECT media.create_own_group(@friend, @group, 'hiking friends');
            INSERT INTO media.user_group (user_id, group_id, created, created_by) VALUES (@guest, @group, NOW(), @friend);
            SELECT media.set_category_groups(@friend, @category, ARRAY[@group]);

            INSERT INTO media.media (id, type_id, created, created_by, modified, modified_by, owner_id)
            SELECT id, @photo, NOW(), @guest, NOW(), @guest, @guest FROM UNNEST(@photos) id;
            INSERT INTO media.file (id, media_id, type_id, scale_id, width, height, bytes, path)
            SELECT uuidv7(), id, @photo, @scale, 320, 240, 1, '/assets/uploads/' || id || '/qvg-fill/photo.avif' FROM UNNEST(@photos) id;
            """,
            new
            {
                by = Constants.USER_ADMIN,
                tag = u.Tag,
                friend = u.Friend,
                guest = u.Outsider,
                guestExternalId = s.GuestExternalId,
                pendingExternalId = s.PendingExternalId,
                category = s.Category,
                group = s.Group,
                photos = s.Photos,
                photo = Constants.TYPE_PHOTO,
                scale = Constants.SCALE_QVG_FILL
            });

        return s;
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
