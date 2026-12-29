using System.Net;
using System.Net.Http.Json;
using Dapper;
using MawMedia.Models;
using NodaTime;

namespace MawMedia.Services.Tests.Api;

// view only links over http, from making one to turning it off.  the rules are in
// ShareLinkTests
public class ShareLinkRoutesTests
    : ApiTestBase
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    readonly TestFixture _fixture;

    public ShareLinkRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AnOwnerMakesReviewsAndTurnsOffALink()
    {
        var u = await Setup();
        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);

        var link = await Make(owner, new { categoryId = u.Category, label = " the team " });

        Assert.Equal((u.Category, "the team", "working", null, null), (link.CategoryId, link.Label, link.State, link.Expires, link.LastUsed));
        Assert.Equal(43, link.Token!.Length);

        // the same address again when reviewing it, and not in the database as it is
        Assert.Equal(link, Assert.Single(await Links(owner)));
        Assert.Equal(link, Assert.Single(await Links(owner, $"?categoryId={u.Category}")));
        Assert.Empty(await Links(owner, $"?categoryId={Guid.CreateVersion7()}"));

        await using (var conn = _fixture.SetupDataSource.CreateConnection())
        {
            var stored = await conn.QuerySingleAsync<string>("SELECT ROW_TO_JSON(sl)::TEXT FROM media.share_link sl WHERE id = @id;", new { id = link.Id });

            Assert.DoesNotContain(link.Token, stored, StringComparison.Ordinal);
            Assert.DoesNotContain(Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(link.Token)), stored, StringComparison.OrdinalIgnoreCase);
        }

        var ends = SystemClock.Instance.GetCurrentInstant() + Duration.FromDays(3);

        Assert.Equal(HttpStatusCode.NoContent, await Put(owner, link.Id, new { label = "the team", expires = ends }));

        var changed = Assert.Single(await Links(owner));

        Assert.Equal(link.Token, changed.Token);
        Assert.InRange((changed.Expires!.Value - ends).TotalSeconds, -1, 1);

        Assert.Equal(HttpStatusCode.NoContent, await Delete(owner, link.Id));

        var off = Assert.Single(await Links(owner));

        Assert.Equal(("off", null), (off.State, off.Token));
        Assert.Equal(HttpStatusCode.NotFound, await Delete(owner, link.Id));
    }

    [Fact]
    public async Task WhatIsRefused()
    {
        var u = await Setup();
        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        using var reader = Client(u.FriendExternalId, ApiScopes.MediaRead);
        using var other = Client(BothExternalId(u), ApiScopes.MediaWrite);
        using var nobody = Factory.CreateClient();

        var link = await Make(owner, new { categoryId = u.Category });

        Assert.Equal(HttpStatusCode.NotFound, await Post(other, new { categoryId = u.Category }));
        Assert.Equal(HttpStatusCode.NotFound, await Post(owner, new { categoryId = Guid.CreateVersion7() }));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(owner, new { categoryId = u.Category, expires = "2001-01-01T00:00:00Z" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(owner, new { categoryId = u.Category, label = new string('x', 101) }));
        Assert.Equal(HttpStatusCode.BadRequest, await Put(owner, link.Id, new { label = new string('x', 101) }));
        Assert.Equal(HttpStatusCode.Forbidden, await Post(reader, new { categoryId = u.Category }));
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(nobody, new { categoryId = u.Category }));

        Assert.Empty(await Links(other));
        Assert.Equal(HttpStatusCode.NotFound, await Put(other, link.Id, new { label = "mine" }));
        Assert.Equal(HttpStatusCode.NotFound, await Delete(other, link.Id));

        Assert.Equal(link, Assert.Single(await Links(owner)));
    }

    // the link is found by its hash, so losing the key only means it cannot be copied again
    [Fact]
    public async Task OneWhoseKeyIsLostIsStillListed()
    {
        var u = await Setup();
        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        var link = await Make(owner, new { categoryId = u.Category });

        await using (var conn = _fixture.SetupDataSource.CreateConnection())
        {
            await conn.ExecuteAsync("UPDATE media.share_link SET token_encrypted = '\\x0102' WHERE id = @id;", new { id = link.Id });
        }

        Assert.Equal(link with { Token = null }, Assert.Single(await Links(owner)));
    }

    async Task<Universe> Setup()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(
            """
            UPDATE media.category SET owner_id = @user WHERE id = @category;

            INSERT INTO media.external_identity (external_id, user_id, created, modified, name, email, email_verified)
            VALUES (@externalId, @both, NOW(), NOW(), 'both', @externalId || '@example.test', TRUE);
            """,
            new { user = u.Friend, category = u.Category, both = u.Both, externalId = BothExternalId(u) });

        return u;
    }

    // who sees the category, and does not own it
    static string BothExternalId(Universe u) => $"restrict-both-{u.Tag}";

    static async Task<ShareLink> Make(HttpClient client, object body)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/share-links", body, JsonOptions, Token);

        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl!.NoStore);

        return (await response.Content.ReadFromJsonAsync<ShareLink>(JsonOptions, Token))!;
    }

    static async Task<ShareLink[]> Links(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<ShareLink[]>($"/api/v1/share-links{query}", JsonOptions, Token))!;

    static async Task<HttpStatusCode> Post(HttpClient client, object body)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/share-links", body, JsonOptions, Token);

        return response.StatusCode;
    }

    static async Task<HttpStatusCode> Put(HttpClient client, Guid id, object body)
    {
        using var response = await client.PutAsJsonAsync($"/api/v1/share-links/{id}", body, JsonOptions, Token);

        return response.StatusCode;
    }

    static async Task<HttpStatusCode> Delete(HttpClient client, Guid id)
    {
        using var response = await client.DeleteAsync(new Uri($"/api/v1/share-links/{id}", UriKind.Relative), Token);

        return response.StatusCode;
    }
}
