using System.Net;
using System.Net.Http.Json;
using Dapper;
using MawMedia.Models;

namespace MawMedia.Services.Tests.Api;

// inviting somebody over http, from the link to what they then see.  the rules are in
// InvitationTests
public class InvitationRoutesTests
    : ApiTestBase
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    readonly TestFixture _fixture;

    public InvitationRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AFriendIsLetInWithNoAdminInvolved()
    {
        var u = await Setup();
        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        using var admin = Client(u.AdminExternalId, ApiScopes.UsersManage);
        using var nobody = Factory.CreateClient();
        using var them = Client(await Stranger(), ApiScopes.MediaRead);

        // so that their state is in the cache as it was
        Assert.Equal("inactive", (await Get<UserStatus>(them, "auth/account-status")).Status);

        var category = await Created(owner, "categories", new { name = u.Tag, effectiveDate = "2027-07-04" });
        var group = await Created(owner, "groups", new { name = "hiking friends" });
        var link = await Answer<InvitationLink>(await Post(owner, "invitations", new { groupId = group }));
        var body = new { token = link.Token };

        Assert.InRange(link.Expires.ToDateTimeOffset(), DateTimeOffset.UtcNow.AddDays(6.9), DateTimeOffset.UtcNow.AddDays(7.1));

        // before signing in, and before there is anything to see
        Assert.Equal(new InvitationPreview($"{u.Tag} friend", "hiking friends", false, false), await Answer<InvitationPreview>(await Post(nobody, "invitations/preview", body)));

        using (var shared = await owner.PutAsJsonAsync($"/api/v1/categories/{category}/groups", new { groups = new[] { group } }, JsonOptions, Token))
        {
            Assert.Equal(HttpStatusCode.OK, shared.StatusCode);
        }

        Assert.True((await Answer<InvitationPreview>(await Post(nobody, "invitations/preview", body))).HasPhotos);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(nobody, "invitations/accept", body)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(them, "invitations/accept", body)).StatusCode);
        Assert.Equal("active", (await Get<UserStatus>(them, "auth/account-status")).Status);
        Assert.Equal(HttpStatusCode.Gone, (await Post(nobody, "invitations/preview", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await Post(them, "invitations/accept", body)).StatusCode);

        var sent = Assert.Single(await Get<Invitation[]>(owner, "invitations"));

        Assert.Equal((link.Id, "accepted", "Stranger"), (sent.Id, sent.State, sent.AcceptedByName));

        // the admin was not asked, and can see it
        Assert.Equal(new Inviter(u.Friend, $"{u.Tag} friend"), (await Get<AccessUser[]>(admin, "access/users")).Single(x => x.Id == sent.AcceptedBy).InvitedBy);
    }

    [Fact]
    public async Task WhatIsRefused()
    {
        var u = await Setup();
        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        using var them = Client(await Stranger(), ApiScopes.MediaWrite);

        Assert.Equal(HttpStatusCode.Forbidden, (await Post(them, "invitations", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, "invitations", new { email = "gran" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(owner, "invitations", new { groupId = u.FriendGroup })).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await Post(them, "invitations/accept", new { token = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await Post(them, "invitations/accept", new { token = "made up" })).StatusCode);

        var link = await Answer<InvitationLink>(await Post(owner, "invitations", new { email = "gran@example.test" }));

        Assert.True((await Answer<InvitationPreview>(await Post(them, "invitations/preview", new { token = link.Token }))).IsForOneAddress);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(them, "invitations/accept", new { token = link.Token })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(owner, "invitations/accept", new { token = link.Token })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await them.DeleteAsync(new Uri($"/api/v1/invitations/{link.Id}", UriKind.Relative), Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(new Uri($"/api/v1/invitations/{link.Id}", UriKind.Relative), Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await Post(them, "invitations/preview", new { token = link.Token })).StatusCode);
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

    async Task<string> Stranger()
    {
        var externalId = $"google-oauth2|{Guid.CreateVersion7():N}";

        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(
            "INSERT INTO media.external_identity (external_id, created, modified, name, email, email_verified) VALUES (@externalId, NOW(), NOW(), 'Stranger', @externalId || '@example.test', TRUE);",
            new { externalId });

        return externalId;
    }

    static async Task<HttpResponseMessage> Post(HttpClient client, string path, object body) =>
        await client.PostAsJsonAsync($"/api/v1/{path}", body, JsonOptions, Token);

    static async Task<Guid> Created(HttpClient client, string path, object body) => await Answer<Guid>(await Post(client, path, body));

    static async Task<T> Answer<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, Token))!;
    }

    static async Task<T> Get<T>(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<T>($"/api/v1/{path}", JsonOptions, Token))!;
}
